namespace Countersign.Server;

public static class Policies
{
    /// <summary>Signing decisions: the quality officer and the head of the lab.</summary>
    public const string Decide = "decide";

    /// <summary>Adding boxes and switching them off: the head of the lab.</summary>
    public const string Manage = "manage";

    /// <summary>A box joins once, so more than a few tries a minute is somebody guessing.</summary>
    public const string JoinLimit = "join";

    /// <summary>Checking a PIN is slow on purpose, so a flood of guesses would keep the processor busy.</summary>
    public const string SignInLimit = "sign-in";
}
