namespace Coldpass;

public sealed class Note
{
    public int Id { get; set; }
    public double At { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class Emergency
{
    public int Id { get; set; }
    public string Site { get; set; } = "";
    public int Group { get; set; }
    public int Units { get; set; }
    public int Here { get; set; }
    public double At { get; set; }
    public double? Done { get; set; }
    public int Missed { get; set; }
}

/// <summary>Everything needed to carry on after a restart.</summary>
public sealed class Saved
{
    public Network Network { get; set; } = new();
    public long DayZero { get; set; } // the real midnight that stands for day 0
    public double Speed { get; set; } // network minutes each real second. 0 means choose for me
    public bool Running { get; set; } = true;
    public List<Note> Notes { get; set; } = [];
    public int NextNote { get; set; } = 1;
    public Emergency? Emergency { get; set; }
    public double OpenedAt { get; set; } // when the practice began, for the counters on the page
}
