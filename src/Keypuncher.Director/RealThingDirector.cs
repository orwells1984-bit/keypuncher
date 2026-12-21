using Keypuncher.Core;
using Keypuncher.Inference;

namespace Keypuncher.Director;

/// <summary>One pick the director tried, kept for the grown-ups' page and the sandbox.</summary>
/// <param name="Subject">The name the model gave, tidied.</param>
/// <param name="Fact">The model's fact about it, if it got that far.</param>
/// <param name="Refused">Why it was turned down, or null if it was used.</param>
/// <param name="Check">The fact checker's answer, if it got that far.</param>
public sealed record DirectorAttempt(string Subject, string? Fact, string? Refused, FactCheck? Check)
{
    /// <summary>A refusal that still holds after this request (not real, a place, not found here), for the loop to
    /// remember through the play; null when the refusal was about this request only, or the pick was used.</summary>
    public TurnedDown? Lasting { get; init; }
    /// <summary>What the director changed about a pick it used, for the log: its spelling, or the kind it is filed as.</summary>
    public string? Note { get; init; }
}

/// <summary>What came of one request: a recipe for the family, or nothing, and every attempt on the way.</summary>
public sealed record DirectorOutcome(DirectorRequest Request, Recipe? Recipe, IReadOnlyList<DirectorAttempt> Attempts, TimeSpan Took)
{
    public bool Accepted => Recipe is not null;
}

/// <summary>
/// Asks the model for a real thing for one key family, in three layers, each catching what the one before
/// lets through:
/// 1. The prompt (<see cref="DirectorPrompts.RealSystem"/>) asks only for real things by their ordinary names,
///    with a fact, and the schema's enums keep the drawing to shapes the toy knows.
/// 2. <see cref="RealThingRules"/> turns away story creatures, odd names, impossible shapes and repeats.
/// 3. <see cref="FactChecker"/>, a separate cold call, must say "real" and name the same kind of thing (a vehicle
///    and an object counting as each other, and a few well-known names passing unasked), and a living animal or
///    plant must be confirmed as found where the scene is: continent and climate by the model, and the element by
///    code (<see cref="Habitat"/>), so no shark at a lake.
/// A refused pick is named in the next try's prompt. A request for an extinct animal also offers a few well-known
/// ones on its last try, or as soon as it has offered a living animal, (those of the sea first when the scene is by the sea) and, if all <see cref="MaxAttempts"/> miss, has the model draw one of them, still checked.
/// Any other request that misses leaves the family as it is, which is always safe.
/// </summary>
/// <param name="random">Picks the well-known extinct animals to offer.</param>
/// <param name="variant">How the author is asked; the toy uses <see cref="PromptVariant.Baseline"/>, the bench tries others.</param>
public sealed class RealThingDirector(ILanguageModel author, FactChecker checker, Random? random = null, PromptVariant? variant = null)
{
    private readonly Random _random = random ?? new Random();
    private readonly PromptVariant _variant = variant ?? PromptVariant.Baseline;

    public const int MaxAttempts = 3;

    public string ModelName => author.ModelName;

    private static readonly System.Text.Json.JsonElement GrowthSchema = System.Text.Json.JsonDocument.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["growsInto"],
          "properties": { "growsInto": { "type": "string" } }
        }
        """).RootElement;

    private const string GrowthSystem = """
        You know how real animals and plants change as they grow, for a picture toy used by a baby. Answer only with
        real things by their ordinary English names in small letters, never anything made up.
        """;

    /// <summary>The prompt that asks what a thing grows into next.</summary>
    public static string GrowthPrompt(string name) =>
        $"""
        What does a {name} grow or turn into next, as it gets older? Give the ordinary name of the very next real
        stage of its life, as a child would be told it: a tadpole grows into a frog, an acorn into an oak tree, a lamb
        into a sheep, a caterpillar into a butterfly. Answer "none" if a {name} is already grown up.
        """;

    /// <summary>What a <paramref name="name"/> grows into next, asked of the author and confirmed by the checker; null
    /// if it is grown up, the answer breaks the growth rules (a rename, going backwards, an odd name) or the checker
    /// does not confirm it. Asked when the child keeps tapping a thing whose next stage nobody knows (2026-12-21: ten
    /// taps on each of a dozen things and nothing grew, because none had one stored).</summary>
    public async Task<string?> GrowthOfAsync(string name, CancellationToken cancellationToken = default)
    {
        var result = await author.GenerateJsonAsync(GrowthSystem, GrowthPrompt(name), GrowthSchema, cancellationToken);
        if (result.Json?.RootElement is not { ValueKind: System.Text.Json.JsonValueKind.Object } answer
            || !answer.TryGetProperty("growsInto", out var g) || g.ValueKind != System.Text.Json.JsonValueKind.String) return null;
        var into = RealThingRules.Tidy(g.GetString() ?? "");
        if (!RealThingRules.MeansAStage(into) || RealThingRules.Renames(name, into) || RealThingRules.NameProblem(into) is not null
            || RealThingRules.GrowsBackwards(name, into)) return null;
        return await checker.ConfirmGrowthAsync(RealThingRules.Tidy(name), into, cancellationToken) ? into : null;
    }

    public async Task<DirectorOutcome> ProposeAsync(DirectorRequest request, CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        var attempts = new List<DirectorAttempt>();
        var turnedDown = new List<string>(EarlierTurnedDown(request));
        var ideas = new List<string>();
        string? idea = null;
        var offeredTheLiving = false;
        for (var i = 0; i < MaxAttempts; i++)
        {
            // After a miss, the model's own next idea that is still free is asked for by name: asked again openly, a
            // small model mostly gives the same answer.
            var asking = idea is null ? request : request with { MustBe = idea };
            // The well-known ones are offered on the last try only. Offered on every try, the small model took the
            // list for the answer: on 2026-11-23 a request for an extinct animal of the beach came back as the list
            // itself, in order, with its first name (allosaurus) as the pick. And on the try after a living animal
            // was offered as extinct: the model has shown it does not have one in mind.
            var suggestions = idea is null && (i == MaxAttempts - 1 || offeredTheLiving) ? Suggestions(request, attempts) : null;
            var result = await AskAsync(asking, turnedDown, suggestions, cancellationToken);
            var built = RealThingRules.TryBuild(result.Json, asking, out var pick, out var recipe, out var error);
            // One of the prompt's own examples handed back is no choice at all, and its ideas are the example's too:
            // it is asked again, told why. Not when that very thing was asked for by name.
            if (pick is not null && asking.MustBe is null && request.GrowInto is null && _variant.FewShot
                && DirectorPrompts.IsExampleEcho(pick.Subject, pick.Fact))
            {
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, EchoedExample, null));
                turnedDown.Add($"{pick.Subject} ({EchoedExample}; choose something of your own that fits this request)");
                idea = NextIdea(request, ideas, attempts);
                continue;
            }
            if (pick?.Ideas is { } offered) ideas.AddRange(offered);
            if (!built)
            {
                var name = pick?.Subject ?? "?";
                attempts.Add(new DirectorAttempt(name, pick?.Fact, error, null)
                {
                    Lasting = error is "the place, not a thing in it" or "from a story, not real" && pick is not null
                        ? new TurnedDown(name, error == "from a story, not real" ? "not real" : "a place, not a thing in it", request.Category) : null,
                });
                if (pick is not null) turnedDown.Add($"{name} ({error})");
                idea = NextIdea(request, ideas, attempts);
                continue;
            }

            // A name made from the site ("reynisfjara reindeer") is taken as the thing itself before anything is checked.
            var notes = new List<string>();
            var stripped = false;
            if (asking.MustBe is null && request.GrowInto is null && RealThingRules.WithoutSite(pick!.Subject, request.Here, request.Place) is { } plain)
            {
                if (!RealThingRules.TryBuild(pick with { Subject = plain }, asking, out var plainPick, out var plainRecipe, out var plainError))
                {
                    attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, plainError, null) { Note = $"taken as {plain}" });
                    turnedDown.Add($"{plain} ({plainError})");
                    idea = NextIdea(request, ideas, attempts);
                    continue;
                }
                notes.Add($"taken as {plain}, not {pick.Subject}");
                stripped = true;
                (pick, recipe) = (plainPick!, plainRecipe!);
            }

            // The same name again gets the same answer, so it is not checked again. In a test run the model offered
            // "wadi rum gazelle" three times running; in another, "sand dollar" in request after request.
            if (attempts.Any(a => a.Refused is not null && RealThingRules.SameThing(a.Subject, pick!.Subject)))
            {
                attempts.Add(new DirectorAttempt(pick!.Subject, pick.Fact, "turned down already", null));
                idea = NextIdea(request, ideas, attempts);
                continue;
            }
            if (request.TurnedDownEarlier(pick!.Subject) is { } earlier)
            {
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, $"turned down earlier: {earlier.Why}", null));
                idea = NextIdea(request, ideas, attempts);
                continue;
            }

            var check = await checker.CheckAsync(pick.Subject, pick.GrowsInto, pick.Category, cancellationToken, secondLook: !stripped);

            // A near miss in the spelling is put right, so the picture search finds it ("lilly pillay" is a lilly pilly).
            if (FactChecker.Respelt(pick.Subject, check.Spelling) is { } respelt)
            {
                if (!RealThingRules.TryBuild(pick with { Subject = respelt }, asking, out var fixedPick, out var fixedRecipe, out var fixedError))
                {
                    // Kept under the name the author gave, so offering it again is "turned down already", unasked.
                    attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, fixedError, check) { Note = $"spelt {respelt}" });
                    turnedDown.Add($"{respelt} ({fixedError})");
                    idea = NextIdea(request, ideas, attempts);
                    continue;
                }
                notes.Add($"spelt {respelt}, not {pick.Subject}");
                (pick, recipe) = (fixedPick!, fixedRecipe!);
            }

            var filedAs = pick.Category;
            if (!check.Passes(pick.Category))
            {
                // Real, but another kind of thing than the author was asked for. The author can only answer in the
                // category asked for, so a sand dollar asked for as an object came back as one, and the checker rightly
                // said animal, twice a request for a whole evening. When the family can hold the checker's kind, the
                // pick is used and filed as that.
                if (Refile(check, request) is { } kind
                    && RealThingRules.TryBuild(pick with { Category = kind }, asking, out var refiledPick, out var refiledRecipe, out _, refiled: true))
                {
                    notes.Add($"filed as {kind}: the checker said \"{check.WhatItIs}\"");
                    (pick, recipe, filedAs) = (refiledPick!, refiledRecipe!, kind);
                }
                else
                {
                    var why = check.Verdict == "real" ? $"checker: {check.Kind}, not {pick.Category}" : $"checker: {check.Verdict}";
                    var told = check.Verdict switch
                    {
                        "fictional" => "not real",
                        "real" when check.Kind == nameof(RealCategory.Animal) && pick.Category == RealCategory.ExtinctAnimal => StillAlive,
                        "real" => $"not {RealThingPick.Describe(pick.Category)}",
                        _ => "not sure it is real",
                    };
                    attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, why, check)
                    {
                        Lasting = check.Verdict is "fictional" or "unsure" ? new TurnedDown(pick.Subject, told, pick.Category) : null,
                    });
                    turnedDown.Add($"{pick.Subject} ({told})");
                    if (told == StillAlive)
                    {
                        // The other ideas that came with a living animal are its neighbours: on 2026-11-24 "baleen
                        // whale" came with "blue whale" and "humpback whale", each was asked for by name and refused
                        // in its turn, and half a minute went by before the request got to an extinct animal. They
                        // are dropped, and the next try is asked openly with the well-known ones to choose from.
                        ideas.Clear();
                        offeredTheLiving = true;
                        idea = null;
                        continue;
                    }
                    idea = NextIdea(request, ideas, attempts);
                    continue;
                }
            }
            // A vehicle and an object pass for each other; what the checker called it is what it is filed as.
            else if (check.Verdict == "real" && Enum.TryParse<RealCategory>(check.Kind, out var said) && said != filedAs)
                filedAs = said;

            // Real, but it must also belong where the scene is.
            if (request.Here is { } here && request.GrowInto is null && filedAs is RealCategory.Animal or RealCategory.Plant
                && await checker.FitAsync(pick.Subject, filedAs, here, request.Landscape, pick.Shape, cancellationToken) is var (fits, specialist)
                && (!fits || (!specialist && !await checker.FoundHereAsync(pick.Subject, filedAs, here, cancellationToken))))
            {
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, $"checker: not found {here}", check)
                {
                    Lasting = new TurnedDown(pick.Subject, $"not found {here}", pick.Category, request.Here),
                });
                turnedDown.Add($"{pick.Subject} (not found {here})");
                idea = NextIdea(request, ideas, attempts);
                continue;
            }

            // An extinct animal is not asked where it lived (the model does not know), but one of the sea does not
            // belong on dry land or at a lake: on 2026-12-06 a megalodon, drawn as a whale, was taken as an animal
            // "that once lived in a forest". Its name or the shape it is drawn with settles it, without a call.
            if (request.GrowInto is null && filedAs == RealCategory.ExtinctAnimal && request.Landscape is { } land
                && !Habitat.Fits(Habitat.Of(pick.Subject, pick.Shape, null), land))
            {
                var where = Scene.Describe(land);
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, $"lived in water, not {where}", check)
                {
                    Lasting = new TurnedDown(pick.Subject, $"lived in water, not {where}", pick.Category, request.Here),
                });
                turnedDown.Add($"{pick.Subject} (it lived in water, not {where})");
                idea = NextIdea(request, ideas, attempts);
                continue;
            }

            // A vehicle or object must be one people use there: a well-known name passes the checker unasked.
            if (request.Here is { } site && request.GrowInto is null && filedAs is RealCategory.Vehicle or RealCategory.Object
                && !await checker.UsedHereAsync(pick.Subject, site, cancellationToken))
            {
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, $"checker: not used {site}", check)
                {
                    Lasting = new TurnedDown(pick.Subject, $"not used {site}", pick.Category, request.Here),
                });
                turnedDown.Add($"{pick.Subject} (nobody uses one {site})");
                idea = NextIdea(request, ideas, attempts);
                continue;
            }

            // The thing is real; a life stage the checker does not confirm is dropped rather than the thing.
            if (recipe!.GrowsInto is not null && !check.GrowsIntoConfirmed) recipe = recipe with { GrowsInto = null };
            recipe = recipe with { Category = filedAs };
            var fact = await CheckedFactAsync(pick.Subject, pick.Fact, filedAs, cancellationToken);
            attempts.Add(new DirectorAttempt(pick.Subject, fact, null, check) { Note = notes.Count == 0 ? null : string.Join("; ", notes) });
            return new DirectorOutcome(request, recipe, attempts, DateTime.UtcNow - started);
        }

        // An extinct animal must not come back empty: draw a well-known one not yet in the world, checked as usual.
        if (Suggestions(request, attempts) is [var fallback, ..])
        {
            var forced = request with { MustBe = fallback };
            var result = await AskAsync(forced, [], null, cancellationToken);
            if (RealThingRules.TryBuild(result.Json, forced, out var pick, out var recipe, out var error))
            {
                var check = await checker.CheckAsync(pick!.Subject, pick.GrowsInto, pick.Category, cancellationToken);
                if (check.Passes(pick.Category))
                {
                    if (recipe!.GrowsInto is not null && !check.GrowsIntoConfirmed) recipe = recipe with { GrowsInto = null };
                    attempts.Add(new DirectorAttempt(pick.Subject, await CheckedFactAsync(pick!.Subject, pick.Fact, pick.Category, cancellationToken), null, check));
                    return new DirectorOutcome(request, recipe, attempts, DateTime.UtcNow - started);
                }
                attempts.Add(new DirectorAttempt(pick.Subject, pick.Fact, $"checker: {check.Verdict}, {check.Kind}", check));
            }
            else attempts.Add(new DirectorAttempt(pick?.Subject ?? fallback, pick?.Fact, error, null));
        }
        return new DirectorOutcome(request, null, attempts, DateTime.UtcNow - started);
    }

    /// <summary>The kind the checker named, when it is real, differs from the claim, and the family can hold it; null
    /// otherwise. Not for a request for an extinct animal (a living one is what the request is there to avoid), a
    /// growth or a forced last resort, or a plant family, which takes plants only.</summary>
    public static RealCategory? Refile(FactCheck check, DirectorRequest request) =>
        request.GrowInto is null && request.Category != RealCategory.ExtinctAnimal && request.Kind == RecipeKind.Creature
        && check.Verdict == "real" && Enum.TryParse<RealCategory>(check.Kind, out var kind) && Enum.IsDefined(kind)
        && RealThingPick.KindOf(kind) == request.Kind && !FactCheck.SameKind(kind, request.Category)
            ? kind : null;

    /// <summary>How the fact of a used extinct animal is kept: as the author gave it when the checker agrees, else
    /// marked unconfirmed, as a scene's fact is. The pick stays (the animal is real; only the sentence is doubted),
    /// and the grown-ups' page shows the mark. Other kinds keep their fact unasked.</summary>
    private async Task<string?> CheckedFactAsync(string subject, string? fact, RealCategory filedAs, CancellationToken cancellationToken)
    {
        if (filedAs != RealCategory.ExtinctAnimal || string.IsNullOrWhiteSpace(fact)) return fact;
        return await checker.ConfirmFactAsync(subject, fact, cancellationToken) ? fact : $"{FactNotConfirmed}: {fact})";
    }

    /// <summary>How an unconfirmed fact begins, as scenes write it.</summary>
    public const string FactNotConfirmed = "(fact not confirmed";

    /// <summary>Why a living animal offered as an extinct one is refused, as the next prompt says it.</summary>
    public const string StillAlive = "still alive today, so not extinct";

    /// <summary>Why an answer copied from the prompt's examples is refused, as the log and the next prompt say it.</summary>
    public const string EchoedExample = "copied from the examples";

    /// <summary>The first of the model's ideas this request has not tried and that is not already in the world or turned
    /// down, or null to ask openly again. None while growing, which has its answer already.</summary>
    public static string? NextIdea(DirectorRequest request, IEnumerable<string> ideas, IReadOnlyList<DirectorAttempt> attempts)
    {
        if (request.GrowInto is not null) return null;
        foreach (var raw in ideas)
        {
            var name = RealThingRules.Tidy(raw);
            name = RealThingRules.WithoutSite(name, request.Here, request.Place) ?? name;
            if (RealThingRules.NameProblem(name) is not null || attempts.Any(a => RealThingRules.SameThing(a.Subject, name))) continue;
            var key = RealThingRules.PlaceKey(name, request.Place, request.Here);
            if (key.Length == 0 || request.TurnedDownEarlier(name) is not null) continue;
            bool Same(string other) => RealThingRules.SameThing(other, name) || RealThingRules.SameThing(RealThingRules.PlaceKey(other, request.Place, request.Here), key)
                || RealThingRules.ShortFormOf(name, other);
            if (request.Existing.Any(Same) || (request.Current is { } now && Same(now))) continue;
            return name;
        }
        return null;
    }

    /// <summary>Earlier refusals in this play of things of the kind asked for, as the prompt names them.</summary>
    private static IEnumerable<string> EarlierTurnedDown(DirectorRequest request) =>
        request.GrowInto is not null || request.TurnedDownBefore is null ? []
        : request.TurnedDownBefore.Where(t => t.Category == request.Category && (t.Here is null || t.Here == request.Here))
            .Take(MaxEarlierNamed).Select(t => $"{t.Name} ({t.Why})");

    /// <summary>How many earlier refusals a prompt names at most; the rest are still refused, unasked.</summary>
    public const int MaxEarlierNamed = 8;

    /// <summary>One try at the author: the prompts as the variant arranges them.</summary>
    private Task<GenerationResult> AskAsync(DirectorRequest request, IReadOnlyList<string> turnedDown, IReadOnlyList<string>? suggestions, CancellationToken cancellationToken)
    {
        var (system, user, schema) = DirectorPrompts.Author(request, turnedDown, suggestions, _variant);
        return author.GenerateJsonAsync(system, user, schema, cancellationToken);
    }

    /// <summary>For an extinct animal, a few well-known ones not yet in the world or already tried; the small model
    /// otherwise tends to offer a living animal or a dinosaur that is already there.</summary>
    private List<string>? Suggestions(DirectorRequest request, List<DirectorAttempt> attempts)
    {
        if (request.Category != RealCategory.ExtinctAnimal || request.GrowInto is not null || request.MustBe is not null) return null;
        var free = RealThingPick.WellKnownExtinct
            .Where(n => !request.Existing.Any(e => RealThingRules.SameThing(e, n)) && !attempts.Any(a => RealThingRules.SameThing(a.Subject, n)))
            .ToList();
        // By the sea, the ones that lived in or by it come first, so a last resort still fits where the scene is.
        var bySea = request.Landscape == Landscape.Beach;
        return [.. free.OrderBy(n => bySea && RealThingPick.WellKnownExtinctOfTheSea.Contains(n) ? 0 : 1).ThenBy(_ => _random.Next()).Take(5)];
    }
}
