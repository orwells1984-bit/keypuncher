using Android.App;
using Android.App.Admin;
using Android.Content;
using Android.Runtime;
using Keypuncher.Core;

namespace Keypuncher.App;

/// <summary>
/// The admin receiver Android needs before the toy can be the phone's device owner. Set once over USB, on a phone
/// with no accounts on it: <c>adb shell dpm set-device-owner is.keypuncher.toy/.KeypuncherAdmin</c> (see
/// docs/phone.md). It asks for no powers; it only lets <see cref="PhoneLock"/> use lock task mode.
/// </summary>
[BroadcastReceiver(Name = "is.keypuncher.toy.KeypuncherAdmin", Permission = "android.permission.BIND_DEVICE_ADMIN", Exported = true)]
[MetaData("android.app.device_admin", Resource = "@xml/device_admin")]
[IntentFilter(["android.app.action.DEVICE_ADMIN_ENABLED"])]
public sealed class KeypuncherAdmin : DeviceAdminReceiver;

/// <summary>
/// Keeps a child in the toy. When the toy is the phone's device owner it uses lock task mode: no Home, Overview,
/// notifications or status bar, and no way out but the grown-ups' page (the power button's menu stays, so a grown-up
/// can still turn the phone off). Otherwise it falls back to screen pinning, which Android asks about at each start
/// and which holding Back and Home together leaves (Back and Overview on some phones). While play shows, the volume keys do nothing.
/// </summary>
public static class PhoneLock
{
    /// <summary>True while play shows; the volume keys are kept from the child then.</summary>
    public static bool Playing { get; set; }

    /// <summary>Whether the toy is the phone's device owner, so its lock cannot be left without the grown-ups' page.</summary>
    public static bool IsOwner(Context context) =>
        context.GetSystemService(Context.DevicePolicyService) is DevicePolicyManager dpm && dpm.IsDeviceOwnerApp(context.PackageName);

    /// <summary>Whether the toy is pinned or in lock task mode now.</summary>
    public static bool IsLocked(Context context) =>
        context.GetSystemService(Context.ActivityService) is ActivityManager am && am.LockTaskModeState != LockTaskMode.None;

    /// <summary>Locks the phone to the toy: lock task mode as device owner, else screen pinning.</summary>
    public static void Start(Activity activity)
    {
        try
        {
            if (activity.GetSystemService(Context.DevicePolicyService) is DevicePolicyManager dpm && dpm.IsDeviceOwnerApp(activity.PackageName))
            {
                dpm.SetLockTaskPackages(Admin(activity), [activity.PackageName!]);
                activity.StartLockTask();
                Log.Info("phone", "locked the phone to the toy as its device owner (lock task mode)");
                return;
            }
            activity.StartLockTask();
            Log.Info("phone", "asked Android to pin the toy's screen (the toy is not the phone's device owner, so Back and Home together unpin it)");
        }
        catch (Exception e)
        {
            Log.Warn("phone", "the phone could not be locked to the toy; turn on Settings > Security > Screen pinning, or make the toy the device owner (docs/phone.md)", e);
        }
    }

    /// <summary>Gives the phone back for good: leaves lock task mode and stops being the device owner, so the toy can
    /// be uninstalled and the phone used as before. From the grown-ups' page only.</summary>
    public static void Release(Activity activity)
    {
        try { activity.StopLockTask(); }
        catch (Exception e) { Log.Warn("phone", "leaving lock task mode failed", e); }
        if (activity.GetSystemService(Context.DevicePolicyService) is not DevicePolicyManager dpm || !dpm.IsDeviceOwnerApp(activity.PackageName)) return;
#pragma warning disable CA1422 // ClearDeviceOwnerApp is deprecated from Android 8 but is still how an owner app gives the phone back
        dpm.ClearDeviceOwnerApp(activity.PackageName);
#pragma warning restore CA1422
        Log.Info("phone", "a grown-up gave the phone back: the toy is no longer its device owner");
    }

    private static ComponentName Admin(Context context) => new(context, Java.Lang.Class.FromType(typeof(KeypuncherAdmin)));
}
