namespace Countersign.Server;

/// <summary>An expected "no". The message is shown to the person as it is. Anything else that is thrown is a real fault.</summary>
public abstract class Expected(string message, int status) : Exception(message)
{
    public int Status => status;
}

/// <summary>A rule of the lab was broken.</summary>
public sealed class RuleBroken(string message) : Expected(message, 400);

/// <summary>This person may not do this.</summary>
public sealed class NotAllowed(string message) : Expected(message, 403);

public sealed class NotHere(string message) : Expected(message, 404);

/// <summary>Something changed since the person last looked.</summary>
public sealed class Stale(string message) : Expected(message, 409);
