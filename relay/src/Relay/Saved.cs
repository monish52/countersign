namespace Relay;

public sealed class Order
{
    public string Id { get; set; } = "";
    public string RecipeId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Batch { get; set; } = "";
    public bool Urgent { get; set; }
    public double Arrives { get; set; }
    public double Due { get; set; }
}

public sealed class Ask
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public int? Tube { get; set; }
    public string? Station { get; set; }
    public double At { get; set; }
    public string[] Choices { get; set; } = [];
    public string? Answer { get; set; }
}

public sealed record Scored(string Text, double Extra);

public sealed class Decided
{
    public int Id { get; set; }
    public double At { get; set; }
    public string Text { get; set; } = "";
    public string Why { get; set; } = "";
    public int Tried { get; set; }
    public List<Scored> Options { get; set; } = [];
}

public sealed class Note
{
    public int Id { get; set; }
    public double At { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>Everything needed to carry on after the power goes off.</summary>
public sealed class Saved
{
    public World World { get; set; } = new();
    public List<Order> Orders { get; set; } = [];
    public List<Ask> Asks { get; set; } = [];
    public List<Decided> Decisions { get; set; } = [];
    public List<Note> Notes { get; set; } = [];
    public List<Block> Past { get; set; } = [];
    public PlanMode Mode { get; set; }
    public int NextId { get; set; } = 1;
    public int NextTube { get; set; } = 4001;
    public long DayStart { get; set; } // the real moment that stands for 09:00
    public double Speed { get; set; } = 90; // lab seconds for each real second
    public bool Running { get; set; } = true;
}
