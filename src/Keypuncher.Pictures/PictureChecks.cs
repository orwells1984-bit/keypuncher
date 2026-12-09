using Keypuncher.Core;
using Keypuncher.Director;

namespace Keypuncher.Pictures;

/// <summary>
/// Shows pictures in play to the vision model and acts on what it says. A picture it passes stays. A picture it
/// fails (a school of fish for "fish", a mare and foal for "horse", the plaid cloth from a photo of coconut sellers
/// for "coconut") is taken out of play at once, so the toy draws its own shape again, and the thing goes back on
/// the wanted list with that photo turned down, so the next fetch brings another photo. A grown-up can put a
/// wrongly failed picture back from the grown-ups' page; that also stops the search for another. A picture a
/// grown-up chose for one of the thing's rungs is never taken out: its verdict is recorded and shown, no more.
/// </summary>
/// <remarks>Until November 2026 a failed check only flagged. On the family desktop gemma3 flagged about 30 of 158
/// pictures, two of them wrongly, and the toy went on showing the 28 bad ones. A wrong flag costs one good photo,
/// which the next fetch usually replaces with another good one; a missed flag shows a baby a heap of animals as one
/// thing. Ollama holds one model on the card, so this never runs while the director is choosing: the console tool
/// runs it at night, and the toy after its goodnight.</remarks>
public sealed class PictureChecks(PictureFolder folder, IVisionChecker checker, Func<DateTime>? clock = null, Action<string>? note = null)
{
    /// <summary>The wanted reason for a thing whose picture the checker turned down.</summary>
    public const string FailedCheck = "failed check";
    /// <summary>The wanted reason for an extinct animal whose photos were turned down as fossils, skeletons or bones
    /// more than once: no more photos are fetched for it, and the image model draws it. On 2026-12-09 the ammonite
    /// was on its twelfth photo, each a fossil, two of them fetched and turned down in that one sleep.</summary>
    public const string OnlyRemains = "only remains found";
    /// <summary>The "model" recorded on a check the cut-out floor made without asking the checker.</summary>
    public const string CutOutRule = "cut-out rule";
    /// <summary>The "model" recorded on a check failed because another thing in play has the same photo.</summary>
    public const string SharedPhotoRule = "same-photo rule";
    /// <summary>The "model" recorded on a check failed by the photo's file name alone (see <see cref="PhotoRules.NameFault"/>).</summary>
    public const string FileNameRule = "file-name rule";

    /// <summary>The rules checks are made under now. Raised when the questions or the reading of the answers change
    /// enough that old verdicts should not stand: 1 (November 2026) stopped telling the model the picture "should show
    /// exactly one" and failed "model" and cloth descriptions; before it, a school of fish and a flock of sheep had passed.
    /// 2 (later that month) fails a counted heap ("50-60 mangoes", "approximately 20 tulips") and things in bowls.
    /// 3 (2026-11-20) fails a single bone, a labelled anatomy picture and a second animal "alongside", which had passed
    /// (a parasaurolophus crest bone, the points of a horse), and no longer fails "close-up" unless it is of a part.
    /// 4 (2026-11-22) fails a second animal "next to a" or "perched on" the first (a thylacine on a dingo), hand-made
    /// pictures of living things (illustration, painting, engraving), a plant "in various stages", and a photo another
    /// thing in play already has (the coconut and the coconut palm shared one).
    /// 5 (2026-11-23) changes how extinct animals alone are read: a page of an old book fails (a leaf of a 16th-century
    /// fish book had passed as Steller's sea cow), so only their verdicts go stale (<see cref="LivingRules"/>).
    /// 6 (2026-11-30) fails a second animal joined to the first whatever the model counted ("a thylacine ... with a
    /// dingo ... stacked on top of each other", counted one, was a photo of two thylacines), so the verdicts on animals,
    /// living and extinct, go stale; plants, vehicles and objects keep theirs.
    /// 7 (2026-12-06) fails a picture "of a megalodon shark's mouth": a part named after its owner (a cast of the jaws
    /// had passed as the shark); again only animals go stale.
    /// Not raised on 2026-12-09, when a sign, plaque or name plate began to fail (a museum's label had passed as the
    /// megalodon) and a thing named as a part whose description never names the part: those read the words the model
    /// already wrote, so <see cref="SweepDescriptions"/> applies them at the next start without asking it again.</summary>
    public const int Rules = 7;

    /// <summary>The oldest rules under which a verdict on a plant, a vehicle or an object still stands.</summary>
    public const int LivingRules = 4;

    public string Model => checker.Model;

    /// <summary>The pictures the checker has not seen yet, or saw under older rules: first those held out of play
    /// until it has (<see cref="PictureSidecar.AwaitsCheck"/>), then what a play has just fetched, then what the old
    /// rules let through; newest first within each.</summary>
    public IReadOnlyList<PictureSidecar> Unchecked() =>
        [.. folder.All().Where(p => Stale(p.Check, p.Category) && (folder.HasPicture(p.Slug) || (p.AwaitsCheck && folder.IsHidden(p.Slug))))
            .OrderBy(p => p.AwaitsCheck ? 0 : p.Check is null ? 1 : 2)];

    /// <summary>Whether a verdict is missing or was made under rules too old for this kind of thing.</summary>
    public static bool Stale(VisionCheck? check, RealCategory category) =>
        check is null || check.Rules < (category is RealCategory.ExtinctAnimal or RealCategory.Animal ? Rules : LivingRules);

    /// <summary>
    /// Takes out of play every fetched photo whose file name would be turned down today, without asking any model:
    /// the fetch vets a name once, with the rules of its day, and the checker never sees the name. The second
    /// manuscript page shown as Steller's sea cow ("... KB 78 E 54 - folio 395v.jpg") was fetched four hours before
    /// the rule against folios, and the full re-check that night asked only the vision model, which passed it. Run
    /// when the toy starts, so the rules of the day hold for every picture in play. Returns the names taken out.
    /// </summary>
    public IReadOnlyList<string> SweepFileNames()
    {
        var now = (clock ?? (() => DateTime.Now))();
        var taken = new List<string>();
        foreach (var sidecar in folder.All().Where(p => p.Source == PictureSource.Photo && folder.HasPicture(p.Slug)))
        {
            if (NameFault(sidecar) is not { } why) continue;
            var check = new VisionCheck(FileNameRule, false, 0, $"{sidecar.Photo!.FileTitle}: {why} [file name]", now) { Rules = Rules };
            folder.WriteSidecar(sidecar with { Check = check, AwaitsCheck = false });
            if (TakeOut(sidecar, check, now)) taken.Add(sidecar.Name);
        }
        return taken;
    }

    /// <summary>
    /// Takes out of play every picture the vision model passed whose kept description would fail as the words are
    /// read today, without asking the model again: it described the megalodon's picture as "a metal sign with the name
    /// ... printed on it" on 2026-12-08 and passed it, and no rule of that day minded a sign. Only what the words alone
    /// decide is read (the model's yes and its count are taken as they were). A picture a grown-up chose stays, as
    /// ever. Run when the toy starts, beside <see cref="SweepFileNames"/>. Returns the names taken out.
    /// </summary>
    public IReadOnlyList<string> SweepDescriptions()
    {
        var now = (clock ?? (() => DateTime.Now))();
        var taken = new List<string>();
        foreach (var sidecar in folder.All().Where(p => p.Check is { Passed: true } && folder.HasPicture(p.Slug)))
        {
            var old = sidecar.Check!;
            if (old.Model is FileNameRule or CutOutRule or SharedPhotoRule) continue;
            var (real, realCategory) = ToyNames.LookUp(sidecar.Name, folder.Cards.Get(sidecar.Slug)?.Category ?? sidecar.Category);
            if (OllamaVision.Fault(old.Saw, 1, true, true, real, realCategory) is not { } why) continue;
            var check = old with { Passed = false, Confidence = 0, Saw = $"{old.Saw} [{why}]", At = now, Rules = Rules };
            folder.WriteSidecar(sidecar with { Check = check, AwaitsCheck = false });
            if (TakeOut(sidecar, check, now)) taken.Add(sidecar.Name);
        }
        return taken;
    }

    /// <summary>Why a fetched photo's file name would be turned down today, or null.</summary>
    private string? NameFault(PictureSidecar sidecar)
    {
        if (sidecar.Source != PictureSource.Photo || sidecar.Photo?.FileTitle is not { Length: > 0 } title) return null;
        var (real, realCategory) = ToyNames.LookUp(sidecar.Name, folder.Cards.Get(sidecar.Slug)?.Category ?? sidecar.Category);
        return PhotoRules.NameFault(title, realCategory, real);
    }

    /// <summary>Shows a picture (in play or hidden) to the checker, records its verdict and, on a fail, takes it out of
    /// play and asks for another. Null when there is no such picture or the checker did not answer.</summary>
    public async Task<VisionCheck?> CheckAsync(string slug, CancellationToken ct = default)
    {
        if (folder.ReadSidecar(slug) is not { } sidecar) return null;
        var path = folder.HasPicture(slug) ? folder.PicturePath(slug) : folder.IsHidden(slug) ? folder.HiddenPath(slug) : null;
        if (path is null) return null;
        return await CheckAsync(sidecar, await File.ReadAllBytesAsync(path, ct), ct);
    }

    /// <summary>As <see cref="CheckAsync(string, CancellationToken)"/>, for a picture just written whose PNG is at hand.</summary>
    public async Task<VisionCheck?> CheckAsync(PictureSidecar sidecar, byte[] png, CancellationToken ct = default)
    {
        var (real, realCategory) = ToyNames.LookUp(sidecar.Name, folder.Cards.Get(sidecar.Slug)?.Category ?? sidecar.Category);
        var now = (clock ?? (() => DateTime.Now))();
        VisionCheck? check;
        if (NameFault(sidecar) is { } nameFault)
        {
            check = new VisionCheck(FileNameRule, false, 0, $"{sidecar.Photo!.FileTitle}: {nameFault} [file name]", now);
        }
        else if (SharedWith(sidecar) is { } owner)
        {
            // Two things cannot both be this photo; the one whose name it fits better keeps it, and this one gets another.
            check = new VisionCheck(SharedPhotoRule, false, 0, $"the same photo as {owner.Name} ({sidecar.Photo!.FileTitle}) [another thing's photo]", now);
        }
        else if (CutOutChain.ZoomedTooLittle(sidecar.CutOut))
        {
            // Cut out before the floor on closer looks: what would not be cut out today needs no model to turn it down.
            check = new VisionCheck(CutOutRule, false, 0, $"a closer look kept too little of the crop ({sidecar.CutOut}) [a part or another thing]", now);
        }
        else
        {
            try { check = await checker.CheckAsync(png, real, realCategory, ct); }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                Note($"{sidecar.Name}: the checker did not answer ({e.Message})");
                Log.Warn("pictures", $"the picture checker did not answer for {sidecar.Name}", e);
                return null;
            }
            if (check is null) { Note($"{sidecar.Name}: the checker did not answer"); return null; }
        }
        check = check with { Rules = Rules };
        var current = folder.ReadSidecar(sidecar.Slug) ?? sidecar;
        if (current.Id != sidecar.Id)
        {
            // Another picture took its place while the checker was looking (a fetch landed, a grown-up added their
            // own): the verdict is about a picture that is no longer the one in play, and must not hide the new one.
            Note($"{sidecar.Name}: picture {sidecar.Id} was replaced by picture {current.Id} while it was being checked; the verdict is dropped");
            return null;
        }
        folder.WriteSidecar(current with { Check = check, AwaitsCheck = false });
        if (check.Passed)
        {
            if (current.AwaitsCheck) folder.Release(sidecar.Slug);
            Note($"{sidecar.Name}: {check.Model} says it looks right: {check.Saw}{(current.AwaitsCheck ? "; it goes into play" : "")}");
            return check;
        }
        TakeOut(current, check, now);
        return check;
    }

    /// <summary>Acts on a failed check: the picture leaves play and another is wanted, unless a grown-up chose it.
    /// Returns whether it was taken out.</summary>
    private bool TakeOut(PictureSidecar current, VisionCheck check, DateTime now)
    {
        if (current.Source == PictureSource.Hand || current.ShownByGrownUp || folder.Cards.ChoseByHand(current.Slug, current.Id))
        {
            // A grown-up looked at this picture and chose it, or put it back; the checker's doubt is shown to them, and that is all.
            Note($"{current.Name}: {check.Model} says it looks WRONG: {check.Saw}; a grown-up chose this picture, so it stays in play");
            return false;
        }
        folder.Hide(current.Slug);
        folder.Wanted.Add(current.Name, current.Category, now);
        // An extinct animal whose pictures keep coming back as fossils has no photo of it alive to find: after the
        // second, or when even a drawing looked like one, it is left to the image model (see OnlyRemains).
        var category = folder.Cards.Get(current.Slug)?.Category ?? current.Category;
        var remains = category == RealCategory.ExtinctAnimal && OllamaVision.SaysRemains(check.Saw)
            && (current.Id >= 2 || current.Source == PictureSource.Generated);
        folder.Wanted.Bump(current.Slug, remains ? OnlyRemains : FailedCheck, now, exclude: current.Photo?.FileTitle);
        Note($"{current.Name}: {check.Model} says it looks WRONG: {check.Saw}; taken out of play, "
            + (remains ? "and no more photos are looked for: they show its remains, so it is drawn instead" : "another picture is wanted"));
        return true;
    }

    /// <summary>The other thing in play (or held for the check) whose picture comes from the same photo and has the
    /// better claim to it, or null. The better claim is the name the file title spells out more of ("Coconut 4.jpg" is
    /// the coconut's, not the coconut palm's), then the picture made first.</summary>
    public PictureSidecar? SharedWith(PictureSidecar sidecar)
    {
        if (sidecar.Photo?.FileTitle is not { Length: > 0 } title) return null;
        var rivals = folder.All().Where(p => p.Slug != sidecar.Slug
                && string.Equals(p.Photo?.FileTitle, title, StringComparison.OrdinalIgnoreCase)
                && (folder.HasPicture(p.Slug) || (p.AwaitsCheck && folder.IsHidden(p.Slug))))
            .ToList();
        if (rivals.Count == 0) return null;
        var mine = Claim(sidecar.Name, title);
        return rivals.Where(r => Claim(r.Name, title) is var theirs && (theirs > mine || (theirs == mine && r.MadeAt < sidecar.MadeAt)))
            .OrderByDescending(r => Claim(r.Name, title)).ThenBy(r => r.MadeAt).FirstOrDefault();
    }

    /// <summary>How well a file title fits a name: the share of the name's words (singular) it spells out.</summary>
    public static double Claim(string name, string fileTitle)
    {
        var words = PhotoRules.Words(fileTitle).Select(OllamaVision.Singular).ToHashSet();
        var own = PhotoRules.Words(name).Select(OllamaVision.Singular).ToList();
        if (own.Count == 0) return 0;
        var found = own.Count(words.Contains);
        return found / (double)own.Count;
    }

    private void Note(string line) => note?.Invoke(line);
}
