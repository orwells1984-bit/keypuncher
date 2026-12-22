using System.Collections.Concurrent;

namespace Keypuncher.Audio;

/// <summary>Real calls for particular animals, one file per thing in the <c>calls</c> folder: <c>&lt;slug&gt;.wav</c>,
/// such as <c>puffin.wav</c> or <c>red-fox.wav</c>. An animal with a file of its own makes that noise instead of the one
/// its drawing borrows from <see cref="AnimalCalls"/>, so a fox no longer says woof and a zebra no longer whinnies.</summary>
/// <remarks>
/// <para>The files are made ahead of time (by ElevenLabs sound effects, loudness evened out) and copied in like the
/// pictures; the toy never fetches them. Any mono or stereo PCM WAV at any rate will do: it is mixed down, resampled to
/// <see cref="Mixer.SampleRate"/>, cut to <see cref="MaxSeconds"/>, and finished the way the made-up calls are, so a
/// real call is no louder than a moo, and the gentle version for babies is softer and darker.</para>
/// <para>Each file is read once, on first use, and kept; a missing or broken file counts as none. Any thread may call
/// any method.</para>
/// </remarks>
public sealed class ThingCalls(string folder)
{
    /// <summary>Longer calls are cut here, with a fade, so one noise never holds the stage.</summary>
    public const double MaxSeconds = 6;

    private readonly ConcurrentDictionary<(string, bool), float[]?> _cache = new();

    public string Folder { get; } = folder;

    public string PathFor(string slug) => Path.Combine(Folder, slug + ".wav");

    /// <summary>Whether the thing has a call of its own.</summary>
    public bool Has(string slug) => slug.Length > 0 && For(slug, gentle: false) is not null;

    /// <summary>The thing's own call, ready for <see cref="Mixer.Call"/>, or null when it has none.</summary>
    /// <param name="gentle">The baby version: quieter, slower to start, darker.</param>
    public float[]? For(string slug, bool gentle) =>
        slug.Length == 0 ? null : _cache.GetOrAdd((slug, gentle), k => Load(k.Item1, k.Item2));

    private float[]? Load(string slug, bool gentle)
    {
        try
        {
            var path = PathFor(slug);
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var (mono, rate) = WavFile.Read(stream);
            var samples = ClipProcessing.Resample(mono, rate, Mixer.SampleRate);
            var max = (int)(MaxSeconds * Mixer.SampleRate);
            if (samples.Length > max) samples = samples[..max];
            else samples = (float[])samples.Clone();
            if (samples.Length == 0) return null;
            AnimalCalls.Finish(samples, gentle);
            return samples;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException
                                      or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
