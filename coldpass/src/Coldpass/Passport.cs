using Countersign.Core;

namespace Coldpass;

public sealed record Reading(long Seq, double At, double Value, bool Signed);

public sealed record Leg(
    string Place,
    string Name,
    string Sort,
    double From,
    double? To,
    double Top,
    double? Warmest,
    double TooWarm,
    double Missing,
    bool Signed,
    List<Reading> Readings
);

/// <param name="Accepted">Problems that a medical officer saw before releasing the bag. The release is itself a signed record.</param>
public sealed record PassportView(bool Proven, List<string> Problems, List<string> Accepted, double? ReleasedAt, List<Leg> Legs);

/// <summary>
/// A bag's proof of cold, worked out again from the signed records alone: where it was, when, and how warm.
/// It doesn't trust what the live network believes, so if someone edits a record or the two disagree, this is where it shows.
/// </summary>
public static class Passport
{
    public static PassportView Build(
        Bag bag,
        double now,
        List<BoxEvent> moves,
        Func<string, double, double, List<BoxEvent>> records,
        Func<BoxEvent, bool> fits,
        Func<double, long> toReal,
        Func<long, double> fromReal
    )
    {
        var legs = new List<Leg>();
        var problems = new List<string>();
        var accepted = new List<string>();
        double? released = null;
        Stay? before = null;
        if (!moves.All(fits))
            problems.Add("A record of where it has been was changed after it was signed.");
        var stays = StaysFrom(moves, fromReal);
        var here = bag.State is BagState.Stored or BagState.Travelling ? bag.Place : null;
        var signedHere = stays.LastOrDefault(x => x.To is null)?.Place;
        if (here != signedHere)
            problems.Add(
                $"The network says it is in {(here is null ? "no fridge or box" : NameOf(here))}, and the signed records say {(signedHere is null ? "no fridge or box" : NameOf(signedHere))}."
            );
        foreach (var stay in stays)
        {
            var end = stay.To ?? now;
            if (before?.To is { } left && stay.From - left > 5)
                problems.Add($"There is no record for {stay.From - left:0} minutes between {NameOf(before.Place)} and {NameOf(stay.Place)}.");
            before = stay;
            var sort =
                stay.Place.StartsWith("box-") ? "box"
                : stay.Place.EndsWith("wardbox") ? "ward"
                : "fridge";
            var every = sort switch
            {
                "box" => Limits.BoxReads,
                "ward" => 10,
                _ => Limits.FridgeReads,
            };
            var top =
                bag.Kind == Kind.Platelets ? Limits.PlateletTop
                : sort == "fridge" ? Limits.FridgeTop
                : Limits.BoxTop;

            // A fridge reading covers the hour before it, so look one step past each end.
            var all = records(stay.Place, stay.From - (sort == "fridge" ? every : 0), end + (sort == "fridge" ? 0 : 1));
            if (all.LastOrDefault(e => e.Type == SeenTypes.Decided && e.SampleId == bag.Code && e.Value == 1 && fits(e)) is { } release)
            {
                // A person saw everything up to here and released the bag. That explains a warm spell or a gap, never a changed record.
                released = fromReal(release.At);
                accepted.AddRange(problems.Where(p => !p.Contains("changed after")));
                problems.RemoveAll(p => !p.Contains("changed after"));
            }
            var found = all.Where(e => e.Type == SeenTypes.Reading && e.Value is not null && (sort != "ward" || e.SampleId == bag.Code)).ToList();
            var readings = found.Select(e => new Reading(e.Seq, fromReal(e.At), e.Value!.Value, fits(e))).ToList();
            double missing = 0,
                last = stay.From;
            foreach (var at in readings.Select(r => r.At).Where(a => a >= stay.From).Append(end))
            {
                missing += Math.Max(0, at - last - every - 1);
                last = Math.Max(last, at);
            }
            double warm = readings.Count(r => r.Value > top) * every;
            var signed = readings.All(r => r.Signed);
            var name = NameOf(stay.Place);

            if (!signed)
                problems.Add($"A reading in {name} was changed after it was signed.");
            var list = released >= stay.From ? accepted : problems;
            if (missing > Limits.GapAllowed)
                list.Add($"{name} has no reading for {missing:0} minutes.");
            if (warm > Limits.AskAfter && sort != "fridge")
                list.Add($"{name} was above {top} °C for about {warm:0} minutes.");
            if (sort == "fridge" && warm > 60)
                list.Add($"{name} was above {top} °C during {readings.Count(r => r.Value > top)} hourly readings.");
            legs.Add(
                new(stay.Place, name, sort, stay.From, stay.To, top, readings.Count == 0 ? null : readings.Max(r => r.Value), warm, missing, signed, readings)
            );
        }
        if (bag.Held is not null)
            problems.Add(problems.Count == 0 ? $"{bag.Held}. A medical officer has to decide." : "A medical officer has to decide.");
        return new(problems.Count == 0, problems, accepted, accepted.Count > 0 ? released : null, legs);
    }

    /// <summary>Pairs each signed "in" with the next signed "out" at the same place.</summary>
    static List<Stay> StaysFrom(List<BoxEvent> moves, Func<long, double> fromReal)
    {
        var outs = moves.Where(m => m.Type == SeenTypes.Out).ToList();
        var stays = new List<Stay>();
        foreach (var i in moves.Where(m => m.Type == SeenTypes.In).OrderBy(m => m.At))
        {
            var left = outs.Where(o => o.BoxId == i.BoxId && (o.At > i.At || (o.At == i.At && o.Seq > i.Seq))).MinBy(o => (o.At, o.Seq));
            if (left is not null)
                outs.Remove(left);
            stays.Add(
                new()
                {
                    Place = i.BoxId,
                    From = fromReal(i.At),
                    To = left is null ? null : fromReal(left.At),
                }
            );
        }
        // A bag can be put down and taken out again in the same minute. The short stay comes first, or the next one looks like a gap.
        return [.. stays.OrderBy(s => s.From).ThenBy(s => s.To ?? double.MaxValue)];
    }

    public static string NameOf(string place)
    {
        if (place.StartsWith("box-"))
            return $"Box {place[4..]}";
        var cut = place.LastIndexOf('-');
        var site = City.At(place[..cut]).Name;
        return place[(cut + 1)..] switch
        {
            "wardbox" => $"{site} ward box",
            "p" => $"{site} platelet shaker",
            var n => City.At(place[..cut]).Fridges == 1 ? $"{site} fridge" : $"{site} fridge {n}",
        };
    }
}
