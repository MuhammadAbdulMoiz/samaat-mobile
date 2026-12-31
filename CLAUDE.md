# Working on Samaat for the phone

Read before you change something:

- **Any screen:** `external/samaat.io/docs/design/app-rules.md` (the owner's rule book, rule by rule, for both apps) and `external/samaat.io/docs/design/ui-audit.md` (the look and what moves).
- **What the phone has of the desktop:** [docs/parity.md](docs/parity.md). Update it with every change to either.
- **Licences, tests and drivers:** `external/samaat.io/CONTRIBUTING.md`.

What goes wrong most often:

- This repository is public. No Bluetooth addresses, names or keys, not even in a test or a picture.
- `external/samaat.io` is a submodule. Shared colours, controls and help live there: change them in samaat.io first, then move the pin.
- Targets are 44 px or more, spacing sits on a 4 px grid, and text must survive twice the size. Tests check.
- A gesture is never the only way to do something, and everything that moves stops with "Reduce motion".
- Before you call a screen done, run it in the preview, use it from start to end and try to break it. Say what still needs a real phone.
- Run the tests for what you changed, and the whole suite once at the end. Push once per pull request.
