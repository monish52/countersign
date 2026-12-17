using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Countersign.Core;

namespace Countersign.Server;

public sealed record DraftNote(string Writer, string Text);

/// <summary>Drafts the note a quality officer would write. A person always edits and signs it.</summary>
public sealed class NoteWriter(AnthropicClient? client, ILogger<NoteWriter> log)
{
    public async Task<DraftNote> Draft(FindingRow f, SampleRow s, TestMethod m, string analyst, CancellationToken ct)
    {
        if (client is not null)
        {
            try
            {
                var facts = JsonSerializer.Serialize(
                    new
                    {
                        sample = s.Id,
                        s.Product,
                        s.Batch,
                        test = m.Name,
                        limit = m.LimitText,
                        analyst,
                        finding = f.Title,
                        f.Detail,
                        onPaper = f.Paper,
                        fromDevice = f.Device,
                    }
                );
                var text = await ClaudeCall.Text(
                    client,
                    new MessageCreateParams
                    {
                        Model = ClaudeReader.ModelId,
                        MaxTokens = 4000,
                        Betas = ["server-side-fallback-2026-07-01"],
                        Fallbacks = new Default(),
                        OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                        Messages =
                        [
                            new BetaUserMessageParam
                            {
                                Content = $"""
                                Draft a short note for a quality officer in a medicine factory, who will edit and sign it.
                                Say what was found, what to check next and who to ask. Use only the facts below. Don't say anyone acted on purpose: the facts can't show that.
                                Plain English, under 90 words, no headings, no markdown.

                                {facts}
                                """,
                            },
                        ],
                    },
                    ct
                );
                return new("Claude", text.Trim());
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Claude could not draft the note. Using the template.");
            }
        }
        return new("Template", Template(f, s, m, analyst));
    }

    static string Template(FindingRow f, SampleRow s, TestMethod m, string analyst)
    {
        var next = f.Rule switch
        {
            Rules.ValueDiffers =>
                $"Ask {analyst} how the written number was obtained. Check the original machine record and repeat the test if the sample allows.",
            Rules.UnreportedRepeat when f.Paper is null && !s.OnPaper => $"Ask {analyst} why this reading was left out. Keep every reading with the record.",
            Rules.UnreportedRepeat => $"Ask {analyst} why the step was repeated and why it isn't on the sheet. Keep every reading with the record.",
            Rules.TypedByHand => $"Ask {analyst} why the machine could not give this number, and repeat the step on a connected machine if the sample allows.",
            Rules.NoResult => "Check what each machine sent and in which unit. Repeat the step that doesn't fit.",
            Rules.WrongOrder => $"Ask {analyst} to explain the order of the steps. Repeat the test if it can't be explained.",
            Rules.CountedTooSoon => "Treat the count as unproven. Keep the plate warm for the full time and count it again, or take a new plate.",
            Rules.IncubatorOutOfRange or Rules.IncubatorNotWatched =>
                "Find the incubator's own log for those hours, and check every other plate that was inside.",
            Rules.NoProof => $"Ask {analyst} which machine was used. If it isn't connected, record its number and attach the printout.",
            Rules.NeverScanned => "Find the sample and confirm it was received. Check the collection log for the same time.",
            Rules.TimeDiffers => $"Ask {analyst} when the entry was written. Compare with the neighbouring entries.",
            Rules.UnsavedWeighing => $"Ask {analyst} why the weight was not saved. Compare it with the one that was.",
            Rules.SignatureMissing or Rules.SamePerson => "Ask the lab head to arrange an independent check before release.",
            Rules.SumIsWrong => "Recalculate from the written weights and correct the entry with a dated signature.",
            Rules.PhotoUnclear => "Look at the photo and count by eye. If it isn't the plate, treat the count as unproven.",
            Rules.StickerUnknown => $"Ask {analyst} where the sticker came from. Keep the sheet, and find the box's own record of this step.",
            Rules.StickerWrongSample => "Set both samples aside and check which container was on the scale.",
            Rules.StickerWrongRow => $"Ask {analyst} to correct the sheet with a dated signature. Leave the sticker where it is.",
            Rules.StickerReprinted => $"Ask {analyst} for the other copy and the reason for printing again.",
            Rules.StickerUnsigned => $"Ask {analyst} to sign across the sticker with today's date and the reason it is late.",
            Rules.StickerLeftOff => $"Ask {analyst} why the number was written by hand. Find the sticker and keep it with the sheet.",
            Rules.OtherTest => $"Ask {analyst} why the first test was never finished. Keep its readings with this batch.",
            Rules.SheetReplaced => $"Put both sheets side by side. Ask {analyst} what was wrong with the first one, and keep them together.",
            Rules.LateRecord =>
                "Find out why the box was offline. Compare this reading with the signed result, and decide whether the batch has to be looked at again.",
            Rules.UnreadableEntry => $"Ask {analyst} what was meant, and correct the entry with one line through it, a dated signature and a reason.",
            Rules.RecordChanged => "Stop using this record. Ask the system owner who had access to the database and restore the signed copy.",
            _ => $"Review the record with {analyst}.",
        };
        var sides = (f.Paper is null ? "" : $"On paper: {f.Paper}. ") + (f.Device is null ? "" : $"Recorded: {f.Device}. ");
        return $"{f.Title} on sample {s.Id} ({m.Name.ToLowerInvariant()}, batch {s.Batch}). {sides}{f.Detail} Next: {next}";
    }
}
