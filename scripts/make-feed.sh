#!/bin/bash
# Writes update.json, the file installed copies of Sparehost read once a day. Run it on Ubuntu; it changes nothing else.
# Usage: scripts/make-feed.sh NOTES.md DEB SIGNATURE [DEB SIGNATURE] [--key PUBLIC_KEY.pem] [--base ADDRESS] [--out FILE]
#   NOTES.md    what is new; its lines that start with "- " become the list
#   SIGNATURE   a file with what Sparkle's sign_update printed for that .deb: sparkle:edSignature="…" length="…", or only the base64
#   --base      where the .deb files will be; GitHub's release of that version if left out
# A signature that doesn't fit its .deb stops it, so a feed that came out can be published.
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
KEY=$ROOT/packaging/update-key.pem BASE='' OUT=$ROOT/dist/update.json
words=()
while [ $# -gt 0 ]; do
    case $1 in
        --key) KEY=$2; shift 2 ;;
        --base) BASE=$2; shift 2 ;;
        --out) OUT=$2; shift 2 ;;
        *) words+=("$1"); shift ;;
    esac
done
[ ${#words[@]} = 3 ] || [ ${#words[@]} = 5 ] || { sed -n '3,6p' "$0" >&2; exit 2; }
NOTES=${words[0]}
grep -q '^- ' "$NOTES" || { echo "$NOTES has no lines that start with \"- \"." >&2; exit 1; }

WORK=$(mktemp -d)
trap 'rm -rf "${WORK:?}"' EXIT
VERSION='' entries=()
for i in 1 3; do
    [ "$i" -lt ${#words[@]} ] || break
    deb=${words[$i]} said=${words[$((i + 1))]}
    [ "$(dpkg-deb -f "$deb" Package)" = sparehost ] || { echo "$deb isn't Sparehost." >&2; exit 1; }
    version=$(dpkg-deb -f "$deb" Version) arch=$(dpkg-deb -f "$deb" Architecture)
    [ -z "$VERSION" ] || [ "$VERSION" = "$version" ] || { echo "The two packages have different versions: $VERSION and $version." >&2; exit 1; }
    VERSION=$version
    # The key inside the package must be the one this feed is checked with: a test-key package never goes into a real feed.
    dpkg-deb --fsys-tarfile "$deb" | tar -xO ./usr/share/sparehost/update-key.pem | cmp -s - "$KEY" \
        || { echo "$deb has another update key inside than $KEY." >&2; exit 1; }
    signature=$(sed -nE 's/.*edSignature="([^"]+)".*/\1/p' "$said")
    [ -n "$signature" ] || signature=$(tr -d '[:space:]' < "$said")
    printf %s "$signature" | base64 -d > "$WORK/signature" || { echo "$said isn't a signature." >&2; exit 1; }
    openssl pkeyutl -verify -pubin -inkey "$KEY" -rawin -in "$deb" -sigfile "$WORK/signature" >/dev/null 2>&1 \
        || { echo "The signature in $said doesn't fit $deb." >&2; exit 1; }
    entries+=("$arch" "${BASE:-https://github.com/badsoorat/sparehost-ubuntu/releases/download/v$version}/$(basename "$deb")" "$(stat -c %s "$deb")" "$(sha256sum "$deb" | cut -d' ' -f1)" "$signature")
done

mkdir -p "$(dirname "$OUT")"
python3 - "$OUT" "$VERSION" "$NOTES" "${entries[@]}" <<'PY'
import json, sys
out, version, notes, *rest = sys.argv[1:]
packages = {arch: {"url": url, "size": int(size), "sha256": sha, "signature": signature}
            for arch, url, size, sha, signature in zip(*[iter(rest)] * 5)}
lines = [line[2:].strip() for line in open(notes, encoding="utf-8") if line.startswith("- ")]
with open(out, "w", encoding="utf-8") as file:
    json.dump({"format": 1, "version": version, "notes": lines, "packages": packages}, file, ensure_ascii=False, indent=2)
    file.write("\n")
PY
echo "$OUT: version $VERSION for $(printf '%s\n' "${entries[@]}" | awk 'NR % 5 == 1' | paste -sd' ')"
[ ${#words[@]} = 5 ] || echo "Only one kind of computer is in it. The other kind will be told this version isn't out for it yet."
