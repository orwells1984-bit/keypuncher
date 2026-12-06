namespace Keypuncher.Core;

/// <summary>
/// Which of Windows' gaming programs the toy closes while it runs, and what it does with the Game Bar settings (see
/// the Windows project's GameBarGuard). On 2026-12-06 a child's Right Win + Menu + AltGr opened the Xbox Game Bar
/// and the Xbox app over play although the keyboard hook kept every key, as Win+F11 had started Xbox mode before:
/// Windows' gaming shell sees Win key shortcuts by a route no hook can stop.
/// </summary>
public static class GameBarPlan
{
    /// <summary>Noted for a setting that did not exist, so putting it back deletes it.</summary>
    public const int Absent = -1;

    /// <summary>The Game Bar itself (its overlay and recording bar) and its helper. They wait in the background
    /// between uses and Windows starts them again when asked, so they are closed whenever the toy finds them.</summary>
    private static readonly string[] Overlay = ["GameBar", "GameBarFTServer"];

    /// <summary>The Xbox app, which the Game Bar brings up with it. A grown-up may have it open for their own use,
    /// so it is only closed when it started after the toy did.</summary>
    private static readonly string[] Apps = ["XboxPcApp", "XboxPcAppFT"];

    /// <summary>Every process name the toy looks for.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Overlay, .. Apps];

    /// <summary>True if the toy should close this process.</summary>
    /// <param name="name">The process name, without ".exe".</param>
    /// <param name="started">When the process started; null when Windows would not say.</param>
    /// <param name="toyStarted">When the toy started.</param>
    public static bool ShouldClose(string name, DateTime? started, DateTime toyStarted)
    {
        if (Overlay.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        return Apps.Contains(name, StringComparer.OrdinalIgnoreCase) && started is { } s && s >= toyStarted;
    }

    /// <summary>What a setting really was before the toy turned it off: a killed run's note wins over what is
    /// there now, which is that run's own "off".</summary>
    public static int Original(int? now, int? noted) => noted ?? now ?? Absent;

}
