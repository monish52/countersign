using System.Text;
using Countersign.Core;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>Who did what, and when. Each line carries the hash of the line before, so an edited line breaks the chain.
/// It does not stop someone who rewrites every line after it: ENGINEERING.md says what production would add.</summary>
public static class Audit
{
    public static void Add(NpgsqlConnection c, string actor, string action, string subject, string detail, long? at = null)
    {
        var last = c.QueryFirstOrDefault<AuditRow>("SELECT * FROM audit ORDER BY seq DESC LIMIT 1");
        var row = new AuditRow
        {
            Seq = (last?.Seq ?? 0) + 1,
            At = at ?? Clock.Now(),
            Actor = actor,
            Action = action,
            Subject = subject,
            Detail = detail,
            PrevHash = last?.Hash ?? "start",
        };
        row.Hash = HashOf(row);
        c.Execute(
            "INSERT INTO audit (seq, at, actor, action, subject, detail, prevHash, hash) VALUES (@Seq, @At, @Actor, @Action, @Subject, @Detail, @PrevHash, @Hash)",
            row
        );
    }

    public static (bool Ok, long Count, long? BrokenAt) Verify(NpgsqlConnection c)
    {
        var prev = "start";
        long n = 0,
            expected = 1;
        foreach (var row in c.Query<AuditRow>("SELECT * FROM audit ORDER BY seq", buffered: false))
        {
            if (row.Seq != expected || row.PrevHash != prev || HashOf(row) != row.Hash)
                return (false, n, row.Seq);
            prev = row.Hash;
            n++;
            expected++;
        }
        return (true, n, null);
    }

    static string HashOf(AuditRow r) =>
        EventChain.Sha(Encoding.UTF8.GetBytes($"{r.Seq}\n{r.At}\n{r.Actor}\n{r.Action}\n{r.Subject}\n{r.Detail}\n{r.PrevHash}"));
}
