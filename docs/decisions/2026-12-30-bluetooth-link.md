# The phone reaches the computer over Bluetooth too

**Date:** 2026-12-30 · **Status:** branch `claude/bluetooth-link`, into `main`. **Not run on a phone**

Moving earbuds needed a shared Wi-Fi. Now the two apps talk straight over Bluetooth when there is none. The link itself is shared code: [why and how](https://github.com/MuhammadAbdulMoiz/samaat.io/blob/dev/docs/modules/phone-handoff.md#two-links-wi-fi-and-bluetooth). This is what the phone needed.

## Changed

| What | How |
|---|---|
| The link | `AndroidBluetoothLink`: offers Samaat's RFCOMM service and dials the computer's, without an Android pairing. It never searches |
| When it runs | While paired, the phone waits for the computer. A connection opens for a move, or once when the app opens and Wi-Fi isn't up, and closes after a minute without use |
| Permission | None new. "Nearby devices" already covers it |
| Pairing | Computers from the phone's Bluetooth settings are listed too, marked "Over Bluetooth" |
| Words | "Connected over Wi-Fi", "Connected over Bluetooth", "Ready over Bluetooth", and the reason when neither works |

## Limits

- A phone that was paired before this version has to be on the same Wi-Fi as the computer once, with Bluetooth on, so the two learn each other's Bluetooth address.
- Phones that stop background apps may also stop the computer from reaching Samaat. Starting the move on the phone always works.

## Tested

The phone app against the real computer side over a simulated radio: pairing, moving both ways and Bluetooth off. The Android code was compiled against Android's reference assemblies; CI builds the APK.
