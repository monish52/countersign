using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Countersign.Server;

/// <summary>Carries only "something changed" messages. The page then asks for what it is allowed to see.</summary>
[Authorize]
public sealed class LiveHub : Hub;

public sealed class Live(IHubContext<LiveHub> hub)
{
    public Task Changed(string what, string? id = null) => hub.Clients.All.SendAsync("changed", new { what, id });
}
