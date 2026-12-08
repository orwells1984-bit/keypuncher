using Keypuncher.Audio;
using Keypuncher.Core;
using Keypuncher.Inference;
using Keypuncher.Language;
using Keypuncher.Storage;

namespace Keypuncher.Toy.Tests;

public sealed class PiperVoiceTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("keypuncher-piper").FullName;
    private readonly List<IReadOnlyList<string>> _runs = [];
    private bool _ready = true;

    /// <summary>A voice whose "program" writes half a second of tone, padded with silence, to each file it is given.</summary>
    private PiperVoice Voice(Func<string, PiperVoiceModel?>? voiceFor = null, bool silent = false) =>
        new(Path.Combine(_dir, "spoken"), voiceFor ?? (tag => PiperVoiceModel.For(tag, null)), _ => _ready, (_, lines, _) =>
        {
            _runs.Add([.. lines.Select(l => l.Text)]);
            foreach (var (_, file) in lines)
            {
                var samples = new float[22050];
                if (!silent)
                    for (var i = 5000; i < 16000; i++) samples[i] = 0.2f * MathF.Sin(i * 0.1f);
                using var s = File.Create(file);
                WavFile.Write(s, samples, 22050);
            }
            return Task.CompletedTask;
        });

    [Fact]
    public async Task A_word_is_made_once_and_kept_under_its_own_name()
    {
        var voice = Voice();
        var first = await voice.SpeakAsync("is", "sól");
        var again = await voice.SpeakAsync("is", "sól");

        Assert.NotNull(first);
        Assert.Equal(first, again);
        Assert.Equal([["sól."]], _runs);
        var file = Path.Combine(_dir, "spoken", "is", "is_IS-salka-medium", "sól.wav");
        Assert.True(File.Exists(file));
        // Trimmed of the silence around it, and nothing half-made is left beside it.
        using var s = File.OpenRead(file);
        var (mono, rate) = WavFile.Read(s);
        Assert.InRange(mono.Length, rate / 4, (rate * 3) / 4);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public async Task Filling_makes_only_what_is_missing_in_one_run()
    {
        var voice = Voice();
        await voice.SpeakAsync("bg", "котка");
        _runs.Clear();

        Assert.Equal(2, await voice.FillAsync("bg", ["котка", "риба", "луна", "риба", " "]));
        Assert.Equal([["риба.", "луна."]], _runs);
        Assert.Equal(0, await voice.FillAsync("bg", ["котка", "риба", "луна"]));
        Assert.True(voice.Has("bg", "луна"));
        Assert.False(voice.Has("bg", "слънце"));
    }

    [Fact]
    public async Task Without_the_program_or_a_voice_nothing_is_made()
    {
        _ready = false;
        var voice = Voice();
        Assert.Null(await voice.SpeakAsync("is", "sól"));
        Assert.Equal(0, await voice.FillAsync("is", ["sól"]));
        Assert.Null(await Voice(_ => null).SpeakAsync("is", "sól"));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task A_sound_made_before_is_still_said_when_the_program_is_gone()
    {
        var voice = Voice();
        await voice.SpeakAsync("en", "cat");
        _ready = false;
        Assert.NotNull(await voice.SpeakAsync("en", "cat"));
    }

    [Fact]
    public async Task Silence_from_the_program_is_not_kept()
    {
        var voice = Voice(silent: true);
        Assert.Null(await voice.SpeakAsync("is", "sól"));
        Assert.False(voice.Has("is", "sól"));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "spoken"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Another_voice_keeps_its_sounds_apart()
    {
        var chosen = new Dictionary<string, string> { ["is"] = "is_IS-ugla-medium" };
        await Voice().SpeakAsync("is", "sól");
        await Voice(tag => PiperVoiceModel.For(tag, chosen)).SpeakAsync("is", "sól");
        Assert.True(File.Exists(Path.Combine(_dir, "spoken", "is", "is_IS-salka-medium", "sól.wav")));
        Assert.True(File.Exists(Path.Combine(_dir, "spoken", "is", "is_IS-ugla-medium", "sól.wav")));
    }

    [Theory]
    [InlineData("Sól", "sól")]
    [InlineData("котка", "котка")]
    [InlineData("nul", "nul_")]
    [InlineData("a/b:c?", "a_b_c_")]
    [InlineData("fire engine.", "fire engine")]
    public void A_text_becomes_a_safe_file_name(string text, string name) =>
        Assert.Equal(name, PiperVoice.FileNameFor(text));

    [Theory]
    [InlineData("is_IS-salka-medium", true)]
    [InlineData("en_GB-alba-medium", true)]
    [InlineData("salka", false)]
    [InlineData("is_IS-salka-medium/../..", false)]
    [InlineData("is_IS-sal ka-medium", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_plain_voice_name_is_taken(string? name, bool taken) =>
        Assert.Equal(taken, PiperVoiceModel.TryParse(name) is not null);

    [Fact]
    public void A_voice_knows_where_its_files_are()
    {
        var voice = PiperVoiceModel.For("is", null)!;
        Assert.Equal("https://huggingface.co/rhasspy/piper-voices/resolve/main/is/is_IS/salka/medium/is_IS-salka-medium.onnx", voice.UrlOf(voice.ModelFile));
        Assert.Equal("bg_BG-dimitar-medium", PiperVoiceModel.For("bg", new Dictionary<string, string> { ["bg"] = "not a voice" })!.Name);
        Assert.Null(PiperVoiceModel.For("de", null));
    }

    [Fact]
    public void Sounds_written_with_two_letters_are_taken_out_of_a_voice_description_once()
    {
        var file = Path.Combine(_dir, "voice.onnx.json");
        File.WriteAllText(file, """{"audio":{"sample_rate":22050},"phoneme_id_map":{"a":[14],"aɪ":[161],"ш":[70],"oʊ":[165],"̃":[141]}}""");

        Assert.True(PiperStore.MakeReadable(file));
        using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(["a", "ш", "̃"], config.RootElement.GetProperty("phoneme_id_map").EnumerateObject().Select(p => p.Name));
        Assert.Equal(22050, config.RootElement.GetProperty("audio").GetProperty("sample_rate").GetInt32());
        Assert.False(PiperStore.MakeReadable(file));
    }

    [Fact]
    public async Task The_next_voice_speaks_when_the_first_cannot_or_fails()
    {
        var chain = new VoiceChain(new Fixed(null), new Fixed(null, fails: true), new Fixed([1, 2, 3]), new Fixed([9]));
        Assert.Equal([1, 2, 3], await chain.SpeakAsync("is", "sól"));
        Assert.Null(await new VoiceChain(new Fixed(null)).SpeakAsync("is", "sól"));
    }

    [Fact]
    public async Task A_recording_wins_over_a_made_sound()
    {
        var clips = new ClipStore(Path.Combine(_dir, "recordings"));
        var recorded = ClipCatalog.ThingClip("is", "sun");
        clips.Save(recorded, s => WavFile.Write(s, new float[Mixer.SampleRate / 10], Mixer.SampleRate));
        var library = new SpeechLibrary(clips, Voice());

        var unrecorded = ClipCatalog.ThingClip("is", "cat");
        float[]? sun = null, cat = null;
        for (var i = 0; i < 200 && (sun is null || cat is null); i++)
        {
            sun = library.TryGet(recorded, "sól");
            cat = library.TryGet(unrecorded, "köttur");
            await Task.Delay(10);
        }

        Assert.Equal(Mixer.SampleRate / 10, sun!.Length);
        Assert.NotNull(cat);
        Assert.Equal([["köttur."]], _runs);
        // Nothing was written among the recordings.
        Assert.Single(Directory.GetFiles(clips.Root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void What_a_voice_can_say_is_numbers_and_words_but_no_letters()
    {
        var spoken = ClipCatalog.Spoken("is", new Dictionary<string, string> { ["sable-antelope"] = "antilópa" }).ToList();
        Assert.DoesNotContain(spoken, s => s.Id.Kind == ClipKind.Letter);
        Assert.Contains((new ClipId("is", ClipKind.Number, "3"), "þrír"), spoken);
        Assert.Contains((ClipCatalog.ThingClip("is", "sun"), "sól"), spoken);
        Assert.Contains((ClipCatalog.ThingClip("is", "sable-antelope"), "antilópa"), spoken);
    }

    private sealed class Fixed(byte[]? wav, bool fails = false) : ISpeech
    {
        public Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default) =>
            fails ? throw new InvalidOperationException("no voice") : Task.FromResult(wav);
    }
}
