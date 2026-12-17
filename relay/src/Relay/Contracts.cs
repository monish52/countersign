namespace Relay;

// What the screens send.

public sealed record ClockChange(bool? Running, double? Speed);

public sealed record ModeChange(string? Mode);

public sealed record NewOrder(string? RecipeId, int Count, string? Batch, bool Urgent, double DueIn);

public sealed record OrderText(string? Text, double Now);

public sealed record AnswerText(string? Answer);

public sealed record NewRecipe(string? Name, RecipeStep?[]? Steps);

public sealed record NewValue(double Value);
