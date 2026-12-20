using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Keypuncher.Core;

namespace Keypuncher.App;

/// <summary>
/// The phone's one window: full screen with the status and navigation bars hidden (they come back only for a swipe in
/// from the edge, and hide again), kept in landscape like the computer's screen, and pinned with Android's screen
/// pinning so a child's taps cannot leave the toy. Android asks the grown-up once each start whether to pin; holding
/// Back and Overview together unpins.
/// </summary>
[Activity(Theme = "@style/Maui.MainTheme.NoActionBar", MainLauncher = true, LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
public sealed class MainActivity : MauiAppCompatActivity
{
    private bool _pinAsked;

    protected override void OnResume()
    {
        base.OnResume();
        HideBars();
        if (_pinAsked) return;
        _pinAsked = true;
        try
        {
            StartLockTask();
            Log.Info("phone", "asked Android to pin the toy's screen");
        }
        catch (Exception e)
        {
            Log.Warn("phone", "screen pinning could not be started; turn it on under Settings > Security > Screen pinning", e);
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideBars();
    }

#pragma warning disable CA1422 // the system UI flags are what Android 6 has; WindowInsetsController came in Android 11
    private void HideBars()
    {
        if (Window?.DecorView is not { } view) return;
        view.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.ImmersiveSticky | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation
            | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutStable);
    }
#pragma warning restore CA1422
}
