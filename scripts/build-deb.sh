#!/bin/bash
# Builds the package. Run it on Ubuntu with the .NET 10 SDK; either computer builds both kinds.
# Usage: scripts/build-deb.sh arm64|amd64 [--test-key PUBLIC_KEY.pem] [--version X]
#   --test-key  the package takes updates signed with this key instead of Sparehost's (for a test feed; never publish it)
#   --version   instead of the one in Directory.Build.props
# Result: dist/sparehost_VERSION_ARCH.deb
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$PWD

ARCH=${1:-}; shift || true
case $ARCH in arm64) RID=linux-arm64 ;; amd64) RID=linux-x64 ;; *) echo "Usage: $0 arm64|amd64 [--test-key PUBLIC_KEY.pem] [--version X]" >&2; exit 2 ;; esac
KEY=packaging/update-key.pem TEST=
VERSION=$(sed -nE 's/.*<Version>(.*)<\/Version>.*/\1/p' Directory.Build.props)
while [ $# -gt 0 ]; do
    case $1 in
        --test-key) KEY=$2 TEST=yes; shift 2 ;;
        --version) VERSION=$2; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ $VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?$ ]] || { echo "The version must look like 1.2.3 (or 1.2.3.4 for a fix), not $VERSION." >&2; exit 1; }
openssl pkey -pubin -in "$KEY" -noout

umask 022
DIST=$ROOT/dist
# A package with a test key says so in its name, so it can't be published by mistake.
OUT=$DIST/sparehost_${VERSION}_$ARCH${TEST:+-TESTKEY}.deb
STAGE=$(mktemp -d)
trap 'rm -rf "${STAGE:?}"' EXIT
TREE=$STAGE/tree
APP=$TREE/usr/lib/sparehost
mkdir -p "$DIST" "$APP"

# Not trimmed: Gir.Core finds its classes by name. PathMap keeps this computer's folders out of the program.
dotnet publish src/Sparehost -c Release -r "$RID" --self-contained -o "$APP" -p:Version="$VERSION" \
    -p:DebugType=embedded -p:PathMap="$ROOT=/sparehost" -nologo -v quiet
[ -x "$APP/sparehost" ] || { echo "The program wasn't built." >&2; exit 1; }
find "${APP:?}" -maxdepth 1 -type f \( -name createdump -o -name '*.pdb' -o -name '*.xml' \) -delete

file() { install -D -m "$1" "$2" "$TREE/$3"; }
file 644 packaging/io.github.badsoorat.sparehost.desktop usr/share/applications/io.github.badsoorat.sparehost.desktop
file 644 packaging/io.github.badsoorat.sparehost.install-update.policy usr/share/polkit-1/actions/io.github.badsoorat.sparehost.install-update.policy
file 755 packaging/install-update usr/libexec/sparehost/install-update
file 644 "$KEY" usr/share/sparehost/update-key.pem
file 644 packaging/copyright usr/share/doc/sparehost/copyright
# .NET's own list of the code inside it; it comes with the runtime that was just published.
PACK=$(ls -d "${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.$RID"/*/ 2>/dev/null | sort -V | tail -1)
[ -f "${PACK}THIRD-PARTY-NOTICES.TXT" ] || { echo "The .NET runtime's THIRD-PARTY-NOTICES.TXT wasn't found." >&2; exit 1; }
file 644 "${PACK}THIRD-PARTY-NOTICES.TXT" usr/share/doc/sparehost/dotnet-THIRD-PARTY-NOTICES.TXT
file 644 "${PACK}LICENSE.TXT" usr/share/doc/sparehost/dotnet-LICENSE.TXT
file 644 packaging/lintian-overrides usr/share/lintian/overrides/sparehost
mkdir -p "$TREE/usr/share/icons" "$TREE/usr/share/metainfo" "$TREE/usr/bin"
cp -r src/Sparehost/Assets/icons/hicolor "$TREE/usr/share/icons/"
ln -s ../lib/sparehost/sparehost "$TREE/usr/bin/sparehost"
WHEN=${SOURCE_DATE_EPOCH:-$(date +%s)}
sed -e "s/@VERSION@/$VERSION/" -e "s/@DATE@/$(date -u -d "@$WHEN" +%F)/" packaging/io.github.badsoorat.sparehost.metainfo.xml.in \
    > "$TREE/usr/share/metainfo/io.github.badsoorat.sparehost.metainfo.xml"
MAINTAINER="badsoorat <badsoorat@users.noreply.github.com>"
gzip -9n > "$TREE/usr/share/doc/sparehost/changelog.gz" <<EOF
sparehost ($VERSION) stable; urgency=medium

  * What is new:
    https://github.com/badsoorat/sparehost-ubuntu/releases/tag/v$VERSION

 -- $MAINTAINER  $(LC_ALL=C date -u -d "@$WHEN" -R)
EOF

find "$TREE" -type d -exec chmod 755 {} +
find "$APP" -type f -exec chmod 644 {} +
chmod 755 "$APP/sparehost"

# packaging/depends.txt, for this kind of computer: "a, b, c".
wants() {
    sed -E 's/#.*//; s/[[:space:]]+$//' packaging/depends.txt | awk -v arch="$ARCH" -v kind="$1" '
        /^$/ { next }
        { want = "depends"; line = $0 }
        line ~ /^recommends: / { want = "recommends"; sub(/^recommends: /, "", line) }
        line ~ /^(arm64|amd64): / { if (index(line, arch ": ") != 1) next; sub(/^[a-z0-9]+: /, "", line) }
        want == kind { printf "%s%s", sep, line; sep = ", " }'
}
mkdir "$TREE/DEBIAN"
install -m 755 packaging/postrm "$TREE/DEBIAN/postrm"
cat > "$TREE/DEBIAN/control" <<EOF
Package: sparehost
Version: $VERSION
Architecture: $ARCH
Maintainer: $MAINTAINER
Installed-Size: $(du -k -s --apparent-size --exclude DEBIAN "$TREE" | cut -f1)
Depends: $(wants depends)
Recommends: $(wants recommends)
Section: admin
Priority: optional
Homepage: https://github.com/badsoorat/sparehost-ubuntu
Description: separate desktops and phones on this computer
 Sparehost makes and runs virtual machines: Ubuntu and Windows desktops, and
 Android phones, each in its own tab. A new machine sets itself up, with no
 installer screens.
 .
 Scripts and agents can make and use machines too, with the sparehost command.
EOF
(cd "$TREE" && find usr -type f -print0 | sort -z | xargs -0 md5sum > DEBIAN/md5sums)

SOURCE_DATE_EPOCH=$WHEN dpkg-deb --root-owner-group -Zxz --build "$TREE" "$OUT" >/dev/null
[ -z "$TEST" ] || echo "This package has a TEST update key in it. Don't publish it."
echo "$OUT ($(du -h "$OUT" | cut -f1))"
