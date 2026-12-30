# Every earbud its own picture on the phone, 2026-12-30

**Status:** branch `claude/earbud-pictures`, into `main`, after the Bluetooth link, the rule book round and the iPhone app it is built on. Needs samaat.io's branch of the same name merged into `dev` first. · **Date:** 2026-12-30

Why, how the pictures are drawn, and what is not settled about the seven older photos are in samaat.io's record, `docs/decisions/2026-12-30-earbud-pictures.md`. This is what the phone does with them.

## Decided

- **The same pictures and choices as the desktop.** The menu comes from the shared code. A phone has no room for menus beside menus, so a maker or "Another model" takes the list's place, with a way back.
- **The pictures stay packed in the app.** The APK holds one copy and reads each picture from there when it is shown. Only the small description files are unpacked at the first start. The set adds about 16 MB.
- **Your own photo stays on the phone.** The phone's own picker opens it, so Samaat needs no permission for your photos. It keeps a small copy, which "Remove your photo" deletes. iPhone photos in HEIC can't be read, and Samaat says so.
- **The buds rise out of the case when they connect**, as on the desktop. Not at start, and not with animations turned off.

## Checked

`LookTests`, `MobileTests` and `MotionTests`, and the pages looked at in the simulator, light and dark.

## Not verified

A real phone, its photo picker, and the first start of an installed app, where the pictures are read from the package.
