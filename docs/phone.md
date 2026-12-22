# Keypuncher on an Android phone

The phone build is a touch-only toy. It is made for the family's CAT S61 (Android 9, 1080x1920), and needs
Android 9 or later. It plays in landscape, like the computer's screen. The phone has no model of its own: it asks Ollama on the family computer, over the home Wi-Fi,
the same questions the computer's toy asks. It plays with the pictures, recordings and spoken words copied over from
the computer. A touch that makes or taps something is felt as a short, soft buzz, a few a second at most while a
child mashes; "Buzz softly" on the grown-ups' page turns it off.

It is built with .NET 10, which is supported until November 2028. .NET 11 (Android 7.0 or later) would also run on it.

## What the phone leaves out

- **Keys.** No keyboard hook and no Win+L, Game Bar, Xbox or Sticky Keys guards. Android's lock task mode (or screen
  pinning) keeps the child in the toy instead (see below), and the volume keys do nothing during play.
- **New pictures.** The phone does not fetch, cut out, check or draw pictures. A thing with no picture copied over
  keeps its drawn shape.
- **Recording.** No webcam or microphone. Record words on the computer and copy the `recordings` folder over.
- **Voices.** Piper does not run on the phone. Words that Piper already said on the computer play if the `spoken`
  folder is copied over. Other unrecorded words stay silent.
- **Pausing other programs.** Nothing on the computer is paused while the phone plays. If another job is using
  Ollama, the phone's picks will be slow, just as on the computer.

## Once, on the computer

1. Let Ollama answer the home network. Set the user environment variable `OLLAMA_HOST` to `0.0.0.0`, then quit
   Ollama from the tray and start it again.
2. Let port 11434 through Windows Firewall for the home (private) network. In an administrator PowerShell:

   ```powershell
   New-NetFirewallRule -DisplayName "Ollama for Keypuncher phone" -Direction Inbound -Protocol TCP -LocalPort 11434 -Profile Private -Action Allow
   ```

3. Note the computer's address on the home network (`ipconfig`, IPv4 address, such as 192.168.1.20).

## Building the phone's app

The Android build needs .NET 10's `maui-android` workload and an Android SDK; Visual Studio is not needed. From the
clone:

```powershell
dotnet publish src/Keypuncher.App -c Release -p:KeypuncherAndroid=true
```

The app is `src/Keypuncher.App/bin/Release/net10.0-android/publish/is.keypuncher.toy-Signed.apk`. It is signed with
the SDK's debug key, which is fine for a family phone.

Without `-p:KeypuncherAndroid=true` the project is the Windows toy as before, so `dotnet run`, F5 and the tests are
unchanged.

## Installing it on the phone

Either:

- **Over USB.** On the phone, turn on Developer options (tap Build number seven times under Settings > About phone),
  then USB debugging. Plug it into the computer, accept the prompt on the phone, and run
  `adb install -r <path to the apk>`.
- **As a file.** Turn on Settings > Security > Unknown sources, copy the APK to the phone and open it there.

## Copying the computer's pictures and words

The toy's folder on the phone is `Android/data/is.keypuncher.toy/files`. It appears when the app first runs, and the
computer sees it over USB (choose "File transfer" on the phone). Close the toy on both, then copy these from
`%LOCALAPPDATA%\Keypuncher` into it:

- `pictures` (the photos and each thing's choices)
- `recordings` (Vanya's words and letters)
- `spoken` (Piper's words)
- `calls` (real animal calls)
- `world.db`, to start from the computer's world. Leave it out to let the phone grow a world of its own.

Leave out `settings.json`, or the phone's grown-ups' page will start with the computer's settings and no Ollama
address. Leave out `videos`, `camera`, `models` and the logs. Copy the folders again whenever there is something new.

Over USB (MTP) the phone may not show files the app wrote itself, such as the log, until it restarts; `adb pull`
always sees them. Files copied to the phone are not affected.

## Keeping the child in the toy

There are two ways, and the grown-ups' page says which one is on.

- **Screen pinning** needs nothing set up, but a child can leave it: holding Back and Home together unpins (Back and Overview on some phones; the pinning box says which).
  Turn on Settings > Security > Screen pinning. Each time the toy comes to the front unpinned, Android asks whether to pin
  the screen: say yes. The toy never shares the screen, so a long press on Overview cannot split it.
- **Lock task mode**, as the phone's device owner, cannot be left without the grown-ups' page. There is no Home,
  Overview, notification shade or status bar while the toy runs, and no question at start. The power button's menu
  still works, so a grown-up can always turn the phone off.

To make the toy the device owner (once):

1. The phone must have no accounts on it (Settings > Accounts: remove the Google account, or start from a factory
   reset and skip signing in). Android refuses a device owner on a phone with accounts.
2. Install the toy (above), then over USB run:

   ```powershell
   adb shell dpm set-device-owner is.keypuncher.toy/.KeypuncherAdmin
   ```

   It answers "Success: Device owner set to package is.keypuncher.toy".
3. Start the toy. It locks at once.

To give the phone back, open the grown-ups' page and press "Give the phone back". The toy stops being the device
owner and can then be uninstalled like any app. Uninstalling it while it is still the owner is refused by Android.
If the grown-ups' page ever cannot be reached, `adb shell am force-stop is.keypuncher.toy` closes the toy; a factory
reset is the last resort.

## First start

1. Set up screen pinning or lock task mode (above).
2. Start Keypuncher.
3. Open the grown-ups' page: hold one finger in each of two opposite corners, or in both corners of the short edge away
   from the phone's Back, Home and Overview keys, with no other finger on the screen, until six shapes appear, then tap the
   four named shapes in order. Type the computer's address under
   Models > "Ollama's address", go back to play, then quit and start the toy again so it uses the address.
4. If the models page says Ollama cannot be reached, check that the computer is on and that both steps above were done.
