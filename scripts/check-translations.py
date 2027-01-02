#!/usr/bin/env python3
"""Compares DivAcerManagerMax/Languages/*.json with the texts of the GUI: missing, unused, or with other {0} markers."""
import html
import json
import re
import sys
from pathlib import Path

GUI = Path(__file__).resolve().parent.parent / "DivAcerManagerMax"
STRING = r'"((?:[^"\\]|\\.)*)"'

# Written by the daemon, the kernel or exceptions, and translated when shown
ELSEWHERE = {
    "UNKNOWN", "NOT CONNECTED PROPERLY", "DRIVER VERSION NOT FOUND",
    "Charging", "Discharging", "Not charging", "Full", "No Battery", "Error", "Unknown",
    "Not connected to daemon", "Failed to communicate with daemon after {0} attempts",
    "Failed to get settings: {0}", "Unknown error", "The GIF cannot be read", "The GIF is too large to convert",
    "The button is not set up. Open Manage DAMX to set it up.", "Choose an image first", "not enough free space",
    "Only JPEG or GIF images under 35 MB with less than 32-bit color are supported",
    "The image is {0}x{1}; the limit is {2}x{3}", "Cannot read {0}: {1}",
}


def texts():
    found = set(ELSEWHERE)
    for file in GUI.glob("*.axaml"):
        for text in re.findall(r"""\{l:Tr '((?:[^'\\]|\\.)*)'\}""", file.read_text("utf-8")):
            found.add(re.sub(r"\\(.)", r"\1", html.unescape(text)))
    for file in GUI.glob("*.cs"):
        for call in re.finditer(r"Tr\.(?:Get|Format)\(", file.read_text("utf-8")):
            code = call.string[call.end():]
            context = re.match(rf'{STRING}, {STRING}\)', code)
            if context and call.group() == "Tr.Get(":
                found.add(f"{context[1]} ({context[2]})")
                continue
            # A choice between several texts: Tr.Get(a ? "x" : "y")
            choice = re.match(rf'(?:[^"()]|!= "")*\? *{STRING}\s*: *{STRING}\)', code)
            text = re.match(rf"\s*{STRING}", code)
            for value in choice.groups() if choice else text.groups() if text else ():
                found.add(json.loads(f'"{value}"'))
    return found


def main():
    used, failed = texts(), False
    for file in sorted((GUI / "Languages").glob("*.json")):
        pairs = json.loads(file.read_text("utf-8"), object_pairs_hook=list)
        keys = [key for key, _ in pairs]
        problems = [f"missing: {text}" for text in sorted(used - set(keys))]
        problems += [f"unused: {text}" for text in sorted(set(keys) - used)]
        problems += [f"twice: {text}" for text in sorted({k for k in keys if keys.count(k) > 1})]
        problems += [f"other markers: {key}" for key, value in pairs
                     if sorted(re.findall(r"\{.*?}", key)) != sorted(re.findall(r"\{.*?}", value))]
        print(f"{file.name}: {len(keys)} texts, {len(problems)} problems", *problems, sep="\n  ")
        failed |= bool(problems)
    return failed


if __name__ == "__main__":
    sys.exit(main())
