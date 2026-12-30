# The phone gets the desktop's new earbuds, noise switching and the Bluetooth LE search

**Date:** 2026-12-30 · **Status:** branch `claude/earbuds-on-android`, into `main`. **Not run on a phone or on real earbuds**

The desktop learned 220 more models, noise switching on 145 of them, and how to find earbuds that keep their controls on a Bluetooth LE address of their own ([models](https://github.com/MuhammadAbdulMoiz/samaat.io/blob/dev/docs/decisions/2026-12-30-more-earbuds.md), [switching and the search](https://github.com/MuhammadAbdulMoiz/samaat.io/blob/dev/docs/decisions/2026-12-30-noise-switching.md)). The drivers and the rules for telling your earbuds from a stranger's are shared code. This is what the phone needed.

## Changed

| What | How |
|---|---|
| Shared code | The submodule moves to samaat.io `dev` @ `c3cec90` |
| The search | `AndroidLowEnergySearch` listens for up to three seconds, only when a model that needs it is connected, and hands what it hears to the shared driver, which decides whose earbuds they are |
| Permission | `BLUETOOTH_SCAN`, declared as never used for location. Android asks for it in the same "Nearby devices" question as before. Without it everything else works |
| Time | A driver that has to search gets 14 seconds instead of 8. A noise change gets the time the model asks for, up to about 11 seconds, and says "Applying…" meanwhile |
| Honesty | Under the modes: "Not tried on a real pair yet", or "Change it on your headphones" when a model is read-only, in the desktop's words |
| Connections | A Bluetooth LE attempt that fails or is given up is closed at once. Android tries one address at a time, so an abandoned one held up the next |
| Longer answers | Android is asked for larger Bluetooth LE packets. Without that it cuts every answer off at 20 bytes; Windows and iOS settle this by themselves |

## Limits

- **Android 12 or newer for JBL and QCY models.** Older versions give scan results only to apps with the location permission. Asking for that to show a battery level isn't worth it, so there these models keep the level Android knows.
- **Android can't open a serial channel by number.** Bose models need the serial port record, and FreeBuds models on channel 16 may show only Android's own battery level.
- Earbuds hold one control link at a time: close the maker's app while Samaat is open.
- iPhone: the same two methods of `IDeviceTransports` (`ListenAsync`, `ConnectAsync`) are all a platform has to add. The shared driver also needs the paired Bluetooth address, which iOS never gives an app, so there it needs another proof first.

## Tested

The phone's own tests, with the new wording, a slow switch and one that never comes. The Android code was compiled against Android's reference assemblies on the machine it was written on; CI builds the APK. The search rules are tested in samaat.io (`LowEnergyTests`).

## To try on a phone

1. Install over the old version and open it: no new question should appear if "Nearby devices" was already allowed.
2. CMF Buds: battery and noise modes as before.
3. A JBL or QCY model from the list, with its own app closed: the battery shows within about 15 seconds.
