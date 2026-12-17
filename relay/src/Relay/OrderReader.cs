using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace Relay;

public sealed record OrderDraft(string Reader, string? RecipeId, int? Count, string? Batch, bool Urgent, double? DueIn, List<string> Missing);

/// <summary>Turns a plain sentence into an order. A person always sees it and presses the button.</summary>
public sealed partial class OrderReader(AnthropicClient? client, Store store, ILogger<OrderReader> log)
{
    public bool UsesClaude => client is not null;

    public async Task<OrderDraft> Read(string text, double labNow, CancellationToken ct)
    {
        var recipes = store.Recipes();
        if (client is not null)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
            patience.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                return await WithClaude(client, text, labNow, recipes, patience.Token);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(e, "Claude could not read the order. Using the simple reader.");
            }
        }
        return Simple(text, labNow, recipes);
    }

    [GeneratedRegex(@"\b(?:batch|lot)\s+(?=[\w\-/]*\d)([A-Za-z0-9][\w\-/]*)", RegexOptions.IgnoreCase)]
    private static partial Regex BatchWords();

    [GeneratedRegex(@"\b([A-Z]{1,4}-?\d[\w\-/]*)\b")]
    private static partial Regex BatchCode();

    [GeneratedRegex(@"\b(?:by|before)\s+(\d{1,2})(?:[:.](\d{2}))?\s*(am|pm)?", RegexOptions.IgnoreCase)]
    private static partial Regex ByTime();

    [GeneratedRegex(@"\b(?:in|within)\s+(\d+(?:\.\d+)?|an?|one|two|three|four|five|six)\s*(day|hour|hr|minute|min)", RegexOptions.IgnoreCase)]
    private static partial Regex InTime();

    [GeneratedRegex(@"\b(\d{1,3}|one|two|three|four|five|six|seven|eight|nine|ten|twelve|a dozen)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CountWord();

    [GeneratedRegex(@"\b(urgent|urgently|asap|rush|priority|right away|immediately)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UrgentWord();

    [GeneratedRegex(@"\b(?:not|isn't|non)[\s-]+urgent\b|\bno\s+(?:rush|hurry)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotUrgent();

    static readonly Dictionary<string, double> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = 1,
        ["an"] = 1,
        ["one"] = 1,
        ["two"] = 2,
        ["three"] = 3,
        ["four"] = 4,
        ["five"] = 5,
        ["six"] = 6,
        ["seven"] = 7,
        ["eight"] = 8,
        ["nine"] = 9,
        ["ten"] = 10,
        ["twelve"] = 12,
        ["a dozen"] = 12,
    };

    static double Value(string s) => Words.TryGetValue(s, out var v) ? v : double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Reads the usual ways people ask, with no internet. Each part is removed once found, so "by 4 pm" can't become four tubes.</summary>
    public static OrderDraft Simple(string text, double labNow, List<Recipe> recipes)
    {
        var rest = text;
        Match Take(Regex r)
        {
            var m = r.Match(rest);
            if (m.Success)
                rest = rest.Remove(m.Index, m.Length).Insert(m.Index, " ");
            return m;
        }

        var batch =
            Take(BatchWords()) is { Success: true } b ? b.Groups[1].Value
            : Take(BatchCode()) is { Success: true } code ? code.Groups[1].Value
            : null;
        double? due = null;
        if (Take(ByTime()) is { Success: true } by)
        {
            var hour = int.Parse(by.Groups[1].Value, CultureInfo.InvariantCulture);
            var half = by.Groups[3].Value.ToLowerInvariant();
            if (half == "pm" && hour < 12 || half == "" && hour is >= 1 and <= 7)
                hour += 12;
            var minutes = (hour - 9) * 60 + (by.Groups[2].Success ? int.Parse(by.Groups[2].Value, CultureInfo.InvariantCulture) : 0) - labNow % 1440;
            due = minutes > 0 ? minutes : minutes + 1440;
        }
        else if (Take(InTime()) is { Success: true } within)
            due =
                Value(within.Groups[1].Value)
                * char.ToLowerInvariant(within.Groups[2].Value[0]) switch
                {
                    'd' => 1440,
                    'h' => 60,
                    _ => 1,
                };

        var urgent = !Take(NotUrgent()).Success && UrgentWord().IsMatch(rest);
        var lower = rest.ToLowerInvariant();
        var recipe = recipes.FirstOrDefault(r => lower.Contains(r.Name.ToLowerInvariant()))
            ?? recipes.FirstOrDefault(r =>
                r.Name.ToLowerInvariant().Split(' ').Any(w => w.Length > 4 && w != "tests" && lower.Contains(w[..Math.Min(w.Length, 6)]))
            );
        int? count = CountWord().Match(rest) is { Success: true } n ? (int)Value(n.Value) : null;

        return Done("Simple reader", recipe?.Id, count, batch, urgent, due);
    }

    static OrderDraft Done(string reader, string? recipe, int? count, string? batch, bool urgent, double? due)
    {
        List<string> missing = [];
        if (recipe is null)
            missing.Add("which test");
        if (count is null)
            missing.Add("how many tubes");
        if (batch is null)
            missing.Add("which batch");
        if (due is null)
            missing.Add("when it is needed");
        return new(reader, recipe, count, batch, urgent, due, missing);
    }

    static async Task<OrderDraft> WithClaude(AnthropicClient client, string text, double labNow, List<Recipe> recipes, CancellationToken ct)
    {
        static JsonElement J(object v) => JsonSerializer.SerializeToElement(v);
        var now = TimeSpan.FromMinutes(540 + labNow).ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var reply = await client.Beta.Messages.Create(
            new MessageCreateParams
            {
                Model = "claude-opus-5-5",
                MaxTokens = 4000,
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Low,
                    Format = new BetaJsonOutputFormat
                    {
                        Schema = new Dictionary<string, JsonElement>
                        {
                            ["type"] = J("object"),
                            ["additionalProperties"] = J(false),
                            ["required"] = J(new[] { "recipe", "count", "batch", "urgent", "dueInMinutes" }),
                            ["properties"] = J(
                                new
                                {
                                    recipe = new { type = new[] { "string", "null" }, @enum = recipes.Select(r => (string?)r.Id).Append(null).ToArray() },
                                    count = new { type = new[] { "integer", "null" } },
                                    batch = new { type = new[] { "string", "null" } },
                                    urgent = new { type = "boolean" },
                                    dueInMinutes = new { type = new[] { "number", "null" } },
                                }
                            ),
                        },
                    },
                },
                Messages =
                [
                    new BetaUserMessageParam
                    {
                        Content = $"""
                        A lab worker typed an order. Fill in the fields. Use null for anything they didn't say, so that a person can add it.
                        Tests: {string.Join(", ", recipes.Select(r => $"{r.Id} = {r.Name}"))}. The lab clock says {now}.

                        <order>{text}</order>
                        """,
                    },
                ],
            },
            cancellationToken: ct
        );
        if (reply.StopReason?.Raw() != "end_turn")
            throw new InvalidOperationException($"Claude stopped early: {reply.StopReason?.Raw()}.");
        using var doc = JsonDocument.Parse(string.Concat(reply.Content.Select(b => b.TryPickText(out var t) ? t.Text : "")));
        var d = doc.RootElement;
        T? Get<T>(string name)
        {
            var e = d.GetProperty(name);
            return e.ValueKind == JsonValueKind.Null ? default : e.Deserialize<T>();
        }
        return Done(
            "Claude",
            Get<string>("recipe"),
            Get<int?>("count"),
            Get<string>("batch"),
            d.GetProperty("urgent").GetBoolean(),
            Get<double?>("dueInMinutes")
        );
    }
}
