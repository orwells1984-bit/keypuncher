using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keypuncher.Core;

/// <summary>A process on this computer, as the toy tells it apart from a later one given the same id.</summary>
/// <param name="StartedTicks">When it started, in UTC ticks.</param>
/// <param name="Path">Its program file, when Windows says; for the log.</param>
public sealed record LocalProcess(int Pid, long StartedTicks, string Name, string? Path = null);

/// <summary>What the toy needs from the operating system to pause the other programs that use the model server.</summary>
public interface IProcessControl
{
    /// <summary>The ids of the processes with a connection open to this port on this computer.</summary>
    IReadOnlyCollection<int> ClientsOf(int port);

    /// <summary>The process with this id, or null when it is gone or cannot be looked at.</summary>
    LocalProcess? Describe(int pid);

    /// <summary>Stops every thread of the process until <see cref="Resume"/>; false when that was not allowed.</summary>
    bool Suspend(int pid);

    /// <summary>Lets a process <see cref="Suspend"/> stopped go on; false when that was not allowed.</summary>
    bool Resume(int pid);

    /// <summary>Whether a process with this id and start time is still running.</summary>
    bool IsAlive(int pid, long startedTicks);
}

/// <summary>
/// Pauses any other program that talks to the model server while the toy runs, and lets each go on when the toy has
/// finished with the server. Ollama holds one model at a time on the family's 6 GB card, so a program asking for
/// another model every few seconds pushes the toy's out before each of its calls.
/// </summary>
/// <remarks>
/// <para>On 2026-11-30 a subtitle translation a grown-up had started from a coding assistant asked gemma3:4b for a
/// line every ten seconds through the whole morning play: every call of the toy's reloaded qwen3:4b first, took 30 to
/// 50 s instead of 2 to 8, and the play got two picks in six minutes. A job with a pause of its own is better paused
/// with it (<see cref="OtherJobPause"/>); this catches whatever else is there, without anyone having to name it.</para>
/// <para>The programs are found by their connections to the server's port, looked at every few seconds, since a
/// program that asks now and then holds a connection only while it waits for an answer. Each is suspended whole (every
/// thread stopped, as a debugger does) and resumed at the end: it loses nothing and carries on where it was. The
/// server itself, browsers, the desktop and other programs that must never freeze are left alone.</para>
/// <para>What the toy paused is written to a lease file before each pause, so a toy that is killed does not leave a
/// program frozen for good: a watcher started beside the toy (<see cref="WatcherScript"/>) resumes them when the toy's
/// process ends however it ends, and a toy started again resumes what a toy that is gone left paused.</para>
/// </remarks>
public sealed class OllamaUsersPause
{
    public const string LeaseName = "ollama-users-paused.json";

    /// <summary>Programs never paused, by process name without ".exe", in small letters: the model server and its
    /// parts, Windows itself, browsers, the coding assistants and editors a grown-up works in, and virtual machines,
    /// which would freeze everything inside them.</summary>
    public static readonly HashSet<string> NeverPaused = new(StringComparer.OrdinalIgnoreCase)
    {
        "ollama", "ollama app", "llama-server", "ollama_llama_server",
        "system", "idle", "svchost", "explorer", "dwm", "csrss", "winlogon", "services", "lsass", "searchhost", "shellexperiencehost",
        "chrome", "msedge", "msedgewebview2", "firefox", "brave", "opera", "vivaldi", "iexplore",
        "claude", "code", "devenv", "rider64", "windowsterminal",
        "vmmem", "vmmemwsl", "wslhost", "wslrelay", "wsl", "com.docker.backend", "docker desktop", "vmwp",
    };

    private readonly IProcessControl _os;
    private readonly string _leaseFile;
    private readonly int _port;
    private readonly LocalProcess _me;
    private readonly Action<string> _story;
    private readonly HashSet<string> _neverPaused;
    private readonly Lock _lock = new();
    private readonly Dictionary<int, LocalProcess> _paused = [];
    private readonly HashSet<int> _passedOver = [];
    private bool _finished;

    /// <param name="port">The model server's port (11434 for Ollama).</param>
    /// <param name="me">This toy's process: never paused, and named in the lease.</param>
    /// <param name="story">Where the toy tells the grown-ups what it did.</param>
    /// <param name="alsoNeverPaused">More program names a grown-up wants left alone.</param>
    public OllamaUsersPause(IProcessControl os, string leaseFile, int port, LocalProcess me, Action<string> story, IEnumerable<string>? alsoNeverPaused = null)
    {
        _os = os;
        _leaseFile = leaseFile;
        _port = port;
        _me = me;
        _story = story;
        _neverPaused = new HashSet<string>(NeverPaused, StringComparer.OrdinalIgnoreCase);
        if (alsoNeverPaused is not null) _neverPaused.UnionWith(alsoNeverPaused.Select(n => n.Trim()).Where(n => n.Length > 0).Select(Bare));
    }

    /// <summary>Raised the first time this run pauses a program, so the watcher can be started.</summary>
    public event Action? FirstPaused;

    /// <summary>The programs this run holds paused now.</summary>
    public IReadOnlyCollection<LocalProcess> Paused { get { lock (_lock) return [.. _paused.Values]; } }

    /// <summary>
    /// At start: lets go on whatever a toy that is gone left paused. A lease of a toy still running is left to that
    /// toy. Never throws.
    /// </summary>
    public void Recover()
    {
        try
        {
            if (ReadLease() is not { } lease) return;
            if (lease.ToyPid != _me.Pid && _os.IsAlive(lease.ToyPid, lease.ToyStarted))
            {
                _story($"other programs using Ollama: another Keypuncher (process {lease.ToyPid}) holds some paused; this run leaves them to it");
                return;
            }
            foreach (var p in lease.Paused)
                if (_os.IsAlive(p.Pid, p.StartedTicks))
                    _story(_os.Resume(p.Pid)
                        ? $"{p.Name} (process {p.Pid}) was still paused by a Keypuncher run that did not close properly; it goes on now"
                        : $"{p.Name} (process {p.Pid}) was left paused by a Keypuncher run that did not close properly, and could not be resumed");
            DeleteLease();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("other job", "could not look at what an earlier run paused", e);
        }
    }

    /// <summary>
    /// Pauses every program now talking to the model server that is not this toy and not one to leave alone; called
    /// every few seconds while the toy needs the server. A program is looked at once: one left alone stays so. Never
    /// throws.
    /// </summary>
    public void Sweep()
    {
        try
        {
            var raise = false;
            foreach (var pid in _os.ClientsOf(_port))
            {
                lock (_lock)
                {
                    if (_finished) return;
                    if (pid == _me.Pid || pid <= 4 || _paused.ContainsKey(pid) || _passedOver.Contains(pid)) continue;
                }
                var who = _os.Describe(pid);
                if (who is null || who.StartedTicks == 0) { lock (_lock) _passedOver.Add(pid); continue; }
                if (_neverPaused.Contains(Bare(who.Name)))
                {
                    lock (_lock) _passedOver.Add(pid);
                    if (!Bare(who.Name).StartsWith("ollama", StringComparison.OrdinalIgnoreCase) && Bare(who.Name) != "llama-server")
                        _story($"{who.Name} (process {pid}) is using Ollama too; it is one the toy leaves alone, so the toy's model may be pushed out");
                    continue;
                }
                lock (_lock)
                {
                    if (_finished) return;
                    // The lease names it before it is paused, so a toy killed in between still has it resumed.
                    _paused[pid] = who;
                    WriteLease();
                }
                if (_os.Suspend(pid))
                {
                    _story($"{who.Name} (process {pid}{(who.Path is { } path ? $", {path}" : "")}) was using Ollama; it is paused while the toy runs and goes on when the toy closes");
                    lock (_lock) raise |= _paused.Count == 1;
                }
                else
                {
                    lock (_lock)
                    {
                        _paused.Remove(pid);
                        _passedOver.Add(pid);
                        WriteLease();
                    }
                    _story($"{who.Name} (process {pid}) is using Ollama too, and Windows would not let the toy pause it, so the toy's model may be pushed out");
                }
            }
            if (raise) FirstPaused?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("other job", "looking for other programs using Ollama failed", e);
        }
    }

    /// <summary>Lets every program this run paused go on, at most once, and stops pausing more. Never throws.</summary>
    public void ResumeAll()
    {
        List<LocalProcess> paused;
        lock (_lock)
        {
            if (_finished) return;
            _finished = true;
            paused = [.. _paused.Values];
            _paused.Clear();
        }
        foreach (var p in paused)
        {
            try
            {
                if (!_os.IsAlive(p.Pid, p.StartedTicks)) continue;
                _story(_os.Resume(p.Pid) ? $"{p.Name} (process {p.Pid}) goes on" : $"{p.Name} (process {p.Pid}) could not be resumed; it may still be paused");
            }
            catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException)
            {
                Log.Warn("other job", $"resuming {p.Name} (process {p.Pid}) failed", e);
            }
        }
        Log.Safely("other job", "removing the lease of the programs paused", DeleteLease);
    }

    /// <summary>
    /// A Windows PowerShell script that waits for the toy's process to end, then resumes every program the lease still
    /// names for this toy, when it is the same process (by start time) and not one given the same id since, and removes
    /// the lease. When the toy resumed them itself, the lease is gone and the script does nothing.
    /// </summary>
    public string WatcherScript()
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        return "$ErrorActionPreference = 'SilentlyContinue'; "
            + $"Wait-Process -Id {_me.Pid}; "
            + $"$lease = {Q(_leaseFile)}; "
            + "if (-not (Test-Path -LiteralPath $lease)) { exit 0 }; "
            + "$l = Get-Content -LiteralPath $lease -Raw | ConvertFrom-Json; "
            + $"if ($l.toyPid -ne {_me.Pid}) {{ exit 0 }}; "
            + "Add-Type -Namespace Kp -Name Nt -MemberDefinition '[DllImport(\"ntdll.dll\")] public static extern int NtResumeProcess(IntPtr h);'; "
            + "foreach ($p in $l.paused) { "
            + "$q = Get-Process -Id $p.pid; "
            + "if ($q -and [Math]::Abs($q.StartTime.ToUniversalTime().Ticks - [long]$p.started) -lt 10000000) { [void][Kp.Nt]::NtResumeProcess($q.Handle) } }; "
            + "Remove-Item -LiteralPath $lease";
    }

    /// <summary>How to start the watcher: Windows PowerShell, hidden, with the script encoded.</summary>
    public ProcessStartInfo WatcherStartInfo()
    {
        var script = Convert.ToBase64String(Encoding.Unicode.GetBytes(WatcherScript()));
        var info = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {script}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.Environment.Remove("PSModulePath");
        return info;
    }

    private static string Bare(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4].ToLowerInvariant() : name.ToLowerInvariant();

    internal sealed record PausedEntry(
        [property: JsonPropertyName("pid")] int Pid,
        [property: JsonPropertyName("started")] long StartedTicks,
        [property: JsonPropertyName("name")] string Name);

    internal sealed record Lease(
        [property: JsonPropertyName("toyPid")] int ToyPid,
        [property: JsonPropertyName("toyStarted")] long ToyStarted,
        [property: JsonPropertyName("paused")] PausedEntry[] Paused);

    private Lease? ReadLease()
    {
        if (!File.Exists(_leaseFile)) return null;
        try { return JsonSerializer.Deserialize<Lease>(File.ReadAllText(_leaseFile)); }
        catch (JsonException e)
        {
            Log.Warn("other job", $"{_leaseFile} is damaged; it is ignored", e);
            return null;
        }
    }

    /// <summary>Writes what this run holds paused; called under the lock. An empty list removes the lease.</summary>
    private void WriteLease()
    {
        if (_paused.Count == 0) { DeleteLease(); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_leaseFile))!);
        var lease = new Lease(_me.Pid, _me.StartedTicks, [.. _paused.Values.Select(p => new PausedEntry(p.Pid, p.StartedTicks, p.Name))]);
        File.WriteAllText(_leaseFile, JsonSerializer.Serialize(lease));
    }

    private void DeleteLease()
    {
        if (File.Exists(_leaseFile)) File.Delete(_leaseFile);
    }
}
