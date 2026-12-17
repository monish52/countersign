using System.Security.Cryptography;
using System.Text;
using Countersign.Core;
using Dapper;
using Npgsql;

namespace Countersign.Server;

public static class Roles
{
    public const string Analyst = "analyst",
        Quality = "quality",
        Admin = "admin";
}

public sealed class Auth(Db db)
{
    static readonly TimeSpan Shift = TimeSpan.FromHours(12),
        Lockout = TimeSpan.FromMinutes(5);
    const int MaxWrongPins = 5;

    public const int PinRounds = 210_000;

    public static string HashPin(string pin, string salt, int rounds = PinRounds) =>
        Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(pin, Encoding.UTF8.GetBytes(salt), rounds, HashAlgorithmName.SHA256, 32));

    public string? SignIn(string userId, string pin)
    {
        if (!PinFits(userId, pin, "sign in"))
            return null;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        db.Write(c =>
        {
            c.Execute("DELETE FROM sessions WHERE expiresAt < @now", new { now = Clock.Now() });
            c.Execute(
                "INSERT INTO sessions (token, userId, expiresAt) VALUES (@hash, @userId, @expires)",
                new
                {
                    hash = HashToken(token),
                    userId,
                    expires = Clock.Now() + (long)Shift.TotalMilliseconds,
                }
            );
        });
        return token;
    }

    public void SignOut(string token) => db.Write(c => c.Execute("DELETE FROM sessions WHERE token = @hash", new { hash = HashToken(token) }));

    public UserRow? Who(string token)
    {
        using var c = db.Open();
        return c.QueryFirstOrDefault<UserRow>(
            "SELECT u.* FROM users u JOIN sessions s ON s.userId = u.id WHERE s.token = @hash AND s.expiresAt > @now",
            new { hash = HashToken(token), now = Clock.Now() }
        );
    }

    /// <summary>
    /// Asked again at every signature, so an unlocked screen isn't enough to approve a batch.
    /// A four-digit PIN has only 10,000 values, so five wrong ones lock the person out for a while.
    /// </summary>
    public bool PinFits(string userId, string pin, string purpose)
    {
        UserRow? u;
        using (var c = db.Open())
            u = c.QueryFirstOrDefault<UserRow>("SELECT * FROM users WHERE id = @userId", new { userId });
        if (u is null)
            return false;
        if (u.LockedUntil > Clock.Now())
            throw new RuleBroken("Too many wrong PINs. Wait five minutes and try again.");

        // The slow hash runs outside the transaction, so it never holds up the one writer.
        var fits = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashPin(pin, u.Salt, u.PinRounds)), Encoding.ASCII.GetBytes(u.PinHash));
        if (fits && u.FailedPins == 0)
            return true;
        db.Write(c =>
        {
            // Looked at again here: wrong guesses sent at the same moment may have locked the person since we first looked.
            if (c.ExecuteScalar<long?>("SELECT lockedUntil FROM users WHERE id = @Id", u) > Clock.Now())
                fits = false;
            else if (fits)
                c.Execute("UPDATE users SET failedPins = 0, lockedUntil = NULL WHERE id = @Id", u);
            else
                CountWrongPin(c, u, purpose);
        });
        return fits;
    }

    /// <summary>Signing means typing the PIN again. A wrong one signs nothing.</summary>
    public void MustFit(Person by, string? pin)
    {
        if (!PinFits(by.Id, pin ?? "", "sign"))
            throw new RuleBroken("That PIN is not right, so nothing was signed.");
    }

    static void CountWrongPin(NpgsqlConnection c, UserRow u, string purpose)
    {
        // Counted inside the transaction, so several guesses sent at once can't share one try.
        var wrong = c.ExecuteScalar<int>("UPDATE users SET failedPins = failedPins + 1 WHERE id = @Id RETURNING failedPins", u);
        Audit.Add(c, u.Name, "Wrong PIN", u.Id, $"Try {wrong} of {MaxWrongPins}, to {purpose}.");
        if (wrong < MaxWrongPins)
            return;
        c.Execute("UPDATE users SET failedPins = 0, lockedUntil = @until WHERE id = @Id", new { until = Clock.Now() + (long)Lockout.TotalMilliseconds, u.Id });
        Audit.Add(c, "Countersign", "Person locked out", u.Id, "Five wrong PINs in a row. Locked for five minutes.");
    }

    /// <summary>Only the hash is stored, so a copy of the database can't be used to act as someone.</summary>
    static string HashToken(string token) => EventChain.Sha(Encoding.ASCII.GetBytes(token));
}
