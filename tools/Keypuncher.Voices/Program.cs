// The Piper voices that say the numbers and words nobody recorded, outside play. Piper runs on the processor, so
// none of this needs Ollama or the graphics card, and it can run while the toy does.
//
//   dotnet run --project tools/Keypuncher.Voices -- status                 each language's voice, and how many of its
//                                                                          unrecorded words and numbers have a sound
//   dotnet run --project tools/Keypuncher.Voices -- setup                  download the Piper program and the voices
//                                                                          (about 220 MB), once
//   dotnet run --project tools/Keypuncher.Voices -- fill                   make a sound for every number and word that
//                                                                          has no recording and no made sound yet
//   dotnet run --project tools/Keypuncher.Voices -- say <is|en|bg> "<text>" [--voice NAME] [--out FILE]
//                                                                          say anything into a WAV file, to hear a voice
//                                                                          before choosing it (the voice is downloaded
//                                                                          if it is not here): is_IS-salka-medium,
//                                                                          is_IS-ugla-medium, is_IS-steinn-medium,
//                                                                          is_IS-bui-medium, bg_BG-dimitar-medium, any
//                                                                          en_US or en_GB voice of the piper-voices list
//
// Every verb takes --data DIR for the toy's data folder (default KEYPUNCHER_DATA or %LOCALAPPDATA%\Keypuncher).
// The program and voices go to <data>\voices, the made sounds to <data>\spoken\<language>\<voice>\<word>.wav.
// Recordings are in <data>\recordings and are never written here: a word with a recording is skipped.
// A language's voice is the one under "Voices" in settings.json ("Voices": { "is": "is_IS-ugla-medium" }), or the
// toy's own choice. Sounds made with another voice stay on disk; delete that voice's folder under spoken to clear them.

using Keypuncher.Core;
using Keypuncher.Language;
using Keypuncher.Pictures;
using Keypuncher.Storage;
using Keypuncher.Toy;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var verb = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "status";
string? Option(string name)
{
    var i = Array.IndexOf(args, "--" + name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

var data = Option("data") ?? Environment.GetEnvironmentVariable("KEYPUNCHER_DATA");
if (string.IsNullOrEmpty(data))
    data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Keypuncher");

var settings = new SettingsStore(Path.Combine(data, "settings.json")).Load();
var store = new PiperStore(data);
PiperVoiceModel? VoiceFor(string tag) => PiperVoiceModel.For(tag, settings.Voices);
var voice = new PiperVoice(store, Path.Combine(data, "spoken"), VoiceFor);
var clips = new ClipStore(Path.Combine(data, "recordings"));
using var words = new WordBook(new PictureFolder(Path.Combine(data, "pictures")).Cards);
var progress = new Progress<PiperProgress>(p =>
    Console.Write($"\r{p.File}: {p.Done / 1_000_000}{(p.Total is { } t ? $" of {t / 1_000_000}" : "")} MB   "));

List<(ClipId Id, string Text)> Unrecorded(string tag) =>
    [.. ClipCatalog.Spoken(tag, words.In(tag)).Where(s => !clips.Exists(s.Id))];

try
{
    switch (verb)
    {
        case "status":
            Status();
            return 0;
        case "setup":
            await store.DownloadMissingAsync(KeyMeanings.Languages.Select(VoiceFor).OfType<PiperVoiceModel>(), progress);
            Console.WriteLine();
            Status();
            return 0;
        case "fill":
            return await FillAsync();
        case "say":
            return await SayAsync(args.Skip(1).TakeWhile(a => !a.StartsWith("--")).ToArray());
        default:
            Console.Error.WriteLine($"Unknown verb '{verb}': status, setup, fill or say.");
            return 2;
    }
}
catch (Exception e) when (e is HttpRequestException or InvalidOperationException or InvalidDataException or IOException or PlatformNotSupportedException)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine(e.Message);
    return 1;
}

void Status()
{
    Console.WriteLine($"Data folder {data}");
    Console.WriteLine($"Piper program: {(store.HasProgram ? store.Program : "not downloaded (run setup)")}");
    foreach (var tag in KeyMeanings.Languages)
    {
        var all = ClipCatalog.Spoken(tag, words.In(tag)).ToList();
        var unrecorded = Unrecorded(tag);
        var line = $"{tag}: {all.Count} words and numbers, {all.Count - unrecorded.Count} recorded";
        if (VoiceFor(tag) is not { } v) Console.WriteLine($"{line}; no Piper voice");
        else Console.WriteLine($"{line}; voice {v.Name} {(store.Has(v) ? "here" : "not downloaded")}, {unrecorded.Count(u => voice.Has(tag, u.Text))} of {unrecorded.Count} unrecorded have a made sound");
    }
}

async Task<int> FillAsync()
{
    var made = 0;
    var failed = false;
    foreach (var tag in KeyMeanings.Languages)
    {
        if (VoiceFor(tag) is not { } v || !store.Ready(v))
        {
            Console.WriteLine($"{tag}: no Piper voice here (run setup); skipped");
            continue;
        }
        var unrecorded = Unrecorded(tag);
        var said = new Progress<string>(text => Console.WriteLine($"  {tag}  {text}"));
        int now;
        try { now = await voice.FillAsync(tag, unrecorded.Select(u => u.Text), said); }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            // One language's voice failing does not stop the others.
            Console.WriteLine($"{tag}: {v.Name} could not speak: {e.Message}");
            failed = true;
            continue;
        }
        made += now;
        Console.WriteLine($"{tag}: {now} made with {v.Name}; {unrecorded.Count(u => voice.Has(tag, u.Text))} of {unrecorded.Count} unrecorded words and numbers now have a sound");
    }
    Console.WriteLine($"{made} sounds made, in {voice.Folder}");
    return failed ? 1 : 0;
}

async Task<int> SayAsync(string[] rest)
{
    if (rest.Length < 2 || !KeyMeanings.Languages.Contains(rest[0]))
    {
        Console.Error.WriteLine("say <is|en|bg> \"<text>\" [--voice NAME] [--out FILE]");
        return 2;
    }
    var text = string.Join(' ', rest.Skip(1));
    var v = Option("voice") is { } name
        ? PiperVoiceModel.TryParse(name) ?? throw new InvalidOperationException($"'{name}' is not a voice name such as is_IS-ugla-medium.")
        : VoiceFor(rest[0]) ?? throw new InvalidOperationException($"No voice for {rest[0]}.");
    await store.DownloadMissingAsync([v], progress);
    var file = Path.GetFullPath(Option("out") ?? $"{v.Name}-{PiperVoice.FileNameFor(text)}.wav");
    // Piper is given a plain name and the file is renamed after, as for the toy's own sounds.
    var plain = Path.Combine(Path.GetDirectoryName(file)!, $"saying-{Guid.NewGuid():N}.tmp");
    try
    {
        await store.SayAsync(v, [(text, plain)], PiperVoice.Slower, CancellationToken.None);
        if (!File.Exists(plain)) throw new InvalidOperationException("Piper wrote no sound.");
        File.Move(plain, file, overwrite: true);
    }
    finally { File.Delete(plain); }
    Console.WriteLine(file);
    return 0;
}
