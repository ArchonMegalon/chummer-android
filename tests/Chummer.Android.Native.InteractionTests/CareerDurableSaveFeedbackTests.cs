using System.Reflection;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;

// Actual coordinator and canonical attribute quote/receipt rules, controlled
// presenter/owner/shell inputs. These are native orchestration regressions,
// not evidence of Core persistence, provider authority or device execution.
internal static class CareerDurableSaveFeedbackTests
{
    internal static async Task RunAsync()
    {
        Require(!AndroidE2EAuthority.Enabled, "Run the focused cases with diagnostic authority disabled.");
        await ExpenseCorrectionsAsync();
        foreach (bool attribute in new[] { false, true })
        {
            await RefreshFaultKeepsSavedOutcomeAsync(attribute, checkpointed: false);
            await RefreshFaultKeepsSavedOutcomeAsync(attribute, checkpointed: true);
            await PostCommitCancellationKeepsSavedOutcomeAsync(attribute);
            await IncompleteSaveNeverBecomesSuccessAsync(attribute);
            await PrecommitErrorsPropagateAsync(attribute);
            await ReplacementSuppressesFeedbackAsync(attribute);
            await LaterAttemptRetiresPendingFeedbackAsync(attribute);
        }
        using (var host = new Host())
        {
            host.AttributeReceipt = host.AttributeReceipt with { ExpenseId = Guid.NewGuid() };
            Require(!await host.ApplyAsync(attribute: true) && host.Saves == 0
                && !host.Coordinator.HasDurableSaveNotice && host.Coordinator.Notice is null,
                "A mismatched attribute expense receipt became durable success.");
        }
        Console.WriteLine("PASS native Career save feedback: exact successor, refresh faults/cancellation, incomplete saves, precommit errors, replacement and stale attempts");
    }

    private static async Task ExpenseCorrectionsAsync()
    {
        foreach (bool karma in new[] { false, true })
        {
            string notice = karma ? "Karma expense saved." : "Nuyen expense saved.";
            foreach (string outcome in new[] { "dirty", "checkpointed", "wrong-command", "wrong-owner", "bad-digest",
                "unknown", "unknown-clean", "rejected", "changed-runner",
                "owner-return", "jumped", "foreign-save", "refresh-failure" })
            {
                using var host = new Host(expenseCorrection: true)
                {
                    CheckpointDuringMutation = outcome is "checkpointed" or "wrong-command" or "wrong-owner"
                        or "bad-digest" or "unknown-clean",
                    MutationRevisionDelta = outcome == "jumped" ? 2 : 1
                };
                if (outcome == "changed-runner")
                    host.AfterCorrection = () => host.Publish(host.NewState(new CharacterWorkspaceId("other"), 8, 7));
                if (outcome == "owner-return")
                    host.AfterCorrection = () =>
                    {
                        host.Owner = new(host.Owner.Owner, host.Owner.AuthorityInstanceId, host.Owner.TransitionRevision + 2);
                        host.Publish(host.NewState(host.Id, 8, 7));
                    };
                if (outcome == "foreign-save")
                    host.OnSave = () => host.Save() with { Value = host.Receipt(new CharacterWorkspaceId("foreign"), 8, 8) };
                if (outcome == "refresh-failure")
                    host.OnRefresh = _ => throw new IOException("Synthetic post-save failure.");

                bool recorded = await host.CorrectAsync(karma, outcome);
                bool written = outcome is "dirty" or "checkpointed" or "refresh-failure";
                Require(host.Mutations == 1
                    && host.Saves == (outcome is "dirty" or "foreign-save" or "refresh-failure" ? 1 : 0)
                    && recorded == written
                    && host.Coordinator.HasDurableSaveNotice == written
                    && host.Coordinator.Notice == (written ? notice : null),
                    $"Incorrect save or feedback after expense correction: {karma}/{outcome}.");
            }
        }
        Console.WriteLine("PASS Career corrections: exact Karma and Nuyen receipts, one owner-bound save, no stale return");
    }

    private static async Task RefreshFaultKeepsSavedOutcomeAsync(bool attribute, bool checkpointed)
    {
        using var host = new Host { CheckpointDuringMutation = checkpointed };
        host.OnRefresh = _ => throw new IOException("Synthetic postcommit shell failure.");
        Require(await host.ApplyAsync(attribute) && host.Mutations == 1
            && host.Saves == (checkpointed ? 0 : 1) && host.Refreshes == 1,
            "A shell refresh fault lost known durability or caused another write.");
        Require(host.Coordinator.HasDurableSaveNotice && host.Coordinator.Notice == Notice(attribute),
            "The exact saved successor did not retain identity-bound feedback after a refresh fault.");

        // The original request cannot replay the already advanced revision.
        await ThrowsAsync<InvalidOperationException>(() => host.ApplyAsync(attribute));
        Require(host.Mutations == 1 && host.Saves == (checkpointed ? 0 : 1),
            "A saved edit was dispatched again after its observation failed.");

        host.Publish(host.NewState(new CharacterWorkspaceId("replacement"), 8, 8) with { Notice = "Replacement feedback" });
        Require(!host.Coordinator.HasDurableSaveNotice && host.Coordinator.Notice == "Replacement feedback",
            "Runner replacement retained the previous durable notice or erased the new feedback.");
    }

    private static async Task PostCommitCancellationKeepsSavedOutcomeAsync(bool attribute)
    {
        using var host = new Host();
        using var canceled = new CancellationTokenSource();
        host.OnSave = () =>
        {
            var receipt = host.Save();
            canceled.Cancel();
            return receipt;
        };
        host.OnRefresh = token =>
        {
            Require(!token.IsCancellationRequested, "Postcommit observation reused canceled write authority.");
            throw new OperationCanceledException("Synthetic shell observation cancellation.", token);
        };
        Require(await host.ApplyAsync(attribute, canceled.Token) && host.Coordinator.HasDurableSaveNotice
            && host.Saves == 1 && host.Refreshes == 1,
            "Cancellation after the exact save became a failed/replayed write.");
    }

    private static async Task IncompleteSaveNeverBecomesSuccessAsync(bool attribute)
    {
        foreach (string outcome in new[] { "incomplete", "refused", "foreign", "later", "unchanged", "jumped" })
        {
            using var host = new Host();
            host.MutationRevisionDelta = outcome == "unchanged" ? 0 : outcome == "jumped" ? 2 : 1;
            host.OnSave = () => outcome switch
            {
                "refused" => new(false, null, "Synthetic refusal", WorkspaceOperationOutcome.Unavailable),
                "foreign" => host.Save() with { Value = host.Receipt(new CharacterWorkspaceId("foreign"), 8, 8) },
                "later" => host.Save() with { Value = host.Receipt(host.Id, 9, 9) },
                _ => new(true, host.Receipt(host.Id, 8, 7), null, WorkspaceOperationOutcome.Success)
            };
            bool persisted = await host.ApplyAsync(attribute);
            Require((!attribute || !persisted) && !host.Coordinator.HasDurableSaveNotice
                && host.Coordinator.Notice is null
                && host.Saves == (outcome is "unchanged" or "jumped" ? 0 : 1),
                "An incomplete, foreign or non-successor save was acknowledged: " + outcome);
        }

        using var uncertain = new Host();
        uncertain.OnSave = () => new(true, uncertain.Receipt(uncertain.Id, 8, 7), null, WorkspaceOperationOutcome.Success);
        var refreshError = new IOException("Synthetic refresh failure without durable proof.");
        uncertain.OnRefresh = _ => throw refreshError;
        Require(ReferenceEquals(await ThrowsAsync<IOException>(() => uncertain.ApplyAsync(attribute)), refreshError)
            && !uncertain.Coordinator.HasDurableSaveNotice && uncertain.Coordinator.Notice is null,
            "The refresh-only catch swallowed an uncertain save's error.");
    }

    private static async Task PrecommitErrorsPropagateAsync(bool attribute)
    {
        foreach (bool duringSave in new[] { false, true })
        foreach (Exception failure in new Exception[] { new IOException("Synthetic write failure"), new OperationCanceledException() })
        {
            using var host = new Host();
            if (duringSave) host.OnSave = () => throw failure;
            else host.BeforeMutation = () => throw failure;
            Require(ReferenceEquals(await ThrowsAsync<Exception>(() => host.ApplyAsync(attribute)), failure)
                && host.Refreshes == 0 && !host.Coordinator.HasDurableSaveNotice
                && host.Coordinator.Notice is null,
                "A mutation/save exception was swallowed as a presentation failure.");
        }
    }

    private static async Task ReplacementSuppressesFeedbackAsync(bool attribute)
    {
        foreach (string replacement in new[] { "runner", "owner", "owner-aba", "revision", "runner-aba" })
        {
            using var host = new Host();
            host.OnRefresh = _ =>
            {
                if (replacement == "runner")
                    host.Publish(host.NewState(new CharacterWorkspaceId("replacement"), 8, 8));
                else if (replacement == "runner-aba")
                {
                    var saved = host.Display;
                    host.Publish(host.NewState(new CharacterWorkspaceId("replacement"), 8, 8));
                    host.Publish(saved);
                }
                else if (replacement == "revision") host.Publish(host.NewState(host.Id, 9, 8));
                else
                {
                    host.Owner = new(replacement == "owner" ? new OwnerScope("another-owner") : host.Owner.Owner,
                        host.Owner.AuthorityInstanceId, host.Owner.TransitionRevision + 1);
                    host.Publish(host.NewState(host.Id, 8, 8));
                }
                throw new IOException("Synthetic refresh failure after replacement.");
            };
            Require(await host.ApplyAsync(attribute) && host.Saves == 1
                && !host.Coordinator.HasDurableSaveNotice && host.Coordinator.Notice is null,
                "Replacement lost a known save or inherited stale feedback: " + replacement);
        }

        using var duringSave = new Host();
        duringSave.OnSave = () =>
        {
            var saved = duringSave.Save();
            duringSave.Publish(duringSave.NewState(new CharacterWorkspaceId("replacement"), 8, 8));
            return saved;
        };
        Require(await duringSave.ApplyAsync(attribute) && duringSave.Refreshes == 0
            && !duringSave.Coordinator.HasDurableSaveNotice && duringSave.Coordinator.Notice is null,
            "An exact original-owner save receipt was lost or published onto a replacement runner.");
    }

    private static async Task LaterAttemptRetiresPendingFeedbackAsync(bool attribute)
    {
        using var host = new Host();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.OnRefresh = async _ =>
        {
            if (host.Refreshes != 1) return;
            entered.SetResult();
            await release.Task;
        };
        Task<bool> first = host.ApplyAsync(attribute);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<bool> later;
        try
        {
            // A newer attempt is refused without changing the saved revision.
            // Revision checks alone must not resurrect the older pending notice.
            host.MutationRevisionDelta = 0;
            later = host.ApplyAsync(!attribute, freshRequest: true);
        }
        finally { release.TrySetResult(); }
        Require(await first, "Known first save was lost.");
        bool laterResult = await later;
        Require(attribute || !laterResult, "An unchanged attribute attempt was acknowledged as saved.");
        Require(host.Mutations == 2 && host.Saves == 1 && host.Coordinator.Notice is null
            && !host.Coordinator.HasDurableSaveNotice,
            "A superseded save attempt published late feedback onto a newer operation.");
    }

    private static string Notice(bool attribute) => attribute
        ? "Attribute advanced and exact Karma expense receipt saved." : "Manual Nuyen saved.";

    private static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T error) { return error; }
        throw new InvalidOperationException("Expected " + typeof(T).Name + ".");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Host : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("career-save-feedback-").FullName;
        private readonly Microsoft.Maui.Storage.IPreferences _priorPreferences = Microsoft.Maui.Storage.Preferences.Default;
        private readonly MethodInfo _setPreferences = typeof(Microsoft.Maui.Storage.Preferences)
            .GetMethod("SetDefault", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        private EventHandler? _stateChanged;
        private readonly CareerAttributeAdvanceRequest _attributeRequest;
        private readonly CareerManualNuyenEditRequest _nuyenRequest;
        internal CharacterWorkspaceId Id { get; } = new("career-save-feedback");
        internal OwnerContextStamp Owner = new(new OwnerScope("career-save-owner"), "career-save-authority", 1);
        internal CharacterOverviewState Display { get; private set; }
        internal RunnerSessionCoordinator Coordinator { get; }
        internal CharacterCareerAttributeAdvanceReceipt AttributeReceipt = null!;
        internal int Mutations, Saves, Refreshes;
        internal int MutationRevisionDelta = 1;
        internal bool CheckpointDuringMutation;
        internal Action? BeforeMutation;
        internal Action? AfterCorrection;
        private WorkspaceWizardResult? _correctionResult;
        internal Func<CommandResult<WorkspaceSaveReceipt>>? OnSave;
        internal Func<CancellationToken, Task>? OnRefresh;

        internal Host(bool expenseCorrection = false)
        {
            Display = NewState(Id, 7, 7);
            _attributeRequest = AttributeRequest(7);
            _nuyenRequest = NuyenRequest(7);
            object? HandlePresenter(string method, object?[]? args)
            {
                switch (method)
                {
                    case "get_State": return Display;
                    case "add_StateChanged": _stateChanged += (EventHandler)args![0]!; return null;
                    case "remove_StateChanged": _stateChanged -= (EventHandler)args![0]!; return null;
                    case "get_LastWizardMutationResult": return _correctionResult;
                    case "get_WizardMutationDispatched": return Mutations != 0;
                    case "ApplyCareerNuyenExpenseEditAsync":
                    case "ApplyCareerKarmaExpenseEditAsync":
                        Mutate();
                        AfterCorrection?.Invoke();
                        return Task.CompletedTask;
                    case "ApplyCareerManualNuyenEditAsync": Mutate(); return Task.CompletedTask;
                    case "ApplyCareerAttributeAdvanceAsync": Mutate(); return Task.FromResult<CharacterCareerAttributeAdvanceReceipt?>(AttributeReceipt);
                    case "SaveAsync":
                        Require(args is { Length: 4 } && Equals(args[0], Owner) && Equals(args[1], Id)
                            && Equals(args[2], Display.ContentRevision), "Save lost its exact original owner/runner/revision.");
                        Saves++;
                        return Task.FromResult(OnSave?.Invoke() ?? Save());
                    default: throw new InvalidOperationException("Unexpected Career presenter call: " + method);
                }
            }
            ICareerDurableSaveTestPresenter presenter = expenseCorrection
                ? CareerDurableSaveDependencyProxy.Create<IExpenseCorrectionTestPresenter>(HandlePresenter)
                : CareerDurableSaveDependencyProxy.Create<ICareerDurableSaveTestPresenter>(HandlePresenter);
            var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) =>
                method == "CaptureOwnerContext" ? Owner
                    : throw new InvalidOperationException("Unexpected Career client call: " + method));
            var shell = ResourcesDisclosureDependencyProxy.Create<IShellPresenter>((method, args) => method switch
            {
                "get_State" => ShellState.Empty with { OwnerContext = Owner, ActiveWorkspaceId = Display.WorkspaceId },
                "SyncWorkspaceContextAsync" => RefreshAsync((CancellationToken)args![^1]!),
                _ => throw new InvalidOperationException("Unexpected Career shell call: " + method)
            });
            var account = ResourcesDisclosureDependencyProxy.Create<IAndroidAccountLinkService>((method, _) =>
                method == "get_Snapshot" ? new AndroidAccountLinkSnapshot(AndroidAccountLinkStatus.Unlinked, "Local fixture")
                    : throw new InvalidOperationException("Unexpected Career account call: " + method));
            _setPreferences.Invoke(null, [new AfterRunAuthorityHarness.RuntimePreferences()]);
            try
            {
                Coordinator = new RunnerSessionCoordinator(presenter, client,
                    null!, null!, null!, null!, null!, shell,
                    ResourcesDisclosureDependencyProxy.Create<IShellSurfaceResolver>((method, _) => method == "Resolve"
                        ? ShellSurfaceState.Empty : throw new InvalidOperationException("Unexpected surface call: " + method)),
                    new DefaultCommandAvailabilityEvaluator(), null!, null!, null!, account,
                    new CharacterRosterFavoritePresenter(new FileCharacterRosterFavoriteStore(_directory)),
                    new ApplicationDeleteConfirmationPresenter(new FileApplicationDeleteConfirmationStore(_directory, new Version(0, 1))));
            }
            catch
            {
                _setPreferences.Invoke(null, [_priorPreferences]);
                Directory.Delete(_directory, recursive: true);
                throw;
            }
        }

        internal async Task<bool> ApplyAsync(bool attribute, CancellationToken token = default, bool freshRequest = false)
        {
            if (attribute)
                return await Coordinator.ApplyCareerAttributeAdvanceAsync(
                    freshRequest ? AttributeRequest(Display.ContentRevision) : _attributeRequest, token);
            await Coordinator.ApplyCareerManualNuyenEditAsync(
                freshRequest ? NuyenRequest(Display.ContentRevision) : _nuyenRequest, token);
            return true; // Manual Nuyen's public contract has no durability return value.
        }

        internal Task<bool> CorrectAsync(bool karma, string outcome)
        {
            DateTime date = new(2080, 4, 12);
            Guid expense = Guid.NewGuid();
            string language = DesktopLocalizationCatalog.NormalizeOrDefault(Display.Preferences.Language);
            var karmaRow = new CharacterCareerKarmaExpenseEntry(expense, date, 3, "Old", false, false, true, "ManualAdd", true);
            var nuyenRow = new CharacterCareerNuyenExpenseEntry(expense, date, 3, "Old", false, false, "ManualAdd", true);
            if (CheckpointDuringMutation)
            {
                WorkspaceWizardAction action = karma
                    ? new WorkspaceKarmaExpenseEdit(10, karmaRow, 4, "Edit", date, language)
                    : new WorkspaceNuyenExpenseEdit(10, nuyenRow, 4, "Edit", date);
                Guid operation = WorkspaceWizardTransaction.OperationIdentity(Id, 7, action);
                string command = WorkspaceWizardTransaction.RequestDigest(new(Id, 7, operation, action));
                var receipt = new WorkspaceWizardReceipt(Id,
                    outcome == "wrong-owner" ? "another-owner" : Owner.Owner.NormalizedValue, operation,
                    outcome == "wrong-command" ? WorkspaceWizardTransaction.Hash("other") : command,
                    7, 8, WorkspaceWizardTransaction.Hash("payload"), null, "");
                _correctionResult = new(WorkspaceWizardOutcome.Applied,
                    Receipt: receipt with { ReceiptDigest = outcome == "bad-digest"
                        ? WorkspaceWizardTransaction.Hash("foreign") : WorkspaceWizardTransaction.Hash(receipt) });
            }
            if (outcome is "unknown" or "unknown-clean") _correctionResult = new(WorkspaceWizardOutcome.Unknown);
            if (outcome == "rejected") _correctionResult = new(WorkspaceWizardOutcome.Rejected);
            return karma
                ? Coordinator.ApplyCareerKarmaExpenseEditAsync(new(Id, 7, 10, karmaRow, 4, "Edit", date, language))
                : Coordinator.ApplyCareerNuyenExpenseEditAsync(new(Id, 7, 10, nuyenRow, 4, "Edit", date));
        }

        internal CharacterOverviewState NewState(CharacterWorkspaceId id, long revision, long savedRevision)
        {
            var state = Program.NewCreationOverview(id, revision, savedRevision);
            return state with
            {
                Profile = state.Profile! with { Created = true }, DisplayOwnerContext = Owner,
                Session = state.Session with { OwnerContext = Owner }
            };
        }

        internal void Publish(CharacterOverviewState state)
        {
            Display = state;
            _stateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Mutate()
        {
            Mutations++;
            BeforeMutation?.Invoke();
            long revision = Display.ContentRevision + MutationRevisionDelta;
            Publish(NewState(Id, revision, CheckpointDuringMutation ? revision : Display.SavedRevision));
        }

        internal WorkspaceSaveReceipt Receipt(CharacterWorkspaceId id, long revision, long savedRevision)
            => new(id, 0, RulesetDefaults.Sr5, ContentRevision: revision, SavedRevision: savedRevision);

        internal CommandResult<WorkspaceSaveReceipt> Save()
        {
            long revision = Display.ContentRevision;
            Publish(NewState(Id, revision, revision));
            return new(true, Receipt(Id, revision, revision), null, WorkspaceOperationOutcome.Success);
        }

        private Task RefreshAsync(CancellationToken token)
        {
            Refreshes++;
            return OnRefresh?.Invoke(token) ?? Task.CompletedTask;
        }

        private CareerManualNuyenEditRequest NuyenRequest(long revision)
            // The outer presenter is controlled: balance/rule evaluation is not
            // under test. The coordinator consumes only the binding here.
            => new(Id, revision, default!, CharacterCareerManualNuyenAction.Gain, 5, 0,
                "Synthetic booking", new DateTime(2080, 4, 12), false, false, false);

        private CareerAttributeAdvanceRequest AttributeRequest(long revision)
        {
            var input = new CharacterCareerAttributeAdvanceInput(new("BOD", CharacterCareerAttributeKind.Normal),
                Created: true, RulesetId: CharacterCareerAttributeAdvanceRules.RulesetId, DisplayName: "Body",
                BasePoints: 1, KarmaPoints: 1, EffectiveValue: 2, NaturalMaximum: 6, MetatypeMinimum: 1,
                AvailableKarma: 35, MagicEnabled: true, MysticAdept: false, MysticAdeptSecondMagicAttributeEnabled: false,
                ResonanceEnabled: true, BurnedEdgePoints: 0,
                Settings: new(5, AlternateMetatypeAttributeKarma: false), Modifiers: [],
                RawSourceState: "<attribute name='BOD' effective='2' />", RawRuleState: "<settings karmaattribute='5' />");
            Require(CharacterCareerAttributeAdvanceRules.TryCreateQuote(input, out var quote), "Invalid fixture quote.");
            var editor = new CareerAttributeAdvanceEditorState(Id, revision, [quote], 0, [], 0);
            Require(Sr5CareerAttributeDraft.TryCreate(editor, quote, Guid.NewGuid(), Guid.NewGuid(),
                new DateTime(2080, 4, 12), out var draft, out var error), error);
            Require(CharacterCareerAttributeAdvanceRules.TryCreateReceipt(draft.Plan.ExpenseId, quote, draft.Plan,
                draft.Plan.SavedAttributeKarmaPoints, draft.Plan.SavedCharacterKarma, draft.Plan.SavedBurnedEdgePoints,
                expenseExistsExactlyOnce: true, out AttributeReceipt), "Invalid fixture receipt.");
            return draft.ToRequest();
        }

        public void Dispose()
        {
            Coordinator.Dispose();
            _setPreferences.Invoke(null, [_priorPreferences]);
            Directory.Delete(_directory, recursive: true);
        }
    }
}

public interface ICareerDurableSaveTestPresenter : ICharacterOverviewPresenter, IOwnerBoundWorkspacePersistencePresenter { }
public interface IExpenseCorrectionTestPresenter : ICareerDurableSaveTestPresenter, ICharacterOverviewWizardMutationPresenter { }

public class CareerDurableSaveDependencyProxy : DispatchProxy
{
    private Func<string, object?[]?, object?> _invoke = null!;
    public static T Create<T>(Func<string, object?[]?, object?> invoke) where T : class
    {
        var instance = Create<T, CareerDurableSaveDependencyProxy>();
        ((CareerDurableSaveDependencyProxy)(object)instance)._invoke = invoke;
        return instance;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args) => _invoke(method!.Name, args);
}
