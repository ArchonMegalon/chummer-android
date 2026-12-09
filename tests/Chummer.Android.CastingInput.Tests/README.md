This focused check reuses the existing `casting-review-correction11180/checks`
managed fixture. It compiles the **current production casting partial**, real
MAUI controls, the fixture's production presenter and Core casting rules.
Host admission, authority inputs, transport and theme/localization plumbing are synthetic. Spell
metadata comes from the ordinary Core spell catalog.

```sh
python3 tests/Chummer.Android.CastingInput.Tests/verify.py \
  --fixture /path/to/casting-review-correction11180/checks \
  --content-root /path/to/core/Chummer \
  --runtime-dependencies /path/to/verified/managed-fixture/runtime \
  --presentation-source /path/to/casting-review-correction11180/checks/focused.rsp \
  --output /new/private/check-directory
```

On the shared build host, run the command above through the existing build-pressure guard. Exit 75 defers compilation. The verifier uses the .NET SDK selected by the current directory. Each output directory
records input hashes, compiler output and runtime results. Use `--source` to
compare an earlier production casting partial with the same test and fixture.
The optional presenter compilation preserves that fixture's correction behavior
while linking the selected Core DLLs; its exact sources are recorded separately.

The cases cover Force, direct rolls, indirect targets, scatter dice, elemental
equipment and signed initiative, plus correction and unchanged domain bounds.
Malformed text must remain editable, show the existing message, preserve the
prepared review, and produce no cast write, pending journal or damage/Drain change.
Genuine text metadata keeps its limit. Android clipboard/IME behavior and the full
native runner admission journey require separate device qualification.
