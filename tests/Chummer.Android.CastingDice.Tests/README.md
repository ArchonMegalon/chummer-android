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
busy/recovery/dice admission and unsupported pools.

Indirect coverage uses catalog-backed Clout (one target) and Blast (area) choices
with Core's `SessionPlayCasting.Describe` setup. Both forms share one displayed
casting pool and one drain pool. Tests verify explicit adoption into the indirect
hit fields, unchanged target inputs, no effects on rolling, faces and hit readback,
ordinary/glitch/critical-glitch handling, and refusal to reroll an unresolved
glitch. Manual results remain available; setting a roll aside clears only its own
hit field and requires a fresh ordinary-cast declaration.

Single-target defense and soak remain manual. Area coverage exercises two targets,
an empty final area, adding/removing target rows, and manual scatter; it offers no
opposed defense roll. Acid, fire, electricity and cold fixtures retain their
elemental declarations and equipment inputs across caster adoption. No target,
scatter, equipment or elemental dice pool is inferred by Android.

The authoritative shapes are `SessionPlayCastingSetup`, `SessionPlayIndirectInput`
and `SessionPlayIndirectTargetInput` in Core's `SessionPlayCastingContracts.cs`.
Core's `SessionPlayCasting.Project` already applies wound/sustaining penalties;
`Describe` copies that casting pool and the separate drain pool into the setup.
The fixture supplies raw 12/displayed 9 pools to catch use of the wrong pool or
an extra adjustment. The real presenter's indirect event payload is also passed
to Core's `SessionPlayIndirect5338.Resolve` with an explicit limited-hit fixture
value, checking target/scatter/elemental shapes against the selected Core DLL.

Host admission and the panel action wrapper are synthetic. Deterministic apply
cases seed scored results into the real form; a separate case clicks both actual
roll buttons using production randomness. Preview transport captures the real
presenter's payload. Indirect target resolution executes in Core, but full casting
service adjudication and persistence are not exercised. Confirmation tests use a
synthetic outcome and decline the prompt; they check stale-control admission,
not an accepted durable cast receipt.
This is managed MAUI coverage, not an Android device, full native wizard lifecycle,
signing, packaging or Play delivery qualification. The existing quick-dice tests
separately cover shared scorer boundaries and the modal free-dice view.
