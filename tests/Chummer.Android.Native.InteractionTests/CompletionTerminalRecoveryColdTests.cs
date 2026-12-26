using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCompletionTerminalRecoveryColdAsync(string contentRoot)
    {
        foreach (string scenario in new[] { "expired-confirmed", "expired-pending", "expired-unconfirmed",
            "expired-predecessor", "expired-foreign-operation", "expired-unavailable", "expired-version",
            "expired-with-apply", "quality-revised", "round-revised" })
            await CompletionTerminalRecoveryColdAsync(contentRoot, scenario);
    }

    private static async Task CompletionTerminalRecoveryColdAsync(string contentRoot, string scenario)
    {
        // Actual coordinator/account/journal, synthetic authenticated peer data.
        // No provider result or Core Apply authority is manufactured by recovery.
        string directory = Directory.CreateTempSubdirectory("chummer-terminal-cold-").FullName;
        string privateDirectory = Path.Combine(directory, "completion-private");
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "terminal-cold-" + scenario);
        var owner = fixture.Owner.Capture();
        bool quality = scenario != "round-revised";
        bool changedRevision = scenario.EndsWith("revised", StringComparison.Ordinal);
        bool pending = scenario is "expired-pending" or "expired-predecessor";
        bool expectedSettlement = scenario is "expired-confirmed" or "expired-pending" or "quality-revised" or "round-revised";
        NativeRewardRuntime CreateRuntime() => new(contentRoot, linkedOwners: fixture.Owner,
            accountService: fixture.Account, retainedStateDirectory: directory,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true);
        try
        {
            CharacterWorkspaceId workspace;
            await using (var first = CreateRuntime())
            {
                var before = PrepareActualFinalizationReadyContext(first, stopBeforeAttributes: true);
                CloneFinalizationRecordFixture(first, owner.Owner, before);
                await first.Shell.InitializeAsync(default);
                await first.Presenter.InitializeAsync(default);
                await first.Presenter.LoadAsync(first.Id, default);
                workspace = first.Id;
                var display = first.Coordinator.State;
                Require(!changedRevision || display.ContentRevision > 0 && display.SavedRevision > 0,
                    "SETUP revised runner needs a previous durable revision.");
                var seed = quality ? QualityCustody8534() : RoundCustody();
                var open = seed.Original with
                {
                    InstallationId = fixture.Metadata.Inner.Rows["chummer.account.installation-id.v1"],
                    Open = seed.Original.Open! with { Selection = seed.Original.Open.Selection with { WorkspaceId = workspace.Value } }
                };
                var original = seed with
                {
                    Owner = owner.Owner.Value, Authority = owner.AuthorityInstanceId, Transition = owner.TransitionRevision,
                    Workspace = workspace.Value, ContentRevision = display.ContentRevision - (changedRevision ? 1 : 0),
                    SavedRevision = display.SavedRevision - (changedRevision ? 1 : 0), Original = open, LastCommand = open
                };
                Require(first.CompletionCustody.BeginRound(original), "SETUP original terminal fence unavailable.");
                var row = RoundDispatch(first.CompletionCustody, original);
                if (quality)
                {
                    Require(first.CompletionCustody.ObserveQualityRound(row, owner, QualityCustodyReply8534(row, 0), out var quoted),
                        "SETUP original quality quote was not retained.");
                    row = scenario == "expired-unconfirmed" ? quoted!
                        : ConfirmQualityCustody8534(first.CompletionCustody, quoted!, owner, pending);
                    if (!changedRevision) AgeQualityCustody8534(privateDirectory, row);
                    if (scenario == "expired-with-apply")
                    {
                        row = first.CompletionCustody.ReadActiveRounds().Single();
                        var settled = CompletionRoundSettlement.Observe(row, owner, QualityCustodyReply8534(row, 2, true));
                        Require(settled is not null && first.CompletionCustody.Add(
                            (RoundCareerApplyIdentity(row, owner) with { Draft = true }).WithDraftRound(settled), 0),
                            "SETUP uncertain Core save custody was not retained.");
                    }
                }
            }

            await using var cold = CreateRuntime();
            cold.Id = workspace;
            await cold.Coordinator.InitializeAsync(default);
            await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await cold.Shell.InitializeAsync(default);
            await cold.Presenter.InitializeAsync(default);
            await cold.Presenter.LoadAsync(workspace, default);
            Require(cold.Coordinator.State.DisplayOwnerContext == owner && cold.Coordinator.State.Profile?.Created == false
                && cold.Coordinator.State.Session.ActiveWorkspaceId == workspace,
                "SETUP cold terminal recovery lost owner/workspace admission.");
            var retained = cold.CompletionCustody.ReadActiveRounds().Single();
            var stored = File.ReadAllBytes(Path.Combine(privateDirectory, CreationCompletionCustodyJournal.FileName));
            var characterFiles = CompletionFiles(cold);
            var response = quality ? QualityCustodyReply8534(retained,
                scenario == "expired-unconfirmed" ? 0 : scenario == "expired-predecessor" ? 1 : 2,
                scenario is not ("expired-unconfirmed" or "expired-predecessor")).Response! : RoundSettled(retained).Response!;
            if (scenario == "expired-foreign-operation")
                response = response with { QualityBundle = response.QualityBundle! with
                    { LastOperation = response.QualityBundle.LastOperation! with { OperationId = Guid.NewGuid().ToString("N") } } };
            if (scenario == "expired-version") response = response with { Version = response.Version + 1 };
            int calls = fixture.CompletionRequests;
            int continuations = fixture.ContinuationRequests;
            fixture.CompletionResponse = (path, body) =>
            {
                bool qualityStatus = path == RoundRoute + "/quality-status";
                var command = retained.Quality?.PendingCommand ?? retained.LastCommand;
                Require(qualityStatus || path == CompletionOperationPath(command),
                    "Terminal recovery dispatched, canceled, or replayed a mutation.");
                var selector = retained.Original with { Open = null, Round = null, ExpectedVersion = null, Quality = null };
                Require(JsonNode.DeepEquals(body, JsonSerializer.SerializeToNode(selector, RoundTestJson)),
                    "Cold terminal observation changed the original installation or OpenId.");
                if (scenario == "expired-unavailable") return new(HttpStatusCode.ServiceUnavailable);
                return qualityStatus ? CompletionReply(response) : CompletedOperationReply(command, response);
            };
            Require(!cold.Coordinator.CanDiscardRecoveredCreationCompletionAi(), "Restart invented terminal settlement.");
            var recovered = await cold.Coordinator.RecoverCreationCompletionAiAsync(cancel: false);
            Require(recovered.Value is null && cold.Coordinator.CreationCompletionQualitySnapshot() is null
                && !cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && cold.Coordinator.CanDiscardRecoveredCreationCompletionAi() == expectedSettlement
                && cold.CompletionCustody.ReadActiveRounds().Length == 1
                && fixture.CompletionRequests == calls + 1 && fixture.ContinuationRequests == continuations,
                "Cold terminal recovery reconstructed advice, retired automatically or failed to expose exact settlement: " + scenario);
            if (expectedSettlement)
            {
                Require(recovered.Blockers.Contains(changedRevision ? "completion.ooda.stale" : RunnerSessionCoordinator.QualityReviewExpired),
                    "Expired/stale settlement was presented as an applicable quote.");
                Require(!await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => false)
                    && cold.CompletionCustody.ReadActiveRounds().Length == 1,
                    "A stale page retired terminal custody.");
                Require(await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true),
                    "Exact expired/stale terminal request remained stuck after explicit discard.");
                var history = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => privateDirectory).ReadRounds().Single();
                Require(history.Retirement?.Disposition == CompletionRoundDisposition.Discarded
                    && history.Original == retained.Original && history.LastCommand == retained.LastCommand
                    && cold.CompletionCustody.ReadActiveRounds().Length == 0,
                    "Explicit terminal discard lost the original command history.");
            }
            else
                Require(!await cold.Coordinator.DiscardRecoveredCreationCompletionAiAsync(() => true)
                    && stored.SequenceEqual(File.ReadAllBytes(Path.Combine(privateDirectory, CreationCompletionCustodyJournal.FileName))),
                    "Expiry or an ambiguous response released or rewrote the original fence.");
            Require(fixture.CompletionRequests == calls + 1, "Disposition sent another hosted operation.");
            AssertCompletionFilesUnchanged(cold, characterFiles);
            Console.WriteLine("PASS cold terminal coordinator recovery without replay or Apply: " + scenario);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
