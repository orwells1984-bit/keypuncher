using Microsoft.Win32;

namespace Keypuncher.Platform.Windows;

/// <summary>
/// Whether Windows' Xbox mode (the Xbox full screen experience, entered with Win+F11) is turned off. On 2026-11-26 and
/// 2026-12-02 a child's Right Win then F11 started it over the toy although the toy's keyboard hook kept both keys:
/// Windows' gaming shell sees the shortcut by a route no hook can stop, so the only block is Settings &gt; Gaming &gt;
/// Xbox mode, off. Turning it off there writes an empty <c>GamingHomeApp</c> under GamingConfiguration (seen on build
/// 26300); with the value missing, Xbox mode is on.
/// </summary>
public static class XboxMode
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\GamingConfiguration";
    private const string Value = "GamingHomeApp";

    /// <summary>True when Xbox mode is off, false when it is on (or has never been turned off), null when Windows
    /// could not be asked.</summary>
    public static bool? IsOff()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(Value) is string { Length: 0 };
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>A line for the log and the grown-ups' page.</summary>
    public static string Summary() => IsOff() switch
    {
        true => "Windows' Xbox mode is off, so Win+F11 cannot start it over the toy.",
        false => "Windows' Xbox mode is ON: a child pressing Win and then F11 can start it over the toy, and no program can stop that key. Turn it off in Settings > Gaming > Xbox mode.",
        null => "Could not tell whether Windows' Xbox mode is on.",
    };
}
