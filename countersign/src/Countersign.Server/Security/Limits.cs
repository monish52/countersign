using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;

namespace Countersign.Server;

/// <summary>How much one visitor may send, and how often.</summary>
public static class Limits
{
    /// <summary>The most any request may carry, except the two that bring pictures.</summary>
    public const long Body = 1024 * 1024;
    public static readonly RequestSizeLimitAttribute Pictures = new(25 * 1024 * 1024);

    public static void AddLimits(this IServiceCollection services, string? addressHeader)
    {
        // Behind a host's proxy every visitor seems to come from the proxy. The header that says who it really was must be one
        // the proxy writes itself: X-Forwarded-For can be filled in by the visitor, to look like somebody new at each try.
        if (addressHeader is not null)
            services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
                o.ForwardedForHeaderName = addressHeader;
                o.KnownIPNetworks.Clear();
                o.KnownProxies.Clear();
            });
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.OnRejected = async (c, ct) => await c.HttpContext.Response.WriteAsJsonAsync(new { message = "Too many tries. Wait a minute." }, ct);
            o.AddPolicy(Policies.JoinLimit, http => PerMinute(http, 10));
            o.AddPolicy(Policies.SignInLimit, http => PerMinute(http, 20));
            // Everything that changes something. The bench box beside the server is on this computer, and isn't limited.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                HttpMethods.IsGet(http.Request.Method) || http.Connection.RemoteIpAddress is not { } ip || IPAddress.IsLoopback(ip)
                    ? RateLimitPartition.GetNoLimiter("")
                    : PerMinute(http, 240)
            );
        });
    }

    static RateLimitPartition<string> PerMinute(HttpContext http, int most) =>
        RateLimitPartition.GetFixedWindowLimiter($"{http.Connection.RemoteIpAddress}", _ => new() { PermitLimit = most, Window = TimeSpan.FromMinutes(1) });
}
