namespace Keypuncher.Core;

/// <summary>
/// The next stage of life of well-known young things, which needs no model to know: an acorn grows into an oak tree,
/// a tadpole into a frog. On the phone (2026-12-21) a child tapped things ten times each and nothing grew, because no
/// thing in the world had a next stage stored; the toy only grows a thing whose next stage it knows.
/// Only one step forward, and only real names a child would be told.
/// </summary>
public static class GrowthBook
{
    private static readonly Dictionary<string, string> Next = new(StringComparer.Ordinal)
    {
        // Plants
        ["acorn"] = "oak tree", ["conker"] = "horse chestnut", ["horse chestnut seed"] = "horse chestnut",
        ["chestnut"] = "chestnut tree", ["walnut"] = "walnut tree", ["hazelnut"] = "hazel", ["coconut"] = "coconut palm",
        ["sunflower seed"] = "sunflower", ["pumpkin seed"] = "pumpkin", ["tulip bulb"] = "tulip",
        ["daffodil bulb"] = "daffodil", ["rosebud"] = "rose", ["pine cone"] = "pine tree", ["fir cone"] = "fir tree",
        ["sycamore seed"] = "sycamore", ["maple seed"] = "maple tree", ["beechnut"] = "beech tree",
        // Insects and other small animals
        ["caterpillar"] = "butterfly", ["chrysalis"] = "butterfly", ["cocoon"] = "moth", ["silkworm"] = "silk moth",
        ["maggot"] = "fly", ["mealworm"] = "darkling beetle", ["ladybird larva"] = "ladybird",
        ["ladybug larva"] = "ladybug", ["dragonfly nymph"] = "dragonfly", ["spiderling"] = "spider",
        ["tadpole"] = "frog", ["polliwog"] = "frog", ["froglet"] = "frog",
        ["toadlet"] = "toad", ["elver"] = "eel",
        // Birds
        ["chick"] = "chicken", ["duckling"] = "duck", ["gosling"] = "goose", ["cygnet"] = "swan", ["owlet"] = "owl",
        ["eaglet"] = "eagle", ["puffling"] = "puffin",
        // Mammals
        ["lamb"] = "sheep", ["calf"] = "cow", ["foal"] = "horse", ["piglet"] = "pig", ["puppy"] = "dog",
        ["kitten"] = "cat", ["fawn"] = "deer", ["joey"] = "kangaroo", ["leveret"] = "hare", ["bunny"] = "rabbit",
        ["lion cub"] = "lion", ["bear cub"] = "bear", ["fox cub"] = "fox", ["seal pup"] = "seal",
        ["reindeer calf"] = "reindeer", ["elephant calf"] = "elephant",
    };

    /// <summary>The young one of a grown-up <paramref name="name"/> by its own name (a lamb for a sheep, an acorn for
    /// an oak tree), or null if this book has none; where it has several, the first listed.</summary>
    public static string? YoungOf(string name)
    {
        var tidy = string.Join(' ', name.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        foreach (var (young, grown) in Next)
            if (grown == tidy && !Next.ContainsValue(young)) return young;
        return null;
    }

    /// <summary>What <paramref name="name"/> grows into next, or null if this book does not know it.</summary>
    public static string? Of(string name)
    {
        var tidy = string.Join(' ', name.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (Next.TryGetValue(tidy, out var next)) return next;
        // "acorns", "ducklings", "puppies"
        if (tidy.EndsWith("ies") && Next.TryGetValue(tidy[..^3] + "y", out next)) return next;
        if (tidy.EndsWith('s') && !tidy.EndsWith("ss") && Next.TryGetValue(tidy[..^1], out next)) return next;
        return null;
    }
}
