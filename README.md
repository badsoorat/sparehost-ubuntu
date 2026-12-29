# Sparehost for Ubuntu

Virtual machines in tabs, for Ubuntu 24.04 and 26.04. One window, one tab per machine, and a `sparehost` command that
does nearly everything the window does. It is the Ubuntu edition of [Sparehost for the Mac](https://github.com/badsoorat/sparehost).

Version 0.1.0 is a first release. Read "What was tested" before you rely on it.

## What it does

- **Ubuntu machines.** Pick 26.04 or 24.04 and press Create. Sparehost downloads Canonical's own image, installs it
  with no window and no questions, and signs in by itself.
- **Android phones** on Intel and AMD computers, with Google's own Android Emulator and Google Play. You read and
  accept Google's terms in the window first. Google has no emulator for Arm computers running Linux, so Sparehost
  says so there.
- **Windows 11 machines** from your own Windows disc file (or Microsoft's download), installed hands-off, with the
  security chip and Secure Boot that Windows 11 asks for. You need your own licence.
- **macOS and iOS** machines need a Mac. The window says so and points to the Mac app.
- Per machine: shared clipboard (text and pictures) while it is open in the window, sound, microphone (off until
  you turn it on), memory and storage, "passwordless" and "keep awake" switches. A phone's camera uses this
  computer's webcam.
- Updates: checked once a day, installed when you quit. Each one is signed, and only a correctly signed, newer
  Sparehost package is ever installed.
- Ubuntu and Windows machines talk to Sparehost over private sockets in your own folders. An Android phone also uses
  ports that only this computer can reach, as Google's emulator needs.

## What was tested

Tested by the maker on one computer: Ubuntu 26.04 on an Arm processor, itself running as a virtual machine.

| | State in 0.1.0 |
|---|---|
| Ubuntu 26.04 machine on an Arm computer | Made, started, used through the window and the command line |
| The package on Ubuntu 26.04, Arm | Installed with `apt`, started |
| The package on Ubuntu 24.04, Arm | Installed with `apt` and the command run in a 24.04 system folder, not on a 24.04 desktop |
| Updates | A test update was found, checked and installed at quit; wrong or changed packages were refused |
| Intel and AMD computers | Built, never run |
| Android phone | Run only with a development build of Google's emulator on Arm; the Intel/AMD path was never run |
| Windows 11 machine | Built and unit-tested; no Windows was ever installed with it |
| Ubuntu 24.04 as the machine's own system | Never run |
| Shared clipboard | Computer to machine: seen working in the window, with the real desktop clipboard. Machine to computer: worked in tests with a stand-in clipboard; with the real desktop clipboard it was only tried by command, and the desktop refused it (it wants a real key or mouse press first). After such a refusal, copies from the computer stop crossing until the next copy made inside the machine |
| Sound, microphone, webcam | The devices are there; no sound was listened to, no microphone or webcam was tried |
| Mouse wheel inside a machine | Sent, never seen to scroll |
| An update signed with the real key, from this page | Tried after 0.1.0 was published: an older build found 0.1.0 here, checked it and installed it when the app quit, with no password |
| Logging out with a machine running | The app holds the logout back, and when told to end it shuts its machines down first. Tried by ending the app's processes; a real logout was not tried |

## Install

Download the `.deb` for your processor from the [latest release](https://github.com/badsoorat/sparehost-ubuntu/releases/latest)
(`arm64` for Arm, `amd64` for Intel and AMD), then:

```bash
sudo apt install ./sparehost_0.1.0_arm64.deb
```

Your computer needs hardware virtualisation that your user may use (`/dev/kvm`); Ubuntu Desktop gives that to the
person signed in. Sparehost tells you in plain words when something is missing.

## The command

```bash
sparehost create work --ubuntu          # make a machine
sparehost ls                            # list them
sparehost start work                    # start it without a window
sparehost action work screenshot --output shot.png
sparehost action work type "hello"
sparehost set work memory 6             # also: storage, clipboard, sound, microphone...
sparehost settings work
sparehost stop work
sparehost updates --check
```

Answers are JSON, so scripts and AI agents can read them. `sparehost --help` lists everything.

## Build it yourself

On Ubuntu 24.04 or 26.04 with `dotnet-sdk-10.0`:

```bash
scripts/test.sh
scripts/build-deb.sh arm64
```

`ARCHITECTURE.md` explains how the parts fit.

## Credits

See [NOTICE.md](NOTICE.md).

## Licence

MIT. See [LICENSE](LICENSE).
