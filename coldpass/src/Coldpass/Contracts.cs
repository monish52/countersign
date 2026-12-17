namespace Coldpass;

// What the screens send.

public sealed record Decision(bool Release, bool Alike = false);

public sealed record Which(string? Why);

public sealed record WardReturn(bool InBox);

public sealed record NewEmergency(string? Site, string? Group, int Units);

public sealed record ClockChange(bool? Running, double? Speed);

public sealed record TamperWith(string? Device, long Seq, double Value);
