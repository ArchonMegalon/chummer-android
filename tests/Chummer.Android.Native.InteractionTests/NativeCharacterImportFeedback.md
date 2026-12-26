# Local character transport regression modes

These modes extend the existing `--native-import-feedback` entry point in
`NativeCharacterImportFeedbackRuntimeTests.cs`. No `Program.cs` or project-file
changes are needed for mode registration. The controller owns source inclusion,
dependency selection and managed build/test execution.

Use the controller-built interaction DLL, the same engine content root used by
the existing import cases, and a codec-valid synthetic native character XML file.
Each initial integration case requires a **fresh, nonexistent state directory**. The
receipt directory must already exist. Large inputs are generated in memory;
there are no large fixture files.

```bash
import_dll=/absolute/path/Chummer.Android.Native.InteractionTests.dll
content_root=/absolute/path/to/engine/content
native_fixture=/absolute/path/to/synthetic-character.chum5
receipts=$(mktemp -d /tmp/chummer-a03.XXXXXX)
umask 077

# No content or character fixture is read by this mode.
dotnet "$import_dll" --native-import-feedback stream-boundaries unused unused unused "$receipts/stream-boundaries.json"

for mode in stream-success json-stream-success json-stream-oversize oversize stream-oversize stream-unreadable stream-empty stream-malformed-xml stream-invalid-utf8 stream-projection; do
    dotnet "$import_dll" --native-import-feedback "$mode" "$content_root" "$receipts/state-$mode" "$native_fixture" "$receipts/$mode.json" || exit 1
done

# Late stream failures must preserve the newer notice, owner and workspace;
# cancellation must still propagate instead of becoming a file-error notice.
for scenario in token-cancel lifetime-cancel; do
    for ending in read-error too-large; do
        mode="$scenario-$ending"
        dotnet "$import_dll" --native-import-feedback "$mode" "$content_root" "$receipts/state-$mode" "$native_fixture" "$receipts/$mode.json" || exit 1
    done
done
```

## Picker owner changes and retained reopen

`picker-owner` and its failure variants hold the actual fixture account's
credential gate while invalidating and republishing its local owner. They check
the intervening loss of authority, the replacement generation, rejection of the
retired import owner, hidden old session, safe feedback and cleared picker bytes.
The synthetic account uses no external account or provider.

Run XML and production-export JSON cases, including malformed late returns:

```bash
for prefix in '' json-; do
    for ending in '' -malformed -read-error -too-large; do
        mode="${prefix}picker-owner${ending}"
        dotnet "$import_dll" --native-import-feedback "$mode" "$content_root" \
            "$receipts/state-$mode" "$native_fixture" "$receipts/$mode.json" || exit 1
    done
done
```

For `picker-revision` and `picker-active` (including JSON and failure variants),
the initial process captures its expectation **while the picker is suspended,
after the intended edit or switch and before the late return**. It records the
active selection, every stored runner's ID,
content/saved revisions, format, SHA-256 of exact UTF-8 content and SHA-256 of the
complete workspace snapshot. After the late-return assertions pass, it writes
that unchanged expectation to `<receipt>.picker-retained-baseline.private.json`.
The final passing receipt is separate; require the initial process to succeed
before running the follow-up.

Use the same retained directory in a **second process**. The five arguments
after `--native-import-feedback` are precisely:

```text
picker-retained-reopen <content-root> <existing-state-directory> <private-baseline-json> <new-receipt-json>
```

The fourth argument is the baseline, **not the original XML fixture**. The mode
is always `picker-retained-reopen`, without `json-` or `stream-`. It compares
against the captured suspended state, opens every retained runner through the
normal coordinator, restores that captured selection and checks the entire
stored set after each open. The active-switch case verifies both copies. It
never invokes a picker or generates expectations from the retained directory.
The original `reopen` mode remains for cases that expect unchanged original XML;
do not use it as the follow-up to an intentional revision mutation.

```bash
# Each dotnet command is a separate process. Keep the same controller-built DLL
# and content root for both commands, and use new paths for every initial case.
for prefix in '' json-; do
    for scenario in picker-revision picker-active; do
        for ending in '' -malformed -read-error -too-large; do
            mode="${prefix}${scenario}${ending}"
            receipt="$receipts/$mode.json"
            state="$receipts/state-$mode"
            dotnet "$import_dll" --native-import-feedback "$mode" "$content_root" \
                "$state" "$native_fixture" "$receipt" || exit 1
            dotnet "$import_dll" --native-import-feedback picker-retained-reopen "$content_root" \
                "$state" "$receipt.picker-retained-baseline.private.json" \
                "$receipts/$mode-reopened.json" || exit 1
        done
    done
done
```

These are trusted, private, test-only baselines for synthetic inputs. Keep the
receipt directory private and outside the retained application directory; use
regular paths without symlink aliases. Baselines are created exclusively and
with owner-only read/write permissions on Unix; on Windows use a private
directory ACL. Do not copy them into application storage, publish their IDs or
hashes, edit/regenerate them for reopen, or treat them as application authority.
Normal summary receipts contain counts and booleans, not baseline identifiers
or document content. Delete the private synthetic test artifacts when the
controller no longer needs them.

`stream-boundaries` exercises the production normal-picker stream handler with
non-seekable, chunked in-memory input: XML and JSON at exactly 8 MiB and one byte
beyond; the single-byte EOF probe; direct-reader oversize rejection; cancellation
before reads, after reads, at EOF and on the overflow byte; split UTF-16 XML and
UTF-8 JSON BOMs; invalid UTF-8; and the actual import router's JSON format choice.

`json-stream-oversize` generates a real Core JSON export whose native XML still
fits 8 MiB. It checks safe rejection through the Android stream handler, native
XML fallback with exactly one stored copy, the visible original-file action's
XML output through that same handler, and preservation of the complete JSON
export with phone round-trip guidance. Its initial-import receipt reports the
rejected JSON; the additional XML/export assertions must also pass before the
final `passed` receipt is written.

Run the corresponding lightweight source contracts from the repository root:

```bash
PYTHONDONTWRITEBYTECODE=1 python3 -m pytest -q -p no:cacheprovider tests/test_android_workspace_import_activation_source_contract.py tests/test_android_document_provider_responsiveness.py
```

The managed modes were added but not executed by the scoped worker. They do not
constitute an Android device or document-provider integration receipt.
