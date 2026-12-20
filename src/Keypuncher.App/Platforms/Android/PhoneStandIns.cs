using Keypuncher.Core;
using SkiaSharp;

namespace Keypuncher.App.Phone;

// The phone build plays by touch alone and has none of the Windows-only parts: no keyboard hook, no Win+L, Xbox Game
// Bar or Sticky Keys to keep from the child, no webcam or microphone recording, no pausing of other programs on the
// computer. These stand-ins have the same names and members as the Windows ones the shared pages use, so the pages
// compile for both, and each does nothing (or says it is not on this phone). The real lock-down on the phone is
// Android's screen pinning (MainActivity).

/// <summary>No keyboard hook on the phone: keys are not watched, and the toy plays by touch.</summary>
public sealed class KeyboardHook : IDisposable
{
    public KeyboardHook(Action<KeyPress, bool> onKey, Func<IntPtr> window) { }
    public Func<KeyPress, bool, KeyBlock> Blocking { get; set; } = static (_, _) => KeyBlock.All;
    public bool UsingIcelandicLayout => false;
    public void Release() { }
    public void Dispose() { }
}

public sealed class AccessibilityShortcuts : IDisposable
{
    public string Summary => "Sticky Keys: not on this phone";
    public void Dispose() { }
}

public sealed class LockShortcut : IDisposable
{
    public bool Active => false;
    public bool NeedsPermission => false;
    public Task<bool> AskForPermissionAsync() => Task.FromResult(false);
    public void Dispose() { }
}

public sealed class GameBarGuard : IDisposable
{
    public string Summary => "Xbox Game Bar: not on this phone";
    public void Dispose() { }
}

/// <summary>Keeps the phone's screen on while <see cref="Active"/> is true, through the activity window's flag.</summary>
public sealed class KeepAwake : IDisposable
{
    private bool _active;

    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            _active = value;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                var window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
                if (window is null) return;
                if (value) window.AddFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
                else window.ClearFlags(Android.Views.WindowManagerFlags.KeepScreenOn);
            });
        }
    }

    public void Dispose() => Active = false;
}

public sealed class MouseExitHook : IDisposable
{
    public MouseExitHook(Action onExit) { }
    public bool Installed => false;
    public void Dispose() { }
}

public static class XboxMode
{
    public static bool? IsOff() => true;
    public static string Summary() => "Xbox mode: not on this phone";
}

public static class Foreground
{
    public static string Describe() => "the toy (phone)";
    public static bool TryBringToFront(IntPtr window) => true;
}

public static class HeldKeys
{
    public static IReadOnlyList<string> ReleaseModifiers(string when) => [];
    public static TimeSpan? SinceLastInput() => null;
}

/// <summary>Never used on the phone: Ollama is on another computer, so there are no programs here to pause.</summary>
public sealed class ProcessControl : IProcessControl
{
    public IReadOnlyCollection<int> ClientsOf(int port) => [];
    public LocalProcess? Describe(int pid) => null;
    public bool Suspend(int pid) => false;
    public bool Resume(int pid) => false;
    public bool IsAlive(int pid, long startedTicks) => false;
}

/// <summary>No Windows voices on the phone: words nobody recorded are said only by sounds Piper already made on the
/// computer and copied over in the spoken folder.</summary>
public sealed class WindowsVoices : Keypuncher.Inference.ISpeech
{
    public Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default) =>
        Task.FromResult<byte[]?>(null);

    public static IReadOnlyList<string> InstalledLanguages() => [];
}

/// <summary>No webcam recording on the phone; creating one fails, which play already handles as "no camera".</summary>
public sealed class CameraRecorder : IDisposable
{
    public const long MaxFolderBytes = 8_000_000_000;

    public CameraRecorder(string folder, string stamp, string? cameraId = null, string? cameraName = null, string? micName = null) =>
        throw new NotSupportedException("The phone does not film the child.");

    public bool? ChildInFrame => null;
    public bool TooDark => false;
    public int FacesAtLastLook => 0;
    public string? VideoFile => null;
    public SKImage? TakePreview() => null;
    public static Task<IReadOnlyList<CaptureDevice>> FindCamerasAsync() => Task.FromResult<IReadOnlyList<CaptureDevice>>([]);
    public static IReadOnlyList<CaptureDevice> FindMicrophones() => [];
    public static Task<byte[]?> SnapshotAsync(string cameraId, CancellationToken cancel = default) => Task.FromResult<byte[]?>(null);
    public void Dispose() { }
}

/// <summary>No recording of words on the phone: record them on the computer and copy the recordings folder over.</summary>
public sealed class MicRecorder : IDisposable
{
    public const int SampleRate = 48000;
#pragma warning disable CS0067 // never raised: nothing is recorded on the phone
    public event Action<float>? Level;
#pragma warning restore CS0067
    public bool Recording => false;
    public void Start() => throw new NotSupportedException("Record words on the computer and copy the recordings folder to the phone.");
    public float[] Stop() => [];
    public void Dispose() { }
}
