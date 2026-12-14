#!/usr/bin/env python3
"""Run the existing damage executable's opt-in durability cases in fresh processes.
Build with DurabilityModel=true, or use the existing bounded csc reference set.
This models disk failures; it does not boot Android or claim device acceptance.
"""
import argparse
import json
from pathlib import Path
import subprocess

parser = argparse.ArgumentParser()
parser.add_argument("--assembly", type=Path, required=True)
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=False)
cases = ["probe-review", "after-run-ack", "after-run-changed", "success", "review-success", "review-false", "review-throw",
         "applying-false", "applying-throw", "owner-false", "resolution-false",
         "owner-remove-false", "remove-success", "remove-false", "remove-throw",
         "switch-owner", "switch-runner", "depart", "review-switch-owner",
         "remove-switch-runner", "lost-before", "lost-after", "legacy"]
results = []

def run(mode, track, path, label):
    p = subprocess.run(["dotnet", str(args.assembly.resolve()), mode, track, str(path.resolve())],
                       capture_output=True, text=True, timeout=30)
    results.append(dict(case=label, exit=p.returncode, output=p.stdout + p.stderr))
    (args.output / "results.json").write_text(json.dumps(results, indent=2))
    print((p.stdout + p.stderr).strip(), flush=True)
    if p.returncode:
        raise SystemExit(1)

for track in ["Physical", "Stun"]:
    for mode in cases:
        path = args.output / f"{track}-{mode}.json"
        run(mode, track, path, f"{track}/{mode}")
        if mode in ["lost-before", "applying-false", "applying-throw"]:
            run("reopen-reviewed", track, path, f"{track}/{mode}/reopen-reviewed")
        elif mode in ["lost-after", "resolution-false", "owner-remove-false", "remove-false", "remove-throw"]:
            run("reopen-applied", track, path, f"{track}/{mode}/reopen-applied")
print(f"PASS {len(results)} fresh-process damage cases")
