using Keypuncher.Core;

namespace Keypuncher.Core.Tests;

public class GrowthBookTests
{
    [Theory]
    [InlineData("acorn", "oak tree")]
    [InlineData("Acorns", "oak tree")]
    [InlineData("tadpole", "frog")]
    [InlineData("puppies", "dog")]
    [InlineData("caterpillar", "butterfly")]
    [InlineData("oak tree", null)]
    [InlineData("frog", null)]
    [InlineData("glass", null)]
    public void A_young_thing_has_its_next_stage_and_a_grown_one_none(string name, string? next) =>
        Assert.Equal(next, GrowthBook.Of(name));

    [Theory]
    [InlineData("sheep", "lamb")]
    [InlineData("oak tree", "acorn")]
    [InlineData("frog", "tadpole")]
    [InlineData("fennec fox", null)]
    public void A_grown_thing_has_its_young_one_by_name(string name, string? young) =>
        Assert.Equal(young, GrowthBook.YoungOf(name));
}
