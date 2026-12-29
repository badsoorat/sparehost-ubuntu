#!/bin/sh
# The public update key as openssl reads it. Usage: make-update-key.sh RAW_KEY_IN_BASE64 > packaging/update-key.pem
# Sparkle (the Mac app's updater) writes an Ed25519 public key as its bare 32 bytes. A PEM file is those same bytes behind the
# fixed 12 that say "an Ed25519 public key" (RFC 8410).
set -eu
[ $# = 1 ] || { echo "Usage: $0 RAW_KEY_IN_BASE64" >&2; exit 2; }
raw=$(printf %s "$1" | base64 -d | od -An -v -tx1 | tr -d ' \n')
[ ${#raw} = 64 ] || { echo "That isn't an Ed25519 public key: it must be 32 bytes." >&2; exit 1; }
echo "-----BEGIN PUBLIC KEY-----"
# base64 of the 12 fixed bytes (no padding, as 12 divides by 3), then of the key itself.
printf 'MCowBQYDK2VwAyEA%s\n' "$1"
echo "-----END PUBLIC KEY-----"
