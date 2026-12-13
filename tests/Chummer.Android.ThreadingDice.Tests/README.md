This bounded check compiles the production threading control, shared dice gate,
Core scorer and inline result view against managed MAUI and selected compatible
Core/Presentation DLLs. It makes no Android build, network or provider request.

```sh
python3 tests/Chummer.Android.ThreadingDice.Tests/verify.py \
  --reference-project /path/to/selected/managed-native/Native.csproj \
  --content-root /path/to/core/Chummer \
  --output /new/private/check-directory
```

The reference recipe must contain explicit DLL HintPaths. All temporary outputs
stay under the selected output directory. Compilation uses one processor, a
bounded heap and a 90-second timeout; execution has a 30-second timeout. Evidence
includes exact source/dependency hashes, build/run logs and exit statuses.

Core authority: `SessionPlayThreadingChoice` carries the source threading and
Fading resistance pools. Core `SessionPlayThreading.Resolve` adds the current
`SessionPlayThreadingCondition.Rules.WoundModifier` only to threading, then calls
`CharacterComplexFormThreadingRules.TryPrepare`. Fading retains its source pool.
The Android control uses that preparation order. The existing panel excludes
active sustained effects and unsupported condition state; other exceptional
conditions remain outside the ordinary declaration. No spell drain or casting
formula is substituted for complex form authority.

The fixture reads Resonance Spike metadata from `data/complexforms.xml` and
supplies explicit source pools: threading 17, wound modifier −3, prepared pool
14, Fading 8, manual opposition 23 and Level 4. A second owned selection uses
21/18/10. Core preparation and wound-offset/ignored-track handling execute in the
selected DLLs. Deterministic UI cases seed shared-scorer results into the form;
separate cases click the production random roll buttons and inspect every face.

Coverage includes separate pools, explicit raw-hit adoption above Level, manual
opposition/hits, faces and glitch display, refusal to reroll/adopt unresolved
glitches, manual set-aside, retained/double-tapped controls, shared roll admission,
in-flight review, cancellation, source/capability/pool/Level/selection changes,
visual/context replacement, missing authority, zero Fading pool and one consumed
confirmation after a simulated lost return. New visuals conservatively discard
all rolls and their adopted hits; manually entered fields survive.

Host current-context admission, source pools, review and confirmation callbacks
are synthetic. This does not exercise Core durable threading adjudication,
storage recovery, a full panel lifecycle or Android devices. The production
confirmation/mutation path is unchanged; no durable receipt, package, signing or
Play delivery is qualified by this check.
