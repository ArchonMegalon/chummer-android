#!/usr/bin/env python3
"""Bounded managed checks against a selected native DLL-reference recipe."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import xml.etree.ElementTree as ET

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--reference-project", type=Path, required=True,
                    help="Managed native .csproj with explicit HintPath references to compatible Core, Presentation and MAUI DLLs")
parser.add_argument("--content-root", type=Path, required=True, help="Core Chummer directory containing data/complexforms.xml")
parser.add_argument("--output", type=Path, required=True, help="New private directory for all temporary files and results")
args = parser.parse_args()
output = args.output.resolve()
output.mkdir(parents=True, exist_ok=False)
project = Path(__file__).with_name("Chummer.Android.ThreadingDice.Tests.csproj").resolve()
recipe = args.reference_project.resolve()
references = ET.Element("Project")
group = ET.SubElement(references, "ItemGroup")
hashes = {}
for reference in ET.parse(recipe).getroot().iter("Reference"):
    hint = reference.find("HintPath")
    if hint is None:
        parser.error("The reference recipe must use explicit DLL HintPaths.")
    path = (recipe.parent / hint.text).resolve()
    if not path.is_file():
        parser.error(f"Missing selected dependency: {path}")
    hint.text = str(path)
    private = reference.find("Private")
    if private is None:
        private = ET.SubElement(reference, "Private")
    private.text = "true"
    group.append(reference)
    hashes[str(path)] = hashlib.sha256(path.read_bytes()).hexdigest()
props = output / "References.props"
ET.ElementTree(references).write(props, encoding="unicode")
config = output / "NuGet.Config"
config.write_text('<configuration><packageSources><clear /></packageSources></configuration>')
env = dict(os.environ, TMPDIR=str(output), TMP=str(output), TEMP=str(output),
           DOTNET_CLI_HOME=str(output / "dotnet-home"), NUGET_PACKAGES=str(output / "nuget"),
           DOTNET_PROCESSOR_COUNT="1", DOTNET_GCHeapHardLimit="0x30000000", DOTNET_EnableDiagnostics="0",
           DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_GENERATE_ASPNET_CERTIFICATE="false", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")
dotnet = os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
if not dotnet:
    parser.error("The selected .NET SDK must be available.")
command = [dotnet, "build", str(project), "--configfile", str(config), "-v:q", "-m:1",
           "-p:UseSharedCompilation=false", "-p:ThreadingRuntimeReferences=" + str(props),
           "-p:BaseIntermediateOutputPath=" + str(output / "obj") + "/",
           "-p:OutputPath=" + str(output / "bin") + "/"]
record = {"qualification": "managed MAUI threading control with Core preparation and scorer; synthetic host admission, source pools, review and confirmation callbacks",
          "reference_recipe": str(recipe), "dependencies": hashes, "build_command": command}
sources = [project, Path(__file__).resolve(), project.with_name("Program.cs"), project.with_name("ThreadingHost.cs")]
repo = project.parents[2]
sources += [repo / "src/Chummer.Android/Native" / name for name in (
    "Sr5ComplexFormThreadingControls.cs", "Sr5QuickDiceRollSession.cs", "Sr5QuickDiceRollText.cs", "Sr5QuickDiceRollView.cs", "RunnerSessionCoordinator.QuickDice.cs")]
sources += [repo / "tests/Chummer.Android.Sr5QuickDice.Tests/NativeShapes.cs", args.content_root.resolve() / "data/complexforms.xml"]
record["inputs"] = {str(p): hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
with (output / "build.log").open("w") as log:
    build = subprocess.run(command, cwd=repo, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=90)
record["build_exit"] = build.returncode
if build.returncode == 0:
    with (output / "run.log").open("w") as log:
        run = subprocess.run([dotnet, str(output / "bin/Chummer.Android.ThreadingDice.Tests.dll"), str(args.content_root.resolve())],
                             cwd=output, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=30)
    record["run_exit"] = run.returncode
    print((output / "run.log").read_text())
(output / "result.json").write_text(json.dumps(record, indent=2) + "\n")
print("Evidence:", output)
raise SystemExit(record.get("run_exit", build.returncode))
