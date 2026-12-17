using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>The Postgres database. All times in it are Unix milliseconds.</summary>
public sealed class Db : IDisposable
{
    const long OneWriter = 5200; // any number, as long as every copy of the server uses the same one

    readonly NpgsqlDataSource source;

    public Db(string address) => source = NpgsqlDataSource.Create(ConnectionString(address));

    public NpgsqlConnection Open() => source.OpenConnection();

    /// <summary>
    /// Runs work in one transaction, one writer at a time. Each audit line carries the hash of the line before it, so two
    /// writers at once could both link to the same line. The lock ends with the transaction, whatever happens.
    /// </summary>
    public T Write<T>(Func<NpgsqlConnection, T> work)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute("SET LOCAL lock_timeout = '10s'; SELECT pg_advisory_xact_lock(@OneWriter)", new { OneWriter });
        var result = work(c);
        tx.Commit();
        return result;
    }

    public void Write(Action<NpgsqlConnection> work) =>
        Write(c =>
        {
            work(c);
            return 0;
        });

    /// <summary>A free database sleeps when nobody uses it, and a new one needs a moment to start. So the first call waits for it, for up to a minute and a half.</summary>
    public void WaitUntilReady(ILogger log)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                using var c = Open();
                return;
            }
            catch (NpgsqlException e)
                when (tries < 30 && e is not PostgresException { SqlState: PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidCatalogName })
            {
                log.LogInformation("The database isn't answering yet ({Reason}). Trying again.", e.Message);
                Thread.Sleep(3000);
            }
        }
    }

    /// <summary>Brings the database up to the newest version. Each step and its version number are saved together, so a crash can't leave half a step behind.</summary>
    public void Migrate()
    {
        Write(c => c.Execute("CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL)"));
        while (Write(Step)) { }
    }

    static bool Step(NpgsqlConnection c)
    {
        var version = c.ExecuteScalar<int?>("SELECT MAX(version) FROM schema_version") ?? 0;
        if (version >= Migrations.All.Length)
            return false;
        Migrations.All[version](c);
        c.Execute("INSERT INTO schema_version (version) VALUES (@next)", new { next = version + 1 });
        return true;
    }

    /// <summary>Hosts give the address as postgres://user:password@host/name. Npgsql wants it written as a list of settings.</summary>
    public static string ConnectionString(string address)
    {
        NpgsqlConnectionStringBuilder b;
        if (Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme is "postgres" or "postgresql")
        {
            var who = url.UserInfo.Split(':', 2);
            b = new()
            {
                Host = url.Host,
                Port = url.IsDefaultPort || url.Port < 0 ? 5432 : url.Port,
                Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
                Username = Uri.UnescapeDataString(who[0]),
                Password = who.Length > 1 ? Uri.UnescapeDataString(who[1]) : null,
                // "Require" only hides the traffic. VerifyFull also checks that the other end really is our database.
                SslMode = url.Query.Contains("sslmode=disable", StringComparison.Ordinal) ? SslMode.Disable : SslMode.VerifyFull,
            };
        }
        else
            b = new(address);
        b.MaxPoolSize = Math.Min(b.MaxPoolSize, 20);
        b.GssEncryptionMode = GssEncryptionMode.Disable; // Kerberos, which we don't use. Without this, each start on Linux logs a missing library
        b.ConnectionIdleLifetime = 60; // a free database goes to sleep and drops its connections, so don't keep old ones
        return b.ConnectionString;
    }

    public void Dispose() => source.Dispose();
}

public static class Clock
{
    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static DateTime Local(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

    /// <summary>
    /// The lab's time zone, by the name browsers use. People write the time on the lab's wall clock, so the screens must use it too,
    /// wherever the visitor sits. On a server abroad it is set with the TZ variable.
    /// </summary>
    public static string ZoneName { get; } =
        TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var name) ? name
        : "UTC";
}
