using Keypuncher.Core;

namespace Keypuncher.Core.Tests;

public sealed class OllamaUsersPauseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kp-ollamausers-" + Guid.NewGuid().ToString("N"));
    private string LeaseFile => Path.Combine(_dir, OllamaUsersPause.LeaseName);
    private readonly List<string> _story = [];
    private static readonly LocalProcess Toy = new(100, 1000, "Keypuncher.App");

    public OllamaUsersPauseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>Stands in for Windows: the processes there, which of them talk to the port, and which are suspended.</summary>
    private sealed class FakeOs : IProcessControl
    {
        public Dictionary<int, LocalProcess> Running { get; } = [];
        public HashSet<int> Talking { get; } = [];
        public HashSet<int> Suspended { get; } = [];
        public HashSet<int> Refuse { get; } = [];

        public FakeOs With(int pid, string name, bool talking = true)
        {
            Running[pid] = new LocalProcess(pid, pid * 10L, name);
            if (talking) Talking.Add(pid);
            return this;
        }

        public IReadOnlyCollection<int> ClientsOf(int port) => port == 11434 ? [.. Talking] : [];
        public LocalProcess? Describe(int pid) => Running.GetValueOrDefault(pid);
        public bool Suspend(int pid) => !Refuse.Contains(pid) && Suspended.Add(pid);
        public bool Resume(int pid) => Suspended.Remove(pid);
        public bool IsAlive(int pid, long startedTicks) => Running.TryGetValue(pid, out var p) && p.StartedTicks == startedTicks;
    }

    private OllamaUsersPause New(FakeOs os, LocalProcess? me = null, IEnumerable<string>? alsoNever = null) =>
        new(os, LeaseFile, 11434, me ?? Toy, _story.Add, alsoNever);

    [Fact]
    public void A_program_asking_for_its_own_model_is_paused_until_the_toy_closes_and_then_goes_on()
    {
        // The subtitle translation of 2026-11-30: a python script asking gemma3:4b for a line every ten seconds.
        var os = new FakeOs().With(100, "Keypuncher.App").With(32944, "python");
        var users = New(os);
        var first = 0;
        users.FirstPaused += () => first++;

        users.Sweep();
        users.Sweep();

        Assert.Equal(new[] { 32944 }, os.Suspended);
        Assert.Equal(1, first);
        Assert.True(File.Exists(LeaseFile));
        Assert.Contains(_story, s => s.Contains("python (process 32944) was using Ollama"));

        users.ResumeAll();
        Assert.Empty(os.Suspended);
        Assert.False(File.Exists(LeaseFile));
        Assert.Contains(_story, s => s.Contains("python (process 32944) goes on"));

        // Once the toy has let go, nothing more is paused.
        users.Sweep();
        Assert.Empty(os.Suspended);
    }

    [Fact]
    public void The_toy_itself_the_server_and_programs_that_must_not_freeze_are_left_alone()
    {
        var os = new FakeOs().With(100, "Keypuncher.App").With(5, "ollama").With(6, "llama-server").With(7, "chrome").With(8, "Claude").With(9, "mytool");
        var users = New(os, alsoNever: ["MyTool.exe"]);

        users.Sweep();

        Assert.Empty(os.Suspended);
        Assert.False(File.Exists(LeaseFile));
        // The server's own parts go unmentioned; another program left alone is told of, once.
        Assert.DoesNotContain(_story, s => s.Contains("ollama (") || s.Contains("llama-server"));
        users.Sweep();
        Assert.Single(_story, s => s.Contains("chrome (process 7)"));
    }

    [Fact]
    public void A_program_Windows_will_not_let_the_toy_pause_is_told_of_and_not_tried_again()
    {
        var os = new FakeOs().With(50, "python");
        os.Refuse.Add(50);
        var users = New(os);

        users.Sweep();
        users.Sweep();

        Assert.Empty(os.Suspended);
        Assert.False(File.Exists(LeaseFile));
        Assert.Single(_story, s => s.Contains("would not let the toy pause it"));
    }

    [Fact]
    public void What_a_toy_that_is_gone_left_paused_is_resumed_at_the_next_start()
    {
        var os = new FakeOs().With(32944, "python").With(40, "pwsh");
        var killed = New(os, me: new LocalProcess(90, 900, "Keypuncher.App"));
        killed.Sweep();
        Assert.Equal(2, os.Suspended.Count);

        // A process given an id the paused one had is not resumed: it was never paused.
        os.Running[40] = new LocalProcess(40, 12345, "notepad");
        var next = New(os);
        next.Recover();

        Assert.Equal(new[] { 40 }, os.Suspended);
        Assert.False(File.Exists(LeaseFile));
        Assert.Contains(_story, s => s.Contains("python (process 32944) was still paused"));
    }

    [Fact]
    public void A_lease_of_a_toy_still_running_is_left_to_it()
    {
        var os = new FakeOs().With(32944, "python").With(90, "Keypuncher.App", talking: false);
        var other = New(os, me: os.Running[90]);
        other.Sweep();

        New(os).Recover();

        Assert.Equal(new[] { 32944 }, os.Suspended);
        Assert.True(File.Exists(LeaseFile));
        Assert.Contains(_story, s => s.Contains("another Keypuncher (process 90)"));
    }

    [Fact]
    public void The_watcher_waits_for_the_toy_and_resumes_only_what_its_lease_names_by_start_time()
    {
        var script = New(new FakeOs()).WatcherScript();

        Assert.StartsWith("$ErrorActionPreference = 'SilentlyContinue'; Wait-Process -Id 100; ", script);
        Assert.Contains($"$lease = '{LeaseFile}'", script);
        Assert.Contains("if ($l.toyPid -ne 100) { exit 0 }", script);
        Assert.Contains("NtResumeProcess($q.Handle)", script);
        Assert.Contains("StartTime.ToUniversalTime().Ticks - [long]$p.started", script);
        Assert.EndsWith("Remove-Item -LiteralPath $lease", script);
    }
}
