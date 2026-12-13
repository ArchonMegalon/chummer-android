The fixture contains an SR5 initiation quote for a synthetic runner. A portable
house rule grants the runner a Perception modifier through Centering. On the
second initiation its bonus changes from +1 to +2. Centering retains its
acquisition grade of 1. This modifier is specific to the fixture.

The before and after improvement XML was emitted by Core. The Android review
uses those values to display the change. The new benefit chosen for this
initiation remains a separate selection.

Run the interaction harness with `--career-magic-owned-effects <core-content-root>`.
It exercises the ordinary review, cancellation and saved-result screens with a
controlled transaction service, in English, German and Spanish.

## Imported runner and process restart

Use the [Core grade fixture](https://github.com/ArchonMegalon/chummer6-core/blob/4cd984cd8b1237e5e8c44dda8f9e815c528485fd/Chummer.Tests/CharacterCareerInitiationTests.PersistedGradeEnvironment.cs) to prepare a fresh synthetic runner. Stop after `PreparePersistedGradeEnvironment`. Supply a disposable private copy of that directory containing `fixture.json`, `imported.closure` and `store/`. Keep the original producer sources absent and the fixture amendment out of the installation. Use an absolute path for each directory.

Run the interaction harness twice in separate processes with the same copy.

```text
--career-magic-imported-grade <Chummer-directory> <private-case-directory>
--career-magic-imported-grade-reopen <Chummer-directory> <private-case-directory>
```

The first invocation cancels a preview and then confirms one purchase through the page. It records operation and revision identifiers and digests for comparison in `phone-grade.json`. The second invocation verifies the saved character, original transaction, rule environment, Perception modifier and owner isolation. A missing expectation or a repeated purchase on an advanced fixture must fail. Keep the fixture private. Its store and exports contain synthetic character data.

These checks exercise managed phone code and Core on the test host. The paired Windows and Android device run still requires a genuine account transfer.
