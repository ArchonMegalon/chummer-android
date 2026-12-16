using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // Real native projection/recovery, real leased account accessor and canonical
    // cold store. This is headless managed evidence, not a device/authentication
    // claim, nor proof that a matching successor belongs to one operation ID.
    // Existing headless refresh fixtures do not raise native OnAppearing. Model
    // its admission flags explicitly and join the new asynchronous disk boundary.
    private static async Task DamageJournalLoadAsync(Sr5PlaytimeDamageWizardPage page)
    {
        var generation = typeof(NativePageBase).GetField("_appearanceGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var subscribed = typeof(NativePageBase).GetField("_subscribed", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object priorGeneration = generation.GetValue(page)!;
        object priorSubscribed = subscribed.GetValue(page)!;
        generation.SetValue(page, Math.Max(1L, (long)priorGeneration));
        subscribed.SetValue(page, 1);
        try
        {
            await (Task)typeof(Sr5PlaytimeDamageWizardPage).GetMethod("PrepareForAppearanceRefreshAsync",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
                .Invoke(page, [CancellationToken.None])!;
            // Match NativePageBase.OnAppearing after the asynchronous read has joined.
            typeof(Sr5PlaytimeDamageWizardPage).GetMethod("Refresh",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.Invoke(page, null);
        }
        finally
        {
            generation.SetValue(page, priorGeneration);
            subscribed.SetValue(page, priorSubscribed);
        }
    }

    public static async Task RunDamageJournalAccountCasesAsync(string contentRoot)
    {
        string[] cases = ["ambiguous-root-overflow", "same-original", "same-successor", "b-original", "b-successor",
            "old-page-b", "old-page-aba", "fresh-page-aba", "legacy-a", "legacy-b",
            "admission-missing", "admission-value-only", "admission-invalidated",
            "admission-foreign-scope", "admission-false-with-lease", "admission-true-with-null"];
        var failures = new List<string>();
        int executed = 0;
        int setupFailures = 0;
        foreach (string scenario in cases)
        {
            executed++;
            try
            {
                if (scenario == "ambiguous-root-overflow")
                    await RunDamageAmbiguousRootOverflowAsync(contentRoot);
                else if (scenario.StartsWith("admission-", StringComparison.Ordinal))
                    await RunDamageJournalAdmissionFailureAsync(contentRoot, scenario);
                else
                    await RunDamageJournalAccountCaseAsync(contentRoot, scenario);
                Console.WriteLine("PASS damage journal account: " + scenario);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                failures.Add(scenario + ": " + error);
                string detail = error.ToString();
                bool setup = detail.Contains("SETUP:", StringComparison.Ordinal)
                    || detail.Contains("unjoined", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("did not join", StringComparison.OrdinalIgnoreCase);
                Console.WriteLine($"FAIL {(setup ? "SETUP" : "REGRESSION")} damage journal account: {scenario}: {detail}");
                if (setup)
                {
                    setupFailures++;
                    break; // Do not interpret later unavailable fixtures as product observations.
                }
            }
        }
        Console.WriteLine($"DAMAGE_JOURNAL_ACCOUNT total={cases.Length} executed={executed} passed={executed - failures.Count} failed={failures.Count} setupFailed={setupFailures} notRun={cases.Length - executed}");
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static async Task RunDamageJournalAdmissionFailureAsync(string contentRoot, string scenario)
    {
        using var account = new ActualAccountFixture();
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var probe = new JournalAdmissionProbe(owners, scenario);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, accountService: account.Account, retainedRuleSources: true,
            damageJournalAccessorDecorator: actual =>
            {
                Require(ReferenceEquals(actual, owners), "SETUP: journal fixture changed the real Core accessor.");
                return scenario switch
                {
                    "admission-missing" => null,
                    "admission-value-only" => new JournalValueOnlyOwner(owners),
                    _ => probe
                };
            });
        await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        var state = runtime.Coordinator.State;
        // Pure fixture projection seeds actual journal bytes without granting a
        // replacement lease or successful validator to the page under test.
        Require(Sr5PlaytimeDamageIntegrity.TryProject(ContactsOwnerA, state.Profile?.Created == true,
                state.Rules?.GameEdition, state.WorkspaceId, state.ContentRevision, state.SavedRevision,
                state.IsDirty, state.Error, state.ActiveConditionMonitor, JournalAccountTrack, out var snapshot)
                && snapshot.IsExact(), "SETUP: canonical clean account fixture did not project.");
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(snapshot, 3, Guid.NewGuid(), out var quote),
            "SETUP: fixture quote failed.");
        var store = JournalAccountStore(ContactsOwnerA, runtime.Id);
        Require(store.TryWriteReview(quote, Guid.NewGuid(), out var review, out var blocker)
                && store.TryBeginApplying(review, out _, out blocker), "SETUP: " + blocker);
        var journalBackend = JournalAccountBackend(ContactsOwnerA, runtime.Id);
        var otherJournalBackend = JournalAccountBackend(ContactsOwnerB, runtime.Id);
        var mutationBackend = new PreferencesSr5CareerMutationOwnerBackend();
        string journal = journalBackend.Read(), reservation = mutationBackend.Read();
        string otherJournal = otherJournalBackend.Read();
        var before = ReadJournalAccountRows(runtime);
        var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator, JournalAccountTrack, runtime.Id, store);
        int constructorCalls = probe.Calls;
        await DamageJournalLoadAsync(page);
        var after = ReadJournalAccountRows(runtime);
        Require(before.All(pair => after[pair.Key].Complete == pair.Value.Complete),
            "Failed lease admission changed a retained account row.");
        Require(journalBackend.Read() == journal && otherJournalBackend.Read() == otherJournal,
            "Failed lease admission changed an account's damage journal.");
        Require(mutationBackend.Read() == reservation,
            "Failed lease admission changed the unresolved mutation reservation.");
        Require(ReferenceEquals(state, runtime.Presenter.State),
            "Failed lease admission discarded or replaced the retained presenter state.");
        bool invalidated = scenario == "admission-invalidated";
        OwnerContextStamp liveOwner = owners.Capture();
        Require(invalidated
                ? liveOwner.Owner == ContactsOwnerB && liveOwner != state.DisplayOwnerContext
                : liveOwner == state.DisplayOwnerContext,
            "SETUP: lease admission did not exercise the intended owner transition.");
        // An owner switch retires the native display, not the presenter's retained
        // state or either account's data. Keeping A visible under B is not success.
        Require(ReferenceEquals(runtime.Coordinator.State, invalidated ? CharacterOverviewState.Empty : state),
            invalidated ? "Invalidated admission exposed the previous owner's display."
                : "Failed admission changed the still-current owner's display.");
        Require(JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot") is null
                && JournalAccountField<Sr5PlaytimeDamageJournal>(page, "_journal") is null
                && !string.IsNullOrWhiteSpace(JournalAccountField<string>(page, "_notice")),
            "Failed lease admission exposed page history or omitted its denial notice.");
        Require(owners.ActiveLeases == 0 && probe.Foreign.ActiveLeases == 0,
            "Failed lease admission leaked an original or foreign lease.");
        Console.WriteLine($"DAMAGE_JOURNAL_ADMISSION_CALLS scenario={scenario} constructor={constructorCalls} load={probe.Calls - constructorCalls} total={probe.Calls} leases={owners.ActiveLeases} foreignLeases={probe.Foreign.ActiveLeases} accountRequests={account.Requests}");
        Require(probe.Calls == (scenario is "admission-missing" or "admission-value-only" ? 0 : 1),
            "The intended lease-admission boundary was not exercised exactly once.");
        int callsAfterLoad = probe.Calls;
        DamagePickerRefresh10813(page);
        Require(probe.Calls == callsAfterLoad && probe.Boundaries.All(boundary => boundary == "journal-load")
                && DamagePickerElements10813(page).OfType<Microsoft.Maui.Controls.Label>()
                    .Any(label => label.Text == JournalAccountField<string>(page, "_notice")),
            "Denied history rendering retried admission or hid the refusal notice.");
        Console.WriteLine("DAMAGE_JOURNAL_BOUNDARIES " + JsonSerializer.Serialize(probe.Boundaries));
        Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
            "Offline damage admission fixture unexpectedly accessed account transport.");
        Console.WriteLine($"DAMAGE_JOURNAL_ADMISSION scenario={scenario} calls={probe.Calls} rowsUnchanged=true journalUnchanged=true otherJournalUnchanged=true reservationUnchanged=true presenterRetained=true displayRetired={invalidated} leases=0");
    }

    private sealed class JournalValueOnlyOwner(ControlledLinkedOwner actual) : IOwnerContextAccessor
    {
        public OwnerScope Current => actual.Current;
    }

    // Hostile capability-return contracts wrap genuine test issuer leases. No
    // wrapper fabricates a successful mutation/receipt or changes Core's client.
    private sealed class JournalAdmissionProbe(ControlledLinkedOwner actual, string scenario) : IOwnerContextLeaseAccessor
    {
        public readonly ControlledLinkedOwner Foreign = new();
        public int Calls;
        public readonly List<string> Boundaries = [];
        public OwnerScope Current => actual.Current;
        public OwnerContextStamp Capture() => actual.Capture();
        public bool TryAcquire(OwnerContextStamp expected, [NotNullWhen(true)] out IOwnerContextLease? lease)
        {
            Calls++;
            Boundaries.Add(new System.Diagnostics.StackTrace().GetFrames().Any(frame =>
                frame.GetMethod()?.Name == "ProjectForOriginalOwner") ? "render-projection" : "journal-load");
            lease = null;
            if (scenario == "admission-invalidated")
            {
                actual.Set(ContactsOwnerB);
                return actual.TryAcquire(expected, out lease);
            }
            if (scenario == "admission-foreign-scope")
            {
                Foreign.Set(ContactsOwnerB);
                return Foreign.TryAcquire(Foreign.Capture(), out lease);
            }
            if (scenario == "admission-false-with-lease")
            {
                Require(actual.TryAcquire(expected, out lease), "SETUP: genuine lease unavailable.");
                return false;
            }
            if (scenario == "admission-true-with-null")
            {
                lease = null!; // Deliberate hostile contract violation.
                return true;
            }
            throw new InvalidOperationException("Unexpected admission fixture.");
        }
    }

    private static async Task RunDamageJournalAccountCaseAsync(string contentRoot, string scenario)
    {
        using var account = new ActualAccountFixture();
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, accountService: account.Account, retainedRuleSources: true);
        await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        OwnerContextStamp originalStamp = owners.Capture();
        var aBackend = JournalAccountBackend(ContactsOwnerA, runtime.Id);
        var bBackend = JournalAccountBackend(ContactsOwnerB, runtime.Id);
        var ownerBackend = new PreferencesSr5CareerMutationOwnerBackend();
        var aStore = JournalAccountStore(ContactsOwnerA, runtime.Id);
        var original = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(runtime.Coordinator,
            originalStamp, runtime.Id, JournalAccountTrack);
        Require(original is { Filled: 2, WorkspaceRevision: 1, SavedRevision: 1 }
                && original.AccountOwner == ContactsOwnerA && original.IsExact(),
            "SETUP: real leased A projection was unavailable.");
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(original!, 3, Guid.NewGuid(), out var quote),
            "SETUP: real projection could not be quoted.");
        // Seed durable Applying through the actual journal store. No mutation or
        // fabricated canonical Core receipt is supplied by this fixture.
        Require(aStore.TryWriteReview(quote, Guid.NewGuid(), out var review, out var blocker)
                && aStore.TryBeginApplying(review, out _, out blocker), "SETUP: " + blocker);
        Require(aStore.TryRead(out var applying, out blocker)
                && applying is { Phase: Sr5PlaytimeDamageTransactionPhase.Applying }, "SETUP: " + blocker);
        var originalPage = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
            JournalAccountTrack, runtime.Id, aStore);

        bool legacy = scenario.StartsWith("legacy-", StringComparison.Ordinal);
        string legacyKey = "sr5.playtime.damage.physical." + JournalAccountHash(runtime.Id.Value) + ".v1";
        const string legacyBytes = "{\"SchemaVersion\":1,\"Phase\":1,\"unbound-history\":true}";
        if (legacy)
        {
            // Model unattributed old storage; no claim that an unbound record
            // can be authenticated or safely assigned to the current account.
            runtime.Settings.Set(legacyKey, legacyBytes);
        }
        bool toB = scenario is "b-original" or "b-successor" or "old-page-b" or "legacy-b";
        bool aba = scenario is "old-page-aba" or "fresh-page-aba";
        if (toB || aba)
        {
            owners.Set(ContactsOwnerB);
            if (aba) owners.Set(ContactsOwnerA);
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
            Require(owners.Capture() != originalStamp, "SETUP: owner transition did not advance its real epoch.");
        }
        bool successor = scenario is "same-successor" or "b-successor";
        if (successor)
        {
            // This independently seeds a saved successor in the selected owner
            // partition; it does NOT attribute that mutation to A's journal.
            var successorBefore = ReadJournalAccountRows(runtime);
            try
            {
                await runtime.Coordinator.ApplyConditionMonitorEditAsync(new(JournalAccountTrack, 3), default);
            }
            catch
            {
                var cold = ReadJournalAccountRows(runtime);
                Console.WriteLine("DAMAGE_JOURNAL_SUCCESSOR_SETUP_FAILURE " + JsonSerializer.Serialize(new
                {
                    scenario, liveOwner = owners.Capture().Owner.Value,
                    before = successorBefore.ToDictionary(pair => pair.Key,
                        pair => new { pair.Value.Content, pair.Value.Saved, pair.Value.Filled }),
                    after = cold.ToDictionary(pair => pair.Key,
                        pair => new { pair.Value.Content, pair.Value.Saved, pair.Value.Filled }),
                    journalPhase = applying!.Phase.ToString(), accountRequests = account.Requests,
                    presenterContent = runtime.Presenter.State.ContentRevision,
                    presenterSaved = runtime.Presenter.State.SavedRevision
                }));
                throw; // Retain the uncertain outcome; never replay this mutation.
            }
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(owners.Capture().Owner, runtime.Id);
            Require(saved.Success && saved.Value is { ContentRevision: 2, SavedRevision: 2 } receipt
                    && receipt.Id == runtime.Id, "SETUP: real atomic successor checkpoint failed.");
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 2);
        }
        var before = ReadJournalAccountRows(runtime);
        string aBytes = aBackend.Read(), bBytes = bBackend.Read(), sharedBytes = ownerBackend.Read();
        Require(aBytes.Length > 0 && bBytes.Length == 0 && sharedBytes.Length > 0,
            "SETUP: A journal/global reservation and empty B namespace were not preserved.");
        OwnerScope liveAccount = owners.Capture().Owner;
        bool oldPage = scenario.StartsWith("old-page-", StringComparison.Ordinal);
        var page = oldPage ? originalPage : new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
            JournalAccountTrack, runtime.Id, JournalAccountStore(liveAccount, runtime.Id));
        CharacterOverviewState displayed = runtime.Coordinator.State;
        await DamageJournalLoadAsync(page);
        // Join journal I/O before independent cold reads. No task or lease
        // survives observation; this direct refresh fixture models appearance.
        var after = ReadJournalAccountRows(runtime);
        string afterA = aBackend.Read(), afterB = bBackend.Read(), afterShared = ownerBackend.Read();
        var pageSnapshot = JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot");
        var pageJournal = JournalAccountField<Sr5PlaytimeDamageJournal>(page, "_journal");
        string? notice = JournalAccountField<string>(page, "_notice");
        Console.WriteLine("DAMAGE_JOURNAL_ACCOUNT_OBSERVATION " + JsonSerializer.Serialize(new
        {
            scenario, originalOwner = originalStamp.Owner.NormalizedValue,
            originalEpoch = originalStamp.TransitionRevision,
            liveOwner = liveAccount.NormalizedValue, liveEpoch = owners.Capture().TransitionRevision,
            before = before.ToDictionary(p => p.Key, p => new { p.Value.Content, p.Value.Saved, p.Value.Filled, p.Value.Digest }),
            after = after.ToDictionary(p => p.Key, p => new { p.Value.Content, p.Value.Saved, p.Value.Filled, p.Value.Digest }),
            journalAChanged = aBytes != afterA, journalBChanged = bBytes != afterB,
            sharedOwnerChanged = sharedBytes != afterShared,
            pageSnapshotOwner = pageSnapshot?.AccountOwner.NormalizedValue,
            pagePhase = pageJournal?.Phase.ToString(), notice, owners.ActiveLeases
        }));
        Require(before.All(pair => after[pair.Key].Complete == pair.Value.Complete)
                && ReferenceEquals(displayed, runtime.Coordinator.State) && owners.ActiveLeases == 0,
            "Recovery changed canonical rows/display or leaked a real owner lease.");
        Require(afterB == bBytes, "Recovery changed another account's journal namespace.");
        if (legacy || toB || oldPage)
        {
            Require(afterA == aBytes && afterShared == sharedBytes,
                "Wrong-account/stale/legacy recovery changed A's journal or released its shared reservation.");
            if (legacy)
                Require(pageSnapshot is null && pageJournal is null
                        && notice == Sr5PlaytimeDamageJournalStore.LegacyUnattributedBlocker
                        && runtime.Settings.Get(legacyKey, string.Empty) == legacyBytes,
                    "Legacy recovery must remain explicitly quarantined, without clearing old bytes.");
            else if (oldPage)
                Require(pageSnapshot is null && pageJournal is null && !string.IsNullOrWhiteSpace(notice),
                    "An old displayed epoch cannot project or read history after B/ABA.");
            else
                Require(pageSnapshot?.AccountOwner == ContactsOwnerB && pageJournal is null,
                    "B may display B's exact runner, but must not borrow A's journal.");
        }
        else
        {
            Require(pageJournal is not null && pageJournal.IsExact()
                    && pageJournal.Quote.Original.AccountOwner == ContactsOwnerA
                    && pageJournal.Phase == (successor ? Sr5PlaytimeDamageTransactionPhase.Applied
                        : Sr5PlaytimeDamageTransactionPhase.Reviewed)
                    && afterShared.Length == 0,
                "Same stable account recovery failed its existing exact resolution semantics.");
            if (successor)
                Require(pageJournal!.Receipt is { } recovered && recovered.IsExact()
                        && recovered.AccountOwner == ContactsOwnerA
                        && recovered.ExpectedWorkspaceRevision == 1 && recovered.AppliedWorkspaceRevision == 2,
                    "Same-account recovered history lost its stable account/revision binding.");
            // Cold store reconstructs the same history without executing Core.
            Require(JournalAccountStore(ContactsOwnerA, runtime.Id).TryRead(out var cold, out blocker)
                    && cold == pageJournal && aBackend.Read() == afterA,
                "Cold same-account history replay changed the durable journal.");
        }
        Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
            "Offline damage recovery fixture unexpectedly accessed account transport.");
    }

    private const WorkspaceConditionMonitorTrack JournalAccountTrack = WorkspaceConditionMonitorTrack.Physical;
    private static Sr5PlaytimeDamageJournalStore JournalAccountStore(OwnerScope owner, CharacterWorkspaceId id)
        => Sr5PlaytimeDamageJournalStore.CreateDefault(owner, JournalAccountTrack, id);
    private static PreferencesSr5PlaytimeDamageJournalBackend JournalAccountBackend(OwnerScope owner, CharacterWorkspaceId id)
        => new(owner, JournalAccountTrack, id);
    private static T? JournalAccountField<T>(object target, string name) where T : class
        => (T?)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!
            .GetValue(target);
    private static string JournalAccountHash(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private sealed record JournalAccountRow(long Content, long Saved, string Filled, string Digest, string DocumentDigest, string Complete);
    private static Dictionary<string, JournalAccountRow> ReadJournalAccountRows(NativeRewardRuntime runtime)
    {
        var cold = new FileWorkspaceStore(runtime.StateDirectory);
        return new[] { (Name: "a", Owner: ContactsOwnerA), (Name: "b", Owner: ContactsOwnerB) }
            .ToDictionary(pair => pair.Name, pair =>
            {
                var read = cold.Get(pair.Owner, runtime.Id);
                Require(read.Success && read.Value is not null, "SETUP: canonical cold row unavailable.");
                var row = read.Value!;
                string exact = JsonSerializer.Serialize(row);
                return new JournalAccountRow(row.ContentRevision, row.SavedRevision,
                    XDocument.Parse(row.Document.Content).Root!.Element("physicalcmfilled")?.Value ?? "",
                    JournalAccountHash(exact), JournalAccountHash(JsonSerializer.Serialize(row.Document)), exact);
            });
    }

    // A standard saved Human Career runner, with the same source-owned native
    // attribute rows consumed by Core's sheet/condition authority. The old fixture
    // omitted these rows and confused root overflow damage with overflow capacity.
    // Explicit alternate saved tracks are the supported legacy projection. A
    // valid ordinary runner remains source-derived even without retained capture.
    private static string JournalAccountLegacyRunner(string contentRoot)
    {
        var document = XDocument.Parse(JournalAccountCareerRunner(contentRoot));
        document.Root!.Add(new XElement("physicalcmiscorecm", "True"));
        return document.ToString(SaveOptions.DisableFormatting);
    }

    private static string JournalAccountCareerRunner(string contentRoot, bool ambiguousOverflow = false)
    {
        var human = XDocument.Load(Path.Combine(contentRoot, "data", "metatypes.xml")).Root!
            .Element("metatypes")!.Elements("metatype").Single(x => x.Element("name")?.Value == "Human");
        var root = XElement.Parse($"""
            <character><name>Account-bound damage recovery fixture</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
            <metatypeguid>{human.Element("id")!.Value}</metatypeguid>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
            <created>True</created><karma>30</karma><nuyen>1000</nuyen><streetcred>10</streetcred>
            <notoriety>4</notoriety><publicawareness>6</publicawareness><burntstreetcred>0</burntstreetcred><improvements/>
            <attributes/>
            <physicalcm>10</physicalcm><physicalcmoverflow>0</physicalcmoverflow><physicalcmfilled>2</physicalcmfilled>
            <stuncm>10</stuncm><stuncmfilled>4</stuncmfilled><contacts/><expenses/>
            <notes>Preserve journal account data</notes></character>
            """);
        foreach (string name in new[] { "BOD", "AGI", "REA", "STR", "CHA", "INT", "LOG", "WIL", "EDG" })
        {
            string key = name.ToLowerInvariant();
            int minimum = (int)human.Element(key + "min")!;
            int value = name == "EDG" ? minimum : 4;
            root.Element("attributes")!.Add(new XElement("attribute", new XElement("name", name),
                new XElement("metatypemin", minimum), new XElement("metatypemax", (int)human.Element(key + "max")!),
                new XElement("metatypeaugmax", (int)human.Element(key + "aug")!),
                new XElement("base", value - minimum), new XElement("karma", 0), new XElement("totalvalue", value)));
        }
        if (ambiguousOverflow) root.SetElementValue("physicalcmoverflow", 3);
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static Task RunDamageAmbiguousRootOverflowAsync(string contentRoot)
        => RunDamageOverflowAuthorityCasesAsync(contentRoot, ambiguousOnly: true);

    private static async Task SeedJournalAccountRuntimeAsync(NativeRewardRuntime runtime, ControlledLinkedOwner owners,
        string contentRoot)
    {
        Require(owners.Capture().Owner == ContactsOwnerA && !owners.Capture().Owner.IsLocalSingleUser,
            "SETUP: canonical fixture requires the independent signed-in test owner A.");
        await runtime.LoadRunnerAsync(JournalAccountCareerRunner(contentRoot));
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(ContactsOwnerA, runtime.Id);
        Require(original.Success && original.Value is not null, "SETUP: A row unavailable.");
        var monitor = CharacterCurrentConditionMonitorQuery.Project(original.Value!, runtime.SourceResolver);
        Require(monitor is { PhysicalTrack: 10, StunTrack: 10, PhysicalFilled: 2, StunFilled: 4,
                PhysicalOverflow: 4, SourceDerivedEditAvailable: true, LegacySavedEditAvailable: true }
                && !string.IsNullOrWhiteSpace(monitor.SourceAuthorityDigest),
            "SETUP: selected Core did not derive canonical Human capacities/damage/source authority.");
        Console.WriteLine("DAMAGE_CANONICAL_MONITOR " + JsonSerializer.Serialize(monitor));
        Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, original.Value!.Document).Success
                && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success,
            "SETUP: real owner-scoped same-ID B clone/checkpoint failed.");
        await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
        var rows = ReadJournalAccountRows(runtime);
        Require(rows.Values.All(row => row.Content == 1 && row.Saved == 1 && row.Filled == "2")
                && rows["a"].DocumentDigest == rows["b"].DocumentDigest, "SETUP: original saved partitions differ.");
    }

    private static async Task OpenJournalAccountMonitorAsync(NativeRewardRuntime runtime)
    {
        // Activation lands on Overview; resolve the real action from Combat.
        await runtime.Coordinator.SelectTabAsync("tab-combat", default);
        var surface = runtime.Services.GetRequiredService<IShellSurfaceResolver>()
            .Resolve(runtime.Presenter.State, runtime.Shell.State);
        Require(surface.ActiveTabId == "tab-combat"
                && surface.WorkspaceActions.Any(item => item.Id == "tab-combat.conditionmonitor"),
            "SETUP: selected Combat tab did not project its real condition-monitor action.");
        await runtime.Presenter.ExecuteWorkspaceActionAsync(
            surface.WorkspaceActions.Single(item => item.Id == "tab-combat.conditionmonitor"), default);
    }

    private static async Task HydrateJournalAccountRuntimeAsync(NativeRewardRuntime runtime,
        ControlledLinkedOwner owners, long revision)
    {
        await ActivateSavedOwnedRuntimeAsync(runtime, owners, revision);
        Trace("activated");
        Chummer.Application.Workspaces.RecoveryPhaseMeasurement.SetEnabled(true);
        await OpenJournalAccountMonitorAsync(runtime);
        Trace("condition-monitor");
        var denied = Chummer.Application.Workspaces.RecoveryPhaseMeasurement.Drain()
            .Where(item => item.State == Chummer.Application.Workspaces.RecoveryPhaseState.Denied)
            .Select(item => item.Phase.ToString());
        Console.WriteLine("DAMAGE_CONDITION_REFUSALS " + string.Join(",", denied));
        Chummer.Application.Workspaces.RecoveryPhaseMeasurement.SetEnabled(false);
        var state = runtime.Coordinator.State;
        Require(state.WorkspaceId == runtime.Id && state.Session.ActiveWorkspaceId == runtime.Id
                && state.DisplayOwnerContext == owners.Capture() && state.Session.OwnerContext == owners.Capture()
                && runtime.Shell.State.OwnerContext == owners.Capture() && state.Error is null
                && state.ConflictState is null && !state.IsBusy && !state.IsDirty
                && state.ContentRevision == revision && state.SavedRevision == revision
                && state.ActiveConditionMonitor is { CareerEditable: true },
            "SETUP: live owner/display/session/shell/clean revision did not hydrate.");

        void Trace(string stage)
        {
            var displayed = runtime.Coordinator.State;
            var raw = runtime.Presenter.State;
            var owner = owners.Capture();
            Console.WriteLine("DAMAGE_HYDRATE " + JsonSerializer.Serialize(new
            {
                stage,
                workspace = displayed.WorkspaceId == runtime.Id,
                active = displayed.Session.ActiveWorkspaceId == runtime.Id,
                displayOwner = displayed.DisplayOwnerContext == owner,
                sessionOwner = displayed.Session.OwnerContext == owner,
                shellOwner = runtime.Shell.State.OwnerContext == owner,
                displayed.ContentRevision, displayed.SavedRevision, displayed.IsBusy, displayed.IsDirty,
                error = displayed.Error is not null, conflict = displayed.ConflictState is not null,
                monitor = displayed.ActiveConditionMonitor is not null,
                editable = displayed.ActiveConditionMonitor?.CareerEditable,
                rawWorkspace = raw.WorkspaceId == runtime.Id,
                rawActive = raw.Session.ActiveWorkspaceId == runtime.Id,
                rawDisplayOwner = raw.DisplayOwnerContext == owner,
                rawSessionOwner = raw.Session.OwnerContext == owner,
                rawRevision = raw.ContentRevision, rawSavedRevision = raw.SavedRevision,
                rawError = raw.Error,
                rawCreated = raw.Profile?.Created, rawEdition = raw.Rules?.GameEdition
            }));
        }
    }
}
