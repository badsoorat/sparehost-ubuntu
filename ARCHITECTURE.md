# How Sparehost for Ubuntu is put together

Sparehost makes and runs virtual machines: Ubuntu, Android and Windows 11 on this computer. It is the Linux sibling of
Sparehost for Mac and keeps the Mac app's files, command line and words, so a person or an agent who knows one knows
the other.

## Layout

| Folder | What it is |
|---|---|
| `src/Sparehost.Engine/` | Everything that is not a window: machines, downloads, setup, the command line. No GTK. Meant to run on Windows too. |
| `src/Sparehost.Engine/Contracts.cs`, `Kinds.cs` | The shared contract and the list of kinds. |
| `src/Sparehost.Engine/Core/` | Names and sizes, settings and switches, the mailbox, the library, driving a screen. |
| `src/Sparehost.Engine/Cli/` | The command line: `ls`, `create`, `start`, `stop`, `status`, `settings`, `set`, `action`, `updates`. |
| `src/Sparehost.Engine/Qemu/` | Ubuntu and Windows machines on QEMU + KVM: the command line for QEMU, its control line (QMP), its screen (VNC on a socket), lines to the helpers inside. |
| `src/Sparehost.Engine/Android/` | Android phones on Google's Android Emulator. |
| `src/Sparehost.Engine/Updates/` | Checking for a new version, checking its signature, handing it to the installer. |
| `src/Sparehost/` | The app: GTK 4 + libadwaita (Gir.Core). `Program.cs` starts the app with no arguments and the command line with any. |
| `guest/` | The small helpers that run inside an Ubuntu machine (Python). |
| `packaging/`, `scripts/` | The .deb, the desktop file, the update helper, build and release scripts. |
| `tests/Sparehost.Engine.Tests/` | Unit tests, one folder per engine area. |

One program, `sparehost`. With no arguments it is the app; with arguments it is the command line.

## Decisions

1. **Files on disk are the Mac app's.** Root: `SPAREHOST_HOME`, else `$XDG_DATA_HOME/sparehost` (`~/.local/share/sparehost`).
   `machines/NAME/machine.json` has the same keys. Downloads go to `cache/` in the root. A machine's folder holds
   `runtime.lock`, `runtime.log`, `host-control/` (the mailbox), `exchange/` (screenshots), `thumbnail.png`.
   Sockets live in a short folder: `$XDG_RUNTIME_DIR/sparehost/` (a socket's path may be at most 107 bytes).
2. **One owner per running machine.** The process that starts a machine owns it: the app, or `sparehost start NAME`
   (which leaves a small owner process behind). Every other command reaches it through the mailbox in the machine's
   folder: a request file in, a reply file out. The owner holds `runtime.lock` (flock) while the machine is on.
3. **The app makes a machine by running `sparehost create ...` as its own process** and reading its progress lines
   (`Say` in the contract). So a setup is the same from the app and from a terminal, and survives the window closing.
4. **Desktops run on QEMU with KVM.** arm64 computers run arm64 guests (`qemu-system-aarch64 -machine virt`), x64
   computers run x64 guests (`qemu-system-x86_64 -machine q35`). QEMU comes from Ubuntu's own packages. No network
   ports are opened: the screen is VNC on a unix socket, control is QMP on a unix socket, and the helpers inside talk
   over virtio-serial ports (`io.sparehost.clipboard`, `io.sparehost.agent`) that end in unix sockets here.
   Network for the machine is QEMU's user-mode network (no root, no bridge).
5. **Disks are qcow2** (`disk.qcow2`): Canonical's image is used as it comes and grown with `qemu-img resize`.
6. **Ubuntu sets itself up** from Canonical's cloud image plus a seed disk (cloud-init), as on the Mac: no installer
   screens. The seed disk is written by our own code (no extra tools).
7. **Keys are Linux evdev codes** everywhere in the engine (`IScreen.Key`). GTK gives them (keycode - 8); QEMU's VNC
   takes them as scan codes; the emulator takes them as they are.
8. **The screen is plain pixels** (`IScreen.CopyFrame`), so any toolkit can draw it. The engine never draws.
9. **Clipboard** goes through `IHostClipboard`. The app supplies the real one; `SPAREHOST_CLIPBOARD_TEST` swaps in a
   private one for tests (the Mac app has the same switch). Text and pictures; files never cross.
10. **Android** uses Google's own Android Emulator, downloaded from Google by the person's own computer after they
    agree to Google's terms (we never ship Google's files). No window of its own: its screen comes over its gRPC line.
11. **macOS and iPhone** machines are made and run by tools the person installs themselves: `reims-ctl` and
    `vphone-linux` (`src/Sparehost.Engine/Apple/`: `MacKind`, `IPhoneKind`). Sparehost only gives them commands and reads
    their answers; the screens are in the tools' own windows. Intel and AMD only. Experimental. Never started on a real PC.
12. **Updates**: the app checks a feed once a day, downloads the new .deb, checks its Ed25519 signature, and installs
    it when the app quits, through a small helper that only installs a correctly signed Sparehost package.
