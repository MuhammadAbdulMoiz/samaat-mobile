# Desktop parity

What the phone app has of the desktop app (`external/samaat.io/src/Samaat.App`), page by page. Checked on 2026-11-06, and again for the changes of 2026-12-30 and 2026-12-31, against the desktop's integration branch (then `feature/ui-redesign`, now `dev`) at v1.1.0 (`4932ec7`).

**Done**: on the phone, with the desktop's wording. **N/A**: doesn't apply to a phone, or Android doesn't allow it. The iPhone app has the same pages; what Apple blocks there is in [IPHONE.md](IPHONE.md). Every desktop page that makes sense on a phone is there; one card is marked "Not yet". Ported desktop code (diagnostics, capability wording, multipoint, accent palette) names its source file in a header comment; moving it into shared code is a desktop follow-up.

## Overview

| Desktop | Phone | Notes |
|---|---|---|
| Device artwork with the battery ring, split pictures per bud and case, "Change look" with colours, your own photo and every model | Done | Same `devices/` pictures and choices; on the phone each level of the menu takes the list's place. |
| The model turns: drag it, or the turn button | Done | One finger, sideways; up and down still scrolls the page. The button is for a screen reader and for anyone who'd rather not drag. A slow phone keeps the still picture. |
| A bud that isn't in use stands in the case, and comes out when it connects | Done | By what the earbuds report, with the shared `BudPlacement`. Its place in fewer words: "Right · in the case". |
| "Connected" under the name opens Disconnect | Done | A sheet from the bottom. Where the phone lets no app end the link, it says where to tap, and on Android opens that page. |
| Battery tiles: left, right, case, with low and critical in words | Done | |
| "Overall" tile, renamed "Lowest bud" (owner decision) | Done | The list shows it beside each device: the lowest bud when a bud reports a level, the combined level when that is all there is. |
| Battery caption naming every piece without a level | Done | Same rule (the phone's `BatterySummary`). |
| Refresh battery ("Ask the device for fresh battery levels") | Done | Under the earbuds; off while disconnected. |
| The OS battery level when no protocol reports one | Done | Android's own HFP level (and its battery broadcast) fills in whenever the driver reports nothing, like the desktop's Windows level. |
| Battery over time, with a guess at the time left | Not yet | The desktop runs all day and can watch the level; the phone app would have to keep its own history. |
| Noise control row and Links row leading to their tabs | Done | The phone shows both on the device page, and noise control on the list too. |

## Sound

| Desktop | Phone | Notes |
|---|---|---|
| Noise control: a picture of the sound over one row of keys | Done | A new choice is an outline until the earbuds confirm it; one that failed says so, with Try again. The list has the keys without the picture. |
| Noise cancelling on/off switch for single-mode models | Done | |
| "Noise control unavailable" with the reason | Done | Was hidden on the phone before. |
| Noise cancelling strength and ambient sound level sliders | Done | Newest value wins while dragging, as on the desktop. |
| Extras: wind noise reduction, conversation awareness | Done | |
| Controls off while disconnected or read-only | Done | The line under the modes says when a model is read-only or was never tried on a real pair. |
| JBL and QCY models, found over Bluetooth LE | Done | Android 12 and newer: older versions want the location permission for it, which Samaat doesn't ask for. |
| Equalizer presets stored on the earbuds, with their curves | Done | A curve only when the earbuds report the gains. |
| "Equalizer unavailable" with the reason | Done | Was hidden on the phone before. |
| Share audio (several outputs, delay, "Switch here") | N/A | Windows audio routing (WASAPI); Android has no equivalent for apps. |

## Links

| Desktop | Phone | Notes |
|---|---|---|
| This computer: connect, disconnect, Bluetooth settings | Done | "Connected" on the device page opens Disconnect, and Connect takes its place afterwards; a swipe on the list does either. Also Bluetooth settings from the empty state and banner. Android may ask for one tap in its output picker. |
| Your phone: pair, move the earbuds, bring them back, with the picture of where they are | Done | The phone's mirror: Computer tab (pair by code) and "Move to computer" / "Bring to this phone" on the device page. |
| Devices: multipoint switch and the hosts the earbuds report | Done | Device page, "Devices" panel: switch, hosts with this phone marked, Switch / Disconnect; off while disconnected. |
| "How links work" explainer | Done | Closed by default, as on the desktop. |

## Diagnostics

| Desktop | Phone | Notes |
|---|---|---|
| Recognition, features available, capability list | Done | "Diagnostics" at the bottom of the device page. |
| Copy report | Done | Includes the recent log lines; the phone now logs through the shared `SamaatLog`. |
| Technical details (Bluetooth services, IDs) | Done | Closed by default. |
| Event log | Done | Closed by default. |

## Help

| Desktop | Phone | Notes |
|---|---|---|
| Help page with search | Done | The ? on every tab. The answers are shared, with the phone's own where they differ. |
| Keyboard shortcuts, keys shown while Ctrl or Alt is held | N/A | On the phone a swipe on the list connects or disconnects. |
| Several messages in one pile | N/A | The phone shows one message at a time. |
| Whose work is inside, in About | Done | Same list. |

## Settings

| Desktop | Phone | Notes |
|---|---|---|
| Appearance: mode (System, Light, Dark) | Done | Settings tab. Dark by default, as on the desktop. |
| Appearance: accent | Done | Lime, Emerald, Ice, Mono. |
| Reduce motion | Done | A switch in Settings; follows Android's "Remove animations" until it is changed. |
| Text size | Done | Follows Android's font size (Avalonia 11.3 doesn't, so the phone scales its type ramp), up to twice the size without cutting words. |
| About: logo, version, GPL notice, Licence and Source code links | Done | Settings tab; links go to the GPL text and this repo. |
| Phone pairing, paired phones, Forget (asks first) | Done | Computer tab: pair, "Forget this computer". |
| Battery alerts: low and critical thresholds, include the case | Done | The device page's low and critical states follow them at once. |
| System notifications | Done | Android notification channel "Battery alerts"; Samaat asks for notification permission only while this is on. |
| Layouts (Studio, Focus, Glance), device list filter | N/A | Window layouts; the phone has one screen size and lists the paired earbuds. |
| Keep running in the tray, start with Windows | N/A | Windows only. The phone keeps the computer link alive with a foreground service. |
