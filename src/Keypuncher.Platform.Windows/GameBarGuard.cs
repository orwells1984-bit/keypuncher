using System.Diagnostics;
using Microsoft.Win32;
using Keypuncher.Core;

namespace Keypuncher.Platform.Windows;

/// <summary>
/// Keeps Windows' Xbox Game Bar (Win+G, the recording bar Win+Alt+R) and the Xbox app from coming up over the toy.
/// The keyboard hook keeps the Win key from Windows, yet on 2026-12-06 a child's Right Win + Menu + AltGr opened
/// both over play (and Win+F11 started Xbox mode on 2026-11-26 and 2026-12-02): the gaming shell sees these
/// shortcuts by a route no hook can stop. So for as long as the toy runs:
/// <list type="bullet">
/// <item>Game Bar is turned off in this account's settings (<c>AppCaptureEnabled</c>, <c>GameDVR_Enabled</c>, and
/// the controller button), the same values Settings &gt; Gaming writes. They also keep Windows from asking for "a
/// new app to open this ms-gamingoverlay link" when the shortcut is pressed with Game Bar closed.</item>
/// <item>Every half second the Game Bar's processes are looked for and closed, and so is an Xbox app that started
/// after the toy did (see <see cref="GameBarPlan"/>). Whatever route opened them, they are gone again within a
/// moment.</item>
/// </list>
/// The settings live in the profile, so what they were is noted under <c>HKCU\Software\Keypuncher</c> first and put
/// back when the toy closes, or by the next start if the toy was killed, as <see cref="LockShortcut"/> does.
/// </summary>
public sealed class GameBarGuard : IDisposable
{
    private const string NoteKey = @"Software\Keypuncher";
    private const int WatchMilliseconds = 500;

    private static readonly (string Key, string Value, string Note)[] Settings =
    [
        (@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "GameBarCaptureWas"),
        (@"System\GameConfigStore", "GameDVR_Enabled", "GameBarDvrWas"),
        (@"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", "GameBarButtonWas"),
    ];

    private readonly DateTime _toyStarted;
    private readonly Timer _watch;
    private readonly HashSet<int> _failed = [];
    private int _looking;
    private bool _disposed;

    public GameBarGuard()
    {
        try { _toyStarted = Process.GetCurrentProcess().StartTime; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { _toyStarted = DateTime.Now; }
        TurnedOff = TurnOff();
        _watch = new Timer(_ => Look(), null, 0, WatchMilliseconds);
    }

    /// <summary>True when Game Bar's settings are off for this run (or were off already).</summary>
    public bool TurnedOff { get; }

    /// <summary>How many times a gaming program was closed this run.</summary>
    public int Closed { get; private set; }

    /// <summary>A line for the log and the grown-ups' page.</summary>
    public string Summary => (TurnedOff
        ? "Windows' Xbox Game Bar is turned off until the toy closes"
        : "Windows' Xbox Game Bar could not be turned off in its settings")
        + ", and the toy closes it and the Xbox app if they start anyway"
        + (Closed > 0 ? $" (closed {Closed} time{(Closed == 1 ? "" : "s")} this run)." : ".");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watch.Dispose();
        Restore("the toy is closing");
    }

    private bool TurnOff()
    {
        try
        {
            using var note = Registry.CurrentUser.CreateSubKey(NoteKey);
            foreach (var (keyName, value, noteName) in Settings)
            {
                using var key = Registry.CurrentUser.CreateSubKey(keyName);
                var original = GameBarPlan.Original(key.GetValue(value) as int?, note.GetValue(noteName) as int?);
                note.SetValue(noteName, original, RegistryValueKind.DWord);
                if (key.GetValue(value) is not 0)
                    key.SetValue(value, 0, RegistryValueKind.DWord);
            }
            return true;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Warn("windows", "could not turn the Xbox Game Bar off in its settings; the toy still closes it when it starts", e);
            return false;
        }
    }

    private static void Restore(string why)
    {
        try
        {
            using var note = Registry.CurrentUser.OpenSubKey(NoteKey, writable: true);
            if (note is null) return;
            var restored = false;
            foreach (var (keyName, value, noteName) in Settings)
            {
                if (note.GetValue(noteName) is not int original) continue;
                using var key = Registry.CurrentUser.CreateSubKey(keyName);
                if (original == GameBarPlan.Absent) key.DeleteValue(value, throwOnMissingValue: false);
                else key.SetValue(value, original, RegistryValueKind.DWord);
                note.DeleteValue(noteName, throwOnMissingValue: false);
                restored = true;
            }
            if (restored) Log.Info("windows", $"the Xbox Game Bar settings are as they were again ({why})");
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Warn("windows", "could not put the Xbox Game Bar settings back; the next start tries again", e);
        }
    }

    /// <summary>Closes the gaming programs found now. Runs on a timer thread; never throws.</summary>
    private void Look()
    {
        if (_disposed || Interlocked.Exchange(ref _looking, 1) == 1) return;
        try
        {
            foreach (var name in GameBarPlan.Names)
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        if (_failed.Contains(process.Id)) continue;
                        DateTime? started = null;
                        try { started = process.StartTime; }
                        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                        if (!GameBarPlan.ShouldClose(name, started, _toyStarted)) continue;
                        try
                        {
                            process.Kill();
                            Closed++;
                            // Windows may start it again and again; the log need not say so twice a second.
                            if (Closed <= 5 || Closed % 50 == 0) Log.Warn("windows", $"{name} (process {process.Id}"
                                + (started is { } s ? $", started {s:HH:mm:ss}" : "")
                                + ") was running over the toy; closed it. A Win key shortcut reaches Windows' gaming shell past the keyboard hook");
                        }
                        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                        {
                            // Tried once per process, so a program that cannot be closed is not logged twice a second.
                            _failed.Add(process.Id);
                            Log.Warn("windows", $"{name} (process {process.Id}) is running and could not be closed", e);
                        }
                    }
                }
            }
        }
        catch (Exception e)
        {
            Log.Error("windows", "looking for the Xbox Game Bar failed", e);
        }
        finally { Interlocked.Exchange(ref _looking, 0); }
    }
}
