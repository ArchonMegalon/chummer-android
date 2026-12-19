This package-free desktop executable checks the SR5 Career string catalog using
the product helper, capability catalog and the SDK's existing Roslyn assemblies.

Run the default suite with:

```sh
dotnet run --project tests/Chummer.Android.Sr5CareerFlowLocalization.Tests --no-restore -p:UseSharedCompilation=false
```

`--augmentation-purchase-text` executes the extracted production `PurchaseText`
wrapper for Bioware and Cyberware in EN/DE/ES, including the special Cyberware
grades title. It checks all 15 current wrapper label/recovery inputs and five
declared service notices, and rejects missing translations and a Render that
bypasses the notice wrapper. These checks also run with `--coverage-regression`,
`--diagnose-usage` and the default suite. Only the 28 keys proven by those cases
are added to catalog usage; the obsolete Bioware success translation is retained
without a proven consumer. Arbitrary snapshot notices remain unresolved.

`--coverage-regression` exercises helper ownership, aliases, local helper
shadowing, complete concatenated templates, named/culture arguments, finite
parameters, a genuinely unused fixture key and a missing fixture key. The
default suite also verifies a real RCC key used outside the former page list.
`--recovery-inventory`, `--gear-status` and `--initial-edge` remain available.
`--diagnose-usage` prints the current source inventory without accepting changes
to the checked-in declarations.

Catalog usage and the strict UI boundary are different scopes. Catalog discovery
reads all Native C# product files, excluding the localization helper's own
implementation as a consumer. It resolves the exact helper symbol, including
aliases and static imports. MAUI/Core references are intentionally absent in
this desktop project: calls with failed overload resolution count only when all
candidate methods belong to the Career helper. That count is reported separately;
this is not an Android compilation result. Constant expressions, conditional and
switch results, arrays, local assignments, renderer-local string producers and
arguments passed through wrappers contribute keys. Other localization helpers
and external service projections do not contribute their entire string universe.

The original nineteen-page boundary still rejects raw visible chrome, other
localization helpers and Core-projected names/IDs/messages. A computed template
is allowed there only when the source walker resolves its finite inputs. The
original syntax, neutral identity, culture fallback, placeholder and layout-token
checks remain. Resource names must also be unique ignoring case, as ResGen folds
case; explicit aliases preserve distinct standalone/inline wording.

`SourceCoverage.json` makes the remaining limitations reviewable:

- The three finite producer declarations connect exact renderer-owned messages
  across a DTO or method-group boundary to an existing dynamic consumer. Every
  declared key must still occur as a string literal in the named producer.
  Capability labels use the actual product-created rows, including admitted
  Before Run variants.
- The exact unresolved expressions are a bounded inventory, not proof that
  arbitrary runtime messages, user names, Core blockers or IDs are localized.
  Known literal alternatives still require resources. A changed expression or
  a newly unresolved call fails until its source ownership is reviewed.
- Inherited entries without a proven current consumer are retained separately.
  They are **not counted as used**. Some are historical copy; others may arrive
  from external projections unavailable to this desktop compilation. No keys
  were bulk-deleted. The fixed inventory rejects new unattributed entries and
  stale declarations; it is not generated from the current catalog at test time.

The December review keeps 100 retired screen messages and four translations
used only by the explicit wording checks in the retained list. The original
screen literals are in `fcd046f1`, plus the later payment warning in
`7b6cb1ec`. None of the 104 have a matching native literal at `e6bc9008`.
The active check for a saved result and the unavailable payment notice now
have native consumers. The reader also follows read-only expression properties
on the same renderer so it checks both payment failure messages.

A passing suite therefore proves the stated catalog and source checks, not all
player-visible strings. Native layout, truncated text on a device, dynamically
projected external messages and UI outside the strict page boundary still need
their own evidence. No Android package, emulator, signing or publishing is part
of this executable.
