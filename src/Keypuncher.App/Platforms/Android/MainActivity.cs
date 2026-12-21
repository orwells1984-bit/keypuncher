using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Keypuncher.Core;

namespace Keypuncher.App;

/// <summary>
/// The phone's one window: full screen with the status and navigation bars hidden (they come back only for a swipe in
/// from the edge, and hide again), kept in landscape like the computer's screen, and locked to the toy by
/// <see cref="PhoneLock"/>: lock task mode when the toy is the phone's device owner, else screen pinning, which Android
/// asks the grown-up about each time the toy comes to the front unpinned, and which holding Back and Home together leaves
/// (Back and Overview on some phones). It never shares the screen: a long press on Overview cannot split it.
/// </summary>
[Activity(Theme = "@style/Maui.MainTheme.NoActionBar", MainLauncher = true, LaunchMode = LaunchMode.SingleTask,
    ResizeableActivity = false,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
public sealed class MainActivity : MauiAppCompatActivity
{
    protected override void OnResume()
    {
        base.OnResume();
        HideBars();
        // Every time, not only at the first start: on 2026-12-20 a grown-up unpinned to switch Wi-Fi off, came back to
        // the toy unpinned, and the phone's Overview key then split the screen and left no way to the grown-ups' page.
        if (!PhoneLock.IsLocked(this)) PhoneLock.Start(this);
    }

    /// <summary>A child mashing the side of the phone during play changes nothing: the volume keys are kept.</summary>
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (PhoneLock.Playing && keyCode is Keycode.VolumeUp or Keycode.VolumeDown or Keycode.VolumeMute) return true;
        return base.OnKeyDown(keyCode, e);
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
    {
        if (PhoneLock.Playing && keyCode is Keycode.VolumeUp or Keycode.VolumeDown or Keycode.VolumeMute) return true;
        return base.OnKeyUp(keyCode, e);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideBars();
    }

#pragma warning disable CA1422 // the system UI flags are what Android 9 has; WindowInsetsController came in Android 11
    private void HideBars()
    {
        if (Window?.DecorView is not { } view) return;
        view.SystemUiFlags = SystemUiFlags.ImmersiveSticky | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation
            | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutStable;
    }
#pragma warning restore CA1422
}
