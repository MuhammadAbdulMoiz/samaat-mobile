# The phone app's second look, 2026-12-30

**Status:** branch `claude/samaat-improvements`, into `main`. Needs samaat.io's branch of the same name merged into `dev` first. · **Date:** 2026-12-30

Why, and the shared parts (lit drawings, stronger rings, equalizer curves, telling earbuds from headsets), are in samaat.io's record, `docs/decisions/2026-12-30-second-look.md`. This is what changed on the phone.

## Fixed

| Problem | Fix |
|---|---|
| The move picture and the computer's list showed the wrong kind of device | Earbuds for earbuds, headphones for headsets |
| The first time a device page opened, it jumped in without its slide: building the page took longer than the slide lasts | The movement starts once the page is laid out |
| Long messages were cut at a fixed width | They use the width there is |
| A refused noise mode said so on the device page only | It also says so on the list, where the choice was made |
| With the earbuds away, their last levels read as current ("In use", "Each level is reported by the earbuds") | "The last levels this phone read", and no "In use" |
| Licence and Source code were underlined text | Quiet buttons |

## Changed

- **Device page:** each earbud inside its own battery ring, with the case under them; the separate battery card is gone, since it repeated the numbers. Noise control is one row of four pictures.
- **List:** a battery ring around each device's picture, and noise control on the card, so changing it doesn't need the device page.
- **Equalizer:** presets are tiles with the curve the earbuds report.
- **Settings:** System, Light and Dark side by side as small pictures.
- **Empty pages:** no earbuds, no computer, and Bluetooth off each show a picture, the steps, and the button that fixes it.

## Left out

**A home screen widget.** It needs native Android code (an `AppWidgetProvider` with its own layout) that can't be built or tried on the machine this was written on.

## Not verified

A real phone, TalkBack, and real earbuds. Checked against the simulator at 320, 360 and 412 px wide, light and dark, with worst-case names and levels. The APK is built by CI.
