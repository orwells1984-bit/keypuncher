using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Keypuncher.Core;

namespace Keypuncher.Toy;

/// <summary>One Piper voice, by its name in the piper-voices collection, such as <c>is_IS-salka-medium</c>.</summary>
/// <param name="Name">Locale, speaker and quality joined by dashes; the model file is this name with <c>.onnx</c>.</param>
public sealed record PiperVoiceModel(string Name)
{
    /// <summary>The voices the toy uses when the grown-ups chose none: Icelandic has four (salka, ugla, steinn, bui),
    /// Bulgarian only dimitar.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        ["is"] = "is_IS-salka-medium",
        ["en"] = "en_US-lessac-medium",
        ["bg"] = "bg_BG-dimitar-medium",
    };

    /// <summary>The voice for a language: the grown-ups' choice in the settings, or the toy's own; null for a
    /// language with neither.</summary>
    public static PiperVoiceModel? For(string languageTag, IReadOnlyDictionary<string, string>? chosen) =>
        chosen is not null && chosen.TryGetValue(languageTag, out var name) && TryParse(name) is { } voice ? voice
        : Defaults.TryGetValue(languageTag, out var own) ? new PiperVoiceModel(own) : null;

    /// <summary>A voice by name, or null when the name is not locale-speaker-quality made of plain letters: the name
    /// becomes a file name and part of a web address, so nothing else is let through.</summary>
    public static PiperVoiceModel? TryParse(string? name)
    {
        var parts = name?.Trim().Split('-') ?? [];
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))) return null;
        var locale = parts[0].Split('_');
        return locale.Length == 2 && locale.All(l => l.Length is >= 2 and <= 3) ? new PiperVoiceModel(name!.Trim()) : null;
    }

    private string[] Parts => Name.Split('-');
    public string Locale => Parts[0];
    public string Speaker => Parts[1];
    public string Quality => Parts[2];
    public string ModelFile => Name + ".onnx";
    public string ConfigFile => Name + ".onnx.json";

    /// <summary>Where the collection keeps a file of this voice.</summary>
    public string UrlOf(string file) =>
        $"https://huggingface.co/rhasspy/piper-voices/resolve/main/{Locale.Split('_')[0]}/{Locale}/{Speaker}/{Quality}/{file}";
}

/// <summary>What a voice download is doing, for a line of progress.</summary>
public sealed record PiperProgress(string File, long Done, long? Total);

/// <summary>
/// The Piper program and its voices under <c>&lt;data folder&gt;/voices</c>: <c>piper/piper.exe</c> and one
/// <c>.onnx</c> with its <c>.onnx.json</c> per voice. Piper is a small speech program that runs on the processor,
/// not the graphics card. The toy never downloads any of it by itself: the grown-ups' page button and the console
/// tool do, to a <c>.part</c> file that is renamed into place once it has arrived whole.
/// </summary>
public sealed class PiperStore
{
    public const string FolderName = "voices";
    /// <summary>The last stand-alone Piper program for Windows (MIT; it carries eSpeak NG, GPL 3, for its sounds).</summary>
    public const string WindowsProgramUrl = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";
    /// <summary>A voice model smaller than this is an error page, not a model.</summary>
    private const long SmallestModel = 5_000_000;

    private readonly HttpClient _http;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _checked = new();

    public PiperStore(string dataFolder, HttpClient? http = null)
    {
        Folder = Path.Combine(dataFolder, FolderName);
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public string Folder { get; }

    /// <summary>The Piper program, whether it is there or not.</summary>
    public string Program => Path.Combine(Folder, "piper", OperatingSystem.IsWindows() ? "piper.exe" : "piper");

    public bool HasProgram => File.Exists(Program);

    public string ModelPath(PiperVoiceModel voice) => Path.Combine(Folder, voice.ModelFile);

    /// <summary>Whether the voice's model and its description are both on disk.</summary>
    public bool Has(PiperVoiceModel voice) =>
        File.Exists(ModelPath(voice)) && File.Exists(Path.Combine(Folder, voice.ConfigFile));

    /// <summary>Whether the voice can speak now: the program and the voice are both here.</summary>
    public bool Ready(PiperVoiceModel voice) => HasProgram && Has(voice);

    /// <summary>Downloads the program (Windows only; elsewhere it is put there by hand) and every voice that is
    /// missing, one after the other. A voice that cannot be had throws once the others are in.</summary>
    public async Task DownloadMissingAsync(IEnumerable<PiperVoiceModel> voices, IProgress<PiperProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Folder);
        if (!HasProgram)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException($"Put the Piper program for this computer at {Program}; only the Windows one is downloaded.");
            var zip = Path.Combine(Folder, "piper.zip");
            await DownloadAsync(WindowsProgramUrl, zip, 1_000_000, progress, ct);
            try
            {
                // The archive holds one folder, piper, with the program, its libraries and eSpeak's data.
                ZipFile.ExtractToDirectory(zip, Folder, overwriteFiles: true);
            }
            finally { File.Delete(zip); }
            if (!HasProgram) throw new InvalidDataException($"The Piper download did not hold {Program}.");
        }

        Exception? failed = null;
        foreach (var voice in voices.Distinct().Where(v => !Has(v)))
        {
            try
            {
                var config = Path.Combine(Folder, voice.ConfigFile);
                await DownloadAsync(voice.UrlOf(voice.ConfigFile), config, 100, progress, ct);
                try { using var _ = JsonDocument.Parse(await File.ReadAllTextAsync(config, ct)); }
                catch (JsonException e)
                {
                    File.Delete(config);
                    throw new InvalidDataException($"What arrived for {voice.ConfigFile} is not a voice description.", e);
                }
                await DownloadAsync(voice.UrlOf(voice.ModelFile), ModelPath(voice), SmallestModel, progress, ct);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException or IOException)
            {
                Log.Warn("speech", $"the voice {voice.Name} could not be downloaded", e);
                failed ??= new InvalidOperationException($"The voice {voice.Name} could not be downloaded: {e.Message}", e);
            }
        }
        if (failed is not null) throw failed;
    }

    private async Task DownloadAsync(string url, string path, long smallest, IProgress<PiperProgress>? progress, CancellationToken ct)
    {
        var part = path + ".part";
        var name = Path.GetFileName(path);
        try
        {
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var from = await response.Content.ReadAsStreamAsync(ct);
                await using var to = File.Create(part);
                var buffer = new byte[1 << 16];
                long done = 0, told = 0;
                int read;
                while ((read = await from.ReadAsync(buffer, ct)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (done - told < 1_000_000) continue;
                    told = done;
                    progress?.Report(new PiperProgress(name, done, total));
                }
                if (total is { } expected && done != expected) throw new InvalidDataException($"{name} stopped at {done} of {expected} bytes.");
                if (done < smallest) throw new InvalidDataException($"{name} is only {done} bytes; that is not the file.");
            }
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
        }
    }

    /// <summary>The voices retrained in late 2026 list a few sounds written with two letters (the English diphthongs
    /// "aɪ", "oʊ" and the like) in their description, and the stand-alone Piper program refuses a description with
    /// any such entry, though it never asks for one: it looks sounds up one letter at a time. Those entries are
    /// taken out of the file, once; everything else is left as it came.</summary>
    public static bool MakeReadable(string configFile)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(configFile)) is not JsonObject config || config["phoneme_id_map"] is not JsonObject map) return false;
            var twoLetter = map.Select(kv => kv.Key).Where(k => k.EnumerateRunes().Count() != 1).ToList();
            if (twoLetter.Count == 0) return false;
            foreach (var key in twoLetter) map.Remove(key);
            var temp = configFile + ".part";
            File.WriteAllText(temp, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            File.Move(temp, configFile, overwrite: true);
            Log.Info("speech", $"{Path.GetFileName(configFile)}: took out {twoLetter.Count} sounds written with more than one letter ({string.Join(" ", twoLetter)}), which this Piper program cannot read");
            return true;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("speech", $"could not check {configFile}; the voice is tried as it is", e);
            return false;
        }
    }

    /// <summary>Has Piper say each text with one voice into its file, in one run of the program so the voice is
    /// loaded once. The texts go in as JSON with every letter outside ASCII escaped, so no code page can spoil an
    /// Icelandic or Bulgarian word on the way in; the files should have plain names for the same reason.</summary>
    /// <param name="slower">Piper's length scale: above 1 speaks slower.</param>
    public async Task SayAsync(PiperVoiceModel voice, IReadOnlyList<(string Text, string File)> lines, double slower, CancellationToken ct)
    {
        if (lines.Count == 0) return;
        if (_checked.TryAdd(voice.Name, 0)) MakeReadable(Path.Combine(Folder, voice.ConfigFile));
        var start = new ProcessStartInfo(Program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(Program)!,
        };
        foreach (var a in new[] { "--model", ModelPath(voice), "--json-input", "--length_scale", slower.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), "--quiet" })
            start.ArgumentList.Add(a);

        using var piper = Process.Start(start) ?? throw new InvalidOperationException("Piper did not start.");
        try
        {
            // Read as they come, so a full pipe never stops the program.
            var output = piper.StandardOutput.ReadToEndAsync(ct);
            var errors = piper.StandardError.ReadToEndAsync(ct);
            try
            {
                foreach (var (text, file) in lines)
                    await piper.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { text, output_file = file }).AsMemory(), ct);
                piper.StandardInput.Close();
            }
            catch (IOException)
            {
                // Piper ended before it had read everything; why is in what it wrote, reported below.
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(60 + (5 * lines.Count)));
            await piper.WaitForExitAsync(limit.Token);
            await output;
            if (piper.ExitCode != 0)
                throw new InvalidOperationException($"Piper ended with code {piper.ExitCode}: {Log.Short(await errors)}");
        }
        finally
        {
            if (!piper.HasExited) Log.Safely("speech", "stopping Piper", () => piper.Kill(entireProcessTree: true));
        }
    }
}
