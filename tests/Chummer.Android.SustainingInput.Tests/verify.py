#!/usr/bin/env python3
"""Exercise the sustaining partial with the existing managed casting fixture."""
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
parser.add_argument("--runtime-dependencies", type=Path, required=True, help="Verified managed fixture DLL directory")
parser.add_argument("--content-root", type=Path, required=True, help="Core Chummer directory containing data/spells.xml")
parser.add_argument("--output", type=Path, required=True, help="New private output directory")
parser.add_argument("--source", type=Path, default=Path(__file__).resolve().parents[2] / "src/Chummer.Android/Native/Sr5LocalPlayPanel.SustainingEffects.cs")
args = parser.parse_args()
fixture, output = args.fixture.resolve(), args.output.resolve()
output.mkdir(parents=True, exist_ok=False)
runtime = output / "runtime"
runtime.mkdir()
for source in args.runtime_dependencies.resolve().glob("*.dll"):
    (runtime / source.name).symlink_to(source.resolve())
inputs = [args.source.resolve(), Path(__file__).with_name("NumericSustaining.cs").resolve(), Path(__file__).resolve()]


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise SystemExit("Unrecognized managed fixture boundary: " + old)
    return text.replace(old, new)


# Reuse the casting fixture's MAUI host, coordinator, gate and Core response mapping.
# Only its rendered route, seeded authority and preview/apply payload change.
for name in ("ActualSupport.cs", "ActualPanel.cs", "Gate.cs", "Theme.cs"):
    original = fixture / name
    text = original.read_text()
    if name == "ActualPanel.cs":
        text = "\n".join(line for line in text.splitlines()
                         if "_castingResultForm" not in line and "_castingChoice" not in line) + "\n"
        text = replace_once(text, "RenderCasting5296(presenter, frame)", "RenderSustaining5262(presenter, frame)")
    elif name == "Theme.cs":
        text = replace_once(text, ",_sustainingChoice", "")
        text = replace_once(text, ' private string _sustainingForce="",_sustainingHits="";\n', "")
        text = replace_once(text, "internal static class Sr5CareerFlowStrings {",
                            "internal static class Sr5CareerFlowStrings {"
                            "public static string PlayText(string value)=>value;"
                            "public static string PlayFormat(string format,params object?[] values)=>string.Format(System.Globalization.CultureInfo.InvariantCulture,format,values);")
    elif name == "ActualSupport.cs":
        text = text.replace("SessionPlayCastingReview", "SessionPlaySustainingReview")
        text = replace_once(text, 'GetType("Chummer.Application.Session.SessionPlayCasting")',
                            'GetType("Chummer.Application.Session.SessionPlaySustainingEffects")')
        text = replace_once(text, " public bool Uncertain;", " public bool Uncertain; public bool Confirm; public Action? DuringConfirm;")
        text = replace_once(text, "DialogCalls++;return Task.FromResult(true);", "DialogCalls++;DuringConfirm?.Invoke();return Task.FromResult(Confirm);")
        start = text.index("  var choice=new SessionPlayCastingChoice(")
        end = text.index("  var derived=", start)
        text = text[:start] + ('  var choice=NumericSustaining.Choice();\n'
                              '  var sustaining=new SessionPlaySustainingAuthority("",[choice],[],2,false,[],new(null,[],0,0));'
                              'sustaining=sustaining with{Digest=Digest(sustaining)};\n') + text[end:]
        text = replace_once(text, "CastingAuthority=casting", "SustainingAuthority=sustaining")
        text = replace_once(text, '(SessionPlayCastingProjection)Call(Casting,"Project",casting,Array.Empty<SessionPlayCastOutcome>(),0,0)',
                            '(SessionPlaySustainingProjection)Call(Casting,"Project",sustaining,Array.Empty<SessionPlayMechanicalEffect>())')
        text = replace_once(text, "Casting=projection", "MechanicalEffects=projection")
        text = "\n".join(line for line in text.splitlines() if "await C.Presenter.PreviewCastingAsync(" not in line) + "\n"
        start = text.index('   if((bool)Call(Casting,"IsSetup",e))')
        end = text.index("\n  };", start)
        text = text[:start] + ('   var before=Snapshot.Play!.MechanicalEffects!;\n'
                              '   var effects=new List<SessionPlayMechanicalEffect>();\n'
                              '   Call(Casting,"Apply",Authority.SustainingAuthority!,effects,e,Snapshot.Play.History);\n'
                              '   var after=(SessionPlaySustainingProjection)Call(Casting,"Project",Authority.SustainingAuthority!,effects);\n'
                              '   return new(request,digest,before,after,[]);') + text[end:]
        text = replace_once(text, "Casting=Snapshot.Play!.Casting! with{History=[reviewed.Outcome!]}", "MechanicalEffects=reviewed.After")
        text = replace_once(text, 'case "PreviewCharacterCastingAsync":', 'case "PreviewCharacterSustainingAsync":')
    (output / name).write_text(text)
    inputs.append(original)

refs = [shlex.split(line)[0] for line in (fixture / "actual.rsp").read_text().splitlines() if line]
refs = [item for item in refs if item.startswith("-r:")]
resolved = []
for item in refs:
    value = item[3:]
    alias, path = value.split("=", 1) if "=" in value else ("", value)
    reference = Path(path)
    candidate = args.runtime_dependencies.resolve() / reference.name
    if candidate.is_file():
        reference = candidate
    if not reference.is_file():
        raise SystemExit("Missing managed reference: " + path)
    resolved.append("-r:" + (alias + "=" if alias else "") + str(reference))
    if "/ref/net" not in str(reference):
        target = runtime / reference.name
        target.unlink(missing_ok=True)
        target.symlink_to(reference.resolve())
binary = runtime / "NumericSustaining.dll"
(runtime / "NumericSustaining.runtimeconfig.json").write_bytes((fixture / "runtime/ActualCasting.runtimeconfig.json").read_bytes())
command = ["-nologo", "-target:exe", "-langversion:preview", "-nullable:enable", "-optimize+", "-out:" + str(binary)]
command += resolved + [str(output / name) for name in ("ActualSupport.cs", "ActualPanel.cs", "Gate.cs", "Theme.cs")]
command += [str(path) for path in inputs[:2]]
rsp = output / "numeric.rsp"
rsp.write_text("\n".join(json.dumps(item) for item in command) + "\n")
record = {"qualification": "managed production MAUI sustaining partial/presenter/Core; synthetic host admission, authority and transport",
          "inputs": {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in inputs},
          "references": {item: hashlib.sha256(Path(item.split("=", 1)[-1] if "=" in item else item[3:]).read_bytes()).hexdigest() for item in resolved}}
env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_GCHeapHardLimit="0x30000000", DOTNET_EnableDiagnostics="0")
dotnet = os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
if not dotnet:
    parser.error("The .NET SDK must be available on PATH or through DOTNET_HOST_PATH.")
sdk = subprocess.check_output([dotnet, "--version"], env=env, text=True).strip()
sdks = subprocess.check_output([dotnet, "--list-sdks"], env=env, text=True).splitlines()
roots = [Path(row[len(sdk) + 2:-1]) for row in sdks if row.startswith(sdk + " [") and row.endswith("]")]
if len(roots) != 1:
    parser.error("Cannot locate the selected .NET SDK " + sdk)
csc = roots[0] / sdk / "Roslyn/bincore/csc.dll"
record["sdk_version"] = sdk
with (output / "compile.log").open("w") as log:
    result = subprocess.run([dotnet, str(csc), "@" + str(rsp)], env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
record["compile"] = result.returncode
if result.returncode == 0:
    with (output / "runtime.log").open("w") as log:
        result = subprocess.run([dotnet, str(binary), str(output / "state"), str(args.content_root.resolve())],
                                env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
    record["runtime"] = result.returncode
(output / "result.json").write_text(json.dumps(record, indent=2) + "\n")
print(json.dumps({key: record[key] for key in ("compile", "runtime") if key in record}))
sys.exit(result.returncode)
