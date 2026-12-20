using Android.Media;
using Keypuncher.Audio;
using Keypuncher.Core;

namespace Keypuncher.App.Phone;

/// <summary>Plays the <see cref="Mixer"/> through an Android AudioTrack at 48 kHz stereo float, on a thread of its
/// own that mixes a few milliseconds at a time and hands them to the track, which waits while its buffer is full.</summary>
public sealed class AudioOutput : IDisposable
{
    private readonly AudioTrack _track;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public AudioOutput(Mixer mixer, int latencyMilliseconds = 40)
    {
        var minBytes = AudioTrack.GetMinBufferSize(Mixer.SampleRate, ChannelOut.Stereo, Android.Media.Encoding.PcmFloat);
        if (minBytes <= 0) throw new InvalidOperationException($"this phone cannot play {Mixer.SampleRate} Hz stereo float sound ({minBytes})");
        var wantedBytes = Mixer.SampleRate * Mixer.Channels * sizeof(float) * latencyMilliseconds / 1000;
        var bufferBytes = Math.Max(minBytes, wantedBytes);
#pragma warning disable CA1422 // this constructor is the one Android 6 has; its replacement, the builder, came in Android 6 too but is clumsier
        _track = new AudioTrack(Android.Media.Stream.Music, Mixer.SampleRate, ChannelOut.Stereo, Android.Media.Encoding.PcmFloat, bufferBytes, AudioTrackMode.Stream);
#pragma warning restore CA1422
        if (_track.State != AudioTrackState.Initialized) throw new InvalidOperationException("the phone's sound did not start");
        LatencyMilliseconds = bufferBytes * 1000 / (Mixer.SampleRate * Mixer.Channels * sizeof(float));
        _track.Play();
        // Half the buffer at a time, so the track always has the other half to play while this one is mixed.
        var chunk = new float[Math.Max(256, bufferBytes / sizeof(float) / 2 / Mixer.Channels * Mixer.Channels)];
        _thread = new Thread(() => Run(mixer, chunk)) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    /// <summary>The track's buffer in milliseconds, for the grown-ups' page.</summary>
    public int LatencyMilliseconds { get; }

    private void Run(Mixer mixer, float[] chunk)
    {
        while (!_stopping)
        {
            try { mixer.Read(chunk); }
            catch (Exception e)
            {
                // A fault in the mixer is heard as a moment's silence rather than ending the sound for the rest of the run.
                Log.Error("audio", "mixing sound failed; this moment is silent", e);
                Array.Clear(chunk);
            }
            try { _track.Write(chunk, 0, chunk.Length, WriteMode.Blocking); }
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
