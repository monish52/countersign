using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Countersign.Server;

/// <summary>Carries only "something changed" messages. The page then asks for what it is allowed to see.</summary>
[Authorize]
public sealed class LiveHub : Hub;

public sealed class Live(IHubContext<LiveHub> hub, Db db, IConfiguration config)
{
    readonly bool practice = config.GetValue("Practice", false);
    volatile bool used; // true once this server has written it down, so it is written once and not at every change

    /// <param name="byHand">False when a machine sent it by itself, such as the incubator's hourly temperature.</param>
    public Task Changed(string what, string? id = null, bool byHand = true)
    {
        if (practice && byHand && what == "sample" && !used)
        {
            using var c = db.Open();
            c.Execute("UPDATE lab SET used = TRUE WHERE NOT used");
            used = true;
        }
        return hub.Clients.All.SendAsync("changed", new { what, id });
    }

    /// <summary>The practice lab has just been set up again, so the next guided tour can use it as it is.</summary>
    public void Fresh()
    {
        using var c = db.Open();
        c.Execute("UPDATE lab SET used = FALSE");
        used = false;
    }

    /// <summary>Nobody has worked in the practice lab since it was set up.</summary>
    public bool IsFresh()
    {
        using var c = db.Open();
        return !c.ExecuteScalar<bool>("SELECT used FROM lab");
    }
}
