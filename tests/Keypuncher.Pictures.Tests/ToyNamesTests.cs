using Keypuncher.Core;
using Keypuncher.Director;

namespace Keypuncher.Pictures.Tests;

public sealed class ToyNamesTests
{
    [Theory]
    [InlineData("wiggrass", true)]
    [InlineData("driftle", true)]
    [InlineData("puffbird", true)]
    [InlineData("cat", false)]
    [InlineData("sable antelope", false)]
    public void An_invented_thing_is_known_by_name(string name, bool invented) => Assert.Equal(invented, ToyNames.IsInvented(name));

    [Theory]
    [InlineData("rex", RealCategory.Animal, "Tyrannosaurus", RealCategory.ExtinctAnimal)]
    [InlineData("longneck", RealCategory.Animal, "Brachiosaurus", RealCategory.ExtinctAnimal)]
    [InlineData("stegosaurus", RealCategory.Animal, "Stegosaurus", RealCategory.ExtinctAnimal)]
    [InlineData("cat", RealCategory.Animal, "cat", RealCategory.Animal)]
    [InlineData("sable antelope", RealCategory.Animal, "sable antelope", RealCategory.Animal)]
    public void A_nursery_name_is_looked_up_under_its_real_name(string name, RealCategory category, string real, RealCategory realCategory) =>
        Assert.Equal((real, realCategory), ToyNames.LookUp(name, category));

    /// <summary>The parasaurolophus was filed Animal by an old play, so restorations of it failed for "digitally
    /// rendered" while the allosaurus beside it passed as "a model" (2026-12-03).</summary>
    [Theory]
    [InlineData("parasaurolophus", RealCategory.Animal, RealCategory.ExtinctAnimal)]
    [InlineData("thylacine", RealCategory.Animal, RealCategory.ExtinctAnimal)]
    [InlineData("woolly mammoth", RealCategory.Animal, RealCategory.ExtinctAnimal)]
    [InlineData("ammonite", RealCategory.Animal, RealCategory.ExtinctAnimal)]
    [InlineData("sloth", RealCategory.Animal, RealCategory.Animal)]
    [InlineData("lion", RealCategory.Animal, RealCategory.Animal)]
    [InlineData("dodo", RealCategory.Object, RealCategory.Object)]
    public void A_well_known_extinct_animal_filed_as_a_living_one_is_read_as_extinct(string name, RealCategory filed, RealCategory read) =>
        Assert.Equal((name, read), ToyNames.LookUp(name, filed));

    [Fact]
    public async Task The_finder_asks_for_the_real_name_and_nothing_for_an_invented_thing()
    {
        var inner = new RecordingFinder();
        var finder = new ToyNameFinder(inner);

        var rex = await finder.FindAsync("rex", RealCategory.Animal, []);
        var grass = await finder.FindAsync("wiggrass", RealCategory.Plant, []);

        Assert.Equal([("Tyrannosaurus", RealCategory.ExtinctAnimal)], inner.Asked);
        Assert.Equal("no photo found", rex.Reason);
        Assert.Null(grass.Photo);
        Assert.False(grass.Offline);
        Assert.Equal("an invented thing", grass.Reason);
    }

    private sealed class RecordingFinder : IPhotoFinder
    {
        public List<(string, RealCategory)> Asked { get; } = [];
        public Task<PhotoSearch> FindAsync(string name, RealCategory category, IReadOnlyCollection<string> exclude, CancellationToken ct = default)
        {
            Asked.Add((name, category));
            return Task.FromResult(PhotoSearch.Nothing("no photo found", []));
        }
    }
}
