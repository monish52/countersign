using Relay;

namespace Relay.Tests;

public class OrderReaderTests
{
    static readonly List<Recipe> Tests = [.. Recipes.Standard];

    [Theory]
    [InlineData("12 strength tests for batch B-204, urgent, by 4 pm", "strength", 12, "B-204", true, 420.0)]
    [InlineData("Run six dissolving tests on lot 77A within 3 hours", "dissolve", 6, "77A", false, 180.0)]
    [InlineData("please do 5 water content on B-2612-30 asap", "water", 5, "B-2612-30", true, null)]
    [InlineData("a dozen strength tests, batch K9, before 14:30", "strength", 12, "K9", false, 330.0)]
    [InlineData("4 dissolution tests batch X1 in an hour", "dissolve", 4, "X1", false, 60.0)]
    public void Everyday_sentences_are_understood(string text, string recipe, int count, string batch, bool urgent, double? due)
    {
        var d = OrderReader.Simple(text, 0, Tests);
        Assert.Equal((recipe, count, batch, urgent, due), (d.RecipeId, d.Count, d.Batch, d.Urgent, d.DueIn));
        Assert.Equal(due is null ? ["when it is needed"] : [], d.Missing);
    }

    [Fact]
    public void Nothing_is_guessed_when_something_is_missing()
    {
        Assert.Equal(["how many tubes", "which batch"], OrderReader.Simple("strength tests by 4 pm please", 0, Tests).Missing);
        Assert.Equal(["which test", "how many tubes", "which batch", "when it is needed"], OrderReader.Simple("hello", 0, Tests).Missing);
    }

    [Theory]
    [InlineData("Run a batch of 12 strength tests by 4 pm", 12, null, false, 420.0)] // "of" is not a batch
    [InlineData("3 strength tests on batch B1 in 2 days", 3, "B1", false, 2880.0)] // not two tubes
    [InlineData("3 strength tests, batch B1, not urgent, by 4 pm", 3, "B1", false, 420.0)]
    [InlineData("3 strength tests, batch B1, no rush, within 6 hours", 3, "B1", false, 360.0)]
    public void Sentences_that_fooled_an_earlier_version(string text, int count, string? batch, bool urgent, double due)
    {
        var d = OrderReader.Simple(text, 0, Tests);
        Assert.Equal((count, batch, urgent, due), (d.Count, d.Batch, d.Urgent, d.DueIn));
    }

    [Fact]
    public void A_time_that_has_passed_means_tomorrow() => Assert.Equal(1440 - 60, OrderReader.Simple("3 strength tests batch A1 by 10 am", 120, Tests).DueIn);
}
