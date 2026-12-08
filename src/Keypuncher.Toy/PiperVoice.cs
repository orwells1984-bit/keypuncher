using Keypuncher.Audio;
using Keypuncher.Core;
using Keypuncher.Inference;

namespace Keypuncher.Toy;

/// <summary>
/// The voice between the grown-ups' recordings and the Windows voices: Piper says a word or a number once, and the
/// sound is kept as a WAV file under <c>&lt;data folder&gt;/spoken/{language}/{voice}/{text}.wav</c>, so it is made
/// only the first time. The files are named by what is said, not by the thing, so a word a grown-up changes gets a
/// new file; and they live apart from <c>recordings</c>, so a made sound can never take the place of a recorded one.
/// Letter sounds are never asked of it: a voice says a letter's name, not its sound.
/// </summary>
public sealed class PiperVoice : ISpeech
{
    /// <summary>A little slower than Piper's own pace: single words for a small child.</summary>
    public const double Slower = 1.15;
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    private readonly Func<string, PiperVoiceModel?> _voiceFor;
    private readonly Func<PiperVoiceModel, bool> _ready;
    private readonly Func<PiperVoiceModel, IReadOnlyList<(string Text, string File)>, CancellationToken, Task> _say;
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <param name="folder">Where the made sounds are kept.</param>
    /// <param name="voiceFor">The voice for a language tag as the settings are now; null for none.</param>
    public PiperVoice(PiperStore store, string folder, Func<string, PiperVoiceModel?> voiceFor)
        : this(folder, voiceFor, store.Ready, (voice, lines, ct) => store.SayAsync(voice, lines, Slower, ct))
    {
    }

    /// <summary>For tests: any stand-in for the program.</summary>
    public PiperVoice(string folder, Func<string, PiperVoiceModel?> voiceFor, Func<PiperVoiceModel, bool> ready,
        Func<PiperVoiceModel, IReadOnlyList<(string Text, string File)>, CancellationToken, Task> say)
    {
        Folder = folder;
        (_voiceFor, _ready, _say) = (voiceFor, ready, say);
    }

    public string Folder { get; }

    /// <summary>The file that holds a text said by a voice.</summary>
    public string PathFor(string languageTag, PiperVoiceModel voice, string text) =>
        Path.Combine(Folder, languageTag, voice.Name, FileNameFor(text) + ".wav");

    /// <summary>Whether a sound for the text was already made with the language's voice.</summary>
    public bool Has(string languageTag, string text) =>
        _voiceFor(languageTag) is { } voice && File.Exists(PathFor(languageTag, voice, text));

    /// <summary>A text as a file name: lower case, with what a file name cannot hold replaced, and never a name
    /// Windows keeps for a device.</summary>
    public static string FileNameFor(string text)
    {
        var name = string.Concat(text.Trim().ToLowerInvariant().Select(c =>
            c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' || char.IsControl(c) ? '_' : c)).TrimEnd('.', ' ');
        if (name.Length > 80) name = name[..80].TrimEnd('.', ' ');
        return name.Length == 0 || DeviceNames.Contains(name.Split('.')[0]) ? name + "_" : name;
    }

    /// <summary>The kept sound for the text, made now if there is none yet; null when the language has no voice on
    /// this computer or the text has nothing to say.</summary>
    public async Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text) || _voiceFor(languageTag) is not { } voice) return null;
        var path = PathFor(languageTag, voice, text);
        if (!File.Exists(path))
        {
            if (!_ready(voice)) return null;
            await MakeAsync(languageTag, voice, [text], null, cancellationToken);
            if (!File.Exists(path)) return null;
        }
        return await File.ReadAllBytesAsync(path, cancellationToken);
    }

    /// <summary>Makes a sound for every text that has none yet, in one run of the program. Returns how many were
    /// made; 0 when the language has no voice here.</summary>
    public async Task<int> FillAsync(string languageTag, IEnumerable<string> texts, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (_voiceFor(languageTag) is not { } voice || !_ready(voice)) return 0;
        return await MakeAsync(languageTag, voice, [.. texts.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct()], progress, ct);
    }

    private async Task<int> MakeAsync(string languageTag, PiperVoiceModel voice, IReadOnlyList<string> texts, IProgress<string>? progress, CancellationToken ct)
    {
        // One run at a time: two would only fight over the processor, and might make the same file twice.
        await _one.WaitAsync(ct);
        var folder = Path.Combine(Folder, languageTag, voice.Name);
        var raw = new List<(string Text, string File)>();
        try
        {
            var missing = texts.Where(t => !File.Exists(PathFor(languageTag, voice, t))).ToList();
            if (missing.Count == 0) return 0;
            Directory.CreateDirectory(folder);
            // Piper writes to plain names; the word itself becomes the file's name here, where its letters are safe.
            var run = Guid.NewGuid().ToString("N")[..8];
            raw = [.. missing.Select((t, i) => (Sentence(t), Path.Combine(folder, $"making-{run}-{i}.tmp")))];
            await _say(voice, raw, ct);

            var made = 0;
            for (var i = 0; i < missing.Count; i++)
            {
                if (Finish(raw[i].File, PathFor(languageTag, voice, missing[i]))) { made++; progress?.Report(missing[i]); }
                else Log.Warn("speech", $"Piper's {voice.Name} gave no sound for \"{missing[i]}\"; it stays silent");
            }
            return made;
        }
        finally
        {
            foreach (var (_, file) in raw) Log.Safely("speech", "clearing a half-made sound", () => File.Delete(file));
            _one.Release();
        }
    }

    /// <summary>A lone word is said as a sentence of its own, so the voice lets it fall at the end and does not
    /// trail off as if more were coming.</summary>
    private static string Sentence(string text)
    {
        var t = text.Trim();
        return t[^1] is '.' or '!' or '?' ? t : t + ".";
    }

    /// <summary>Trims the silence around what Piper said, brings it to the level of a recording and puts it in its
    /// place through a temporary file. False when there is nothing to hear.</summary>
    private static bool Finish(string raw, string path)
    {
        if (!File.Exists(raw)) return false;
        float[] clip;
        int rate;
        try
        {
            using var s = File.OpenRead(raw);
            (var mono, rate) = WavFile.Read(s);
            clip = ClipProcessing.TrimAndNormalize(mono, rate);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            return false;
        }
        if (clip.Length < rate / 20) return false;
        var temp = path + ".part";
        using (var s = File.Create(temp)) WavFile.Write(s, clip, rate);
        File.Move(temp, path, overwrite: true);
        return true;
    }
}

/// <summary>Several voices in order of preference: the first that can say the text does. One that fails is passed
/// over, as if it had no voice for the language.</summary>
public sealed class VoiceChain(params ISpeech[] voices) : ISpeech
{
    public async Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default)
    {
        foreach (var voice in voices)
        {
            try
            {
                if (await voice.SpeakAsync(languageTag, text, cancellationToken) is { } wav) return wav;
            }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
            {
                Log.Warn("speech", $"{voice.GetType().Name} could not say \"{text}\" in {languageTag}; trying the next voice", e);
            }
        }
        return null;
    }
}
