using Android.Content;
using Android.OS;
using Keypuncher.Core;

namespace Keypuncher.App;

/// <summary>
/// Short, soft buzzes for touches, so a child feels "I did that". Android 8 and later (the S61 has 9) set how strong a
/// buzz is, not only how long; on a motor that cannot, every buzz is full strength, so it is kept shorter there.
/// </summary>
public sealed class Haptics
{
    /// <summary>The longest buzz, for a whole hand on the screen; the lightest is about half of it.</summary>
    public const int LongestMilliseconds = 30;
    /// <summary>The motor's strength for the strongest buzz, of 255: soft, never the motor's full kick.</summary>
    public const int StrongestAmplitude = 160;

    private readonly Vibrator? _vibrator;
    private readonly bool _amplitude;

    public Haptics(Context context)
    {
        _vibrator = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? (context.GetSystemService(Context.VibratorManagerService) as VibratorManager)?.DefaultVibrator
            : OldVibrator(context);
        Works = _vibrator?.HasVibrator ?? false;
        _amplitude = Works && _vibrator!.HasAmplitudeControl;
        Log.Info("phone", Works
            ? $"buzzes on touch: {(_amplitude ? "soft (this phone sets how strong a buzz is)" : "short only (this phone's motor cannot be made softer)")}"
            : "this phone has no vibration motor; touches are not felt");
    }

    /// <summary>Whether the phone can buzz at all.</summary>
    public bool Works { get; }

#pragma warning disable CA1422 // Context.VibratorService is how Android 9 to 11 hand out the vibrator
    private static Vibrator? OldVibrator(Context context) => context.GetSystemService(Context.VibratorService) as Vibrator;
#pragma warning restore CA1422

    /// <summary>One buzz, <paramref name="strength"/> from 0 to 1.</summary>
    public void Buzz(double strength)
    {
        if (!Works) return;
        strength = Math.Clamp(strength, 0, 1);
        try
        {
            var effect = _amplitude
                ? VibrationEffect.CreateOneShot((long)(LongestMilliseconds * (0.5 + (strength / 2))), (int)(40 + ((StrongestAmplitude - 40) * strength)))
                : VibrationEffect.CreateOneShot((long)(LongestMilliseconds * (0.3 + (strength / 3))), VibrationEffect.DefaultAmplitude);
            _vibrator!.Vibrate(effect);
        }
        catch (Exception e)
        {
            Log.Warn("phone", "a buzz failed", e);
        }
    }
}
