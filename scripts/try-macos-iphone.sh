#!/bin/bash
# Tries a macOS machine or an iPhone on a real Intel or AMD PC, and writes down what happened in one file you can send back.
#
# EXPERIMENTAL. Nobody has started one of these on a real PC with Sparehost yet. This script is how that first try is made.
#
#     scripts/try-macos-iphone.sh macos            needs reims-ctl, installed by you
#     scripts/try-macos-iphone.sh iphone work      needs vphone-linux and a phone made with it, here called "work"
#
# Run it from this folder's parent (a checkout of Sparehost for Ubuntu) on Ubuntu with dotnet-sdk-10.0. It builds
# Sparehost from this code, because no package has these machine types yet (the first build gets .NET packages from
# nuget.org). It installs nothing, downloads nothing else itself and deletes nothing. The tool you installed downloads
# Apple's files when the machine is made. Close Sparehost before you start: an older Sparehost that is open would answer
# instead of this one. A second run adds to the same report. Apple's licence allows
# macOS and iOS only on Apple's own hardware: you must have agreed to that notice once in Sparehost's window before this
# script can make a machine (the script tells you when).
#
# Set SPAREHOST to use a Sparehost you built already. The report leaves out your user name, your home folder and this
# PC's name; other names in paths are not taken out, so read the report before you send it.
set -u
what="${1:-}"; phone="${2:-}"
case "$what" in macos|iphone) ;; *) sed -n '2,8p' "$0" | sed 's/^# \{0,1\}//'; exit 2;; esac
if [ "$what" = iphone ] && [ -z "$phone" ]; then echo "Say which phone of vphone-linux to use: scripts/try-macos-iphone.sh iphone NAME"; exit 2; fi
cd "$(dirname "$0")/.." || exit 1

report="${REPORT:-$HOME/sparehost-try-$what.txt}"
echo "----------" >> "$report" || { echo "Can't write $report"; exit 1; }
me="$(id -un)"; pc="$(hostname)"
if pgrep -u "$me" -x sparehost > /dev/null; then echo "Sparehost is open, or one of its machines is on. Quit Sparehost (its menu, Quit) and turn its machines off, then run this again."; exit 1; fi
# Everything shown is also written down, with the home folder, the user name and the PC's name taken out.
clean() { sed -e "s|$HOME|~|g" -e "s|$me|you|g" -e "s|$pc|this-pc|g"; }
note() { printf '%s\n' "$*"; printf '%s\n' "$*" | clean >> "$report"; }
run() {   # run NAME command... : runs it, shows and records the output and the exit code
    local name="$1"; shift
    note ""; note "\$ sparehost $*"
    # Shown line by line as it comes (making a machine can take long), and kept for the report.
    local out; out="$("$sparehost" "$@" 2>&1 | tee /dev/stderr; exit "${PIPESTATUS[0]}")"; code=$?
    printf '%s\n' "$out" | clean >> "$report"; note "(exit $code)"
    results="$results$name: $([ $code -eq 0 ] && echo ok || echo "FAILED ($code)")"$'\n'
    last="$out"
}
ask() {   # yes or no; anything else is asked again
    local answer
    while :; do
        read -r -p "$1 (y/n) " answer || answer=n
        case "$answer" in [Yy]*) note "$1 -> yes"; return 0;; [Nn]*) note "$1 -> no"; return 1;; esac
    done
}
results=""; last=""; code=0

note "Sparehost try: $what, $(date -u '+%Y-%m-%d %H:%M UTC')"
note "System: $(. /etc/os-release; echo "$PRETTY_NAME"), Linux $(uname -r), $(uname -m), $(nproc) processor threads, $(awk '/MemTotal/ {printf "%.0f GB", $2/1e6}' /proc/meminfo) memory"
note "Processor: $(awk -F': ' '/model name/ {print $2; exit}' /proc/cpuinfo)"
note "Graphics: $(lspci 2>/dev/null | grep -Ei 'vga|3d|display' | sed 's/^[^ ]* //' | paste -sd';' -)"

sparehost="${SPAREHOST:-}"
if [ -z "$sparehost" ]; then
    note ""; note "Building Sparehost from this code…"
    built="$(dotnet build src/Sparehost -c Release -v quiet -nologo 2>&1)"; ok=$?
    printf '%s\n' "$built" | clean >> "$report"
    if [ $ok -ne 0 ]; then note "The build failed. See $report."; exit 1; fi
    sparehost="$PWD/src/Sparehost/bin/Release/net10.0/sparehost"
fi
[ -x "$sparehost" ] || { note "No Sparehost program at $sparehost"; exit 1; }

name="try-$what"
if [ "$what" = macos ]; then run "make the machine" create "$name" --macos
else run "link the phone" create "$name" --ios --phone "$phone"; fi
if [ $code -ne 0 ]; then
    case "$last" in
        *"notice isn't agreed"*) note ""; note "Open Sparehost's window ($sparehost), choose New Virtual Machine, then ${what/macos/macOS}, read the notice and click the button. Then run this script again.";;
        *"already exists"*) note ""; note "“$name” is there from an earlier try. Going on with it."; code=0
            results="${results%make the machine: FAILED*}"; results="${results%link the phone: FAILED*}"; results="${results}the machine: was there already"$'\n';;
    esac
    [ $code -ne 0 ] && { note ""; note "Stopped here. The report is $report"; exit 1; }
fi

run "start it" start "$name"
if [ $code -eq 0 ]; then
    if [ "$what" = macos ]; then
        ask "Did a window open that shows macOS starting or Apple's installer?" && results="${results}a window with macOS: seen"$'\n' || results="${results}a window with macOS: NOT seen"$'\n'
        echo; echo "Now do the steps above in that window (about an hour). Come back here when you see the macOS desktop,"
        read -r -p "or when it is stuck. Press Enter then. " _
        if ask "Do you see the macOS desktop?"; then run "installer taken out" ask "$name" finish-install; else note "What did you see instead? Type one line:"; read -r seen; note "$seen"; fi
    else
        echo; echo "The first start of a phone can take 15 minutes."
        ask "Do you see the iPhone's home screen in vphone-linux's window?" && results="${results}the iPhone's screen: seen"$'\n' || results="${results}the iPhone's screen: NOT seen"$'\n'
    fi
    run "its state" status "$name"
    run "shut it down" stop "$name"; refused=$code
    off=no
    # stop waits by itself and says why when the tool refuses; then one look is enough.
    for _ in $(seq 1 60); do
        case "$("$sparehost" status "$name" 2>&1)" in *'"stopped"'*) off=yes; break;; esac
        [ $refused -ne 0 ] && break
        sleep 3
    done
    if [ $off = yes ]; then results="${results}off after that: yes"$'\n'
    else
        if [ $refused -ne 0 ]; then results="${results}off after that: NO, the shutdown was refused"$'\n'; else results="${results}off after that: NOT within 3 minutes"$'\n'; fi
        note "“$name” is still on. Turn it off in the tool's window, or: $sparehost stop $name --force"
    fi
fi

log="${SPAREHOST_HOME:-${XDG_DATA_HOME:-$HOME/.local/share}/sparehost}/machines/$name/runtime.log"
if [ -f "$log" ]; then note ""; note "The end of its log ($log):"; tail -n 40 "$log" | clean >> "$report"; fi

note ""; note "RESULT"; note "$results"
note "Nothing was deleted. To remove “$name”: open Sparehost's window ($sparehost) and delete it there."
echo; echo "The report is $report . Read it, then send that file back."
