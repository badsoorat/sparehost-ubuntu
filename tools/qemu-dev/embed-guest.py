#!/usr/bin/env python3
"""Writes guest/*.py into src/Sparehost.Engine/Qemu/GuestFiles.cs, so the engine carries them itself.
Run it after every change in guest/ (a unit test compares the two)."""
import pathlib
import re

root = pathlib.Path(__file__).resolve().parents[2]


def text(name):
    body = (root / "guest" / name).read_text(encoding="utf-8")
    assert '""""' not in body
    return "\n".join("        " + line if line else "" for line in body.split("\n"))


builds = {re.search(r"^BUILD = (\d+)", (root / "guest" / name).read_text(encoding="utf-8"), re.M).group(1)
          for name in ("sparehost-agent.py", "sparehost-clipboard.py")}
(build,) = builds   # one number for both

(root / "src/Sparehost.Engine/Qemu/GuestFiles.cs").write_text(f'''namespace Sparehost.Engine.Qemu;

/// <summary>
/// Sparehost's helpers inside an Ubuntu machine, as they are in guest/. Written by tools/qemu-dev/embed-guest.py: change the
/// files there, not here, and count BUILD up in both.
/// </summary>
static class GuestFiles
{{
    public const string AgentName = "sparehost-agent.py", ClipboardName = "sparehost-clipboard.py";
    public const int Build = {build};

    public const string Agent = """"
{text("sparehost-agent.py")}
        """";

    public const string Clipboard = """"
{text("sparehost-clipboard.py")}
        """";
}}
''', encoding="utf-8")
