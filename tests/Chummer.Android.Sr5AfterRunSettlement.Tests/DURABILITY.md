The opt-in `DurabilityModel=true` build runs the production Android preference
branch against a managed SharedPreferences failure model. It uses this existing
console test project and the existing After Run fixture. It does not use an
Android SDK, emulator, Java runtime or physical storage device.

Run each case in a fresh process with a new private state-file path. Production
uncertainty deliberately has no in-process reset. For example, with the normal
Core project location (or an existing offline `ChummerCoreReferenceDirectory`)
configured and host build admission satisfied:

```sh
dotnet run --project tests/Chummer.Android.Sr5AfterRunSettlement.Tests -p:DurabilityModel=true -- owner-false /tmp/settlement-owner-false.json
```

Cases: `owner-false`, `checkpoint-false`, `checkpoint-throw`, `legacy`,
`partition`, `blocked`, `cancel`, `owner-remove-false`,
`checkpoint-remove-false`, `remove-success`, `success`.
Run `reopen` in a separate process against the state file from `success`.

The model changes memory before reporting a failed commit. Its MAUI adapter
uses asynchronous Apply semantics so the same assertions expose the original
pre-dispatch defect when compiled against the original production sources.
Successful commits persist the model's dictionary to its private file; reopening
that file tests process recovery of the model, not Android crash/power-loss
durability. `blocked` exercises an off-thread fence, not native frame rendering.
The ordinary build of this project retains its existing host preference stub.
