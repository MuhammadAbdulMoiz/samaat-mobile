# Samaat on an iPhone

The iPhone app is the same app as on Android, with less behind it, because Apple lets an app do less with earbuds. It is **not yet tried on a real iPhone**; the checklist at the end is what's left to find out.

<p>
  <img src="images/iphone-devices.png" width="24%" alt="The earbuds list on a simulated iPhone" />
  <img src="images/iphone-device.png" width="24%" alt="One pair of earbuds with each level" />
  <img src="images/iphone-computer.png" width="24%" alt="Pairing with a computer" />
  <img src="images/iphone-devices-light.png" width="24%" alt="The earbuds list in light mode" />
</p>

*From a simulated iPhone with simulated earbuds.*

## What works, and what Apple blocks

| Feature | On an iPhone | Why |
|---|---|---|
| Earbuds in use now, and the ones used before | Yes | iOS tells an app only what it's playing through, so Samaat remembers them. |
| Battery per bud, noise control, equalizer | **Only some models** (below) | They need the earbuds' own protocol over Bluetooth Low Energy. |
| Move earbuds to or from the computer | Yes, **with a tap from you**, and with Samaat open | No app may connect or disconnect headphones, and iOS pauses apps you leave. |
| Disconnect from Samaat | **No**; it says where to tap | Same reason. "Connected" on their page shows the way through Control Centre, which no app can open for you. |
| Earbuds that turn under your finger | Yes | They are drawn by Samaat itself. |
| Pair with the computer | Yes, **on the same Wi-Fi** | Samaat looks for the computer on your Wi-Fi. No change on the computer. The link straight over Bluetooth that Android has uses classic Bluetooth, which Apple keeps from apps. |
| Battery alerts | Only while Samaat is open | Same pause. |
| Share audio, change the output silently | No | No such thing for apps. |

| Earbuds | On an iPhone | How sure |
|---|---|---|
| **Audionic ParadoX-E**, other Jieli earbuds with control over Bluetooth Low Energy | Battery per bud, noise control, equalizer presets | The ParadoX-E's control was recorded over Bluetooth Low Energy on a real pair, from a computer |
| **OnePlus, OPPO, realme** (56 models in the list) | Battery and noise control | [OneBuds](https://github.com/himanshudev28/OneBuds) does it with a real OnePlus Buds 3, through the same Apple framework |
| **Soundcore** | Battery and noise control; the equalizer is shown | [OpenSCQ30](https://github.com/Oppzippy/OpenSCQ30) reaches some models this way; not every one offers it |
| **Bose** | Battery and noise control | [Bose Control](https://github.com/depau/bosectl-android) does it with real QC Ultra Earbuds (2nd gen); needs the earbuds paired with this iPhone |
| **SOUNDPEATS, MOONDROP, EarFun, Sennheiser** with Qualcomm chips | Battery and noise control | [PairFree](https://github.com/Omega-Destroyer/PairFree) has the SOUNDPEATS H3 answering this way; the others are a guess |
| **JBL** (Wave Buds 2, Tune Beam 2, Tune 230NC, Tune Buds, Tune 780NC) and **QCY** (8 models) | Battery and, on most, noise control | These use Bluetooth Low Energy everywhere, so also here |
| Any earbuds with the standard Bluetooth battery service | One battery level | A Bluetooth standard |
| Samsung Galaxy Buds, Sony, Nothing and CMF, Huawei, and earbuds with only Google Fast Pair (**realme Buds T200 Lite**) | Listed, and movable between the iPhone and the computer. No battery, no noise control. | Their control uses classic Bluetooth |

The last row speaks classic Bluetooth serial (RFCOMM). Apple opens that only to [accessories in its MFi programme](https://developer.apple.com/forums/thread/769197), through an app their maker approves. Nothing in the first six rows has been tried with Samaat on an iPhone yet.

## Install it from a Windows laptop

Get the file first: on GitHub, **Actions**, **iPhone**, the newest run with a green tick, **samaat-iphone** under Artifacts. Unzip it once; inside is `samaat-iphone-unsigned.ipa`. It isn't signed: the tool below signs it with *your* Apple account.

| Way | Costs | Lasts | Needs |
|---|---|---|---|
| **Sideloadly** (easiest) | Free | 7 days, then install again | Windows, a cable, an Apple account |
| **xtool** | Free | 7 days, then install again | The same, plus Linux on Windows (WSL) and USB passed on to it |
| Either one with a paid Apple membership | $99 a year | 1 year | [Apple Developer Program](https://developer.apple.com/programs/) |
| **TestFlight** | $99 a year | [90 days per build](https://developer.apple.com/help/app-store-connect/test-a-beta-version/testflight-overview) | The membership, and a signed build (not set up here yet) |

A free account may have [3 apps on 3 devices at a time](https://developer.apple.com/support/compare-memberships/). Both free tools ask for your Apple account's password on your laptop, so use a second Apple account made for this if you'd rather not give them your own.

### Sideloadly

1. Remove iTunes and iCloud if they came from the Microsoft Store. Install both from Apple's own site instead, then [Sideloadly](https://sideloadly.io/).
2. Connect the iPhone by cable, unlock it, and tap **Trust**.
3. Drag `samaat-iphone-unsigned.ipa` into Sideloadly, enter your Apple account, and press **Start**.
4. On the iPhone: **Settings**, **General**, **VPN & Device Management**, your account, **Trust**.
5. **Settings**, **Privacy & Security**, **Developer Mode**: turn it on. The iPhone restarts.
6. Open Samaat, and allow Bluetooth.

Before the 7 days are over, do step 3 again with the same account, or tick Sideloadly's automatic refresh. Your pairings stay.

### xtool

[xtool](https://github.com/xtool-org/xtool) also builds iPhone apps without a Mac, but only ones written in Swift; Samaat is C#, so here it only installs. In Ubuntu on WSL, after its [setup for Windows](https://github.com/xtool-org/xtool/blob/main/Documentation/xtool.docc/Installation-Linux.md) (WSL, USB passthrough, `usbmuxd`, the xtool download; Swift and Xcode aren't needed just to install):

```bash
xtool auth login
xtool install samaat-iphone-unsigned.ipa
```

Then steps 4 to 6 above.

## The App Store and TestFlight

Installing it on your own iPhone, as above, is fine. Offering it to others through Apple isn't, as things stand, and the reason is the licence, not the app:

- Samaat is GPL-3.0, and so is code in it that other people wrote: the drivers for Samsung, Soundcore, OnePlus/OPPO/realme, Huawei/Honor, Nothing/CMF, and parts of EarFun and MOONDROP ([the list](https://github.com/MuhammadAbdulMoiz/samaat.io/blob/dev/THIRD_PARTY_NOTICES.md)).
- Apple [requires](https://www.apple.com/legal/internet-services/itunes/dev/minterms/) that each person's licence is "non-transferable" and limited to Apple's own devices and usage rules. The GPL forbids adding such limits. The Free Software Foundation, which wrote the GPL, [holds that the two conflict](https://mailman.videolan.org/pipermail/vlc-devel/2010-November/077059.html).
- The holder of the copyright may allow it anyway, as [Signal does](https://signal.org/blog/license-update/) for its code. Samaat's owner can do that for Samaat's own code, but not for other people's.

Two ways out: ask those projects for that permission, or make an iPhone edition without their code. The ParadoX-E, Bose, JBL, QCY, SOUNDPEATS and Sennheiser drivers come from Samaat itself or MIT-licensed projects. TestFlight is the same question, since Apple hands out the copies there too. This is a reading of the licences, not legal advice.

## Try it

Do this once on a real iPhone and write down what differs:

- [ ] Samaat opens, asks for Bluetooth, and shows the earbuds that are playing.
- [ ] ParadoX-E: both bud levels show within about 10 seconds.
- [ ] ParadoX-E: noise cancelling, transparency and off each change what you hear.
- [ ] ParadoX-E: an equalizer preset changes the sound.
- [ ] Computer page: allow the local network. With **Pair a phone** open on the computer, the computer shows within about 10 seconds, and both show the same code.
- [ ] Move from the computer to the iPhone: a message says what to tap, and closes by itself once they play here.
- [ ] Move back: the message asks to disconnect them, then the computer connects.
- [ ] Leave Samaat for a minute and come back: the computer and the battery return.

The computer gives the iPhone 17 seconds for its tap, then takes the earbuds back.

## Build

The **iPhone** workflow builds it on GitHub's Mac, runs it on a simulated iPhone and keeps pictures of each page. On a Mac with the Xcode version named in [`iphone.yml`](../.github/workflows/iphone.yml):

```bash
dotnet workload install ios --version <WORKLOADS in iphone.yml>
dotnet build src/Samaat.iOS -c Release -r ios-arm64 -p:EnableCodeSigning=false
```

Most of the iPhone's logic is in `src/Samaat.Platform.Apple`, which builds and is tested on any computer. `src/Samaat.iOS` only wraps Apple's frameworks.
