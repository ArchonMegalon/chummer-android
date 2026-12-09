#!/usr/bin/env python3
"""Run the production casting partial with the existing managed casting fixture."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shlex
import shutil
import subprocess
import sys

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--fixture", type=Path, required=True, help="casting-review-correction11180/checks")
parser.add_argument("--content-root", type=Path, required=True, help="Core Chummer directory containing data/spells.xml")
parser.add_argument("--runtime-dependencies", type=Path, help="Verified managed fixture DLL directory, if older fixture links were retired")
parser.add_argument("--presentation-source", type=Path, help="Matching Chummer.Presentation directory or the existing fixture's focused.rsp")
parser.add_argument("--output", type=Path, required=True, help="New private output directory")
parser.add_argument("--source", type=Path, default=Path(__file__).resolve().parents[2] / "src/Chummer.Android/Native/Sr5LocalPlayPanel.Casting.cs")
args = parser.parse_args()
fixture, output = args.fixture.resolve(), args.output.resolve()
output.mkdir(parents=True, exist_ok=False)
runtime = output / "runtime"
runtime.mkdir()
inputs = [args.source.resolve(), Path(__file__).with_name("NumericCasting.cs").resolve()]
for name in ("ActualSupport.cs", "ActualPanel.cs", "Gate.cs", "Theme.cs"):
    original = fixture / name
    text = original.read_text()
    if name == "ActualSupport.cs":
        # Replace the fixture's placeholder choice with ordinary catalog metadata.
        lines = text.splitlines(keepends=True)
        matches = [i for i, line in enumerate(lines) if "var choice=new SessionPlayCastingChoice(" in line]
        if len(matches) != 1:
            raise SystemExit("Unrecognized managed casting fixture choice boundary")
        lines[matches[0]] = "  var choice=NumericCasting.Choice(kind,element);\n"
        text = "".join(lines)
    elif name == "Theme.cs":
        # Localization belongs to the host fixture; use existing English keys.
        text = text.replace("internal static class Sr5CareerFlowStrings {", "internal static class Sr5CareerFlowStrings {"
            "public static string PlayText(string value)=>value;"
            "public static string PlayFormat(string format,params object?[] values)=>string.Format(System.Globalization.CultureInfo.InvariantCulture,format,values);")
    (output / name).write_text(text)
    inputs.append(original)
refs = [shlex.split(line)[0] for line in (fixture / "actual.rsp").read_text().splitlines() if line]
refs = [item for item in refs if item.startswith("-r:")]
resolved = []
for item in refs:
    value = item[3:]
    alias, path = value.split("=", 1) if "=" in value else ("", value)
    reference = Path(path)
    if args.runtime_dependencies:
        candidate = args.runtime_dependencies.resolve() / reference.name
        if candidate.is_file():
            reference = candidate
    if not reference.is_file():
        raise SystemExit("Missing managed reference: " + path)
    resolved.append("-r:" + (alias + "=" if alias else "") + str(reference))
refs = resolved
for source in (fixture / "runtime").iterdir():
    if source.is_file() and source.suffix in (".dll", ".json"):
        (runtime / source.name).symlink_to(source.resolve())
if args.runtime_dependencies:
    for source in args.runtime_dependencies.resolve().glob("*.dll"):
        target = runtime / source.name
        target.unlink(missing_ok=True)
        target.symlink_to(source)
binary = runtime / "NumericCasting.dll"
(runtime / "NumericCasting.runtimeconfig.json").write_bytes((fixture / "runtime/ActualCasting.runtimeconfig.json").read_bytes())
command = ["-nologo", "-target:exe", "-langversion:preview", "-nullable:enable", "-optimize+", "-out:" + str(binary)]
command += refs + [str(output / name) for name in ("ActualSupport.cs", "ActualPanel.cs", "Gate.cs", "Theme.cs")]
command += [str(path) for path in inputs[:2]]
rsp = output / "numeric.rsp"
rsp.write_text("\n".join(json.dumps(item) for item in command) + "\n")
record = {"qualification": "managed MAUI casting partial/presenter/Core; synthetic host admission, authority inputs and transport",
          "inputs": {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in inputs},
          "reference_recipe": str(fixture / "actual.rsp")}
record["resolved_references"] = refs
env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_GCHeapHardLimit="0x30000000", DOTNET_EnableDiagnostics="0")
dotnet = os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
if not dotnet:
    parser.error("The .NET SDK must be available on PATH or through DOTNET_HOST_PATH.")
sdk_version = subprocess.check_output([dotnet, "--version"], env=env, text=True).strip()
sdks = subprocess.check_output([dotnet, "--list-sdks"], env=env, text=True).splitlines()
sdk_roots = [Path(row[len(sdk_version) + 2:-1]) for row in sdks
             if row.startswith(sdk_version + " [") and row.endswith("]")]
if len(sdk_roots) != 1:
    parser.error(f"Cannot locate the selected .NET SDK {sdk_version}.")
csc = sdk_roots[0] / sdk_version / "Roslyn" / "bincore" / "csc.dll"
record["sdk_version"] = sdk_version
if args.presentation_source:
    selected = args.presentation_source.resolve()
    if selected.is_file():
        sources = [Path(shlex.split(line)[0]) for line in selected.read_text().splitlines()
                   if line and shlex.split(line)[0].endswith(".cs")]
    else:
        sources = sorted((selected / "Overview").glob("Sr5LocalPlay*.cs")) + [selected / "ISessionClient.cs"]
    globals_file = output / "GlobalUsings.cs"
    globals_file.write_text("\n".join("global using " + name + ";" for name in
        ("System", "System.IO", "System.Linq", "System.Collections.Generic", "System.Threading", "System.Threading.Tasks")))
    presentation = runtime / "Casting.Presentation.dll"
    presentation.unlink(missing_ok=True)
    base_refs = [item.replace("-r:legacy=", "-r:") for item in refs if not item.endswith("/Casting.Presentation.dll")]
    presentation_rsp = output / "presentation.rsp"
    presentation_rsp.write_text("\n".join(json.dumps(item) for item in
        ["-nologo", "-target:library", "-langversion:preview", "-nullable:enable", "-nowarn:0436", "-out:" + str(presentation)]
        + base_refs + [str(path) for path in sources] + [str(globals_file)]) + "\n")
    with (output / "presentation-compile.log").open("w") as log:
        result = subprocess.run([dotnet, csc, "@" + str(presentation_rsp)], env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
    record["presentation_compile"] = result.returncode
    record["presentation_inputs"] = {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in sources}
    if result.returncode:
        (output / "result.json").write_text(json.dumps(record, indent=2) + "\n")
        print(json.dumps({"presentation_compile": result.returncode}))
        sys.exit(result.returncode)
    command = ["-r:" + str(presentation) if item.endswith("/Casting.Presentation.dll") else item for item in command]
    rsp.write_text("\n".join(json.dumps(item) for item in command) + "\n")
record["resolved_references"] = [item for item in command if item.startswith("-r:")]
with (output / "compile.log").open("w") as log:
    result = subprocess.run([dotnet, csc, "@" + str(rsp)], env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
record["compile"] = result.returncode
if result.returncode == 0:
    with (output / "runtime.log").open("w") as log:
        result = subprocess.run([dotnet, str(binary), str(output / "state"), str(args.content_root.resolve())],
                                env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
    record["runtime"] = result.returncode
(output / "result.json").write_text(json.dumps(record, indent=2) + "\n")
print(json.dumps({key: record[key] for key in ("compile", "runtime") if key in record}))
sys.exit(result.returncode)
