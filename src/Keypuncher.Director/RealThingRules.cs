using System.Text.Json;
using Keypuncher.Core;

namespace Keypuncher.Director;

/// <summary>What the director is asked for: a new real thing for one key family.</summary>
/// <param name="Slot">The family in <see cref="KeyFamilies"/>.</param>
/// <param name="Kind">The family's kind, which it keeps: a plant family only ever holds plants.</param>
/// <param name="Current">The family's thing now; null while it is still an invented built-in one.</param>
/// <param name="Existing">Names of the real things already in the world, so the pick is something new.</param>
/// <param name="Category">The one kind of real thing asked for; the schema allows only this category, so a plant
/// family always gets a plant and a creature family is varied between animals, extinct animals, vehicles and
/// objects by the loop rather than by the model's habits.</param>
/// <param name="Place">Where such a thing is found, as the prompt puts it ("that really lives at Lake Bled,
/// Slovenia"): where the scene is, or drawn at random when there is no scene. Naming a place also keeps a small
/// model from offering the same three animals every time.</param>
/// <param name="GrowInto">When the current thing really grows into something (a tadpole), the next pick must be that.</param>
/// <param name="MustBe">The director's last resort for a category the model keeps missing: the pick must be this
/// well-known real thing, which is still checked like any other.</param>
/// <param name="Here">Where the scene is, when it is a named place ("at Lake Bled, Slovenia"); a living animal or plant must be
/// confirmed as really found there by <see cref="FactChecker.FitsAsync"/>.</param>
/// <param name="Landscape">What the scene looks like, when it is known: a lake takes no sea creatures, a desert no
/// fish (<see cref="Habitat"/>).</param>
/// <param name="Been">What this family has been earlier in the play, so it does not grow back into one of them: a
/// coconut grew into a coconut palm and straight back into a coconut (Nov 2026).</param>
/// <param name="TurnedDownBefore">Picks turned down by earlier requests in this play for reasons that still hold (not
/// real, a place, not found here), so the model is told and the same name is not checked again.</param>
public sealed record DirectorRequest(
    int Slot,
    RecipeKind Kind,
    string? Current,
    IReadOnlyList<string> Existing,
    string? GrowInto = null,
    RealCategory Category = RealCategory.Animal,
    string? Place = null,
    string? MustBe = null,
    string? Here = null,
    Landscape? Landscape = null,
    IReadOnlyList<string>? Been = null,
    IReadOnlyList<TurnedDown>? TurnedDownBefore = null)
{
    /// <summary>The earlier refusal of <paramref name="name"/> that still holds for this request, if any: one about where
    /// the scene is counts only while the scene is still there.</summary>
    public TurnedDown? TurnedDownEarlier(string name) =>
        TurnedDownBefore?.FirstOrDefault(t => RealThingRules.SameThing(t.Name, name) && (t.Here is null || t.Here == Here));
}

/// <summary>A pick turned down for a reason that outlasts its request.</summary>
/// <param name="Why">As the next prompt puts it: "not real", "not found at Bondi Beach, Australia".</param>
/// <param name="Category">What it was offered as, so only requests for the same kind of thing are told of it.</param>
/// <param name="Here">The place the refusal was about, or null when it holds anywhere.</param>
public sealed record TurnedDown(string Name, string Why, RealCategory Category, string? Here = null);

/// <summary>
/// The checks a pick must pass before anything is asked about whether it is real. They cannot prove a thing
/// is real (that is <see cref="FactChecker"/>'s job), but they turn away the usual failures of a small model
/// cheaply and for certain: the stock fantasy creatures, names that are not names, a shape that cannot be the
/// thing (a dinosaur-shaped bus), a thing that does not fit its key family, and repeats.
/// </summary>
public static class RealThingRules
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Words that, on their own, mean a pick is from a story. Checked as whole words, so "dragonfly"
    /// and "snapdragon" pass; real names that contain one are in <see cref="RealDespiteTheWord"/>.</summary>
    private static readonly HashSet<string> FantasyWords =
    [
        "dragon", "unicorn", "fairy", "faerie", "mermaid", "merman", "monster", "ghost", "troll", "elf", "goblin",
        "gnome", "phoenix", "griffin", "gryphon", "pegasus", "yeti", "bigfoot", "sasquatch", "alien", "zombie",
        "vampire", "werewolf", "wizard", "witch", "kraken", "hydra", "centaur", "minotaur", "cyclops", "pixie",
        "sprite", "imp", "demon", "magic", "magical", "enchanted", "pokemon", "nessie", "kelpie", "selkie",
        "hobbit", "ogre", "leprechaun", "genie", "jackalope",
    ];

    /// <summary>Real things whose names hold a word from <see cref="FantasyWords"/>.</summary>
    private static readonly HashSet<string> RealDespiteTheWord =
    [
        "komodo dragon", "bearded dragon", "sea dragon", "leafy sea dragon", "weedy sea dragon", "water dragon",
        "dragon fruit", "gila monster", "ghost crab", "ghost shark", "ghost orchid", "ghost pepper",
        "fairy tern", "fairy shrimp", "fairy penguin", "fairy wren", "elf owl", "witch hazel", "unicorn fish",
        "monster truck",
    ];

    /// <summary>Group words: real, but not one kind of thing a child could picture.</summary>
    private static readonly HashSet<string> GroupWords =
    [
        "animal", "animals", "creature", "dinosaur", "dinosaurs", "dino", "dinos", "bird", "mammal", "reptile", "insect", "bug",
        "plant", "flower", "tree", "vegetable", "fruit", "vehicle", "object", "thing", "toy", "baby", "fossil",
    ];

    /// <summary>Words that describe rather than name: "extinct marine reptile" is not one kind of thing.</summary>
    private static readonly HashSet<string> DescribingWords = ["extinct", "prehistoric", "ancient", "fossil", "unknown", "some", "any", "kind", "type"];

    /// <summary>Group words that end a description rather than a name: "sea animal", "flying reptile".</summary>
    private static readonly HashSet<string> GroupEndings = ["animal", "animals", "creature", "creatures", "reptile", "reptiles", "mammal", "mammals", "beast", "species", "dinosaur", "dinosaurs", "thing", "vehicle", "vehicles", "object", "objects"];
    /// <summary>Last words that make a name a place rather than a thing in it: offered a plant that grows at Bondi Beach,
    /// the model answered "bondi beach" (Nov 2026). Things whose name only starts with one (beach ball, sea lion) pass.</summary>
    private static readonly HashSet<string> PlaceEndings =
    [
        "beach", "lake", "forest", "woods", "mountain", "mountains", "desert", "island", "river", "meadow", "jungle",
        "savanna", "savannah", "valley", "bay", "coast", "shore", "sea", "ocean", "park", "lagoon",
        "glacier", "canyon", "hills", "plain", "plains", "reef",
    ];

    /// <summary>What the model hands back when it echoes the schema instead of answering: in a run it offered
    /// "string" three times for a vehicle.</summary>
    private static readonly HashSet<string> Placeholders = ["string", "name", "subject", "text", "example", "placeholder", "item", "value", "unknown", "tbd"];

    /// <summary>Ordinary things the checker is known to call "unsure": in the bench (Nov 2026) it turned away a jeep, a
    /// pickup truck, a hydrofoil, an SUV, a woolly rhinoceros five times and a sabre-toothed cat, all real, while it
    /// let fewer fakes through than that. A pick by one of these names, in the kind given, passes without the call.
    /// Vehicles and the well-known extinct animals only: animals and plants alive today are too many to list and are
    /// where a made-up name would hide.</summary>
    private static readonly Dictionary<string, RealCategory> WellKnown = BuildWellKnown();

    private static Dictionary<string, RealCategory> BuildWellKnown()
    {
        var known = new Dictionary<string, RealCategory>(StringComparer.Ordinal);
        foreach (var v in new[]
        {
            "car", "bus", "van", "truck", "lorry", "pickup truck", "pick-up truck", "jeep", "suv", "taxi", "tractor", "digger", "excavator",
            "bulldozer", "dump truck", "fire engine", "fire truck", "ambulance", "police car", "bicycle", "bike", "tricycle", "scooter",
            "motorbike", "motorcycle", "skateboard", "train", "steam train", "tram", "cable car", "ski lift", "aeroplane", "airplane",
            "helicopter", "hot-air balloon", "glider", "boat", "rowing boat", "rowboat", "row boat", "sailing boat", "sailboat", "fishing boat",
            "motorboat", "speedboat", "canoe", "kayak", "ferry", "hydrofoil", "ship", "tugboat", "submarine", "snowmobile", "sled", "sledge",
            "dune buggy", "quad bike", "camper van", "wheelbarrow", "pram", "pushchair",
        }) known[v] = RealCategory.Vehicle;
        foreach (var e in RealThingPick.WellKnownExtinct) known[e] = RealCategory.ExtinctAnimal;
        foreach (var e in new[]
        {
            "tyrannosaurus", "tyrannosaurus rex", "t. rex", "t-rex", "triceratops", "stegosaurus", "brontosaurus", "apatosaurus",
            "saber-toothed cat", "sabre-toothed tiger", "saber-toothed tiger", "woolly rhino", "mammoth", "quagga", "aurochs",
            "elephant bird", "giant moa", "cave lion", "dire wolf", "pterodactyl", "mosasaurus",
        }) known[e] = RealCategory.ExtinctAnimal;
        return known;
    }

    /// <summary>The kind a well-known name is, or null if the name is not on the list.</summary>
    public static RealCategory? WellKnownKind(string name)
    {
        var tidy = Tidy(name);
        if (WellKnown.TryGetValue(tidy, out var kind)) return kind;
        // "a jeep" and "jeeps" are a jeep.
        if (tidy.StartsWith("a ") || tidy.StartsWith("an ")) return WellKnownKind(tidy[(tidy.IndexOf(' ') + 1)..]);
        return WellKnown.FirstOrDefault(k => SameThing(k.Key, tidy)).Key is not null ? WellKnown.First(k => SameThing(k.Key, tidy)).Value : null;
    }

    /// <summary>Peoples and languages whose name is not made from the place's by a plain ending.</summary>
    private static readonly Dictionary<string, string[]> IrregularDemonyms = new()
    {
        ["england"] = ["english"], ["britain"] = ["british"], ["wales"] = ["welsh"], ["scotland"] = ["scottish", "scots"],
        ["ireland"] = ["irish"], ["france"] = ["french"], ["spain"] = ["spanish"], ["portugal"] = ["portuguese"],
        ["netherlands"] = ["dutch"], ["holland"] = ["dutch"], ["switzerland"] = ["swiss"], ["denmark"] = ["danish"],
        ["sweden"] = ["swedish"], ["finland"] = ["finnish"], ["norway"] = ["norwegian"], ["greece"] = ["greek"],
        ["turkey"] = ["turkish"], ["poland"] = ["polish"], ["germany"] = ["german"], ["china"] = ["chinese"],
        ["japan"] = ["japanese"], ["vietnam"] = ["vietnamese"], ["nepal"] = ["nepali", "nepalese"], ["thailand"] = ["thai"],
        ["philippines"] = ["filipino", "philippine"], ["cyprus"] = ["cypriot"], ["malta"] = ["maltese"], ["peru"] = ["peruvian"],
        ["argentina"] = ["argentine", "argentinian"], ["chile"] = ["chilean"], ["morocco"] = ["moroccan"], ["mexico"] = ["mexican"],
        ["canada"] = ["canadian"], ["madagascar"] = ["malagasy"], ["new zealand"] = ["kiwi"], ["iceland"] = ["icelandic"],
    };

    /// <summary>The words a place lends to a name: the place's own words ("lake", "bled", "slovenia") and the ways
    /// English makes a people from them ("slovenian"). The place is written as the prompt puts it ("that really lives at
    /// Lake Bled, Slovenia"), so its proper nouns are the capitalised words.</summary>
    public static HashSet<string> PlaceWords(params string?[] places)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var place in places)
        {
            if (place is null) continue;
            foreach (var raw in place.Split(' ', ',', ';', '(', ')', '"'))
            {
                if (raw.Length < 3 || !char.IsUpper(raw[0])) continue;
                var w = raw.ToLowerInvariant().Trim('.', '\'');
                words.Add(w);
                foreach (var ending in new[] { "n", "an", "ian", "ic", "ish", "ese", "i", "s" }) words.Add(w + ending);
                var stem = w.TrimEnd('a', 'e', 'o', 'y');
                if (stem.Length >= 3) foreach (var ending in new[] { "an", "ian", "ean", "n", "ic" }) words.Add(stem + ending);
                if (IrregularDemonyms.TryGetValue(w, out var irregular)) words.UnionWith(irregular);
            }
            var lower = place.ToLowerInvariant();
            foreach (var (name, people) in IrregularDemonyms) if (lower.Contains(name)) words.UnionWith(people);
        }
        return words;
    }

    /// <summary>The name without the place the request named, for telling repeats apart: "slovenian ferry", "lake bled
    /// ferry" and "ferry" are one thing. The pick keeps its full name; a place in a name is harmless in itself (the child
    /// never sees it) and often part of a real kind's name (iceland poppy, icelandic horse). Empty when the name was
    /// nothing but the place.</summary>
    public static string PlaceKey(string name, params string?[] places)
    {
        var words = PlaceWords(places);
        var kept = Tidy(name).Split(' ').Where(w => !words.Contains(w.Trim('-')) && !w.Split('-').All(words.Contains));
        return string.Join(' ', kept);
    }

    /// <summary>The name without the site it was made from, or null when it does not begin with the site: "reynisfjara
    /// reindeer" at Reynisfjara, Iceland is a reindeer, "wadi rum gazelle" a gazelle. The small model makes such names
    /// though the prompt asks it not to, and the checker cannot say they are real: on 2026-11-20 "reynisfjara reindeer"
    /// cost two checks to be called "unsure". Only the site itself (what stands before the comma) is taken off; the
    /// country stays, since it is part of real names (icelandic horse, iceland poppy). Besides the whole site, a name
    /// that begins with the site's own proper words or the adjective made from them is taken off too: at "Daintree
    /// Rainforest, Australia" the model offered "daintree tree kangaroo" and "daintree fig" (2026-11-30), and at
    /// "Tuscany, Italy" "tuscan fennel" (2026-11-25). Ordinary words a site's name also uses ("great", "lake") stay,
    /// since they begin real names (great white shark, lake trout).</summary>
    public static string? WithoutSite(string name, params string?[] places)
    {
        var tidy = Tidy(name);
        foreach (var place in places)
        {
            if (place is null || !place.Contains(',')) continue;
            var site = place[..place.IndexOf(',')].Split(' ', StringSplitOptions.RemoveEmptyEntries).SkipWhile(w => !char.IsUpper(w[0])).ToArray();
            if (site.Length == 0) continue;
            var prefix = Tidy(string.Join(' ', site)) + " ";
            if (tidy.StartsWith(prefix, StringComparison.Ordinal) && tidy.Length > prefix.Length) return tidy[prefix.Length..];

            var own = SiteWords(site);
            var words = tidy.Split(' ');
            var lead = words.TakeWhile(w => own.Contains(w)).Count();
            if (lead > 0 && lead < words.Length) return string.Join(' ', words[lead..]);
        }
        return null;
    }

    /// <summary>The words a site's own name lends to a name made from it: its proper words ("daintree", "reynisfjara")
    /// and the adjectives English makes from them ("tuscan" from Tuscany), less ordinary words.</summary>
    private static HashSet<string> SiteWords(string[] site)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in site)
        {
            var w = raw.ToLowerInvariant().Trim('.', '\'', ',');
            if (w.Length < 3 || OrdinarySiteWords.Contains(w) || PlaceEndings.Contains(w)) continue;
            words.UnionWith(PlaceWords(raw));
            // "Tuscany" makes "tuscan", which the endings in PlaceWords do not.
            if (w.EndsWith('y') && w.Length >= 6) words.Add(w[..^1]);
            // "Cotswolds" makes "cotswold": on 2026-12-21 a "cotswold fox" passed as real at the Cotswolds.
            if (w.EndsWith('s') && !w.EndsWith("ss") && w.Length >= 6) words.Add(w[..^1]);
        }
        words.ExceptWith(OrdinarySiteWords);
        return words;
    }

    /// <summary>Ordinary words that sites' names use and real things' names begin with.</summary>
    private static readonly HashSet<string> OrdinarySiteWords =
    [
        "great", "little", "big", "lake", "lakes", "mount", "mountain", "national", "rainforest", "rain", "north", "south", "east",
        "west", "northern", "southern", "eastern", "western", "new", "old", "red", "white", "black", "blue", "green", "grand",
        "upper", "lower", "saint", "san", "santa", "the", "royal", "golden", "high", "long", "sand", "salt", "rock", "snow",
        "cape", "falls", "fjord", "gorge", "peak", "point", "head", "port", "harbour", "harbor", "marsh", "moor", "fen", "hill",
    ];

    /// <summary>What a model writes when it means no life stage.</summary>
    private static readonly HashSet<string> Nothing = ["null", "none", "nothing", "n/a", "na", "no", "-"];

    /// <summary>Whether a tidied answer names a life stage at all, not "none" or nothing.</summary>
    public static bool MeansAStage(string tidy) => tidy.Length > 0 && !Nothing.Contains(tidy);

    /// <summary>Names that have a shape of their own; a pick by that name is drawn with it whatever the model chose.</summary>
    private static readonly Dictionary<string, Shape> OwnShapes = new(StringComparer.Ordinal)
    {
        ["tyrannosaurus"] = Shape.Rex, ["tyrannosaurus rex"] = Shape.Rex, ["t. rex"] = Shape.Rex, ["t-rex"] = Shape.Rex,
        ["brontosaurus"] = Shape.LongNeck, ["apatosaurus"] = Shape.LongNeck, ["brachiosaurus"] = Shape.LongNeck,
        ["diplodocus"] = Shape.LongNeck,
        ["woolly mammoth"] = Shape.Elephant, ["mammoth"] = Shape.Elephant,
        ["sea turtle"] = Shape.Turtle, ["tortoise"] = Shape.Turtle, ["blue whale"] = Shape.Whale,
        ["orca"] = Shape.Whale, ["killer whale"] = Shape.Whale, ["humpback whale"] = Shape.Whale,
        ["puppy"] = Shape.Dog, ["kitten"] = Shape.Cat, ["lamb"] = Shape.Sheep, ["foal"] = Shape.Horse,
        ["pony"] = Shape.Horse, ["duckling"] = Shape.Duck, ["bunny"] = Shape.Rabbit, ["calf"] = Shape.Cow,
    };

    /// <summary>Names of two words or more whose last word would mislead <see cref="NameShapes"/>.</summary>
    private static readonly Dictionary<string, Shape> TwoWordShapes = new(StringComparer.Ordinal)
    {
        ["sea lion"] = Shape.Seal, ["prairie dog"] = Shape.Mouse, ["guinea pig"] = Shape.Mouse, ["sea horse"] = Shape.Seahorse,
        ["sea star"] = Shape.Starfish,
    };

    /// <summary>A name's last word that says which drawing suits it, whatever shape the model chose: a fennec fox is
    /// drawn as a dog, not as a striped fish, and a fire engine as a car. Used only where the category allows the
    /// shape (an animal shape for a living thing, a car or boat for a vehicle, a ball or egg for an object).</summary>
    private static readonly Dictionary<string, Shape> NameShapes = new(StringComparer.Ordinal)
    {
        ["fox"] = Shape.Dog, ["wolf"] = Shape.Dog, ["jackal"] = Shape.Dog, ["coyote"] = Shape.Dog, ["dingo"] = Shape.Dog,
        ["lion"] = Shape.Cat, ["tiger"] = Shape.Cat, ["leopard"] = Shape.Cat, ["cheetah"] = Shape.Cat, ["lynx"] = Shape.Cat,
        ["jaguar"] = Shape.Cat, ["puma"] = Shape.Cat, ["cougar"] = Shape.Cat, ["wildcat"] = Shape.Cat,
        ["zebra"] = Shape.Horse, ["donkey"] = Shape.Horse, ["mule"] = Shape.Horse, ["antelope"] = Shape.Horse, ["deer"] = Shape.Horse,
        ["gazelle"] = Shape.Horse, ["impala"] = Shape.Horse, ["moose"] = Shape.Horse, ["elk"] = Shape.Horse, ["reindeer"] = Shape.Horse,
        ["camel"] = Shape.Horse, ["llama"] = Shape.Horse, ["alpaca"] = Shape.Horse, ["giraffe"] = Shape.Horse, ["okapi"] = Shape.Horse,
        ["goat"] = Shape.Sheep, ["ibex"] = Shape.Sheep, ["ram"] = Shape.Sheep,
        ["ox"] = Shape.Cow, ["bull"] = Shape.Cow, ["buffalo"] = Shape.Cow, ["bison"] = Shape.Cow, ["yak"] = Shape.Cow,
        ["hen"] = Shape.Bird, ["chicken"] = Shape.Bird, ["owl"] = Shape.Bird, ["penguin"] = Shape.Bird, ["eagle"] = Shape.Bird,
        ["parrot"] = Shape.Bird, ["robin"] = Shape.Bird, ["sparrow"] = Shape.Bird, ["flamingo"] = Shape.Bird, ["ostrich"] = Shape.Bird,
        ["puffin"] = Shape.Bird, ["gull"] = Shape.Bird, ["seagull"] = Shape.Bird, ["crow"] = Shape.Bird, ["pigeon"] = Shape.Bird,
        ["goose"] = Shape.Duck, ["swan"] = Shape.Duck,
        ["hippo"] = Shape.Elephant, ["hippopotamus"] = Shape.Elephant, ["rhino"] = Shape.Elephant, ["rhinoceros"] = Shape.Elephant,
        ["squirrel"] = Shape.Mouse, ["hamster"] = Shape.Mouse, ["rat"] = Shape.Mouse, ["vole"] = Shape.Mouse, ["shrew"] = Shape.Mouse,
        ["gerbil"] = Shape.Mouse, ["lemming"] = Shape.Mouse,
        ["hare"] = Shape.Rabbit, ["kangaroo"] = Shape.Rabbit, ["wallaby"] = Shape.Rabbit,
        ["trout"] = Shape.Fish, ["salmon"] = Shape.Fish, ["cod"] = Shape.Fish, ["carp"] = Shape.Fish, ["pike"] = Shape.Fish,
        ["perch"] = Shape.Fish, ["tuna"] = Shape.Fish, ["herring"] = Shape.Fish, ["goldfish"] = Shape.Fish, ["clownfish"] = Shape.Fish,
        ["porpoise"] = Shape.Dolphin, ["walrus"] = Shape.Seal, ["moth"] = Shape.Butterfly, ["butterfly"] = Shape.Butterfly,
        ["car"] = Shape.Car, ["bus"] = Shape.Car, ["truck"] = Shape.Car, ["lorry"] = Shape.Car, ["tractor"] = Shape.Car,
        ["train"] = Shape.Car, ["van"] = Shape.Car, ["jeep"] = Shape.Car, ["engine"] = Shape.Car, ["taxi"] = Shape.Car,
        ["boat"] = Shape.Boat, ["ship"] = Shape.Boat, ["ferry"] = Shape.Boat, ["sailboat"] = Shape.Boat, ["yacht"] = Shape.Boat,
        ["canoe"] = Shape.Boat, ["kayak"] = Shape.Boat, ["ball"] = Shape.Ball, ["egg"] = Shape.Egg,
    };

    /// <summary>The drawing a pick's name settles, or null to keep the model's choice: a name with a shape of its own
    /// first, then a name's last word, when the category allows that shape.</summary>
    public static Shape? ShapeByName(string subject, RealCategory category)
    {
        if (OwnShapes.TryGetValue(subject, out var own)) return own;
        var words = subject.Split(' ');
        var shape = words.Length >= 2 && TwoWordShapes.TryGetValue(string.Join(' ', words[^2..]), out var two) ? two
            : NameShapes.TryGetValue(words[^1], out var last) ? last
            : BuiltInAnimal(words[^1]);
        if (shape is not { } s) return null;
        var fits = category switch
        {
            RealCategory.Animal or RealCategory.ExtinctAnimal => s.IsAnimal() && !IsDinosaurShape(s),
            RealCategory.Vehicle => s is Shape.Car or Shape.Boat,
            RealCategory.Object => s is Shape.Ball or Shape.Egg,
            _ => false,
        };
        return fits ? s : null;
    }

    /// <summary>The shape of a built-in animal named by this one word ("bear" in "polar bear"), if any.</summary>
    private static Shape? BuiltInAnimal(string word) =>
        BuiltInRecipes.Animals.All.FirstOrDefault(a => a.Name == word && a.Name is not ("rex" or "longneck"))?.Body.Shape;

    static RealThingRules()
    {
        foreach (var animal in BuiltInRecipes.Animals.All.Where(a => a.Name is not ("rex" or "longneck")))
            OwnShapes[animal.Name] = animal.Body.Shape;
    }

    private static bool IsDinosaurShape(Shape s) => s is Shape.Rex or Shape.LongNeck or Shape.Triceratops or Shape.Stegosaurus;

    /// <summary>Lower case, single spaces, no quotes around it.</summary>
    public static string Tidy(string name) =>
        string.Join(' ', name.Trim().Trim('"', '\'', '.', '!').ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The same name, or one is the other with a plural ending: apple and apples, peach and peaches.</summary>
    public static bool SameThing(string a, string b)
    {
        a = Tidy(a);
        b = Tidy(b);
        return a == b || a + "s" == b || b + "s" == a || a + "es" == b || b + "es" == a;
    }

    /// <summary>Whether one of two names is the other with words in front ("mammoth" and "woolly mammoth"), so the two
    /// are one animal to a child. On 2026-12-04 "wooly mammoth" went into the world and "mammoth" two minutes later on
    /// another key. A shorter name that is one of the toy's built-in things (bear, fish, bird) does not count
    /// against a longer one: "brown bear" beside the built-in bear is a real kind of its own, as the prompt asks for.</summary>
    public static bool ShortFormOf(string a, string b)
    {
        var (wa, wb) = (Tidy(a).Split(' ', StringSplitOptions.RemoveEmptyEntries), Tidy(b).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (wa.Length == 0 || wb.Length == 0 || wa.Length == wb.Length) return false;
        var (shorter, longer) = wa.Length < wb.Length ? (wa, wb) : (wb, wa);
        if (BuiltInNames.Contains(string.Join(' ', shorter))) return false;
        var tail = longer[^shorter.Length..];
        return shorter.Zip(tail).All(p => SameThing(p.First, p.Second));
    }

    /// <summary>The names of the toy's built-in things, which are general on purpose.</summary>
    private static readonly HashSet<string> BuiltInNames =
        BuiltInRecipes.Palette.Select(r => r.Name.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    /// <summary>Why <paramref name="name"/> cannot be a real thing's ordinary name, or null if it could be.</summary>
    public static string? NameProblem(string name)
    {
        if (name.Length is < 2 or > 24) return "name length";
        if (!name.All(c => c is (>= 'a' and <= 'z') or ' ' or '-' or '\'' or '.')) return "not a plain English name";
        if (name.Count(c => c == ' ') > 3) return "too many words";
        if (Placeholders.Contains(name)) return "a placeholder, not a name";
        var parts = name.Split(' ');
        if (GroupWords.Contains(name) || parts.Any(DescribingWords.Contains) || GroupEndings.Contains(parts[^1]))
            return "too general, not one kind";
        if (PlaceEndings.Contains(parts[^1])) return "the place, not a thing in it";
        if (RealDespiteTheWord.Contains(name)) return null;
        var words = name.Split(' ', '-');
        if (FantasyWords.Contains(name) || words.Any(FantasyWords.Contains)) return "from a story, not real";
        return null;
    }

    /// <summary>Turns the model's JSON into a pick and a recipe for <paramref name="request"/>'s family, or says why not.</summary>
    public static bool TryBuild(JsonDocument? json, DirectorRequest request, out RealThingPick? pick, out Recipe? recipe, out string? error)
    {
        pick = null;
        recipe = null;
        error = null;
        if (json is null) { error = "not JSON"; return false; }

        RealThingPick? parsed;
        try { parsed = json.RootElement.Deserialize<RealThingPick>(Options); }
        catch (JsonException e)
        {
            Log.Warn("director", $"the pick did not fit the schema: {Log.Short(json.RootElement.GetRawText())}", e);
            error = "bad JSON: " + e.Message;
            return false;
        }
        if (parsed is null) { error = "empty"; return false; }
        return TryBuild(parsed, request, out pick, out recipe, out error);
    }

    /// <summary>A pick and a recipe for <paramref name="request"/>'s family from a parsed answer, or why not.</summary>
    /// <param name="refiled">The pick is being filed under the kind the checker named rather than the one the author
    /// was made to answer in (a sand dollar asked for as an object is an animal): the category may differ from the
    /// request's, and a drawing that does not suit the new kind becomes a plain blob rather than a refusal.</param>
    public static bool TryBuild(RealThingPick parsed, DirectorRequest request, out RealThingPick? pick, out Recipe? recipe, out string? error, bool refiled = false)
    {
        recipe = null;
        error = null;
        var subject = Tidy(parsed.Subject);
        pick = parsed with { Subject = subject };
        if (NameProblem(subject) is { } problem) { error = problem; return false; }
        if (string.IsNullOrWhiteSpace(parsed.Fact)) { error = "no fact"; return false; }

        if ((request.GrowInto ?? request.MustBe) is { } next && subject != Tidy(next)) { error = $"should have been {next}"; return false; }
        // Repeats are told apart without the place in the name: "lake bled ferry" is the ferry already there.
        var key = PlaceKey(subject, request.Place, request.Here);
        if (key.Length == 0 || (request.Place is { } where && where.Split(' ').Any(w => SameThing(w, subject)))) { error = "the place, not a thing in it"; return false; }
        bool Same(string other) => SameThing(other, subject) || SameThing(PlaceKey(other, request.Place, request.Here), key) || ShortFormOf(subject, other);
        if (request.GrowInto is null && (request.Existing.Any(Same) || (request.Current is { } now && Same(now))))
        {
            error = "already in the world";
            return false;
        }

        if (parsed.Category != request.Category && request.GrowInto is null && !refiled)
        {
            error = $"not {RealThingPick.Describe(request.Category)}";
            return false;
        }
        if (RealThingPick.KindOf(parsed.Category) != request.Kind)
        {
            error = request.Kind == RecipeKind.Plant ? "not a plant" : "a plant, but this family is not";
            return false;
        }

        var shape = ShapeByName(subject, parsed.Category) ?? parsed.Shape;
        var living = parsed.Category is RealCategory.Animal or RealCategory.ExtinctAnimal;
        if (refiled && !RealThingSchema.ShapesFor(parsed.Category, anyAnimal: true).Contains(shape)) shape = Shape.Blob;
        if (shape.IsAnimal() && !living) { error = "an animal shape for a thing that is not an animal"; return false; }
        if (IsDinosaurShape(shape) && parsed.Category != RealCategory.ExtinctAnimal)
        {
            if (!refiled) { error = "a dinosaur shape for an animal alive today"; return false; }
            shape = Shape.Blob;
        }

        // Plants stay rooted; nothing in a family bursts, which is for effects.
        var motion = parsed.Motion.Type switch
        {
            _ when request.Kind == RecipeKind.Plant && parsed.Motion.Type is not (MotionType.Still or MotionType.Sway) => parsed.Motion with { Type = MotionType.Sway },
            MotionType.Burst => parsed.Motion with { Type = MotionType.Drift },
            _ => parsed.Motion,
        };

        if (!RecipeValidator.IsNote(parsed.Voice.Root)) { error = "root"; return false; }

        // A life stage must be something new: not what the family is now or was earlier in the play under any name
        // (see Renames), and not something already in the world, which growing would copy (a coconut palm grew into
        // the coconut on another key).
        var grows = parsed.GrowsInto is { } g && Tidy(g) is var tidy && !Nothing.Contains(tidy) && !Renames(subject, tidy) && NameProblem(tidy) is null
            && !GrewFrom(tidy, request) && !GrowsBackwards(subject, tidy) ? tidy : null;
        // Small models sometimes slip a stray character from another script into the fact; it is shown to grown-ups.
        var fact = new string(parsed.Fact.Trim().Where(c => c < 0x2E80).ToArray());
        pick = pick with { Shape = shape, GrowsInto = grows, Fact = fact };
        recipe = RecipeValidator.Normalise(new Recipe
        {
            Kind = request.Kind,
            Name = subject,
            Body = new Body(shape, parsed.Lobes, parsed.Hue, parsed.Size),
            // Faces only on living things; an animal shape draws its own face.
            Eyes = living && !shape.IsAnimal() ? 2 : 0,
            Motion = motion,
            Voice = parsed.Voice,
            GrowsInto = grows,
            Category = parsed.Category,
        });
        return true;
    }

    /// <summary>Whether growing into <paramref name="name"/> would go back or copy: it is what the family is now or was
    /// earlier, or it is already in the world.</summary>
    public static bool GrewFrom(string name, DirectorRequest request) =>
        (request.Current is { } now && Renames(now, name))
        || (request.Been?.Any(b => Renames(b, name)) ?? false)
        || request.Existing.Any(e => SameThing(e, name));

    /// <summary>Life stages by how early they come: 0 a seed or egg, 1 young, 2 the stage before grown up. Anything not
    /// listed counts as grown up (3).</summary>
    private static readonly Dictionary<string, int> Stages = new(StringComparer.Ordinal)
    {
        // What a plant makes is no later stage of it: on 2026-12-22 a date palm "grew" into a "date fruit".
        ["fruit"] = 0, ["berry"] = 0, ["pod"] = 0, ["grain"] = 0,
        ["seed"] = 0, ["acorn"] = 0, ["nut"] = 0, ["conker"] = 0, ["pip"] = 0, ["kernel"] = 0, ["spore"] = 0, ["egg"] = 0,
        ["spawn"] = 0, ["frogspawn"] = 0, ["bulb"] = 0, ["tuber"] = 0, ["cone"] = 0, ["pinecone"] = 0, ["roe"] = 0,
        ["seedling"] = 1, ["sprout"] = 1, ["shoot"] = 1, ["larva"] = 1, ["caterpillar"] = 1, ["tadpole"] = 1, ["grub"] = 1,
        ["maggot"] = 1, ["nymph"] = 1, ["fry"] = 1, ["elver"] = 1, ["hatchling"] = 1, ["chick"] = 1, ["duckling"] = 1,
        ["gosling"] = 1, ["cygnet"] = 1, ["cub"] = 1, ["kitten"] = 1, ["puppy"] = 1, ["foal"] = 1, ["calf"] = 1,
        ["lamb"] = 1, ["piglet"] = 1, ["joey"] = 1, ["fawn"] = 1, ["kit"] = 1, ["leveret"] = 1, ["owlet"] = 1, ["eaglet"] = 1,
        ["pupa"] = 2, ["chrysalis"] = 2, ["cocoon"] = 2, ["sapling"] = 2, ["froglet"] = 2, ["fledgling"] = 2, ["bud"] = 2,
    };

    /// <summary>How early in life <paramref name="name"/> is, by its last word ("oak acorn" is a seed): 0 to 2, or 3
    /// for a grown-up thing.</summary>
    public static int StageOf(string name)
    {
        var words = Tidy(name).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return 3;
        var last = words[^1];
        var single = last.Length > 3 && last.EndsWith('s') && !last.EndsWith("ss") ? last[..^1] : last;
        return Stages.TryGetValue(last, out var stage) || Stages.TryGetValue(single, out stage) ? stage : 3;
    }

    /// <summary>Whether <paramref name="now"/> growing into <paramref name="into"/> would go backwards: into a seed,
    /// an egg or a young one no later in life than it is now. On the phone (2026-12-20) an oak tree "grew" into an
    /// acorn; the checker passed it, since an oak tree does make acorns.</summary>
    public static bool GrowsBackwards(string now, string into)
    {
        var to = StageOf(into);
        return to < 3 && to <= StageOf(now);
    }

    /// <summary>Whether two names are one thing under two names: the same, or one made of the other's words and more
    /// ("alpine buttercup seed", "alpine buttercup flower", "baby giraffe", "adult frog" beside the plain name). On
    /// 2026-11-15 a family went alpine buttercup, alpine buttercup seed, alpine buttercup flower in six minutes: three
    /// picks and three picture searches for one flower. A real change has a name of its own (tadpole and frog, acorn
    /// and oak tree, caterpillar and butterfly).</summary>
    public static bool Renames(string a, string b)
    {
        if (SameThing(a, b)) return true;
        var (wa, wb) = (NameWords(a), NameWords(b));
        if (wa.Count == 0 || wb.Count == 0) return false;
        return wa.IsSubsetOf(wb) || wb.IsSubsetOf(wa);
    }

    private static HashSet<string> NameWords(string name) =>
        [.. Tidy(name).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w)];
}
