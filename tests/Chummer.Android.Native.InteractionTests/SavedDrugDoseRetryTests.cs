using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static void RunSavedDrugDoseRetryContract()
    {
        foreach (bool clock in new[] { false, true })
        {
            var owner = new OwnerContextStamp(OwnerScope.LocalSingleUser, "dose-retry-test", 0);
            var runner = new Sr5AfterRunRewardRunnerBinding(Guid.NewGuid(), new("dose-retry-runner"),
                1, true, "SR5", 7, 7, false, null);
            var entry = new CareerSocialEntry(owner, runner);
            var pending = new Sr5DrugDosePending(owner.Owner.NormalizedValue, true, Guid.NewGuid(),
                DoseRetryCommand(entry, clock));
            var original = new Sr5DrugDoseFrame(entry, null, null) { Pending = pending };
            var reloaded = original with { Pending = pending with { Command = pending.Command with
                { Request = pending.Command.Request with { } } } };
            Require(Sr5DrugDoseReviewContract.CanRetryOriginal(original, reloaded),
                "An unchanged reloaded intent must retain retry admission.");
            void Reject(Sr5DrugDoseFrame? before, Sr5DrugDoseFrame? after, string change) =>
                Require(!Sr5DrugDoseReviewContract.CanRetryOriginal(before, after),
                    $"{(clock ? "Clock" : "Dose")} retry admitted {change}.");
            Reject(null, reloaded, "a missing read-only checked frame");
            Reject(original, null, "a missing reload");
            Reject(original with { Pending = null }, reloaded, "a check without an intent");
            Reject(original, reloaded with { Pending = null }, "a reload without an intent");
            Reject(original with { Pending = pending with { Resolved = true } }, reloaded, "a resolved checked intent");

            foreach (var (name, changed) in DoseRetryChangedIntents(pending))
                Reject(original, reloaded with { Pending = changed }, name);
            foreach (var (name, changed) in new (string, CareerSocialEntry)[]
            {
                ("a different account", entry with { Owner = owner with { Owner = new("another-owner") } }),
                ("another owner authority", entry with { Owner = owner with { AuthorityInstanceId = "another-authority" } }),
                ("an owner switch away and back", entry with { Owner = owner with { TransitionRevision = 2 } }),
                ("a different runner", entry with { Runner = runner with { WorkspaceId = new("another-runner") } }),
                ("a different runner owner", entry with { Runner = runner with { OwnerId = Guid.NewGuid() } }),
                ("a reactivated runner", entry with { Runner = runner with { ActivationGeneration = 2 } }),
                ("a changed content revision", entry with { Runner = runner with { ContentRevision = 8, SavedRevision = 8 } })
            }) Reject(original, reloaded with { Entry = changed }, name);
            // Both observations must match the command's expected revision.
            Reject(original with { Entry = entry with { Runner = runner with { ContentRevision = 6 } } },
                reloaded, "a stale checked revision");
            Console.WriteLine($"PASS saved {(clock ? "game clock" : "dose")} retry: unchanged intent, full pending identity, owner/runner/revision, missing check");
        }
    }

    private static WorkspaceWizardCommand DoseRetryCommand(CareerSocialEntry entry, bool clock)
    {
        WorkspaceWizardAction action = clock
            ? new WorkspaceDrugDoseAdvanceTime(new("campaign-clock", 100), new("campaign-clock", 200))
            : new WorkspaceDrugDoseApply(Guid.NewGuid(), new string('a', 64), new("campaign-clock", 100))
                { TableRuling = new(600, "Injection", "Agreed campaign ruling", true, true) };
        var request = new WorkspaceWizardRequest(entry.Runner.WorkspaceId, entry.Runner.ContentRevision,
            Guid.NewGuid(), action);
        Require(WorkspaceWizardTransaction.Valid(request), "SETUP: retry fixture must use a valid compiled Core request.");
        // The probe controls receipt lookup. This binding is fixture identity,
        // not Core-issued mutation authority; no lifecycle mutation is committed.
        return new(request, new string('b', 64));
    }

    private static IEnumerable<(string, Sr5DrugDosePending)> DoseRetryChangedIntents(Sr5DrugDosePending pending)
    {
        yield return ("another pending owner", pending with { Owner = "another-owner" });
        yield return ("another pending owner scope", pending with { Local = false });
        yield return ("another custody identity", pending with { CustodyId = Guid.NewGuid() });
        yield return ("a resolved reloaded intent", pending with { Resolved = true });
        yield return ("another command binding", pending with { Command = pending.Command with { BindingDigest = new string('c', 64) } });
        var request = pending.Command.Request;
        Sr5DrugDosePending Request(WorkspaceWizardRequest changed) => pending with
            { Command = pending.Command with { Request = changed } };
        yield return ("a replacement operation on the same runner and revision", Request(request with { OperationId = Guid.NewGuid() }));
        yield return ("another request workspace", Request(request with { WorkspaceId = new("another-runner") }));
        yield return ("another request revision", Request(request with { ExpectedContentRevision = request.ExpectedContentRevision + 1 }));
        IEnumerable<(string, WorkspaceWizardAction)> actions = request.Action switch
        {
            WorkspaceDrugDoseApply dose => new (string, WorkspaceWizardAction)[]
            {
                ("another dose target", dose with { TargetDrugId = Guid.NewGuid() }),
                ("another dose plan", dose with { PlanDigest = new string('d', 64) }),
                ("another dose clock", dose with { Time = dose.Time with { ClockId = "another-clock" } }),
                ("another dose time", dose with { Time = dose.Time with { Seconds = 101 } }),
                ("a missing table ruling", dose with { TableRuling = null }),
                ("another duration", dose with { TableRuling = dose.TableRuling! with { DurationSeconds = 601 } }),
                ("another delivery", dose with { TableRuling = dose.TableRuling! with { Delivery = "inhalation" } }),
                ("another ruling reference", dose with { TableRuling = dose.TableRuling! with { RulingReference = "Another ruling" } }),
                ("unconfirmed ruling", dose with { TableRuling = dose.TableRuling! with { Confirmed = false } }),
                ("unacknowledged aftermath", dose with { TableRuling = dose.TableRuling! with { AcknowledgePendingAftermath = false } }),
                ("a clock action replacing a dose", new WorkspaceDrugDoseAdvanceTime(new("campaign-clock", 100), new("campaign-clock", 200)))
            },
            WorkspaceDrugDoseAdvanceTime time => new (string, WorkspaceWizardAction)[]
            {
                ("another expected clock", time with { ExpectedTime = time.ExpectedTime with { ClockId = "another-clock" } }),
                ("another expected time", time with { ExpectedTime = time.ExpectedTime with { Seconds = 101 } }),
                ("another destination clock", time with { Time = time.Time with { ClockId = "another-clock" } }),
                ("another destination time", time with { Time = time.Time with { Seconds = 201 } }),
                ("a dose action replacing a clock", new WorkspaceDrugDoseApply(Guid.NewGuid(), new string('a', 64), new("campaign-clock", 100)))
            },
            _ => throw new InvalidOperationException("SETUP: unexpected retry action.")
        };
        foreach (var (name, action) in actions) yield return (name, Request(request with { Action = action }));
    }

    public static async Task RunSavedDrugDoseRetryPageAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool clock in new[] { false, true })
            {
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, runContacts: true);
                var journal = new Sr5DrugDoseJournal(Path.Combine(runtime.StateDirectory, "dose-retry"),
                    Sr5CareerMutationOwnerStore.CreateIsolated());
                DoseRetryField(typeof(RunnerSessionCoordinator), "_drugDoseJournal").SetValue(runtime.Coordinator, journal);
                var proxy = DispatchProxy.Create<IWorkspaceWizardMutationCapability, SavedDoseRetryMutationProbe>();
                var probe = (SavedDoseRetryMutationProbe)(object)proxy;
                DoseRetryField(typeof(RunnerSessionCoordinator), "_runContactWorkspaces").SetValue(runtime.Coordinator, proxy);
                await runtime.Coordinator.InitializeAsync();
                var runner = XElement.Parse(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                runner.Element("drugs")?.Remove();
                await runtime.LoadRunnerAsync(runner.ToString(SaveOptions.DisableFormatting));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                Require(entry is not null && runtime.Coordinator.SupportsDrugDoseMutation,
                    "SETUP: actual saved SR5 mutation/owner gates are unavailable.");
                var pending = journal.Begin(entry!.Owner, DoseRetryCommand(entry, clock), () => true);
                probe.Owner = entry.Owner;
                probe.Request = pending.Command.Request;
                var page = new Sr5DrugDoseReviewPage(runtime.Coordinator, entry);
                _ = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Button? Retry() => IssuedElements(page).OfType<Button>().SingleOrDefault(x => x.AutomationId == "sr5-play-drug-dose-retry");
                Sr5DrugDoseFrame Frame() => (Sr5DrugDoseFrame)DoseRetryField(page.GetType(), "_frame").GetValue(page)!;
                Require(Frame().Pending is not null && Retry() is null && probe.Lookups == 0 && probe.Commits == 0,
                    "A pending journal must not expose retry before a read-only receipt check.");

                var checkedFrame = Frame();
                var result = await runtime.Coordinator.RecoverDrugDoseAsync(checkedFrame, false, () => true, default);
                Require(result.CanRetry && !result.Applied && !result.Resolved && probe.Lookups == 1 && probe.Commits == 0
                    && Sr5DrugDoseJournal.SameIntent(pending, journal.Inspect(entry.Owner, entry.Runner.WorkspaceId)!),
                    "Read-only NotFound must retain the exact original intent without committing it.");
                async Task Resolve(Sr5DrugDoseFrame? checkedIntent, bool canRetry = true, CancellationToken token = default)
                {
                    var method = page.GetType().GetMethod("ResolveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    await (Task)method.Invoke(page, [result with { CanRetry = canRetry }, token, checkedIntent])!;
                    page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                }
                var checkButton = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr5-play-drug-dose-recover");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)checkButton).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                var retainedRetry = Retry();
                Require(retainedRetry is { IsEnabled: true } && probe.Lookups == 2 && probe.Commits == 0,
                    "The actual read-only check control must offer retry for its unchanged intent without committing it.");

                // Simulate another completed recovery followed by a new operation at
                // the same runner/revision between receipt lookup and page reload.
                journal.Complete(pending);
                Require(journal.Inspect(entry.Owner, entry.Runner.WorkspaceId) is null, "SETUP: old intent did not resolve.");
                var replacement = journal.Begin(entry.Owner, pending.Command with
                    { Request = pending.Command.Request with { OperationId = Guid.NewGuid() } }, () => true);
                await Resolve(checkedFrame);
                Require(Frame().Entry.Runner.ContentRevision == checkedFrame.Entry.Runner.ContentRevision
                    && Frame().Pending!.Command.Request.OperationId == replacement.Command.Request.OperationId && Retry() is null,
                    "A NotFound result for the old operation must not authorize its replacement at the same revision.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retainedRetry!).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.Lookups == 2 && probe.Commits == 0
                    && Sr5DrugDoseJournal.SameIntent(replacement, journal.Inspect(entry.Owner, entry.Runner.WorkspaceId)!),
                    "A retained stale retry control must perform no lookup/commit and preserve the replacement intent.");
                await Resolve(null);
                Require(Retry() is null, "A result without its explicitly checked intent must not offer retry.");
                await Resolve(Frame(), canRetry: false);
                Require(Retry() is null, "A receipt result without retry admission must not offer retry.");
                var departedToken = ((CancellationTokenSource)DoseRetryField(page.GetType(), "_lifetime").GetValue(page)!).Token;
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var returnedFrame = Frame();
                Require(returnedFrame is { Pending: not null }
                    && Sr5DrugDoseJournal.SameIntent(replacement, returnedFrame.Pending),
                    "SETUP: the returned page must load the current replacement intent.");
                // Deliver the old appearance's continuation after the new appearance has loaded.
                // This reorders only the UI result; the original command is never dispatched again.
                try { await Resolve(checkedFrame, token: departedToken); }
                catch (OperationCanceledException) when (departedToken.IsCancellationRequested) { }
                Require(ReferenceEquals(returnedFrame, Frame()) && Retry() is null
                    && probe.Lookups == 2 && probe.Commits == 0
                    && Sr5DrugDoseJournal.SameIntent(replacement, journal.Inspect(entry.Owner, entry.Runner.WorkspaceId)!),
                    "A canceled result must not clear a returned page or authorize retry for its replacement intent.");
                try
                {
                    await (Task)page.GetType().GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, [departedToken])!;
                }
                catch (OperationCanceledException) when (departedToken.IsCancellationRequested) { }
                Require(ReferenceEquals(returnedFrame, Frame()),
                    "A canceled reload continuation must not clear a returned page's recovery frame.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Console.WriteLine($"PASS actual saved {(clock ? "game clock" : "dose")} page: read-only NotFound, no unchecked retry, replacement at same revision, stale control, canceled result after return; commits=0");
            }
            foreach (bool lostReply in new[] { false, true })
                await VerifyLastSavedDrugDoseAsync(contentRoot, ui, lostReply);
            await VerifyLastSavedDrugDoseAsync(contentRoot, ui, lostReply: false,
                failRefresh: () => Task.FromException(new IOException("Test postcommit presenter refresh failure.")));
            await VerifyLastSavedDrugDoseAsync(contentRoot, ui, lostReply: false,
                failRefresh: () => Task.FromCanceled(new CancellationToken(canceled: true)));
        });
    }

    private static FieldInfo DoseRetryField(Type type, string name) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"SETUP: missing compiled field {type.Name}.{name}.");
}

// Models only the external receipt outcome. Android's coordinator, journal,
// owner leases, frame reload and page rendering remain the actual compiled code.
public class SavedDoseRetryMutationProbe : DispatchProxy
{
    public OwnerContextStamp Owner;
    public WorkspaceWizardRequest Request = null!;
    public int Lookups, Commits;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IWorkspaceWizardMutationCapability.LookupWizardMutation))
        {
            if (args is not { Length: 5 } || !Equals(args[1], Owner)
                || args[2] is not IOwnerContextLease lease || lease.Stamp != Owner
                || args[3] is not WorkspaceWizardRequest request
                || WorkspaceWizardTransaction.RequestDigest(request) != WorkspaceWizardTransaction.RequestDigest(Request))
                throw new InvalidOperationException("Receipt lookup escaped the original owner/intent.");
            Lookups++;
            return new WorkspaceWizardResult(WorkspaceWizardOutcome.NotFound);
        }
        if (method.Name == nameof(IWorkspaceWizardMutationCapability.CommitWizardMutation)) Commits++;
        throw new InvalidOperationException($"Unexpected mutation capability call: {method.Name}.");
    }
}

// Delegate every rule decision and save to Core. Only the delivery of the
// already-persisted commit result is delayed or lost at this transport boundary.
public class SavedDoseCommitReplyProbe : DispatchProxy
{
    public IWorkspaceWizardMutationCapability Inner = null!;
    public ManualResetEventSlim Release = null!;
    public bool LostReply;
    public int Commits, Lookups;
    public WorkspaceWizardCommand? Command;
    public TaskCompletionSource<WorkspaceWizardResult> Persisted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IWorkspaceWizardMutationCapability.LookupWizardMutation)) Lookups++;
        if (method.Name != nameof(IWorkspaceWizardMutationCapability.CommitWizardMutation))
            return method.Invoke(Inner, args);
        Commits++;
        Command = (WorkspaceWizardCommand)args![3]!;
        WorkspaceWizardResult result;
        try { result = (WorkspaceWizardResult)method.Invoke(Inner, args)!; }
        catch (Exception error) { Persisted.TrySetException(error); throw; }
        Persisted.TrySetResult(result);
        if (!Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("The test did not release the commit reply.");
        if (LostReply) throw new IOException("Test transport lost the persisted dose reply.");
        return result;
    }
}

public interface ISavedDoseRefreshPresenter : ICharacterOverviewPresenter, IOwnerBoundWorkspaceRefreshPresenter { }

public class SavedDoseRefreshFailureProbe : DispatchProxy
{
    public ICharacterOverviewPresenter Inner = null!;
    public Func<Task> FailRefresh = null!;
    public int Refreshes;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IOwnerBoundWorkspaceRefreshPresenter.LoadBeforeShellSyncAsync))
        {
            Refreshes++;
            return FailRefresh();
        }
        return method.Invoke(Inner, args);
    }
}
