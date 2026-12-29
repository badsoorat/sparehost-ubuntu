#!/bin/sh
# Every unit test. They need no network, no KVM and no screen. More words go to `dotnet test`, such as --filter "FullyQualifiedName~Updates".
set -eu
cd "$(dirname "$0")/.."
# Some tests ask how much space is free. Ubuntu 26.04 keeps /tmp in memory, which is too small for the answer they need.
export TMPDIR="${TMPDIR:-/var/tmp}"
exec dotnet test tests/Sparehost.Engine.Tests "$@"
