using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Actual native/account handlers with synthetic authenticated HTTP replies.
    internal static async Task RunNativeCompletionAiCasesAsync(string contentRoot)
    {
        await RunNativeCompletionExecution577Async(contentRoot);
        await RunNativeCompletionPostExecutionCasesAsync(contentRoot);
    }

    internal static async Task RunNativeCompletionPostExecutionCasesAsync(string contentRoot)
    {
        RunCompletionRoundRetirementCases();
        await NativeCompletionAiSignedDispatchAsync(contentRoot);
        await NativeCompletionAiOptOutAndNoLinkAsync(contentRoot);
        await NativeCompletionAiUncertainFenceAsync(contentRoot);
        await NativeCompletionAiCurrentnessAsync(contentRoot);
        await RunNativeCompletionAiRecoveryAsync(contentRoot);
        await NativeCompletionAiFixedAuthorityAsync(contentRoot);
        await NativeCompletionAiPageNoLinkAsync(contentRoot);
        await NativeCompletionAiReviewRegistryAsync(contentRoot);
        // Existing genuine Core fixtures retain all three explicit result actions,
        // issued-review identity, one-use apply and separate draft/Career authority.
        // These are regression calls, not a fabricated positive Complete graph.
        await CompletionPreparationDoesNotSaveAsync(contentRoot);
        await CompletionSelectedPolicyForwardedAsync(contentRoot);
        await CompletionExplicitApplySavesOnceAsync(contentRoot);
        await RunCreationCompletionDraftPageAsync(contentRoot, "draft-discard");
        await RunCreationCompletionDraftPageAsync(contentRoot, "draft-discard-return-owner");
        await RunCreationCompletionDraftPageAsync(contentRoot, "draft-discard-return-aba");
        await RunCreationCompletionDraftPageAsync(contentRoot, "draft-reopen-edit-finish");
    }

    private static async Task NativeCompletionAiSignedDispatchAsync(string contentRoot)
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "native-ai-dispatch");
        await using var runtime = new NativeRewardRuntime(contentRoot,
            linkedOwners: fixture.Owner, accountService: fixture.Account);
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var round = CompletionAttempt(open);
        var sent = new List<(string Path, JsonObject Body)>();
        fixture.CompletionResponse = (path, body) =>
        {
            sent.Add((path, (JsonObject)body.DeepClone()));
            if (path == RoundRoute + "/operations/" + Chummer.Run.Contracts.Completion.CompletionHostedIdentity.OperationId(round))
                return new(HttpStatusCode.NotFound);
            var reply = CompletionReply(path.EndsWith("/open", StringComparison.Ordinal)
                ? CompletionObservation(open) : path.EndsWith("/cancel", StringComparison.Ordinal)
                ? CompletionObservation(open, 4, 2) with { State = "canceled", CancellationRequested = true, CanDispatch = false }
                : CompletionObservation(open, 3, 2));
            if (sent.Count == 1) reply.Headers.Add("Chummer-Starter-Languages", "de fr it");
            return reply;
        };
        foreach (var call in new[] { (open, false, false), (round, false, false),
            (round, false, true), (round, true, false) })
        {
            var result = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner,
                call.Item1, call.Item2, call.Item3, true, () => true);
            Require(result.Outcome == AndroidCompletionRoundOutcome.Response,
                $"Coordinator lost the signed response ({result.Outcome}, requests {sent.Count}).");
            Require(runtime.Coordinator.StarterLanguages == "de fr it",
                "A signed region hint was lost on a subsequent headerless reply.");
        }
        Require(sent.Select(row => row.Path).SequenceEqual(new[] { "/open", "/round",
                "/operations/" + Chummer.Run.Contracts.Completion.CompletionHostedIdentity.OperationId(round), "/status", "/cancel" }
            .Select(suffix => RoundRoute + suffix)), "AI dispatch did not use the canonical signed client routes.");
        Require(JsonNode.DeepEquals(sent[0].Body, JsonSerializer.SerializeToNode(open, RoundTestJson))
            && JsonNode.DeepEquals(sent[1].Body, JsonSerializer.SerializeToNode(round, RoundTestJson)),
            "Coordinator changed the exact captured command.");
        foreach (var row in sent.Skip(2))
            Require(JsonNode.DeepEquals(row.Body, JsonSerializer.SerializeToNode(
                round with { Open = null, Round = null, ExpectedVersion = null }, RoundTestJson)),
                "Recovery replaced the original operation identity.");
        // ContinuationAccountFixture verifies the production RSA proof over the
        // exact POST body/path and grant/installation. No provider is called.
        Require(fixture.CompletionRequests == 5, "Coordinator replayed a paid dispatch.");

        fixture.CompletionResponse = (_, body) =>
        {
            Require(body["open"]!["purpose"]!.GetValue<string>() == "complete", "AI downgraded Complete.");
            return CompletionRaw("{\"code\":\"completion.round.complete-capability-unavailable\"}", HttpStatusCode.Conflict);
        };
        var refusal = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, open,
            false, false, true, () => true);
        Require(refusal.Outcome == AndroidCompletionRoundOutcome.CompleteAuthorityUnavailable
            && refusal.Response is null && fixture.CompletionRequests == 6,
            "Fixed Complete refusal was hidden or turned into a fallback.");
        Require(RunnerSessionCoordinator.AiTransportBlocked(refusal).Blockers
            .SequenceEqual(new[] { "completion.round.complete-capability-unavailable" }),
            "The stable actionable refusal key changed.");
        await fixture.LinkAsync("other-subject", "native-ai-dispatch-other");
        Require(fixture.Account.StarterLanguages is null && runtime.Coordinator.StarterLanguages is null,
            "The previous account's regional hint was used by a different owner.");
        await fixture.LinkAsync("subject", "native-ai-dispatch-new-grant");
        Require(fixture.Account.StarterLanguages is null && fixture.CompletionRequests == 6,
            "Relinking revived the old language hint or dispatched another request.");
        Console.WriteLine("PASS signed language hint, headerless recovery, original identity and refusal without replay");
        Console.WriteLine("PASS retired language hints stay unavailable across A -> B -> A");
    }

    private static async Task NativeCompletionAiOptOutAndNoLinkAsync(string contentRoot)
    {
        using var fixture = new ContinuationAccountFixture();
        await using var runtime = new NativeRewardRuntime(contentRoot,
            linkedOwners: fixture.Owner, accountService: fixture.Account);
        var optedOut = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(
            null!, null!, false, () => true);
        var unlinked = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(
            null!, null!, true, () => true);
        Require(optedOut.Value is null && optedOut.Blockers.Contains("completion.ai-disabled")
            && unlinked.Value is null && unlinked.Blockers.Contains("completion.android.link-required")
            && fixture.CompletionRequests == 0 && fixture.ContinuationRequests == 0,
            "Opt-out/no link reached Core preparation, remote admission or deterministic fallback.");

        await fixture.LinkAsync("subject", "native-ai-opt-out");
        var open = CompletionOpen(fixture);
        var owner = fixture.Owner.Capture();
        var stopped = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, open, false, false, false, () => true);
        Require(stopped.Outcome == AndroidCompletionRoundOutcome.OptedOut && fixture.CompletionRequests == 0,
            "Explicit opt-out reached the signed client.");
        fixture.CompletionResponse = (_, _) => CompletionRaw("{\"code\":\"completion.ai-disabled\"}", HttpStatusCode.Conflict);
        var savedOff = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, open, false, false, true, () => true);
        Require(savedOff.Error == AndroidCompletionRoundError.AiDisabled
            && RunnerSessionCoordinator.AiTransportBlocked(savedOff).Blockers.Contains("completion.ai-disabled")
            && fixture.CompletionRequests == 1, "Saved account opt-out was retried, enabled or hidden.");
    }

    private static async Task NativeCompletionAiUncertainFenceAsync(string contentRoot)
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "native-ai-unknown");
        await using var runtime = new NativeRewardRuntime(contentRoot,
            linkedOwners: fixture.Owner, accountService: fixture.Account);
        var owner = fixture.Owner.Capture();
        var open = CompletionOpen(fixture);
        var custody = new CompletionRoundCustody(owner.Owner.Value, owner.AuthorityInstanceId,
            owner.TransitionRevision, open.Open!.Selection.WorkspaceId, 1, 1,
            CharacterCreationFinalizationDigest.Compute("inputs"),
            CharacterCreationFinalizationDigest.Compute("scope"), open, open);
        string path = Path.Combine(runtime.StateDirectory, "ai-private");
        var journal = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
        Require(journal.BeginRound(custody), "Could not retain the original identity before dispatch.");
        fixture.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic lost reply");
        var unknown = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, open,
            false, false, true, () => true);
        Require(unknown.Response is null && unknown.RequiresStatusReconciliation && fixture.CompletionRequests == 1,
            "A lost response became a known cancellation or was repeated.");
        var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
        var retained = cold.ReadRounds().Single();
        var replacement = open with { OpenId = Guid.NewGuid().ToString("N") };
        Require(retained == custody && !cold.BeginRound(custody with
            { Original = replacement, LastCommand = replacement }),
            "Restart lost the original identity or admitted another operation.");

        fixture.CompletionResponse = (route, _) =>
        {
            if (route == RoundRoute + "/operations/" + Chummer.Run.Contracts.Completion.CompletionHostedIdentity.OperationId(open))
                return new(HttpStatusCode.NotFound);
            Require(route == RoundRoute + "/status", "Unexpected paid route on status recovery.");
            return CompletionReply(CompletionObservation(open));
        };
        var status = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, retained.LastCommand,
            false, true, false, () => true);
        Require(status.Response is not null && cold.ReadRounds().Single() == retained
            && fixture.CompletionRequests == 3, "Status reset the paid fence.");
        fixture.CompletionResponse = (_, _) => throw new HttpRequestException("Synthetic cancel reply loss");
        var canceled = await runtime.Coordinator.SendCreationCompletionCommandAsync(owner, retained.LastCommand,
            true, false, false, () => true);
        Require(canceled.Response is null && canceled.RequiresStatusReconciliation
            && cold.ReadRounds().Single() == retained && fixture.CompletionRequests == 4,
            "Transport cancellation was treated as a remote acknowledgement.");

        var round = CompletionAttempt(open);
        var advanced = cold.AdvanceRound(retained, round);
        Require(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path)
            .ReadRounds().Single().LastCommand == round, "The exact last command was not durable.");
        Require(!advanced.CanRead(new(owner.Owner, owner.AuthorityInstanceId, owner.TransitionRevision + 2)),
            "Same-process owner ABA authorized recovery.");
        Require(advanced.CanRead(new(owner.Owner, "new-process-authority", 0)),
            "Fresh same-owner status admission was incorrectly treated as replay authority.");
        File.Delete(Path.Combine(path, CreationCompletionCustodyJournal.FileName));
        var missing = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
        Require(!missing.IsAvailable, "Missing custody reset an uncertain operation after restart.");
    }

    private static async Task NativeCompletionAiCurrentnessAsync(string contentRoot)
    {
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "native-ai-current");
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: fixture.Owner,
            accountService: fixture.Account, creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        CloneFinalizationRecordFixture(runtime, fixture.Owner.Capture().Owner, before);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var inputs = (await runtime.Coordinator.LoadCreationCompletionInputsAsync()).Value!;
        Require(inputs is not null, "SETUP: real current Core inputs unavailable.");
        var intent = CompletionIntent(fixture.Owner.Capture(), inputs);
        var files = CompletionFiles(runtime);
        var pageDrift = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent, true, () => false);
        var revisionDrift = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs,
            intent with { InputsSnapshotDigest = new string('0', 64) }, true, () => true);
        await fixture.LinkAsync("different-subject", "native-ai-other");
        await fixture.LinkAsync("subject", "native-ai-return");
        var aba = await runtime.Coordinator.BuildCreationCompletionAiProposalAsync(inputs, intent, true, () => true);
        Require(new[] { pageDrift, revisionDrift, aba }.All(result => result.Value is null
            && result.Blockers.Contains("completion.ooda.stale")) && fixture.CompletionRequests == 0,
            "Page/input/owner ABA drift reached a paid command or issued a proposal.");
        AssertCompletionFilesUnchanged(runtime, files);
    }

    private static async Task NativeCompletionAiPageNoLinkAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            using var account = new ContinuationAccountFixture();
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account.Account, creationCompletion: true, creationFinalization: true,
                productionCreationOverview: true);
            try
            {
                var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
                await HydrateFinalizationOwnerAsync(runtime, owners, before);
                var files = CompletionFiles(runtime);
                var root = new BuildPage(runtime.Coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                Require(!MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open")
                    && MinimalVisible(root).OfType<Button>().Any(x => x.AutomationId == "creation-stage-method")
                    && account.CompletionRequests == 0,
                    "An unlinked runner needs manual creation without a Starter suggestions entry or a remote request.");
                AssertCompletionFilesUnchanged(runtime, files);
                IssuedPageLifecycle(root, "OnDisappearing");
            }
            finally { Application.Current = previousApp; }
        });
    }

    private static async Task NativeCompletionAiReviewRegistryAsync(string contentRoot)
    {
        // Existing legal local plan fixture: this does not claim the remote
        // Complete route can currently issue any proposal.
        var owners = new ControlledLinkedOwner();
        var ui = new SynchronizationContext();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var (_, proposal, career) = await PrepareCompletionReviewAsync(runtime, owners, ui);
        var display = runtime.Coordinator.State;
        const string digest = "same-snapshot";
        Require(CreationCompletionPage.CanRetainLanguage(display, display with { }, digest, digest)
            && !CreationCompletionPage.CanRetainLanguage(display, display, digest, "changed")
            && !CreationCompletionPage.CanRetainLanguage(display, display with { WorkspaceId = null }, digest, digest)
            && !CreationCompletionPage.CanRetainLanguage(display, display with { DisplayOwnerContext = null }, digest, digest)
            && !CreationCompletionPage.CanRetainLanguage(display, display, null, digest),
            "A language override must stay with exactly the same owner, runner and inputs.");
        Console.WriteLine("PASS manual language preference retained only for unchanged creation inputs");
        var draft = (await runtime.Coordinator.ReviewCreationCompletionDraftAsync(proposal)).Value!;
        Require(draft is not null, "SETUP: a genuine separate Core draft review is required.");
        var files = CompletionFiles(runtime);
        var copiedDraft = JsonSerializer.Deserialize<CharacterCreationCompletionDraftReview>(JsonSerializer.Serialize(draft))!;
        var copiedCareer = JsonSerializer.Deserialize<CharacterCreationCompletionApplyReview>(JsonSerializer.Serialize(career))!;
        Require((await runtime.Coordinator.ApplyCreationCompletionDraftAsync(copiedDraft, "native-ai-foreign", true)).Value is null
            && (await runtime.Coordinator.ApplyCreationCompletionAsync(copiedCareer, "native-ai-foreign", true)).Value is null,
            "A copied review acquired issued-review authority.");
        Require((await runtime.Coordinator.ApplyCreationCompletionDraftAsync(draft, "native-ai-no-confirm", false)).Value is null
            && (await runtime.Coordinator.ApplyCreationCompletionAsync(career, "native-ai-no-confirm", false)).Value is null,
            "Draft or Career bypassed explicit confirmation.");
        Require(runtime.Coordinator.DiscardCreationCompletion(proposal)
            && (await runtime.Coordinator.ApplyCreationCompletionDraftAsync(draft, "native-ai-discard", true)).Value is null
            && (await runtime.Coordinator.ApplyCreationCompletionAsync(career, "native-ai-discard", true)).Value is null,
            "Discard retained either apply authority.");
        AssertCompletionFilesUnchanged(runtime, files);
    }

    internal static Task RunNativeCompletionAiRecoveryAsync(string contentRoot)
        => RunNativeCompletionAiRecoveryAsync(contentRoot, null);

    internal static async Task RunNativeCompletionAiRecoveryAsync(string contentRoot,
        CompletionOodaRequestSemantics? custodySemantics)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-ai-cold-discard-").FullName;
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "native-ai-cold-discard");
        try
        {
            Chummer.Contracts.Workspaces.CharacterWorkspaceId workspace;
            CompletionRoundCustody dispatched;
            Chummer.Run.Contracts.Completion.CompletionRoundRequest original;
            bool pending = false;
            bool missingAdvice = true;
            await using (var first = new NativeRewardRuntime(contentRoot,
                linkedOwners: fixture.Owner, accountService: fixture.Account,
                retainedStateDirectory: directory, creationCompletion: true,
                creationFinalization: true, productionCreationOverview: true))
            {
                var before = PrepareActualFinalizationReadyContext(first, stopBeforeAttributes: true);
                CloneFinalizationRecordFixture(first, fixture.Owner.Capture().Owner, before);
                await first.Shell.InitializeAsync(default);
                await first.Presenter.InitializeAsync(default);
                await first.Presenter.LoadAsync(first.Id, default);
                workspace = first.Id;
                var owner = fixture.Owner.Capture();
                var open = CompletionOpen(fixture);
                original = open with { Open = open.Open! with
                    { Selection = open.Open.Selection with { WorkspaceId = workspace.Value } } };
                var row = new CompletionRoundCustody(owner.Owner.Value, owner.AuthorityInstanceId,
                    owner.TransitionRevision, workspace.Value, first.Coordinator.State.ContentRevision,
                    first.Coordinator.State.SavedRevision, CharacterCreationFinalizationDigest.Compute("inputs"),
                    CharacterCreationFinalizationDigest.Compute("scope"), original, original) { RequestSemantics = custodySemantics };
                Require(first.CompletionCustody.BeginRound(row), "SETUP: original AI custody failed.");
                var candidate = first.CompletionCustody.AdvanceRound(row, CompletionAttempt(original));
                dispatched = first.CompletionCustody.AdvanceRound(candidate,
                    original with { Open = null, Round = 2, ExpectedVersion = 3 });
                fixture.CompletionResponse = (path, _) =>
                {
                    if (path == RoundRoute + "/operations/" + Chummer.Run.Contracts.Completion.CompletionHostedIdentity.OperationId(dispatched.LastCommand))
                        return new(HttpStatusCode.NotFound);
                    Require(path.EndsWith("/status", StringComparison.Ordinal),
                        "Cold discard dispatched work or canceled instead of reading status.");
                    return CompletionReply(pending
                        ? CompletionObservation(original, 4, 2) with
                        {
                            State = "execution-unknown", PendingRound = 2, CanDispatch = false,
                            Progress = "observing-retained-round", PollAfterMilliseconds = 1000,
                            PaidStatus = "AwaitingDispatch"
                        }
                        : CompletionObservation(original, 5, 2) with
                        {
                            State = nameof(CompletionOodaOutcome.ReadyForReview), CanDispatch = false,
                            Progress = "review-ready-or-closed", PaidStatus = "Completed",
                            Feedback = [new("candidate-a", "available", [], new string('a', 64))],
                            CandidateAdvice = missingAdvice ? null : new("candidate-a", "{\"candidateId\":\"candidate-a\"}")
                        });
                };
                var result = await first.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                Require(result.Value is null && !first.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                    && first.CompletionCustody.ReadActiveRounds().Single() == dispatched,
                    "Incomplete terminal readback unlocked discard.");
                missingAdvice = false;
                result = await first.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
                Require(result.Value is null && first.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                    && first.CompletionCustody.ReadActiveRounds().Single() == dispatched,
                    "Settled readback either restored lost advice or automatically retired the paid fence.");
                first.Coordinator.RetireCreationCompletionAdvice();
                Require(first.CompletionCustody.ReadActiveRounds().Single() == dispatched,
                    "Automatic advice retirement freed paid custody.");
            }

            await using var cold = new NativeRewardRuntime(contentRoot,
                linkedOwners: fixture.Owner, accountService: fixture.Account,
                retainedStateDirectory: directory, creationCompletion: true,
                creationFinalization: true, productionCreationOverview: true);
            cold.Id = workspace;
            await cold.Shell.InitializeAsync(default);
            await cold.Presenter.InitializeAsync(default);
            await cold.Presenter.LoadAsync(workspace, default);
            var files = CompletionFiles(cold);
            Require(!cold.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                && !await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true),
                "Recreated coordinator trusted a pre-restart settlement witness.");
            pending = true;
            await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
            Require(!cold.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                && !await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true),
                "Pending readback unlocked explicit discard.");
            pending = false;
            await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
            Require(cold.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                && !await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => false),
                "A stale page could retire recovered paid custody.");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                Require(!await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true, canceled.Token),
                    "Canceled discard retired custody.");
            }
            catch (OperationCanceledException) { }
            Require(cold.CompletionCustody.ReadActiveRounds().Single() == dispatched,
                "Rejected explicit discard changed the original dispatch.");
            Require(await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true),
                "Explicit settled discard failed under the actual native owner lease.");
            var retired = cold.CompletionCustody.ReadRounds().Single();
            Require(retired.Original == original && retired.LastCommand == dispatched.LastCommand
                && retired.Retirement?.Disposition == CompletionRoundDisposition.Discarded
                && !cold.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                && !await cold.Coordinator.HasCreationCompletionAiCustodyAsync()
                && fixture.CompletionRequests == 8 && fixture.ContinuationRequests == 0,
                "Cold explicit discard lost history, replayed provider work or remained active.");
            AssertCompletionFilesUnchanged(cold, files);
            Console.WriteLine("PASS native reconstructed coordinator: fresh status, pending/page/cancel refusal, explicit discard and no mutation/replay");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task NativeCompletionAiFixedAuthorityAsync(string contentRoot)
    {
        using var source = new NativeCompletionPolicySource(contentRoot);
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(source.ContentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var loaded = await runtime.Coordinator.LoadCreationCompletionPolicyInputsAsync();
        Require(loaded.Value is not null, "SETUP: current consumer-policy inputs unavailable.");
        var inputs = loaded.Value!;
        var intent = CompletionIntent(owners.Capture(), inputs);
        string beforeInputs = JsonSerializer.Serialize(inputs), beforeIntent = JsonSerializer.Serialize(intent);
        var canonical = CompletionOodaPreparation.PrepareMissingOnlyWithCompleteAssessment(inputs, intent,
            CharacterCreationPolicyRequirement.Complete, inputs.EffectivePolicy?.PolicyDigest);
        var result = RunnerSessionCoordinator.PrepareCreationCompletionAiContext(inputs, intent);
        Require(canonical.Value is null && result.Value is null
            && result.Blockers.Contains("completion.round.complete-capability-unavailable")
            && canonical.Blockers.All(result.Blockers.Contains),
            "The actual fixed-authority refusal was weakened, downgraded or lost diagnostics.");
        Require(JsonSerializer.Serialize(inputs) == beforeInputs && JsonSerializer.Serialize(intent) == beforeIntent,
            "Local preparation rewrote source/policy bindings or player choices.");
    }
}
