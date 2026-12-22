using Keypuncher.Audio;

namespace Keypuncher.Audio.Tests;

public sealed class ThingCallsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("keypuncher-calls").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_call_file_is_resampled_and_finished_like_the_made_up_calls()
    {
        Write("puffin", 22050, 2.0, 0.05f);
        var call = new ThingCalls(_dir).For("puffin", gentle: false);
        Assert.NotNull(call);
        Assert.Equal(2.0 * Mixer.SampleRate, call.Length, tolerance: Mixer.SampleRate * 0.01);
        var peak = call.Max(MathF.Abs);
        Assert.InRange(peak, 0.5f, AnimalCalls.MaxPeak);
        Assert.Equal(0f, call[0]);
    }

    [Fact]
    public void The_gentle_call_is_quieter()
    {
        Write("seal", Mixer.SampleRate, 1.0, 0.9f);
        var calls = new ThingCalls(_dir);
        Assert.True(calls.For("seal", gentle: true)!.Max(MathF.Abs) < calls.For("seal", gentle: false)!.Max(MathF.Abs));
    }

    [Fact]
    public void A_long_call_is_cut_short()
    {
        Write("whale-song", 16000, 20, 0.5f);
        Assert.Equal(ThingCalls.MaxSeconds * Mixer.SampleRate, new ThingCalls(_dir).For("whale-song", false)!.Length, tolerance: 1);
    }

    [Fact]
    public void A_missing_or_broken_file_is_no_call()
    {
        File.WriteAllText(Path.Combine(_dir, "broken.wav"), "not a wave file");
        var calls = new ThingCalls(_dir);
        Assert.False(calls.Has("nobody"));
        Assert.False(calls.Has("broken"));
        Assert.False(calls.Has(""));
        Assert.False(new ThingCalls(Path.Combine(_dir, "no-such-folder")).Has("puffin"));
    }

    private void Write(string slug, int rate, double seconds, float level)
    {
        var samples = new float[(int)(rate * seconds)];
        for (var i = 0; i < samples.Length; i++) samples[i] = level * MathF.Sin(2 * MathF.PI * 300 * i / rate);
        using var file = File.Create(Path.Combine(_dir, slug + ".wav"));
        WavFile.Write(file, samples, rate);
    }
}
