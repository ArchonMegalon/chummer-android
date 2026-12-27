using System.Globalization;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static class Sr5RunnerHistoryTests
{
    internal static async Task RunAsync()
    {
        await CompleteSavedSnapshotIsProjected();
        await RejectedOrChangingObservationsNeverPublish();
        await CancellationStopsPublication();
        await SelectionAndRevisionChangesRetireContent();
        await DepartedLoadCannotReplaceNewLoad();
        await UnavailableReadCanBeRetried();
        RecordedValuesAndPrivacy();
        LocalizedCoverageAndEmptyState();
        Console.WriteLine("SR5 runner history: 8 focused regression groups passed.");
    }

    static async Task CompleteSavedSnapshotIsProjected()
    {
        var snapshot = Snapshot();
        int reads = 0;
        var result = await Sr5RunnerHistoryReader.ReadAsync(_ =>
        {
            reads++;
            return Task.FromResult(snapshot);
        }, () => true, Admits, Same, default);
        Check(reads == 2 && result is not null, "Read/verify the complete observation.");
        Check(result!.Rows.Count == 30 && result.Coverage.SupportedEntryCount == 31
            && result.Coverage.LimitOmittedCount == 1, "Retain the shared bounded projection and coverage.");
        Check(result.Coverage.UnprojectedSources.Contains("ExtensionData"), "Do not discard auxiliary state.");
        var nuyen = result.Rows[0].Values.Single(v => v.Value == WorkspaceChangeValue.Nuyen);
        Check(nuyen.Before == 10m && nuyen.After == 12.5m && nuyen.Delta == 2.5m, "Use recorded receipt values.");
    }

    static async Task RejectedOrChangingObservationsNeverPublish()
    {
        var saved = Snapshot();
        foreach (var rejected in new[]
        {
            saved with { Id = new("another-runner") },
            saved with { SavedRevision = 40 },
            saved with { ContentRevision = 42, SavedRevision = 42 },
            saved with { Document = new("private payload", "sr6") }
        })
        {
            int reads = 0;
            var result = await Sr5RunnerHistoryReader.ReadAsync(_ =>
            {
                reads++;
                return Task.FromResult(rejected);
            }, () => true, Admits, Same, default);
            Check(result is null && reads == 1, "A rejected first snapshot must not be projected or reread.");
        }
        foreach (var changed in new[]
        {
            saved with { Document = saved.Document with { State = saved.Document.State with { Payload = "changed" } } },
            saved with { Document = saved.Document with { State = saved.Document.State with { AuxiliaryState = WorkspaceDocumentAuxiliaryState.Empty } } },
            saved with { LastUpdatedUtc = saved.LastUpdatedUtc.AddSeconds(1) }
        })
        {
            int reads = 0;
            var result = await Sr5RunnerHistoryReader.ReadAsync(_ => Task.FromResult(++reads == 1 ? saved : changed),
                () => true, Admits, Same, default);
            Check(result is null && reads == 2, "Same-revision document/receipt changes invalidate the display.");
        }
        int staleReads = 0;
        bool current = true;
        var stale = await Sr5RunnerHistoryReader.ReadAsync(_ =>
        {
            staleReads++;
            current = false;
            return Task.FromResult(saved);
        }, () => current, Admits, Same, default);
        Check(stale is null && staleReads == 1, "An owner/selection change during a read suppresses completion.");
    }

    static async Task CancellationStopsPublication()
    {
        using var cancellation = new CancellationTokenSource();
        int reads = 0;
        try
        {
            await Sr5RunnerHistoryReader.ReadAsync(_ =>
            {
                reads++;
                cancellation.Cancel();
                return Task.FromResult(Snapshot());
            }, () => true, Admits, Same, cancellation.Token);
            throw new Exception("A cancelled read was accepted.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        Check(reads == 1, "Cancellation must prevent the verification read.");

        var entered = Signal();
        var release = new TaskCompletionSource<WorkspaceChangeHistoryResult?>();
        var session = new Sr5RunnerHistorySession(() => true, _ => { entered.SetResult(); return release.Task; });
        using var appearance = new CancellationTokenSource();
        Task loading = session.LoadAsync(appearance.Token);
        await entered.Task;
        appearance.Cancel();
        release.SetResult(Result()); // A non-cooperative client must still never publish.
        await loading;
        Check(session.Result is null && session.Status != Sr5RunnerHistoryStatus.Ready, "Appearance cancellation fences late output.");
    }

    static async Task SelectionAndRevisionChangesRetireContent()
    {
        // Coordinator supplies a complete owner stamp, selection generation and both revisions.
        var original = (Owner: 1, Selection: 1, Content: 41, Saved: 41);
        foreach (var changed in new[] { (2, 1, 41, 41), (1, 2, 41, 41), (1, 1, 42, 41), (1, 1, 42, 42) })
        {
            var observed = original;
            var session = new Sr5RunnerHistorySession(() => observed == original, _ => Task.FromResult<WorkspaceChangeHistoryResult?>(Result()));
            await session.LoadAsync(default);
            Check(session.Result is not null, "Initial content should be visible.");
            observed = changed;
            Check(!session.ObserveCurrent() && session.Result is null, "Changed owner/runner/revision must retire displayed data.");
            observed = original;
            await session.LoadAsync(default);
            Check(session.Status == Sr5RunnerHistoryStatus.Retired && session.Result is null, "A retired page cannot revive on A -> B -> A.");

            var entered = Signal();
            var release = new TaskCompletionSource<WorkspaceChangeHistoryResult?>();
            var pending = new Sr5RunnerHistorySession(() => observed == original, _ => { entered.SetResult(); return release.Task; });
            Task work = pending.LoadAsync(default);
            await entered.Task;
            observed = changed;
            release.SetResult(Result());
            await work;
            Check(pending.Status == Sr5RunnerHistoryStatus.Retired && pending.Result is null, "In-flight changes must also retire content.");
        }
    }

    static async Task DepartedLoadCannotReplaceNewLoad()
    {
        var entered = Signal();
        var old = new TaskCompletionSource<WorkspaceChangeHistoryResult?>();
        var latest = Result();
        int loads = 0;
        CancellationToken oldToken = default;
        var session = new Sr5RunnerHistorySession(() => true, token =>
        {
            if (++loads > 1) return Task.FromResult<WorkspaceChangeHistoryResult?>(latest);
            oldToken = token;
            entered.SetResult();
            return old.Task;
        });
        Task first = session.LoadAsync(default);
        await entered.Task;
        session.Stop();
        Check(oldToken.IsCancellationRequested && session.Result is null, "Departure cancels and clears immediately.");
        await session.LoadAsync(default);
        old.SetResult(Result());
        await first;
        Check(ReferenceEquals(session.Result, latest), "The previous appearance cannot replace the current one.");
        session.Stop();
        Check(session.Result is null, "Retained content must also be cleared after a successful read.");
    }

    static async Task UnavailableReadCanBeRetried()
    {
        int loads = 0;
        var session = new Sr5RunnerHistorySession(() => true, _ => ++loads == 1
            ? Task.FromException<WorkspaceChangeHistoryResult?>(new IOException("PRIVATE diagnostic"))
            : Task.FromResult<WorkspaceChangeHistoryResult?>(Result()));
        await session.LoadAsync(default);
        Check(session.Status == Sr5RunnerHistoryStatus.Unavailable && session.Result is null, "Read errors expose only a fixed unavailable state.");
        await session.LoadAsync(default);
        Check(session.Status == Sr5RunnerHistoryStatus.Ready && loads == 2, "Only an explicit fresh read retries an unavailable result.");
    }

    static void RecordedValuesAndPrivacy()
    {
        var culture = CultureInfo.GetCultureInfo("en");
        var source = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var row = new WorkspaceChangeHistoryRow(WorkspaceChangeKind.CareerContacts, "PRIVATE operation", null,
            WorkspaceChangeObservation.Pending, "PRIVATE label",
            [new(WorkspaceChangeValue.Karma, null, null, -2), new(WorkspaceChangeValue.Nuyen, 10, 12.5m, 2.5m),
             new(WorkspaceChangeValue.PhysicalMonitorDamage, null, 0, null)],
            [new(WorkspaceChangeSourceKind.Quality, source)], 7, 9);
        string text = string.Join("\n", Sr5RunnerHistoryText.Details(row, culture));
        Check(text.Contains("Karma: not recorded → not recorded; change -2"), "Delta-only receipts must keep both endpoints unknown.");
        Check(text.Contains("Nuyen: 10 → 12.5; change +2.5"), "Preserve recorded endpoints and signed decimal delta.");
        Check(text.Contains("not recorded → 0; change not recorded"), "Unknown damage before is not zero or an inferred delta.");
        Check(text.Contains(source.ToString("D")) && text.Contains("Pending entry; not a confirmed change"), "Render source identity and pending semantics.");
        Check(text.Contains("Revision not recorded") && !text.Contains("PRIVATE"), "Never display opaque IDs or caller labels.");
        var failed = row with { Observation = WorkspaceChangeObservation.Failed, Values = [] };
        string failure = string.Join("\n", Sr5RunnerHistoryText.Details(failed, culture));
        Check(failure.Contains("Failed entry; not a confirmed change") && failure.Contains("No recorded numeric values."), "Empty values and failed intents are explicit.");
    }

    static void LocalizedCoverageAndEmptyState()
    {
        var result = new WorkspaceChangeHistoryResult([], new(30, 2, 2, ["PRIVATE group"]));
        foreach (string language in new[] { "en", "de", "es" })
        {
            var culture = CultureInfo.GetCultureInfo(language);
            string coverage = string.Join("\n", Sr5RunnerHistoryText.Coverage(result, culture));
            Check(!coverage.Contains("PRIVATE") && coverage.Contains("2"), "Only counts of unprojected groups belong in UI copy.");
            string title = Sr5CareerFlowStrings.Text("Recent runner changes", culture);
            Check(language == "en" || title != "Recent runner changes", "Localized history title must resolve from embedded resources.");
            foreach (var kind in Enum.GetValues<WorkspaceChangeKind>())
                Check(!string.IsNullOrWhiteSpace(Sr5RunnerHistoryText.Title(kind, culture)), "Every supported kind needs a display label.");
        }
        string english = string.Join("\n", Sr5RunnerHistoryText.Coverage(result, CultureInfo.GetCultureInfo("en")));
        Check(english.Contains("Incomplete history") && english.Contains("number is unknown")
            && english.Contains("Event times are not recorded"), "Empty results must still explain omissions and unknown timing.");
        var delta = new WorkspaceChangeHistoryRow(WorkspaceChangeKind.CareerContacts, "opaque", 41,
            WorkspaceChangeObservation.Committed, "ignored", [new(WorkspaceChangeValue.Nuyen, 10, 12.5m, 2.5m)], [], 0, 0);
        foreach (string language in new[] { "de", "es" })
            Check(string.Join("\n", Sr5RunnerHistoryText.Details(delta, CultureInfo.GetCultureInfo(language))).Contains("+2,5"),
                "Numbers must follow the display culture.");
    }

    static bool Admits(WorkspaceDocumentSnapshot snapshot) => snapshot.Id.Value == "synthetic-history-runner"
        && snapshot.ContentRevision == 41 && snapshot.SavedRevision == 41 && snapshot.Document.RulesetId == "sr5";
    static bool Same(WorkspaceDocumentSnapshot a, WorkspaceDocumentSnapshot b) => a.Id == b.Id
        && a.ContentRevision == b.ContentRevision && a.SavedRevision == b.SavedRevision && a.LastUpdatedUtc == b.LastUpdatedUtc
        && a.Document.Content == b.Document.Content && a.Document.AuxiliaryStateDigest == b.Document.AuxiliaryStateDigest;
    static WorkspaceChangeHistoryResult Result() => WorkspaceChangeHistory.Project(Snapshot());
    static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    static WorkspaceDocumentSnapshot Snapshot()
    {
        // Synthetic typed receipts only; no real runner, store, service or action dispatch.
        var workspace = new CharacterWorkspaceId("synthetic-history-runner");
        var receipts = Enumerable.Range(1, 31).Select(index =>
        {
            var id = new Guid(index, 0, 0, new byte[8]);
            var command = new CharacterAfterRunRewardCommand(workspace, id, id, index, "synthetic", "synthetic", 1, 0,
                new DateTime(2080, 1, 1), "PRIVATE reason");
            var before = new CharacterAfterRunRewardBeforeEvidence(workspace, index, index, "synthetic", "synthetic", 3, 10, []);
            return new CharacterAfterRunRewardReceipt(id, id, "synthetic", index, index + 1, 3, 4, 10, 12.5m,
                null, null, command, before, "synthetic", "synthetic");
        }).ToArray();
        var auxiliary = new WorkspaceDocumentAuxiliaryState(CharacterAfterRunRewardReceipts: receipts)
        {
            ExtensionData = new Dictionary<string, JsonElement> { ["private-extension"] = JsonSerializer.SerializeToElement("PRIVATE extension") }
        };
        return new(workspace, new WorkspaceDocument(new WorkspaceDocumentState("sr5", 1, "workspace", "PRIVATE payload")
            { AuxiliaryState = auxiliary }), DateTimeOffset.UnixEpoch, 41, 41);
    }
}
