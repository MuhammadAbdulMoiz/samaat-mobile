# Turning earbuds, buds in their case, noise control and Disconnect on the phone, 2026-12-31

**Status:** one pull request into `main`, for the same release as Samaat 1.3.0 on Windows, whose code it uses (samaat.io's `dev`). · **Date:** 2026-12-31

Why, and how the models and the noise picture work, is in samaat.io: `docs/decisions/2026-12-31-turning-models.md` and `2026-12-31-noise-and-disconnect.md`. This is what a phone needs differently.

## Turning

- **Sideways turns, up and down scrolls.** The first 8 px decide, and sideways has to win clearly (1.3 to 1). After that the finger keeps the one it started, so the page never jumps in the middle of a turn.
- **The outer 40 px of the screen don't turn anything.** They belong to the phone's own back gesture.
- **A second finger changes nothing.** The turn follows the first.
- **The turn button does the same without a drag**, for a screen reader and for one hand.
- **A slow phone keeps the still picture.** Samaat measures once how long one piece takes to draw. Over 34 ms, a turn would stutter and warm the phone, so the button isn't shown either. The still picture is the same view.
- **Faster, after the first try on a real phone.** The owner's phone needed 75 ms a piece, so its earbuds stayed still. The limit stays at 34 ms. What changed: the shared code draws a moving model in about half the time (samaat.io's `2026-12-31-turning-models.md`), and the Android app is compiled with LLVM, which makes about half as many instructions of the drawing code. The speed is also taken once the drawing has got going, half a second in and as the middle one of five, not from the first four while the page is still opening. The log says what it found: "One piece takes … ms on this phone, so they turn". How fast that phone is now is still to be read there.
- **At rest and out of sight nothing is drawn.** Leaving the page stops a turn on its way.
- **The shapes stay packed in the app** beside the pictures. One is written out when its model is first shown.

## A bud that isn't in use is in the case

The owner: "If one is connected, show one outside the box. If two are connected, show both outside the box." When to move a bud is the shared code's decision (`BudPlacement`): only what the earbuds report counts, a bud comes out at once, and it goes back when they still say so after 3 seconds. On the phone:

- **ParadoX-E:** a charging bud is in the case. A bud without a level while the other one has a level counts as not connected; that is inferred, and still to be seen on a real pair.
- **The Quantum Zbuds** report one level for the pair, so both stay outside while they are connected.
- Earbuds that aren't connected to this phone are both in the case.
- The words are shorter than on the desktop, "Right · in the case", because the three levels share a phone's width. A screen reader hears the whole of it.
- On a slow phone the picture stays, whose case is drawn empty. There the bud stays on its ring and only the words change.

## Noise control

The desktop's picture of the sound over one row of keys, with keys as tall as a thumb needs. In a narrow row the signs go and the words stay, and four modes still fit at 320 px. The list keeps the keys without the picture: there it is a shortcut. A failed change says so on the page, with Try again, and on the list.

A pair that is being tried again, or that Samaat gave up on, now says that instead of "unavailable".

## Disconnect

"Connected" under the earbuds opens a sheet from the bottom, with one button near the thumb. Back, the scrim and the cross close it.

| Phone | What the sheet offers | Why |
|---|---|---|
| Android that allows it | Disconnect | The call is hidden from apps, and most phones refuse it. Samaat asks once, with an address no device has, and believes the answer. |
| Other Android | "Open Bluetooth settings", then it waits and closes by itself | Android 11 and newer keep the call for the system's own apps. |
| iPhone | Where to tap in Control Centre | Apple lets no app end the link, or open Control Centre. |

When the call is refused, Samaat goes to the settings at once. It used to wait 8 seconds first for a disconnect that couldn't come.

## Trying again by itself (Android)

The rest of what samaat.io's `DriverRetrySchedule` did for Windows: a driver that didn't open while the earbuds are connected is tried again after 5, 15 and 45 seconds, and no more. A reconnect starts over, and also opens a driver again whose session ended with the connection.

## Version

Android's version now comes from the shared code: 1.3.0, and 10300 as the number an update is told by. It said 0.1.0 before, whatever the app itself showed in Settings.

## Not verified

Everything here ran in the simulator and in tests, and the Android and iPhone apps are built by CI. Left for a real phone: how the turn feels and how fast it is, the back gesture beside it, TalkBack and VoiceOver, whether the phone lets Samaat disconnect, a bud that goes into its case, and the tries on real earbuds.
