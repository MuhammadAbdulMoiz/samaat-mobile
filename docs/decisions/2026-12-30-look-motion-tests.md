# The phone app: movement, one picture per move, and Forget asks first, 2026-12-30

**Status:** branch `claude/samaat-improvements`, into `main`. Needs samaat.io's branch of the same name merged into `dev` first (the submodule points at it). · **Date:** 2026-12-30 · Followed by [the second look](2026-12-30-second-look.md).

The shared part (phone link order, checked text, the drawn earbuds, the movement styles) is in samaat.io's record, `docs/decisions/2026-12-30-phone-link-look-motion.md`. This is what changed on the phone.

## Fixed

| Severity | Problem | Fix |
|---|---|---|
| High | **A move the computer started and that failed showed here with a success tick.** | The phone reads the outcome the computer now sends, and shows the failure as one. |
| Medium | **"Forget this computer" ended the pairing on one tap.** | It asks first, with Keep beside it. |
| Medium | **Choosing a noise mode or an equalizer preset rebuilt every row,** so TalkBack and a keyboard lost their place each time. | The rows stay; only the marks move. |
| Low | **Pages shared one scroll position.** | A page opens at its top, and going back returns to where you were. |

## Changed

- **List:** each device shows its photo, a drawn pair of buds, or headphones, instead of headphones for everything.
- **Device page:** the picture of where the earbuds are sits on the move card. Noise control comes next, then battery, equalizer and the other devices: what you came to do is above what you look up. The large figure is hidden when the artwork already shows a level per piece.
- **Pages** open from the right and go back from the left; tabs rise in place. Only the arriving page moves.
- **Reduce motion** is in Settings. Until it is changed there, the phone's own "Remove animations" decides.
- **Switches and drop-downs** match the desktop's, at touch size. The switch's position and colour say on or off, and screen readers read its state.
- **CI** runs with a read-only token, as in samaat.io.

## Not verified

A real phone, Android's back gesture with the new page movement, TalkBack, and real earbuds. The APK is built by CI, not on the machine this was written on.
