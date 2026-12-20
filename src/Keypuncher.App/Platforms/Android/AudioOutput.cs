using Android.Content;
using Android.Media;
using Keypuncher.Audio;
using Keypuncher.Core;

namespace Keypuncher.App.Phone;

/// <summary>
/// Plays the <see cref="Mixer"/> through an Android AudioTrack at 48 kHz stereo, on a thread of its own that mixes a
/// few milliseconds at a time and hands them to the track, which waits while its buffer is full.
/// <para>A tap's sound should come as soon after the tap as it can: the track asks for Android's low-latency path
/// (Android 8 and later) with a small buffer. Some phones of Android 8 and 9 give that path only to 16-bit sound, so
/// when float sound does not get it, 16-bit is tried before settling for the normal path.</para>
/// </summary>
public sealed class AudioOutput : IDisposable
{
    private readonly AudioTrack _track;
    private readonly bool _shorts;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public AudioOutput(Mixer mixer, int latencyMilliseconds = 20)
    {
        var (nativeRate, burstFrames) = NativeOutput();
        if (nativeRate is { } rate && rate != Mixer.SampleRate)
            Log.Info("audio", $"the phone's own sound runs at {rate} Hz, not {Mixer.SampleRate}; Android resamples, and the fast path may not be given");

        (_track, _shorts) = Open(Android.Media.Encoding.PcmFloat, latencyMilliseconds, burstFrames);
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && _track.PerformanceMode != AudioTrackPerformanceMode.LowLatency)
        {
            var (track16, _) = Open(Android.Media.Encoding.Pcm16bit, latencyMilliseconds, burstFrames);
            if (track16.PerformanceMode == AudioTrackPerformanceMode.LowLatency)
            {
                _track.Release();
                _track.Dispose();
                (_track, _shorts) = (track16, true);
            }
            else
            {
                track16.Release();
                track16.Dispose();
            }
        }
        var bufferFrames = OperatingSystem.IsAndroidVersionAtLeast(24) ? _track.BufferSizeInFrames : latencyMilliseconds * Mixer.SampleRate / 1000;
        LatencyMilliseconds = bufferFrames * 1000 / Mixer.SampleRate;
        LowLatency = OperatingSystem.IsAndroidVersionAtLeast(26) && _track.PerformanceMode == AudioTrackPerformanceMode.LowLatency;
        Log.Info("audio", $"sound: {(_shorts ? "16-bit" : "float")}, {LatencyMilliseconds} ms buffer, "
            + (LowLatency ? "on Android's low-latency path" : "on the normal path (no low-latency track)")
            + (burstFrames is { } b ? $"; the phone mixes {b} frames at a time" : ""));
        _track.Play();
        // Half the buffer at a time, so the track always has the other half to play while this one is mixed; never
        // less than one of the phone's own mixing steps.
        var chunkFrames = Math.Max(Math.Max(64, burstFrames ?? 0), bufferFrames / 2);
        var chunk = new float[chunkFrames * Mixer.Channels];
        _thread = new Thread(() => Run(mixer, chunk)) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    /// <summary>The track's buffer in milliseconds, for the grown-ups' page.</summary>
    public int LatencyMilliseconds { get; }

    /// <summary>Whether Android gave the track its low-latency path.</summary>
    public bool LowLatency { get; }

    /// <summary>The phone's own output rate and the frames it mixes at a time, as Android reports them; null where it
    /// does not say.</summary>
    private static (int? Rate, int? BurstFrames) NativeOutput()
    {
        try
        {
            if (Android.App.Application.Context.GetSystemService(Context.AudioService) is not AudioManager audio) return (null, null);
            static int? Parse(string? v) => int.TryParse(v, out var n) && n > 0 ? n : null;
            return (Parse(audio.GetProperty(AudioManager.PropertyOutputSampleRate)), Parse(audio.GetProperty(AudioManager.PropertyOutputFramesPerBuffer)));
        }
        catch (Exception e)
        {
            Log.Warn("audio", "the phone did not say how it plays sound", e);
            return (null, null);
        }
    }

    /// <summary>A stereo track at 48 kHz in <paramref name="encoding"/>, asking for the low-latency path with a buffer
    /// of about <paramref name="latencyMilliseconds"/>, two of the phone's mixing steps, or the least it takes.</summary>
    private static (AudioTrack Track, bool Shorts) Open(Android.Media.Encoding encoding, int latencyMilliseconds, int? burstFrames)
    {
        var shorts = encoding == Android.Media.Encoding.Pcm16bit;
        var frameBytes = Mixer.Channels * (shorts ? sizeof(short) : sizeof(float));
        var minBytes = AudioTrack.GetMinBufferSize(Mixer.SampleRate, ChannelOut.Stereo, encoding);
        if (minBytes <= 0) throw new InvalidOperationException($"this phone cannot play {Mixer.SampleRate} Hz stereo {encoding} sound ({minBytes})");
        var wantedBytes = Math.Max(latencyMilliseconds * Mixer.SampleRate / 1000, 2 * (burstFrames ?? 0)) * frameBytes;
        var bufferBytes = Math.Max(minBytes, wantedBytes);

        using var attributes = new AudioAttributes.Builder()
            .SetUsage(AudioUsageKind.Game)!
            .SetContentType(AudioContentType.Sonification)!
            .Build()!;
        using var format = new AudioFormat.Builder()
            .SetEncoding(encoding)!
            .SetSampleRate(Mixer.SampleRate)!
            .SetChannelMask(ChannelOut.Stereo)!
            .Build()!;
        using var builder = new AudioTrack.Builder()
            .SetAudioAttributes(attributes)!
            .SetAudioFormat(format)!
            .SetBufferSizeInBytes(bufferBytes)!
            .SetTransferMode(AudioTrackMode.Stream)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) builder.SetPerformanceMode(AudioTrackPerformanceMode.LowLatency);
        var track = builder.Build()!;
        if (track.State != AudioTrackState.Initialized)
        {
            track.Release();
            track.Dispose();
            throw new InvalidOperationException("the phone's sound did not start");
        }
        return (track, shorts);
    }

    private void Run(Mixer mixer, float[] chunk)
    {
        var shorts = _shorts ? new short[chunk.Length] : null;
        while (!_stopping)
        {
            try { mixer.Read(chunk); }
            catch (Exception e)
            {
                // A fault in the mixer is heard as a moment's silence rather than ending the sound for the rest of the run.
                Log.Error("audio", "mixing sound failed; this moment is silent", e);
                Array.Clear(chunk);
            }
            try
            {
                if (shorts is null) _track.Write(chunk, 0, chunk.Length, WriteMode.Blocking);
                else
                {
                    for (var i = 0; i < chunk.Length; i++) shorts[i] = (short)(Math.Clamp(chunk[i], -1f, 1f) * short.MaxValue);
                    _track.Write(shorts, 0, shorts.Length, WriteMode.Blocking);
                }
            }
            catch (Exception e) when (_stopping || e is Java.Lang.IllegalStateException)
            {
                if (!_stopping) Log.Error("audio", "the phone's sound stopped", e);
                return;
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        try { _track.Pause(); _track.Flush(); } catch (Java.Lang.IllegalStateException) { }
        _thread.Join(500);
        _track.Release();
        _track.Dispose();
    }
}
