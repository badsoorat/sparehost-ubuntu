# Notices

## Sparehost for the Mac and terminal-mac

This is the Ubuntu edition of [Sparehost](https://github.com/badsoorat/sparehost), which began as
[terminal-mac](https://github.com/govijr/terminal-mac) by Govijr, under the MIT licence kept in [LICENSE](LICENSE).
The command's words, the machine files, the helpers that run inside a machine and the wording follow the Mac app.

## What is inside the package

- The [.NET](https://github.com/dotnet/runtime) runtime, MIT licence.
- [Gir.Core](https://github.com/gircore/gir.core), the bridge to GTK 4 and libadwaita, MIT licence.
- [Protocol Buffers](https://github.com/protocolbuffers/protobuf) (BSD 3-Clause) and
  [gRPC for .NET](https://github.com/grpc/grpc-dotnet) (Apache 2.0), used to talk to Google's Android Emulator.
- Code generated from `emulator_controller.proto` of the Android Open Source Project, Apache 2.0. The file is in
  `src/Sparehost.Engine/Android/Protos/` with its own notice.

The package's `copyright` file (`packaging/copyright`) lists each with its licence text.

## What Sparehost uses from your system

GTK 4, libadwaita, QEMU with KVM and its firmware, swtpm, OpenSSL, polkit and adb come from Ubuntu's own packages.
They are not copied into Sparehost.

## What Sparehost downloads, and from where

- Ubuntu: Canonical's cloud image from `cloud-images.ubuntu.com`, checked against Canonical's own checksum list.
- Android: Google's Android Emulator and system images from Google's own servers, checked against Google's list,
  only after you have read and accepted Google's terms.
- Windows: only from Microsoft's own servers, or your own disc file. Windows' drivers for virtual hardware come from
  the [virtio-win](https://github.com/virtio-win/virtio-win-pkg-scripts) project's own disc on `fedorapeople.org`,
  each file checked against a checksum kept in Sparehost.
- Updates: from this repository's releases, each checked against Sparehost's update key before it is installed.

## Trademarks

Ubuntu is a trademark of Canonical Ltd. Android and Google Play are trademarks of Google LLC. Windows is a trademark
of the Microsoft group of companies. Mac, macOS and iOS are trademarks of Apple Inc. Sparehost is not made by, or
affiliated with, any of them.
