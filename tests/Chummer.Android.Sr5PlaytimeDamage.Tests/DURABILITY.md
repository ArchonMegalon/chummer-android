The opt-in `DurabilityModel=true` build runs the production damage wizard/review
pages, transaction journal, shared mutation owner store and `Sr5DurablePreferences`
Android branch with real MAUI controls. The existing managed preference model
separates memory, asynchronous Apply and Commit, including memory changes before
Commit returns false or throws. Core mutation/save, the page lifecycle, navigation
and account transitions are explicit boundary seams.

Build the existing project with `-p:DurabilityModel=true` and the usual local Core
and Presentation roots, then run `python3 run_durability.py --assembly <test.dll>
--output <new-empty-directory>`. The worker used the existing small compiler
references instead of restoring packages or building Android. Each case and reopen
runs in a separate process. The script refuses to reuse an output directory.

Both Physical and Stun cover review and Applying commit failures, shared ownership,
resolution and removal failures, lost responses before/after modeled authority
commit, fresh-process recovery without dispatch, UI responsiveness while a commit
is held, duplicate callbacks, account/runner/page changes, untouched other-track
and foreign-account bytes, and fail-closed unattributed legacy records. A separate
compile with actual API 36/MAUI Essentials bindings checks the production Android
storage calls; it is not device execution.

The native interaction fixtures also await asynchronous journal I/O. Their direct
refresh fixtures explicitly model appearance admission; the review-owner fixture
continues to drive actual NativePageBase lifecycle/button dispatch. These tests do
not claim physical-device durability, Android process-kill acceptance or new Core
operation-ID attribution. After Run healing and shared stable stores are unchanged.
