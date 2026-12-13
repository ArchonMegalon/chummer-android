using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDamageCorrectionContractAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string[] cases = ["phone-apply", "phone-clear", "phone-read-denied", "notification-throws",
                "owner-switch", "legacy-dirty", "wizard-atomic",
                "phone-unverified-mutation", "wizard-unverified-mutation",
                "phone-unverified-read", "wizard-unverified-read"];
            int passed = 0;
            foreach (string scenario in cases)
            {
                await RunDamageCorrectionCaseAsync(contentRoot, ui, scenario);
                passed++;
                Console.WriteLine("PASS damage correction contract: " + scenario);
            }
            Console.WriteLine($"DAMAGE_CORRECTION total={cases.Length} passed={passed} failed=0");
        });
    }

    private static async Task RunDamageCorrectionCaseAsync(string contentRoot, IssuedPageUiContext ui, string scenario)
    {
        bool legacy = scenario == "legacy-dirty";
        using var account = new ActualAccountFixture();
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: account.Account, retainedRuleSources: !legacy);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        if (!legacy) await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
        else
        {
            // Explicit legacy alternate saved track, with no retained/current capture.
            await runtime.LoadRunnerAsync(JournalAccountLegacyRunner(contentRoot));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var row = store.Get(ContactsOwnerA, runtime.Id).Value!;
            Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, row.Document).Success
                && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success, "SETUP: legacy B row missing.");
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
        }
        var original = runtime.Coordinator.State;
        if (legacy) Require(original.ActiveConditionMonitor is { SourceDerivedEditAvailable: false }
            && original.ActiveConditionMonitor.Tracks.Single(x => x.Track == JournalAccountTrack).ActsAsAlternateTrack,
            "SETUP: legacy test did not use Core's explicit alternate saved-track projection.");
        var owner = owners.Capture();
        var before = ReadJournalAccountRows(runtime);
        var initialXml = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!.Document.Content;
        var presenter = DispatchProxy.Create<ICorrectionPresenterProbe, CorrectionPresenterProbe>();
        var writes = (CorrectionPresenterProbe)presenter;
        writes.Inner = runtime.Presenter;
        writes.Unverified = scenario.EndsWith("-unverified-mutation", StringComparison.Ordinal);
        var client = DispatchProxy.Create<ICorrectionClientProbe, CorrectionClientProbe>();
        var reads = (CorrectionClientProbe)client;
        reads.Inner = runtime.Client;
        reads.ExpectedOwner = owner;
        reads.ExpectedId = runtime.Id;
        reads.Deny = scenario == "phone-read-denied";
        reads.Unverified = scenario.EndsWith("-unverified-read", StringComparison.Ordinal);
        bool unverified = reads.Deny || reads.Unverified || writes.Unverified;
        void Inject(string name, object value) => typeof(RunnerSessionCoordinator)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(runtime.Coordinator, value);
        Inject("_presenter", presenter);
        Inject("_client", client);
        int hooks = 0;
        EventHandler hook = (_, _) =>
        {
            if (hooks != 0) return;
            if (scenario == "notification-throws" && runtime.Coordinator.Notice == "Damage saved.")
            {
                hooks++;
                throw new IOException("Synthetic optional damage feedback failure");
            }
            if (scenario == "owner-switch" && runtime.Coordinator.State is { ContentRevision: 2, SavedRevision: 2 })
            {
                hooks++;
                Require(owners.ActiveLeases == 0, "SETUP: owner transition hook retained a lease.");
                owners.Set(ContactsOwnerB);
            }
        };
        runtime.Coordinator.Changed += hook;
        bool accepted = false, ownerReadRefused = false;
        NativePageBase? page = null;
        int filled = scenario == "phone-clear" ? 0 : 3;
        try
        {
            if (scenario.StartsWith("phone-", StringComparison.Ordinal))
            {
                page = new ConditionMonitorEditPage(runtime.Coordinator, JournalAccountTrack);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(page, animated: false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var button = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId ==
                    (filled == 0 ? "condition-monitor-clear-physical" : "condition-monitor-save-physical"));
                IssuedElements(page).OfType<Picker>().Single().SelectedIndex = filled;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                string expectedNotice = unverified
                    ? "The damage change could not be verified for the original runner. Reopen it to review the outcome before retrying."
                    : "Damage saved.";
                string? expectedLabel = PhoneStrings.RunnerNotice(expectedNotice);
                Console.WriteLine("DAMAGE_CORRECTION_PHONE_FEEDBACK " + JsonSerializer.Serialize(new
                { scenario, expectedNotice, actualNotice = runtime.Coordinator.Notice, writes.Applies, writes.Saves, reads.Reads,
                    labels = IssuedElements(page).OfType<Label>().Select(x => x.Text).ToArray(),
                    alerts = alerts.Titles.ToArray(), runtime.Coordinator.State.ContentRevision, runtime.Coordinator.State.SavedRevision }));
                Require(runtime.Coordinator.Notice == expectedNotice
                    && !string.IsNullOrWhiteSpace(expectedLabel)
                    && IssuedElements(page).OfType<Label>().Any(x => x.Text == expectedLabel),
                    "The actual phone editor did not show its saved/unverified outcome.");
                // A delayed callback from the old rendered control cannot repeat a write.
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                Require(writes.Applies == 1, "A detached correction button replayed its mutation.");
                accepted = !unverified;
            }
            else if (scenario.StartsWith("wizard-", StringComparison.Ordinal))
            {
                var receipt = await runtime.Coordinator.TryApplyAndSaveBoundConditionMonitorEditAsync(
                    new(JournalAccountTrack, filled), original, () => true);
                accepted = receipt is { ContentRevision: 2, SavedRevision: 2 } && receipt.Id == runtime.Id;
                if (unverified) Require(receipt is null && runtime.Coordinator.Notice != "Damage saved.",
                    "The wizard treated an unavailable result as a verified save.");
            }
            else
            {
                try
                {
                    accepted = await runtime.Coordinator.TryApplyBoundConditionMonitorEditAsync(
                        new(JournalAccountTrack, filled), original, () => true);
                }
                catch (InvalidOperationException error) when (scenario == "owner-switch"
                    && error.Message == "Owner authority changed before dispatch. Reopen the operation before editing.")
                {
                    // The real owner-bound checkpoint read refuses the retired
                    // stamp. This is uncertainty, never authority to replay.
                    ownerReadRefused = true;
                }
            }

            var after = ReadJournalAccountRows(runtime); // New FileWorkspaceStore for both partitions.
            var actual = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
            var expectedXml = XDocument.Parse(initialXml);
            expectedXml.Root!.Element("physicalcmfilled")!.Value = filled.ToString();
            bool expectedAccepted = !unverified && scenario != "owner-switch";
            Require(accepted == expectedAccepted && writes.Applies == 1 && writes.Saves == 0
                && reads.Reads == (legacy || writes.Unverified ? 0 : 1), "Correction did not join exactly one mutation/read with no second save.");
            Require(actual.ContentRevision == 2 && actual.SavedRevision == (legacy ? 1 : 2)
                && after["b"].Complete == before["b"].Complete
                && XDocument.Parse(actual.Document.Content).ToString(SaveOptions.DisableFormatting)
                    == expectedXml.ToString(SaveOptions.DisableFormatting)
                && owners.ActiveLeases == 0, "Correction changed extra bytes, wrong owner, revision, or leaked a lease.");
            Require(ownerReadRefused == (scenario == "owner-switch"), "Unexpected original-owner read admission.");
            Require(hooks == (scenario is "notification-throws" or "owner-switch" ? 1 : 0), "Intended postcommit hook was not exercised.");
            if (legacy) Require(runtime.Coordinator.State.IsDirty && runtime.Coordinator.Notice == "Damage track updated.",
                "Uncaptured legacy correction no longer remains dirty.");
            // Old issued frames remain refused after success, uncertainty, or owner drift.
            Require(!await runtime.Coordinator.TryApplyBoundConditionMonitorEditAsync(new(JournalAccountTrack, filled), original, () => true)
                && writes.Applies == 1 && writes.Saves == 0, "Old correction frame replayed after its first dispatch.");
            Require(account.Requests == 0 && !account.Account.Snapshot.IsLinked, "Correction accessed account transport.");
            Console.WriteLine("DAMAGE_CORRECTION_OBSERVATION " + JsonSerializer.Serialize(new
            {
                scenario, accepted, writes.Applies, writes.Saves, reads.Reads, hooks, ownerReadRefused,
                before = before.ToDictionary(x => x.Key, x => new { x.Value.Content, x.Value.Saved, x.Value.Filled, x.Value.Digest }),
                after = after.ToDictionary(x => x.Key, x => new { x.Value.Content, x.Value.Saved, x.Value.Filled, x.Value.Digest }),
                notice = runtime.Coordinator.Notice, account.Requests, owners.ActiveLeases
            }));
        }
        finally
        {
            if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
            runtime.Coordinator.Changed -= hook;
            Inject("_presenter", runtime.Presenter);
            Inject("_client", runtime.Client);
        }
    }
}

public interface ICorrectionPresenterProbe : ICharacterOverviewPresenter,
    IOwnerBoundWorkspaceMutationPresenter, IOwnerBoundWorkspacePersistencePresenter { }
public class CorrectionPresenterProbe : DispatchProxy
{
    public object Inner = null!;
    public int Applies, Saves;
    public bool Unverified;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "ApplyConditionMonitorEditAsync")
        {
            Applies++;
            if (Unverified)
                return MissingOutcome((Task<CommandResult<WorkspaceRevisionReceipt>>)method.Invoke(Inner, args)!);
        }
        if (method.Name == "SaveAsync") Saves++;
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException!).Throw(); throw; }
    }
    // A real write can finish before the adapter loses its authoritative outcome.
    // Keep the genuine payload and success bit to exercise both admission checks.
    internal static async Task<CommandResult<T>> MissingOutcome<T>(Task<CommandResult<T>> response)
        where T : class
    {
        var actual = await response;
        if (!actual.Success || actual.Outcome != WorkspaceOperationOutcome.Success || actual.Value is null)
            throw new InvalidOperationException("The underlying operation did not succeed.");
        return actual with { OperationOutcome = WorkspaceOperationOutcome.Unavailable };
    }
}
public interface ICorrectionClientProbe : IChummerClient, IOwnerBoundWorkspaceMutationClient, IOwnerBoundShellStateClient { }
public class CorrectionClientProbe : DispatchProxy
{
    public object Inner = null!;
    public OwnerContextStamp ExpectedOwner;
    public CharacterWorkspaceId ExpectedId;
    public bool Deny, Unverified;
    public int Reads;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "GetWorkspaceAsync" && args is [OwnerContextStamp owner, CharacterWorkspaceId id, CancellationToken _])
        {
            Reads++;
            if (owner != ExpectedOwner || id != ExpectedId) throw new InvalidOperationException("Checkpoint read recaptured an owner or runner.");
            if (Unverified)
                return CorrectionPresenterProbe.MissingOutcome((Task<CommandResult<WorkspaceDocumentSnapshot>>)method.Invoke(Inner, args)!);
            if (Deny) return Task.FromResult(new CommandResult<WorkspaceDocumentSnapshot>(false, null,
                "Synthetic unavailable checkpoint read", WorkspaceOperationOutcome.Unavailable));
        }
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException!).Throw(); throw; }
    }
}
