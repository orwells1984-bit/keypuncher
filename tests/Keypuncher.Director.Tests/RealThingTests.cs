using System.Text.Json;
using Keypuncher.Core;
using Keypuncher.Director;
using Keypuncher.Inference;

namespace Keypuncher.Director.Tests;

public class RealThingTests
{
    private static readonly DirectorRequest CreatureFamily = new(0, RecipeKind.Creature, null, ["cat", "dog"]);
    private static readonly DirectorRequest PlantFamily = new(1, RecipeKind.Plant, null, [], Category: RealCategory.Plant);
    private static readonly DirectorRequest Vehicles = CreatureFamily with { Category = RealCategory.Vehicle };
    private static readonly DirectorRequest Extinct = CreatureFamily with { Category = RealCategory.ExtinctAnimal };

    [Fact]
    public void Schema_asks_what_the_thing_is_before_how_it_looks()
    {
        var order = RealThingSchema.Element.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(["ideas", "subject", "category", "fact"], order.Take(4));
        Assert.DoesNotContain("Burst", RealThingSchema.Element.GetProperty("properties").GetProperty("motion").ToString());
    }

    [Fact]
    public void A_real_animal_becomes_a_creature_with_its_name_and_no_child_facing_text()
    {
        Assert.True(Build(Pick("Puffin", "Animal", "Bird"), CreatureFamily, out var pick, out var recipe, out var error), error);
        Assert.Equal("puffin", recipe!.Name);
        Assert.Equal(RecipeKind.Creature, recipe.Kind);
        Assert.Equal(Shape.Bird, recipe.Body.Shape);
        Assert.Equal("Lives on sea cliffs in Iceland.", pick!.Fact);
    }

    [Theory]
    [InlineData("unicorn")]
    [InlineData("baby dragon")]
    [InlineData("rainbow fairy")]
    [InlineData("sea-monster")]
    [InlineData("glitter123")]
    [InlineData("Ñandú")]
    public void Story_creatures_and_odd_names_are_refused(string name)
    {
        Assert.False(Build(Pick(name, "Animal", "Blob"), CreatureFamily, out _, out _, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("komodo dragon")]
    [InlineData("dragonfly")]
    [InlineData("gila monster")]
    [InlineData("ghost crab")]
    public void Real_things_with_a_story_word_in_their_name_pass(string name) =>
        Assert.True(Build(Pick(name, "Animal", "Blob"), CreatureFamily, out _, out _, out var error), error);

    [Fact]
    public void A_pick_must_fit_its_family_and_its_shape()
    {
        Assert.False(Build(Pick("oak tree", "Plant", "Cloud"), CreatureFamily, out _, out _, out _));
        Assert.False(Build(Pick("hedgehog", "Animal", "Blob"), PlantFamily, out _, out _, out _));
        Assert.False(Build(Pick("bus", "Vehicle", "Stripe"), CreatureFamily, out _, out _, out var e0));
        Assert.Equal("not a kind of animal alive today", e0);
        Assert.False(Build(Pick("rickshaw", "Vehicle", "Elephant"), Vehicles, out _, out _, out var e1));
        Assert.Contains("animal shape", e1);
        Assert.False(Build(Pick("crocodile", "Animal", "Rex"), CreatureFamily, out _, out _, out var e2));
        Assert.Contains("dinosaur", e2);
        Assert.True(Build(Pick("allosaurus", "ExtinctAnimal", "Rex"), Extinct, out _, out _, out var e3), e3);
    }

    [Fact]
    public void A_name_with_its_own_shape_is_drawn_with_it()
    {
        Assert.True(Build(Pick("cow", "Animal", "Horse"), CreatureFamily with { Existing = [] }, out _, out var cow, out _));
        Assert.Equal(Shape.Cow, cow!.Body.Shape);
        Assert.True(Build(Pick("woolly mammoth", "ExtinctAnimal", "Blob"), Extinct, out _, out var mammoth, out _));
        Assert.Equal(Shape.Elephant, mammoth!.Body.Shape);
    }

    [Fact]
    public void A_names_last_word_picks_the_drawing_where_the_category_allows_it()
    {
        // From a live run: a fennec fox came back as a pink Stripe, which draws as a fish.
        Assert.True(Build(Pick("fennec fox", "Animal", "Stripe"), CreatureFamily, out _, out var fox, out _));
        Assert.Equal(Shape.Dog, fox!.Body.Shape);
        Assert.True(Build(Pick("polar bear", "Animal", "Blob"), CreatureFamily, out _, out var bear, out _));
        Assert.Equal(Shape.Bear, bear!.Body.Shape);
        Assert.True(Build(Pick("fire engine", "Vehicle", "Stripe"), Vehicles, out _, out var engine, out _));
        Assert.Equal(Shape.Car, engine!.Body.Shape);
        // Two words that would mislead by their last one, and a word that suits no shape of this category.
        Assert.Equal(Shape.Seal, RealThingRules.ShapeByName("sea lion", RealCategory.Animal));
        Assert.Equal(Shape.Mouse, RealThingRules.ShapeByName("prairie dog", RealCategory.Animal));
        Assert.Null(RealThingRules.ShapeByName("teddy bear", RealCategory.Object));
        Assert.Null(RealThingRules.ShapeByName("oak tree", RealCategory.Plant));
        Assert.Null(RealThingRules.ShapeByName("toy car", RealCategory.Animal));
        Assert.Equal(Shape.Ball, RealThingRules.ShapeByName("beach ball", RealCategory.Object));
    }

    [Fact]
    public void Faces_only_on_animals_and_plants_stay_rooted()
    {
        Assert.True(Build(Pick("ladybird", "Animal", "DotField"), CreatureFamily, out _, out var bug, out _));
        Assert.Equal(2, bug!.Eyes);
        Assert.True(Build(Pick("fire engine", "Vehicle", "Stripe"), Vehicles, out _, out var engine, out _));
        Assert.Equal(0, engine!.Eyes);
        Assert.True(Build(Pick("tulip", "Plant", "Petal", motion: "Hop"), PlantFamily, out _, out var tulip, out _));
        Assert.Equal(RecipeKind.Plant, tulip!.Kind);
        Assert.Equal(MotionType.Sway, tulip.Motion.Type);
        Assert.Equal(0, tulip.Eyes);
    }

    [Fact]
    public void Repeats_are_refused_unless_the_family_is_growing_into_it()
    {
        Assert.False(Build(Pick("Cat", "Animal", "Cat"), CreatureFamily, out _, out _, out var error));
        Assert.Equal("already in the world", error);

        var growing = new DirectorRequest(0, RecipeKind.Creature, "tadpole", ["frog"], GrowInto: "frog");
        Assert.True(Build(Pick("frog", "Animal", "Blob"), growing, out _, out _, out _));
        Assert.False(Build(Pick("newt", "Animal", "Blob"), growing, out _, out _, out var wrong));
        Assert.Contains("frog", wrong);
    }

    [Fact]
    public void A_plural_of_something_already_there_and_the_place_itself_are_refused()
    {
        Assert.False(Build(Pick("apples", "Plant", "Blob"), PlantFamily with { Existing = ["apple"] }, out _, out _, out var plural));
        Assert.Equal("already in the world", plural);
        var kitchen = CreatureFamily with { Category = RealCategory.Object, Place = "in a kitchen" };
        Assert.False(Build(Pick("kitchen", "Object", "Blob"), kitchen, out _, out _, out var place));
        Assert.Equal("the place, not a thing in it", place);
        Assert.True(Build(Pick("teapot", "Object", "Blob"), kitchen, out _, out _, out _));
    }

    [Fact]
    public void A_story_life_stage_is_dropped_but_the_thing_kept()
    {
        Assert.True(Build(Pick("caterpillar", "Animal", "Stripe", growsInto: "Butterfly"), CreatureFamily, out _, out var real, out _));
        Assert.Equal("butterfly", real!.GrowsInto);
        Assert.True(Build(Pick("caterpillar", "Animal", "Stripe", growsInto: "fairy"), CreatureFamily, out _, out var story, out _));
        Assert.Null(story!.GrowsInto);
        Assert.True(Build(Pick("strawberry", "Plant", "DotField", growsInto: "null"), PlantFamily, out _, out var none, out _));
        Assert.Null(none!.GrowsInto);
    }

    [Theory]
    [InlineData("dinosaur")]
    [InlineData("flower")]
    [InlineData("bird")]
    [InlineData("extinct marine reptile")]
    [InlineData("extinct animal")]
    [InlineData("sea animal")]
    [InlineData("prehistoric bird")]
    public void Group_words_are_refused(string name) =>
        Assert.Equal("too general, not one kind", Build(Pick(name, "Animal", "Blob"), CreatureFamily, out _, out _, out var e) ? null : e);

    [Theory]
    [InlineData("string")]
    [InlineData("name")]
    [InlineData("placeholder")]
    public void Schema_placeholders_echoed_back_are_refused(string name) =>
        Assert.Equal("a placeholder, not a name", Build(Pick(name, "Vehicle", "Stripe"), CreatureFamily, out _, out _, out var e) ? null : e);

    [Theory]
    [InlineData("a vehicle")]
    [InlineData("everyday object")]
    public void Vehicle_and_object_as_group_words_are_refused(string name) =>
        Assert.Equal("too general, not one kind", Build(Pick(name, "Vehicle", "Stripe"), CreatureFamily, out _, out _, out var e) ? null : e);

    [Fact]
    public async Task An_animal_the_strict_checker_is_unsure_of_gets_a_second_gentler_look()
    {
        // In a run the strict pass called a salamander and a mudfish "unknown".
        var checker = new ScriptedModel(Check("unknown", "unsure", kind: "None"), Check("an amphibian", "real"));
        var check = await new FactChecker(checker).CheckAsync("salamander", null, RealCategory.Animal);
        Assert.True(check.Passes(RealCategory.Animal));
        Assert.Equal(2, checker.Prompts.Count);
        Assert.Contains("real kind of animal", checker.Prompts[1]);

        // A plant gets the same second look, but a vehicle or an object does not: the strict pass is final.
        var plants = new ScriptedModel(Check("unknown", "unsure", kind: "None"), Check("a water plant", "real", kind: "Plant"));
        Assert.True((await new FactChecker(plants).CheckAsync("watercress", null, RealCategory.Plant)).Passes(RealCategory.Plant));
        var vehicles = new ScriptedModel(Check("unknown", "unsure", kind: "None"), Check("a boat", "real", kind: "Vehicle"));
        Assert.False((await new FactChecker(vehicles).CheckAsync("slovenian boat", null, RealCategory.Vehicle)).Passes(RealCategory.Vehicle));
        Assert.Single(vehicles.Prompts);

        // The second look can only turn "unsure" into a verdict; a second "unsure" stays unsure, and a growsInto
        // claim keeps the first pass's answer.
        var twice = new ScriptedModel(Check("unknown", "unsure", kind: "None", growsInto: "false"), Check("unknown", "unsure", kind: "None"));
        var still = await new FactChecker(twice).CheckAsync("fluffaroo", "frog", RealCategory.Animal);
        Assert.Equal("unsure", still.Verdict);
        Assert.False(still.GrowsIntoConfirmed);
    }

    [Fact]
    public void The_loop_changes_the_invented_family_the_child_uses_most()
    {
        var world = new World();
        using var loop = new DirectorLoop(new RealThingDirector(new BrokenModel(), new FactChecker(new BrokenModel())), new Random(5));
        var favourite = Enumerable.Range(0, BuiltInRecipes.InventedFamilies).Last(i => world.Families.ChangedAt(i) is null);
        for (var i = 0; i < 9; i++) world.Families.Use((uint)favourite);
        world.Families.Use(2);
        for (var i = 0; i < 5; i++) Assert.Equal(favourite, loop.NextRequest(world.Families)!.Slot);

        // Once it is real, the next most used invented family is asked about.
        world.Families.Restyle(favourite, world.Families[favourite] with { Name = "real thing" }, 1);
        Assert.Equal(2, loop.NextRequest(world.Families)!.Slot);
    }

    [Fact]
    public void Each_request_gets_a_schema_that_allows_only_its_category_and_shapes()
    {
        static List<string> Enum(JsonElement schema, string prop) =>
            schema.GetProperty("properties").GetProperty(prop).GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToList();

        var plant = RealThingSchema.For(PlantFamily);
        Assert.Equal(["Plant"], Enum(plant, "category"));
        Assert.DoesNotContain("Cat", Enum(plant, "shape"));
        Assert.Contains("Petal", Enum(plant, "shape"));

        var alive = RealThingSchema.For(CreatureFamily);
        Assert.Contains("Cat", Enum(alive, "shape"));
        Assert.DoesNotContain("Rex", Enum(alive, "shape"));
        Assert.Contains("Rex", Enum(RealThingSchema.For(Extinct), "shape"));
        Assert.DoesNotContain("Whale", Enum(RealThingSchema.For(Vehicles), "shape"));
    }

    [Fact]
    public void Numbers_are_clamped_as_for_any_recipe() =>
        Assert.True(Build(Pick("hedgehog", "Animal", "Blob").Replace("\"size\":0.5", "\"size\":7"), CreatureFamily, out _, out var r, out _)
                    && r!.Body.Size == 1.0);

    [Fact]
    public void Only_a_sure_real_in_the_right_category_passes_the_check()
    {
        Assert.True(new FactCheck("a seabird", "real", "Animal", "none").Passes(RealCategory.Animal));
        Assert.False(new FactCheck("unknown", "unsure", "Animal", "none").Passes(RealCategory.Animal));
        Assert.False(new FactCheck("a myth", "fictional", "Animal", "none").Passes(RealCategory.Animal));
        Assert.False(new FactCheck("a seabird", "real", "Animal", "none").Passes(RealCategory.ExtinctAnimal));
        Assert.False(new FactCheck("an extinct bird", "real", "ExtinctAnimal", "none").Passes(RealCategory.Animal));
    }

    [Fact]
    public async Task The_director_names_refused_picks_in_its_next_try_and_uses_the_first_real_one()
    {
        var author = new ScriptedModel(Pick("unicorn", "Animal", "Horse"), Pick("fluffaroo", "Animal", "Blob"), Pick("puffin", "Animal", "Bird"));
        var checker = new ScriptedModel(Check("unknown", "fictional"), Check("a seabird", "real"));
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(CreatureFamily);

        Assert.True(outcome.Accepted);
        Assert.Equal("puffin", outcome.Recipe!.Name);
        Assert.Equal(["unicorn", "fluffaroo", "puffin"], outcome.Attempts.Select(a => a.Subject));
        Assert.Equal([false, false, true], outcome.Attempts.Select(a => a.Refused is null));
        Assert.Contains("unicorn", author.Prompts[1]);
        Assert.Contains("fluffaroo (not real)", author.Prompts[2]);
        Assert.Contains("\"fluffaroo\"", checker.Prompts[0]);
        Assert.DoesNotContain("Lives on sea cliffs", checker.Prompts[0]);   // the checker never sees the author's fact
    }

    [Fact]
    public async Task A_real_thing_that_is_not_found_where_the_scene_is_is_refused()
    {
        // In a run at Lake Bled the model offered a mango; it is real, but grows nowhere near Slovenia.
        var plants = new DirectorRequest(1, RecipeKind.Plant, null, [], Category: RealCategory.Plant,
            Place: "that really grows at Lake Bled, Slovenia", Here: "at Lake Bled, Slovenia");
        var author = new ScriptedModel(Pick("mango", "Plant", "Blob"), Pick("water lily", "Plant", "Petal"));
        var checker = new ScriptedModel(Check("a tropical fruit", "real", kind: "Plant"), Fit("no"),
            Check("a pond flower", "real", kind: "Plant"), Fit("yes"));
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(plants);

        Assert.Equal("water lily", outcome.Recipe!.Name);
        Assert.Equal("checker: not found at Lake Bled, Slovenia", outcome.Attempts[0].Refused);
        Assert.Contains("mango (not found at Lake Bled, Slovenia)", author.Prompts[1]);
        Assert.Contains("really grows at Lake Bled, Slovenia", author.Prompts[0]);
        Assert.Contains("\"mango\"", checker.Prompts[1]);
        Assert.Contains("at Lake Bled, Slovenia", checker.Prompts[1]);
    }

    [Fact]
    public async Task A_thing_fits_a_place_only_on_its_continent_and_in_its_climate_and_vehicles_are_not_asked()
    {
        static bool Fits(string place, string climate, string[] continents, string[] climates) => FactChecker.Fits(
            JsonDocument.Parse(JsonSerializer.Serialize(new { placeContinent = place, placeClimate = climate, thingContinents = continents, thingClimates = climates })).RootElement);
        Assert.True(Fits("Europe", "Temperate", ["Europe", "Asia"], ["Temperate", "Cold"]));     // a mute swan at Lake Bled
        Assert.False(Fits("Europe", "Temperate", ["Africa", "Asia"], ["Dry", "Temperate"]));     // a gazelle at a Bulgarian beach
        Assert.False(Fits("Europe", "Cold", ["Europe", "Asia"], ["Tropical"]));                  // a banana in Iceland
        Assert.False(FactChecker.Fits(null));

        var here = CreatureFamily with { Here = "at Lake Bled, Slovenia" };
        var boat = await new RealThingDirector(new ScriptedModel(Pick("rowing boat", "Vehicle", "Stripe")),
            new FactChecker(new ScriptedModel(Check("a small boat", "real", kind: "Vehicle")))).ProposeAsync(here with { Category = RealCategory.Vehicle });
        Assert.Equal("rowing boat", boat.Recipe!.Name);
    }

    [Fact]
    public async Task A_bare_no_does_not_overrule_a_thing_that_lives_in_just_such_places()
    {
        // On 2026-12-21 a fennec fox was "Africa, Dry", the Sahara "Africa, Dry", and still turned down there.
        static string Answer(string[] continents, string[] climates) => JsonSerializer.Serialize(new
        {
            placeContinent = "Africa", placeClimate = "Dry", thingContinents = continents, thingClimates = climates, thingElements = new[] { "Land" },
        });
        var no = Verdict("no");
        var sahara = CreatureFamily with { Category = RealCategory.Animal, Here = "at Sahara, Africa", Place = "that really lives at Sahara, Africa", Landscape = Landscape.Desert };

        var addax = new ScriptedModel(Check("a desert antelope", "real"), Answer(["Africa"], ["Dry"]), no);
        var taken = await new RealThingDirector(new ScriptedModel(Pick("addax", "Animal", "Blob")), new FactChecker(addax) { TrustWellKnown = false }).ProposeAsync(sahara);
        Assert.Equal("addax", taken.Recipe!.Name);
        Assert.Equal(2, addax.Prompts.Count);   // the found-here question was not asked at all

        // A thing of many climates is still asked, and its "no" still counts.
        var broad = new ScriptedModel(Check("a wild dog", "real"), Answer(["Africa", "Asia", "Europe"], ["Dry", "Temperate"]), no);
        var refused = await new RealThingDirector(new ScriptedModel(Pick("golden jackal", "Animal", "Blob")), new FactChecker(broad) { TrustWellKnown = false }).ProposeAsync(sahara);
        Assert.Equal("checker: not found at Sahara, Africa", refused.Attempts[0].Refused);
    }

    /// <summary>PR 107 let a bitter orange into Bialowieza Forest: "Europe, Temperate" alone made it a specialist.
    /// Only a narrow climate (Dry, Cold, Polar) does.</summary>
    [Theory]
    [InlineData("Dry", true)]
    [InlineData("Cold", true)]
    [InlineData("Polar", true)]
    [InlineData("Temperate", false)]
    [InlineData("Tropical", false)]
    public void Only_a_narrow_climate_makes_a_specialist(string climate, bool specialist)
    {
        var answer = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            placeContinent = "Europe", placeClimate = climate, thingContinents = new[] { "Europe" }, thingClimates = new[] { climate }, thingElements = new[] { "Land" },
        })).RootElement;
        Assert.Equal(specialist, FactChecker.Specialist(answer));
    }

    /// <summary>On 2026-11-22 a "ferry used by tourists to cross the Reynisfjara cliffs" went in at a beach with no
    /// harbour: a well-known vehicle passed unasked. Now it is asked whether people use one there, and only "no" refuses.</summary>
    [Fact]
    public async Task A_vehicle_nobody_uses_at_the_place_is_refused_and_one_people_use_is_taken()
    {
        var here = Vehicles with { Here = "at Reynisfjara, Iceland" };
        var author = new ScriptedModel(Pick("ferry", "Vehicle", "Stripe"), Pick("bus", "Vehicle", "Stripe"));
        var checker = new ScriptedModel(Verdict("no"), Verdict("unsure"));
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(here);

        Assert.Equal("bus", outcome.Recipe!.Name);
        Assert.Equal("checker: not used at Reynisfjara, Iceland", outcome.Attempts[0].Refused);
        Assert.Equal(new TurnedDown("ferry", "not used at Reynisfjara, Iceland", RealCategory.Vehicle, "at Reynisfjara, Iceland"), outcome.Attempts[0].Lasting);
        Assert.Contains("\"ferry\"", checker.Prompts[0]);
        Assert.Contains("Reynisfjara", checker.Prompts[0]);
        Assert.Contains("ferry (nobody uses one at Reynisfjara, Iceland)", author.Prompts[1]);
    }

    /// <summary>On 2026-11-22 the author said Steller's sea cow "lived in the Caribbean Sea and died out around 1600".
    /// The animal is real and stays; the sentence is marked, as a scene's unconfirmed fact is.</summary>
    [Theory]
    [InlineData("yes", false)]
    [InlineData("no", true)]
    [InlineData("unsure", true)]
    public async Task An_extinct_animals_fact_is_checked_and_marked_when_not_confirmed(string verdict, bool marked)
    {
        var author = new ScriptedModel(Pick("dodo", "ExtinctAnimal", "Bird"));
        var checker = new ScriptedModel(Verdict(verdict));
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(Extinct);

        Assert.Equal("dodo", outcome.Recipe!.Name);
        var fact = outcome.Attempts[^1].Fact!;
        Assert.Equal(marked, fact.StartsWith(RealThingDirector.FactNotConfirmed));
        Assert.Contains("Lives on sea cliffs in Iceland.", fact);
        Assert.Contains("Sentence: \"Lives on sea cliffs in Iceland.\"", Assert.Single(checker.Prompts));
    }

    [Fact]
    public async Task A_living_animal_offered_as_extinct_is_refused_by_the_checkers_own_call()
    {
        var author = new ScriptedModel(Pick("puffin", "ExtinctAnimal", "Bird"), Pick("dodo", "ExtinctAnimal", "Bird"));
        var checker = new ScriptedModel(Check("a seabird", "real", kind: "Animal"), Check("an extinct bird", "real", kind: "ExtinctAnimal"));
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(Extinct);

        Assert.Equal("dodo", outcome.Recipe!.Name);
        Assert.Equal("checker: Animal, not ExtinctAnimal", outcome.Attempts[0].Refused);
        Assert.DoesNotContain("ExtinctAnimal", checker.Prompts[0].Split("kind:")[0]);   // the claim is not shown to the checker
        Assert.Contains("puffin (still alive today, so not extinct)", author.Prompts[1]);
    }

    [Fact]
    public async Task A_last_try_at_an_extinct_animal_gets_well_known_ones_not_yet_in_the_world()
    {
        var author = new ScriptedModel(Pick("puffin", "ExtinctAnimal", "Bird"), Pick("puffin", "ExtinctAnimal", "Bird"), Pick("moa", "ExtinctAnimal", "Bird"));
        // The second puffin is not checked again: the same name gets the same answer.
        var checker = new ScriptedModel(Check("a seabird", "real"), Check("an extinct bird", "real", kind: "ExtinctAnimal"));
        var request = Extinct with { Existing = [.. RealThingPick.WellKnownExtinct.Where(n => n != "moa" && n != "dodo")] };
        var outcome = await new RealThingDirector(author, new FactChecker(checker), new Random(1)).ProposeAsync(request);

        Assert.Equal("moa", outcome.Recipe!.Name);
        Assert.Equal("turned down already", outcome.Attempts[1].Refused);
        Assert.Equal(2, checker.Prompts.Count);   // the puffin, then the moa's fact; the moa is well known and goes unasked
        Assert.Contains("Sentence:", checker.Prompts[1]);
        // The first try is not offered them: offered at once, the model hands the list back as its answer. After a
        // living animal they are offered on every try.
        Assert.DoesNotContain("choose one of these", author.Prompts[0]);
        Assert.Contains("choose one of these", author.Prompts[1]);
        var last = author.Prompts[2];
        Assert.Contains("choose one of these: ", last);
        var offered = last[(last.IndexOf("choose one of these: ") + 21)..].TrimEnd('.', '\n', ' ').Split(", ");
        Assert.Equal(["dodo", "moa"], offered.Order());
    }

    [Fact]
    public async Task At_a_beach_the_well_known_extinct_animals_of_the_sea_are_offered_first()
    {
        var author = new ScriptedModel(Pick("puffin", "ExtinctAnimal", "Bird"), Pick("puffin", "ExtinctAnimal", "Bird"), Pick("plesiosaur", "ExtinctAnimal", "LongNeck"));
        var checker = new ScriptedModel(Check("a seabird", "real"), Check("an extinct sea reptile", "real", kind: "ExtinctAnimal"));
        var request = Extinct with { Landscape = Landscape.Beach, Place = "that once lived on a beach" };
        await new RealThingDirector(author, new FactChecker(checker), new Random(1)).ProposeAsync(request);

        var last = author.Prompts[2];
        var offered = last[(last.IndexOf("choose one of these: ") + 21)..].TrimEnd('.', '\n', ' ').Split(", ");
        Assert.Equal(5, offered.Length);
        Assert.All(offered, name => Assert.Contains(name, RealThingPick.WellKnownExtinctOfTheSea));
    }

    [Fact]
    public async Task An_extinct_animal_request_that_misses_three_times_draws_a_well_known_one()
    {
        var author = new ScriptedModel(
            Pick("extinct animal", "ExtinctAnimal", "Blob"), Pick("extinct animal", "ExtinctAnimal", "Blob"),
            Pick("extinct animal", "ExtinctAnimal", "Blob"), Pick("dodo", "ExtinctAnimal", "Bird"));
        var checker = new ScriptedModel(Check("an extinct bird", "real", kind: "ExtinctAnimal"));
        var request = Extinct with { Existing = [.. RealThingPick.WellKnownExtinct.Where(n => n != "dodo")] };
        var outcome = await new RealThingDirector(author, new FactChecker(checker)).ProposeAsync(request);

        Assert.Equal("dodo", outcome.Recipe!.Name);
        Assert.Equal(RealThingDirector.MaxAttempts + 1, outcome.Attempts.Count);
        Assert.Contains("subject must be \"dodo\"", author.Prompts[3]);
        // The group words never reached the checker, and the dodo is well known: only its fact is asked about.
        Assert.Contains("Sentence:", Assert.Single(checker.Prompts));
    }

    [Fact]
    public void No_example_in_the_standing_orders_can_pass_for_an_extinct_animal() =>
        Assert.DoesNotContain("puffin", DirectorPrompts.RealSystem);

    [Fact]
    public async Task The_director_gives_up_after_three_tries_and_drops_an_unconfirmed_life_stage()
    {
        var none = await new RealThingDirector(
            new ScriptedModel(Pick("dragon", "Animal", "Blob"), Pick("dragon", "Animal", "Blob"), Pick("dragon", "Animal", "Blob")),
            new FactChecker(new ScriptedModel())).ProposeAsync(CreatureFamily);
        Assert.False(none.Accepted);
        Assert.Equal(RealThingDirector.MaxAttempts, none.Attempts.Count);

        var unconfirmed = await new RealThingDirector(
            new ScriptedModel(Pick("caterpillar", "Animal", "Stripe", growsInto: "moth")),
            new FactChecker(new ScriptedModel(Check("a larva", "real", growsInto: "false")))).ProposeAsync(CreatureFamily);
        Assert.Null(unconfirmed.Recipe!.GrowsInto);
    }

    [Fact]
    public async Task The_loop_waits_restyles_invented_families_first_then_grows_things_into_what_they_become()
    {
        var world = new World();
        var author = new ScriptedModel(Pick("tadpole", "Animal", "Blob", growsInto: "frog"), Pick("frog", "Animal", "Blob"));
        var checker = new ScriptedModel(Check("a young frog", "real", growsInto: "true"), Check("an amphibian", "real"));
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(checker)), new Random(3), [RealCategory.Animal]);
        // Plant families are real already, so the one invented family left to ask about is a creature one.
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            if (world.Families[i].Kind == RecipeKind.Plant) world.Families.Restyle(i, world.Families[i] with { Name = $"plant{i}" }, 0);
        var plants = world.Families.Restyled().Count();
        loop.Update(world, Every(1), enabled: true);
        Assert.False(loop.Busy);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(1), enabled: true);
        Assert.True(loop.Busy);
        await Settle(loop, world);

        Assert.Equal(plants + 1, world.Families.Restyled().Count());
        var slot = Enumerable.Range(0, BuiltInRecipes.InventedFamilies).Single(i => world.Families[i].Name == "tadpole");
        Assert.Equal("tadpole", world.Families[slot].Name);
        Assert.Equal(RecipeKind.Creature, world.Families[slot].Kind);
        Assert.True(world.Dirty);

        // Every invented family is real now; the tadpole is the next to change, and becomes a frog.
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            if (i != slot && world.Families.ChangedAt(i) is null) world.Families.Restyle(i, world.Families[i] with { Name = $"thing{i}" }, world.Time);
        var next = loop.NextRequest(world.Families)!;
        Assert.Equal((slot, "tadpole", "frog"), (next.Slot, next.Current, next.GrowInto));
        Assert.Contains("tadpole", next.Existing);

        Tick(world, 59);
        loop.Update(world, Every(1), enabled: true);
        Assert.False(loop.Busy);
        Tick(world, 1);
        loop.Update(world, Every(1), enabled: true);
        await Settle(loop, world);
        Assert.Equal("frog", world.Families[slot].Name);
    }

    [Fact]
    public async Task The_loop_asks_nothing_while_off_and_logs_an_unreachable_model()
    {
        var world = new World();
        using var loop = new DirectorLoop(new RealThingDirector(new BrokenModel(), new FactChecker(new BrokenModel())));
        loop.Update(world, Every(1), enabled: false);
        Tick(world, 600);
        loop.Update(world, Every(1), enabled: false);
        Assert.False(loop.Busy);

        loop.Update(world, Every(1), enabled: true);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(1), enabled: true);
        await Settle(loop, world);
        Assert.Contains("refused", Assert.Single(loop.Log).Error);
        Assert.Empty(world.Families.Restyled());
    }

    [Fact]
    public async Task An_empty_answer_is_tried_again_soon_not_a_whole_interval_later()
    {
        var world = new World();
        var author = new ScriptedModel(Pick("dragon", "Animal", "Blob"), Pick("dragon", "Animal", "Blob"), Pick("dragon", "Animal", "Blob"), Pick("hedgehog", "Animal", "Blob"));
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(new ScriptedModel(Check("a small mammal", "real")))), creatureCategories: [RealCategory.Animal]);
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            if (world.Families[i].Kind == RecipeKind.Plant) world.Families.Restyle(i, world.Families[i] with { Name = $"plant{i}" }, 0);
        var before = world.Families.Restyled().Count();

        loop.Update(world, Every(10), enabled: true);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(10), enabled: true);
        await Settle(loop, world);
        Assert.False(Assert.Single(loop.Log).Outcome!.Accepted);

        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(10), enabled: true);
        Assert.True(loop.Busy);
        await Settle(loop, world);
        Assert.Equal(before + 1, world.Families.Restyled().Count());
    }

    private static string Grows(string into) => JsonSerializer.Serialize(new { growsInto = into });

    /// <summary>2026-12-21 on the phone: ten taps on each of a dozen things and nothing grew, because no thing had a
    /// next stage stored and nobody asked for one.</summary>
    [Fact]
    public async Task What_a_thing_grows_into_is_asked_of_the_author_and_must_be_confirmed()
    {
        static RealThingDirector Director(string answer, string growsInto) =>
            new(new ScriptedModel(Grows(answer)), new FactChecker(new ScriptedModel(Check("a young insect", "real", growsInto: growsInto))));

        Assert.Equal("beetle", await Director("Beetle", "true").GrowthOfAsync("grub"));
        Assert.Null(await Director("beetle", "false").GrowthOfAsync("grub"));      // the checker does not confirm it
        Assert.Null(await Director("none", "true").GrowthOfAsync("brown bear"));            // grown up already
        Assert.Null(await Director("adult mayfly nymph", "true").GrowthOfAsync("mayfly nymph"));   // the same thing renamed
        Assert.Null(await Director("acorn", "true").GrowthOfAsync("oak tree"));             // backwards
    }

    [Fact]
    public async Task A_thing_the_child_keeps_tapping_is_asked_what_it_grows_into_once_then_for_its_grown_form()
    {
        var world = new World();
        var slot = Enumerable.Range(0, world.Families.Count).First(i => KeyFamilies.CanRestyle(i) && world.Families[i].Kind == RecipeKind.Creature);
        world.Families.Restyle(slot, world.Families[slot] with { Name = "grub", GrowsInto = null }, 0);
        var author = new ScriptedModel(Grows("beetle"), Pick("beetle", "Animal", "Blob"));
        var checker = new ScriptedModel(Check("a young insect", "real", growsInto: "true"), Check("an insect", "real"));
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(checker)), creatureCategories: [RealCategory.Animal]);
        var learned = new List<string>();
        loop.GrowthLearned += (name, into) => learned.Add($"{name}>{into}");
        Assert.Equal("grub", loop.GrowthQuestion(world.Families, slot));

        loop.WantGrowth(slot);
        loop.Update(world, Every(10), enabled: true);
        Assert.True(loop.Busy);
        await Settle(loop, world);
        Assert.Equal(["grub>beetle"], learned);
        Assert.Null(loop.GrowthQuestion(world.Families, slot));   // asked once a play

        // The grown form is asked for at once, out of turn.
        loop.Update(world, Every(10), enabled: true);
        await Settle(loop, world);
        Assert.Equal("beetle", world.Families[slot].Name);
        Assert.Contains("beetle", author.Prompts[1]);
    }

    [Fact]
    public void A_thing_in_the_growth_book_needs_no_question()
    {
        var world = new World();
        var slot = Enumerable.Range(0, world.Families.Count).First(i => KeyFamilies.CanRestyle(i) && world.Families[i].Kind == RecipeKind.Creature);
        world.Families.Restyle(slot, world.Families[slot] with { Name = "tadpole", GrowsInto = null }, 0);
        using var loop = new DirectorLoop(new RealThingDirector(new BrokenModel(), new FactChecker(new BrokenModel())));
        Assert.Null(loop.GrowthQuestion(world.Families, slot));
        Assert.Equal("frog", loop.GrowthRequest(world.Families, slot)!.GrowInto);
    }

    [Fact]
    public async Task A_growth_that_keeps_coming_to_nothing_is_not_asked_for_again_this_play()
    {
        // On the phone "dandelion grows into puffball" was refused 125 times in a row, and nothing else changed.
        var world = new World();
        var author = new ScriptedModel(Pick("dragon", "Animal", "Blob"));
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(new ScriptedModel(Check("a fungus", "real")))), new Random(2), [RealCategory.Plant]);
        var slots = Enumerable.Range(0, BuiltInRecipes.InventedFamilies).ToList();
        foreach (var i in slots) world.Families.Restyle(i, world.Families[i] with { Name = $"thing{i}" }, 0);
        var slot = slots.First(i => world.Families[i].Kind == RecipeKind.Plant);
        world.Families.Restyle(slot, world.Families[slot] with { Name = "dandelion", GrowsInto = "puffball" }, 1);

        loop.Update(world, Every(10), enabled: true);
        for (var asked = 0; asked < DirectorLoop.GrowthTries; asked++)
        {
            Assert.Equal("puffball", loop.NextRequest(world.Families)!.GrowInto);
            Tick(world, DirectorLoop.FirstAfterSeconds);
            loop.Update(world, Every(10), enabled: true);
            Assert.True(loop.Busy);
            await Settle(loop, world);
            Assert.False(loop.Log[0].Outcome!.Accepted);
        }

        var next = loop.NextRequest(world.Families)!;
        Assert.Null(next.GrowInto);
        Assert.Equal("dandelion", world.Families[slot].Name);
    }

    [Fact]
    public async Task A_request_that_never_comes_back_is_given_up_and_the_director_goes_on()
    {
        // On the phone one answer was lost on the way and the call never ended; the director asked nothing for hours.
        var world = new World();
        var never = new TaskCompletionSource();
        var author = new ScriptedModel(Pick("puffin", "Animal", "Bird")) { Gate = never.Task };
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(new ScriptedModel(Check("a seabird", "real")))), creatureCategories: [RealCategory.Animal])
        {
            GiveUpAfter = TimeSpan.FromMilliseconds(50),
        };
        loop.Update(world, Every(1), enabled: true);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(1), enabled: true);
        Assert.True(loop.Busy);

        await Task.Delay(100);
        loop.Update(world, Every(1), enabled: true);
        Assert.False(loop.Busy);
        Assert.True(Assert.Single(loop.Log).TimedOut);

        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(1), enabled: true);
        Assert.True(loop.Busy);
    }

    [Fact]
    public async Task An_answer_for_a_world_that_was_cleared_meanwhile_is_not_used()
    {
        var world = new World();
        var gate = new TaskCompletionSource();
        var author = new ScriptedModel(Pick("puffin", "Animal", "Bird")) { Gate = gate.Task };
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(new ScriptedModel(Check("a seabird", "real")))), creatureCategories: [RealCategory.Animal]);
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            if (world.Families[i].Kind == RecipeKind.Plant) world.Families.Restyle(i, world.Families[i] with { Name = $"plant{i}" }, 0);
        loop.Update(world, Every(1), enabled: true);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(1), enabled: true);
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            world.Families.Restyle(i, world.Families[i] with { Name = "changed" }, world.Time);
        gate.SetResult();
        await Settle(loop, world);
        Assert.All(world.Families.All.Take(BuiltInRecipes.InventedFamilies), f => Assert.Equal("changed", f.Name));
        Assert.True(Assert.Single(loop.Log).Outcome!.Accepted);
    }

    [Fact]
    public async Task A_pick_is_announced_with_the_category_it_was_asked_for_right_after_the_restyle()
    {
        var world = new World();
        var author = new ScriptedModel(Pick("hedgehog", "Animal", "Blob"));
        using var loop = new DirectorLoop(new RealThingDirector(author, new FactChecker(new ScriptedModel(Check("a small mammal", "real")))), creatureCategories: [RealCategory.Animal]);
        for (var i = 0; i < BuiltInRecipes.InventedFamilies; i++)
            if (world.Families[i].Kind == RecipeKind.Plant) world.Families.Restyle(i, world.Families[i] with { Name = $"plant{i}" }, 0);
        var order = new List<string>();
        var picked = new List<(Recipe Recipe, RealCategory Category)>();
        loop.Restyled += (_, recipe) => order.Add("restyled " + recipe.Name);
        loop.Picked += (recipe, category) => { order.Add("picked " + recipe.Name); picked.Add((recipe, category)); };

        loop.Update(world, Every(10), enabled: true);
        Tick(world, DirectorLoop.FirstAfterSeconds);
        loop.Update(world, Every(10), enabled: true);
        await Settle(loop, world);

        var (recipe, category) = Assert.Single(picked);
        Assert.Equal("hedgehog", recipe.Name);
        Assert.Equal(RealCategory.Animal, category);
        Assert.Equal(["restyled hedgehog", "picked hedgehog"], order);
        Assert.Contains(world.Families.Restyled(), f => ReferenceEquals(f.Recipe, recipe));
    }

    /// <summary>Limits with a family change every <paramref name="minutes"/> and no scene change for a long while.</summary>
    internal static CalmLimits Every(double minutes) => CalmLimits.Toddler with { RestyleMinutes = minutes, SceneMinutes = 1000 };

    internal static void Tick(World world, double seconds)
    {
        for (var t = 0.0; t < seconds - 1e-9; t += 0.5) world.Tick(Math.Min(0.5, seconds - t));
    }

    private static async Task Settle(DirectorLoop loop, World world)
    {
        for (var i = 0; i < 200 && loop.Busy; i++)
        {
            await Task.Delay(10);
            loop.Update(world, Every(1), enabled: false);
        }
        Assert.False(loop.Busy);
    }

    private static bool Build(string json, DirectorRequest request, out RealThingPick? pick, out Recipe? recipe, out string? error) =>
        RealThingRules.TryBuild(JsonDocument.Parse(json), request, out pick, out recipe, out error);

    private static string Pick(string subject, string category, string shape, string motion = "Drift", string? growsInto = null) =>
        $$"""
        {"subject":"{{subject}}","category":"{{category}}","fact":"Lives on sea cliffs in Iceland.",
         "shape":"{{shape}}","lobes":3,"hue":20,"size":0.5,"motion":{"type":"{{motion}}","speed":0.4},
         "voice":{"wave":"Sine","attack":0.01,"decay":0.4,"scale":"pentatonic","root":"E5"},
         "growsInto":{{(growsInto is null ? "null" : $"\"{growsInto}\"")}}}
        """;

    private static string Verdict(string verdict) => JsonSerializer.Serialize(new { verdict });

    private static string Check(string what, string verdict, string kind = "Animal", string growsInto = "none") =>
        JsonSerializer.Serialize(new { whatItIs = what, verdict, kind, growsInto });

    private static string Fit(string verdict) => verdict == "yes"
        ? JsonSerializer.Serialize(new { placeContinent = "Europe", placeClimate = "Temperate", thingContinents = new[] { "Europe", "Asia" }, thingClimates = new[] { "Temperate", "Cold" } })
        : JsonSerializer.Serialize(new { placeContinent = "Europe", placeClimate = "Temperate", thingContinents = new[] { "Asia", "Africa" }, thingClimates = new[] { "Tropical" } });

    /// <summary>Answers each prompt with the next scripted JSON and remembers the prompts.</summary>
    internal sealed class ScriptedModel(params string[] answers) : ILanguageModel
    {
        private int _next;
        public List<string> Prompts { get; } = [];
        public Task? Gate { get; init; }
        public string ModelName => "scripted";

        public async Task<GenerationResult> GenerateJsonAsync(string systemPrompt, string userPrompt, JsonElement jsonSchema, CancellationToken cancellationToken = default)
        {
            if (Gate is not null) await Gate;
            Prompts.Add(userPrompt);
            var raw = answers[Math.Min(_next++, answers.Length - 1)];
            return new GenerationResult(raw, JsonDocument.Parse(raw), new GenerationTiming(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, 0, 0));
        }
    }

    internal sealed class BrokenModel : ILanguageModel
    {
        public string ModelName => "broken";
        public Task<GenerationResult> GenerateJsonAsync(string systemPrompt, string userPrompt, JsonElement jsonSchema, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("connection refused");
    }
}
