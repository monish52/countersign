using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Countersign.Server;

/// <summary>Plugs our sessions into ASP.NET's own sign-in system, so endpoints and the live hub use the standard checks.</summary>
public sealed class SessionHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logs, UrlEncoder encoder, Auth auth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logs, encoder)
{
    public const string Name = "session";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (TokenOf(Request) is not { } token)
            return Task.FromResult(AuthenticateResult.NoResult());
        if (auth.Who(token) is not { } u)
            return Task.FromResult(AuthenticateResult.Fail("The session has ended."));
        Claim[] claims = [new(ClaimTypes.NameIdentifier, u.Id), new(ClaimTypes.Name, u.Name), new(ClaimTypes.Role, u.Role), new("title", u.Title)];
        return Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity(claims, Name)), Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) => Answer(401, "Please sign in again.");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        Answer(403, "Your role can't do this. Sign in as the quality officer or the head of the lab.");

    Task Answer(int status, string message)
    {
        Response.StatusCode = status;
        return Response.WriteAsJsonAsync(new { message });
    }

    /// <summary>A browser can't send headers on a web socket, so the live hub alone may take the token from the address.</summary>
    public static string? TokenOf(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.Ordinal))
            return header[7..];
        return request.Path.StartsWithSegments("/live") && request.Query["access_token"].ToString() is { Length: > 0 } token ? token : null;
    }
}

public static class People
{
    public static Person Me(this ClaimsPrincipal p) =>
        new(p.FindFirstValue(ClaimTypes.NameIdentifier)!, p.Identity!.Name!, p.FindFirstValue(ClaimTypes.Role)!, p.FindFirstValue("title")!);
}

/// <summary>Who is asking.</summary>
public sealed record Person(string Id, string Name, string Role, string Title)
{
    public bool MayDecide => Role is Roles.Quality or Roles.Admin;
}
