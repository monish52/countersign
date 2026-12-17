namespace Coldpass;

public enum Kind
{
    Red,
    Platelets,
}

public enum BagState
{
    Stored,
    Travelling,
    Ward,
    Used,
    Expired,
    Discarded,
}

public static class Blood
{
    public static readonly string[] Groups = ["O+", "B+", "A+", "AB+", "O-", "B-", "A-", "AB-"];
    public static readonly double[] Mix = [0.35, 0.31, 0.21, 0.08, 0.02, 0.015, 0.01, 0.005];

    public static double LifeDays(Kind k) => k == Kind.Red ? 42 : 5;

    /// <summary>Whether red cells of one group may go to a patient of another. The medical officer still decides.</summary>
    public static bool Suits(int donor, int patient)
    {
        string d = Groups[donor],
            p = Groups[patient];
        if (d.EndsWith('+') && p.EndsWith('-'))
            return false;
        return d[..^1].Replace("O", "").All(letter => p.Contains(letter));
    }
}

/// <summary>Working rules of the practice network. They follow the research notes, not any hospital's own procedure.</summary>
public static class Limits
{
    public const double FridgeTop = 6,
        BoxTop = 10,
        PlateletTop = 24;
    public const double AskAfter = 30; // minutes too warm before a person must decide
    public const double ThrowAfter = 120; // minutes too warm before the advice is to discard
    public const double GapAllowed = 10; // minutes a box may travel with no reading
    public const double ReturnWindow = 30; // with no proof, a bag back from a ward later than this is refused
    public const double BoxReads = 5,
        FridgeReads = 60; // minutes between signed readings
    public const double GiveUp = 360; // minutes before an unmet request counts as failed
}

public sealed record Site(
    string Id,
    string Name,
    string Group,
    double X,
    double Y,
    double RedADay,
    double PlateletsADay,
    double DonationsADay,
    double SplitShare,
    double Camp,
    int Fridges,
    int BookedPatients
)
{
    public bool Collects => DonationsADay > 0;
}

public static class City
{
    // Two owners: a hospital group with one main centre and three storage sites, and a separate charity centre.
    public static readonly Site[] Sites =
    [
        new("main", "Main hospital", "hospital", 47, 46, 11, 3.6, 21, 0.28, 0, 2, 0),
        new("charity", "Charity centre", "charity", 78, 67, 9, 1.8, 12, 0.18, 34, 2, 30),
        new("north", "North hospital", "hospital", 39, 15, 5.5, 1.2, 0, 0, 0, 1, 0),
        new("east", "East hospital", "hospital", 80, 27, 3.5, 0.7, 0, 0, 0, 1, 0),
        new("coast", "Coast clinic", "hospital", 18, 74, 1.4, 0.2, 0, 0, 0, 1, 0),
    ];

    public static Site At(string id) => Array.Find(Sites, s => s.Id == id) ?? throw new NetworkError("There is no such site.");

    // What a centre may charge for a bag, from the research notes. A trip's cost is my guess.
    public const double RedPrice = 1550,
        PlateletPrice = 400,
        TripCost = 250;

    public static double Minutes(string a, string b)
    {
        Site p = At(a),
            q = At(b);
        return Math.Round(12 + Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)) * 0.85);
    }

    public static bool SameOwner(string a, string b) => At(a).Group == At(b).Group;
}

/// <summary>A stretch of time a bag spent in one cold place. The proof is read from that place's signed records.</summary>
public sealed class Stay
{
    public string Place { get; set; } = "";
    public double From { get; set; }
    public double? To { get; set; }
}

public sealed class Bag
{
    public int Id { get; set; }
    public string Code => $"B-{Id}";
    public Kind Kind { get; set; }
    public int Group { get; set; }
    public string Site { get; set; } = "";
    public string Place { get; set; } = ""; // the fridge, shaker, box or ward it is in
    public double Born { get; set; }
    public double Ready { get; set; } // when its infection tests are back
    public double Expires { get; set; }
    public BagState State { get; set; }
    public bool Crossed { get; set; } // the rules let a bag change owner only once
    public bool Proven { get; set; } = true; // false once it has travelled with no readings, or was ever held for warmth or a gap
    public double Spell { get; set; } // minutes too warm in the place it is in now, added up
    public double Worst { get; set; } // the most it has had in any one place
    public double Gap { get; set; } // minutes with no reading
    public string? Held { get; set; } // why a person must look at it
    public double HeldSince { get; set; }
    public double? End { get; set; }
    public string? EndWhy { get; set; }
    public int TimesOut { get; set; } // how often it has gone to a ward
    public List<Stay> Stays { get; set; } = [];
}

/// <summary>A fridge, a platelet shaker, a travelling box or a ward box. Each has a sensor and signs its own records.</summary>
public sealed class Cold
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Site { get; set; } = "";
    public Kind For { get; set; }
    public bool Travels { get; set; }
    public double Set { get; set; }
    public double Top { get; set; }
    public double Temp { get; set; }
    public string? Fault { get; set; } // "open" or "broken"
    public double FaultSince { get; set; }
    public double? FixAt { get; set; }
    public bool SensorOff { get; set; }
    public double Hot { get; set; }
    public double LastSigned { get; set; } = -1e9;
    public double Peak { get; set; } = -1e9; // the warmest since the last signed reading
}

public sealed class Trip
{
    public int Id { get; set; }
    public string Box { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public Kind Kind { get; set; }
    public List<int> Bags { get; set; } = [];
    public double Leaves { get; set; }
    public double Arrives { get; set; }
    public string Why { get; set; } = ""; // supply, rescue, urgent or return
}

public sealed record PlanItem(int Bag, string Code, int Group, double DaysLeft, double Here, double There);

public sealed class Plan
{
    public int Id { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public Kind Kind { get; set; }
    public string Why { get; set; } = "rescue"; // rescue, shortage or urgent
    public string? Reason { get; set; }
    public List<PlanItem> Items { get; set; } = [];
    public double MadeAt { get; set; }
    public double Minutes { get; set; }
    public double Saves => Items.Sum(i => i.There - i.Here);
}

public sealed class Need
{
    public int Id { get; set; }
    public string Site { get; set; } = "";
    public Kind Kind { get; set; }
    public int Group { get; set; }
    public double At { get; set; }
    public int? Emergency { get; set; }
    public int? Coming { get; set; }
}

public sealed class WardBag
{
    public int Bag { get; set; }
    public double Until { get; set; }
    public bool ComesBack { get; set; }
    public double Out { get; set; }
}

public sealed class Alarm
{
    public int Id { get; set; }
    public string Cold { get; set; } = "";
    public string Text { get; set; } = "";
    public double Since { get; set; }
    public int Level { get; set; }
}

public sealed record Arrival(double At, string Site, bool Donation, Kind Kind, int Group, bool Split, bool Booked);

/// <summary>Something a device saw or a person did. The live server signs these.</summary>
public sealed record Seen(string Type, double At, string Place, string? Bag = null, double? Value = null, string? Unit = null);

public static class SeenTypes
{
    public const string Reading = "reading",
        In = "in",
        Out = "out",
        Opened = "lid_open",
        Closed = "lid_shut",
        Lost = "sensor_lost",
        Back = "sensor_back",
        Decided = "decided";
}

/// <summary>How a network works. The comparison runs the same days under four of these.</summary>
public sealed record Method(bool SeesStock, bool HasProof);

/// <summary>The guesses a visitor can change on the comparison page.</summary>
public sealed record Guess(double ReturnPercent = 1.6, double FaultsAYear = 0.55, double PhonePercent = 55)
{
    public Guess Sane() => new(Math.Clamp(ReturnPercent, 0, 15), Math.Clamp(FaultsAYear, 0, 12), Math.Clamp(PhonePercent, 0, 100));
}

public sealed record Tally
{
    public int RedMade { get; set; }
    public int PlateletsMade { get; set; }
    public int RedExpired { get; set; }
    public int PlateletsExpired { get; set; }
    public int Refused { get; set; } // good bags thrown away because nobody could prove they stayed cold
    public int Spoiled { get; set; }
    public int WarmUnnoticed { get; set; } // given to a patient after a warm spell nobody knew about
    public int Asked { get; set; }
    public int Unmet { get; set; }
    public double Lost { get; set; } // what the wasted bags would have earned, in rupees
    public int Rescued { get; set; }
    public int Trips { get; set; }
    public int BackInUse { get; set; } // returned bags that proof put back on the shelf
}

public class NetworkError(string message) : Exception(message);

public sealed class NotFound(string message) : NetworkError(message);
