namespace Keypuncher.Core;

/// <summary>
/// The emergency exit a grown-up gives with the mouse alone: hold the right button down and click the left button
/// <see cref="Clicks"/> times within <see cref="WithinSeconds"/> of pressing the right one. It is for when the toy can
/// no longer be seen or the keyboard reaches nothing (on 2026-12-02 a child's keys put Windows into its Xbox full
/// screen mode on top of the toy, the toy kept every key, its own exits need the word on its screen, and the computer
/// had to be restarted). The toy then lets go of the keyboard at once and closes, without the after-Quit check.
/// </summary>
/// <remarks>
/// A child does not give it by chance: a palm on a mouse presses both buttons together, which counts no left
/// clicks; the right button must stay down the whole time, go down first, with the left one up; and every left
/// click is a press and a release while it is held. Taps on a touch screen never count (the platform hook leaves out
/// mouse input that a touch made, and a touch has no right button). Not thread-safe: fed from the mouse hook's thread.
/// </remarks>
public sealed class MouseExitGesture
{
    /// <summary>Left clicks wanted while the right button is held.</summary>
    public const int Clicks = 5;
    /// <summary>All of them within this long of the right button going down.</summary>
    public const double WithinSeconds = 6;

    /// <summary>How the exit is given, in words, for the grown-ups' page and the log.</summary>
    public static readonly string HowTo = $"hold the right mouse button down and click the left button {Clicks} times";

    private DateTimeOffset? _rightDownAt;
    private bool _leftDown, _leftDownBeforeRight;
    private int _clicks;

    /// <summary>The right button went down or up.</summary>
    public void Right(bool down, DateTimeOffset at)
    {
        _clicks = 0;
        if (!down) { _rightDownAt = null; return; }
        // Both buttons pressed by one palm: the left was already down, so this hold never counts.
        _leftDownBeforeRight = _leftDown;
        _rightDownAt = at;
    }

    /// <summary>The left button went down or up. True when this release completed the exit.</summary>
    public bool Left(bool down, DateTimeOffset at)
    {
        var wasDown = _leftDown;
        _leftDown = down;
        if (_rightDownAt is not { } since) return false;
        if (down) return false;
        if (!wasDown) return false;
        // The left button held from before the right one: its release is not a click.
        if (_leftDownBeforeRight) { _leftDownBeforeRight = false; return false; }
        if ((at - since).TotalSeconds > WithinSeconds) return false;
        if (++_clicks < Clicks) return false;
        _clicks = 0;
        _rightDownAt = null;
        return true;
    }

    /// <summary>Left clicks counted so far under the held right button (for tests and the log).</summary>
    public int Counted => _clicks;
}
