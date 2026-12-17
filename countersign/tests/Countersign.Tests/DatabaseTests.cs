using Countersign.Server;
using Npgsql;

namespace Countersign.Tests;

public class DatabaseTests
{
    [Fact]
    public async Task Many_writers_at_once_keep_the_audit_chain_in_one_line()
    {
        using var db = new Db(TestDatabase.New());
        db.Migrate();
        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(w =>
                    Task.Run(() =>
                    {
                        for (var i = 0; i < 25; i++)
                            db.Write(c => Audit.Add(c, $"Writer {w}", "Test", "S-1", $"Line {i}"));
                    })
                )
        );
        using var c = db.Open();
        Assert.Equal((true, 200L, (long?)null), Audit.Verify(c));
    }

    [Fact]
    public void Starting_twice_changes_nothing()
    {
        var address = TestDatabase.New();
        using (var first = new Db(address))
        {
            first.Migrate();
            first.Write(c => Audit.Add(c, "Meera N", "Test", "S-1", "Still here"));
        }
        using var second = new Db(address);
        second.Migrate();
        using var c = second.Open();
        Assert.Equal(1, Audit.Verify(c).Count);
    }

    [Theory]
    [InlineData(
        "postgresql://lab:p%40ss@ep-cool.aws.neon.tech/neondb?sslmode=require&channel_binding=require",
        "ep-cool.aws.neon.tech",
        5432,
        "neondb",
        "p@ss",
        SslMode.VerifyFull
    )]
    [InlineData("postgres://lab:secret@db:5433/lab?sslmode=disable", "db", 5433, "lab", "secret", SslMode.Disable)]
    [InlineData("Host=localhost;Port=5434;Database=lab;Username=lab;Password=secret;SSL Mode=Prefer", "localhost", 5434, "lab", "secret", SslMode.Prefer)]
    public void Both_ways_of_writing_the_address_work(string address, string host, int port, string name, string password, SslMode ssl)
    {
        var b = new NpgsqlConnectionStringBuilder(Db.ConnectionString(address));
        Assert.Equal((host, port, name, "lab", password, ssl), (b.Host, b.Port, b.Database, b.Username, b.Password, b.SslMode));
    }
}
