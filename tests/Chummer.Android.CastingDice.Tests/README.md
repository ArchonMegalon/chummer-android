This bounded check compiles the production casting partial and shared dice result
view against real MAUI controls and the selected package-compatible Core and
Presentation assemblies. The shared SR5 scorer produces every test roll; the
native buttons and callbacks apply hits. Core describes the spell setup from
catalog metadata and fixture-supplied source pools. The real presenter serializes
the manual preview request.

```sh
python3 tests/Chummer.Android.CastingDice.Tests/verify.py \
  --reference-project /path/to/selected/managed-native/Native.csproj \
  --content-root /path/to/core/Chummer \
  --output /new/private/check-directory
```

The reference recipe must contain explicit, compatible DLL HintPaths. No Core
or Android build or provider request is made. The output records exact input and
dependency hashes, build output and runtime results. All temporary files stay in
the chosen output directory; compilation uses one processor and a bounded heap.

Checks cover displayed versus raw pools, separate casting/drain results, faces,
raw hits above Force, explicit application, declaration reset, manual inputs,
glitch/critical-glitch refusal, cancellation, retained/double-tapped controls,
redraw, replaced reviews, runner/owner/revision/runtime/appearance changes,
busy/recovery/dice admission, unsupported pools and unchanged indirect controls.

Host admission and the panel action wrapper are synthetic. Deterministic apply
cases seed scored results into the real form; a separate case clicks both actual
roll buttons using production randomness. Preview transport captures the real
presenter's payload but does not execute Core casting adjudication or persistence.
This is managed MAUI coverage, not an Android device, full native wizard lifecycle,
signing, packaging or Play delivery qualification. The existing quick-dice tests
separately cover shared scorer boundaries and the modal free-dice view.
