// Managed Android disk/cache failure model; this is not device or native lifecycle evidence.
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

internal static partial class Program
{
    private const string CalendarKey = "sr5.career.downtime-calendar.journal.v1";

    private static async Task CheckDurabilityAsync(string[] args)
    {
        string mode = args[0], path = args[1];
        var disk = global::Android.Preferences.PreferenceManager.Store;
        disk.Open(path);
        if (mode == "reopen")
        {
            var expected = JsonSerializer.Deserialize<Sr5DowntimeCalendarJournal>(File.ReadAllText(path + ".expected"));
            var reopened = Sr5DowntimeCalendarJournalStore.CreateDefault();
            bool found = reopened.TryRead(out var saved, out string readBlocker);
            Require(found == (expected is not null), readBlocker);
            Require(saved == expected, "Fresh process changed the retained transaction identity or revision.");
            if (saved?.Phase == Sr5DowntimeCalendarJournalPhase.Review)
            {
                var session = new Sr5DowntimeCalendarDesktopSession();
                var editor = Editor(41, "old notes");
                Require(session.Bind(Binding(editor, 41, 'a', 'b'), editor, saved.Review).Resume.Restored,
                    "Durable review did not restore.");
                Require(!session.State.Confirmed && !session.State.CanApply, "Restart restored confirmation.");
            }
            Require(disk.ApplyCount == 0, "Recovery used asynchronous MAUI Apply.");
            Console.WriteLine("PASS fresh-process " + (saved?.Phase.ToString() ?? "empty"));
            return;
        }

        Require(disk.Disk.Count == 0, "Writer requires isolated empty test data.");
        disk.Memory["unrelated-calendar-owner"] = "preserve other owner";
        disk.Memory["training-result"] = "preserve training";
        disk.Memory["lifestyle-result"] = "preserve lifestyle";
        disk.Memory["current-day"] = "2081-03-19";
        string legacyOwner = JsonSerializer.Serialize(new Sr5CareerMutationOwner(
            Sr5CareerMutationOwner.CurrentSchemaVersion, Sr5CareerMutationDomains.DowntimeCalendar,
            "another-runner", Guid.NewGuid(), Guid.NewGuid(), 2, 17, new string('f', 64)));
        disk.Memory["sr5.career.mutation-owner.v1"] = legacyOwner;
        disk.PersistSetup();
        var before = Editor(41, "old notes");
        var sessionBefore = new Sr5DowntimeCalendarDesktopSession();
        sessionBefore.Bind(Binding(before, 41, 'a', 'b'), before);
        Require(sessionBefore.TryPreviewEdit(WeekId, "healed and trained", "Chocolate", out string blocker), blocker);
        var edit = sessionBefore.CreateCheckpoint().Preview;
        var editRequest = new WorkspaceCalendarEdit(before.CalendarRevision, before.SourceAuthorityDigest,
            before.Weeks[0], before.Weeks[0].LogicalRevision, before.Weeks[0].SourceRevision,
            edit.Notes, edit.NotesColor);
        var request = new WorkspaceWizardRequest(WorkspaceId, 41,
            Chummer.Application.Workspaces.WorkspaceWizardTransaction.OperationIdentity(WorkspaceId, 41, editRequest), editRequest);
        var store = Sr5DowntimeCalendarJournalStore.CreateDefault();
        Sr5DowntimeCalendarJournal? review = null, applying = null, applied = null;
        if (!mode.StartsWith("review-"))
            Require(store.TryWriteReview(sessionBefore, Guid.NewGuid(), out review, out blocker, "local-single-user"), blocker);
        if (mode.StartsWith("complete-") || mode.StartsWith("release-")
            || mode.StartsWith("clear-") || mode.StartsWith("return-"))
            Require(store.TryBeginApplying(review!, out applying, out blocker, request, "local-single-user"), blocker);
        Sr5DowntimeCalendarPersistenceReceipt Receipt()
        {
            var after = Editor(42, "healed and trained");
            return Sr5DowntimeCalendarPersistenceReceipt.Create(applying!, Binding(after, 42, 'c', 'd'), after);
        }
        if (mode.StartsWith("clear-"))
            Require(store.TryComplete(applying!, Receipt(), out applied, out blocker), blocker);

        string target = mode.Split('-')[0];
        bool fail = mode.EndsWith("false") || mode.EndsWith("throw");
        bool triggered = false;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        disk.BeforeCommit = (key, remove) =>
        {
            bool hit = target switch
            {
                "owner" => key.StartsWith("sr5.career.mutation-owner."),
                "release" => key.StartsWith("sr5.career.mutation-owner.") && remove,
                "discard" or "clear" => key == CalendarKey && remove,
                _ => key == CalendarKey && !remove
            };
            if (!hit) return true;
            triggered = true;
            if (mode.EndsWith("delay"))
            {
                entered.SetResult();
                release.Task.GetAwaiter().GetResult();
            }
            if (mode.EndsWith("throw")) throw new IOException("Modeled disk commit exception.");
            return !fail;
        };
        string? priorPayload = disk.Disk.GetValueOrDefault(CalendarKey);
        bool Attempt()
        {
            return target switch
            {
                "review" => store.TryWriteReview(sessionBefore, Guid.NewGuid(), out _, out blocker, "local-single-user"),
                "applying" or "owner" => store.TryBeginApplying(review!, out _, out blocker, request, "local-single-user"),
                "complete" or "release" => store.TryComplete(applying!, Receipt(), out _, out blocker),
                "discard" => store.TryDiscardUnappliedReview(review!, out blocker),
                "clear" => store.TryClearResolved(applied!, out blocker),
                "return" => store.TryReturnToReview(applying!, out _, out blocker),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
        }
        Task<bool> attempt = Task.Run(Attempt);
        if (mode.EndsWith("delay"))
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(!attempt.IsCompleted, "The checkpoint acknowledged an unfinished Commit.");
            // The caller can continue while the storage fence is blocked.
            await Task.Yield();
            release.SetResult();
        }
        bool success = await attempt.WaitAsync(TimeSpan.FromSeconds(5));
        Require(triggered && success != fail, "Commit failure was not observed: " + blocker);
        Require(disk.ApplyCount == 0, "Calendar used MAUI's asynchronous Set/Remove.");
        if (fail)
        {
            if (target != "release")
                Require(disk.Disk.GetValueOrDefault(CalendarKey) == priorPayload,
                    "A failed fence destroyed the last durable calendar transaction.");
            // A false/throwing Commit may have changed the Android in-memory cache.
            // A replacement backend must share the process-wide uncertainty fence.
            var replacement = Sr5DowntimeCalendarJournalStore.CreateDefault();
            Require(!replacement.TryReadRetained(out _, out blocker) && !string.IsNullOrWhiteSpace(blocker),
                "A replacement store trusted uncertain memory.");
            Require(!replacement.TryWriteReview(sessionBefore, Guid.NewGuid(), out _, out blocker),
                "A replacement store overwrote the last durable transaction.");
        }
        else
        {
            var replacement = Sr5DowntimeCalendarJournalStore.CreateDefault();
            bool found = replacement.TryReadRetained(out var saved, out blocker);
            Require(found == disk.Disk.ContainsKey(CalendarKey), blocker);
            if (found) Require(JsonSerializer.Serialize(saved) == disk.Disk[CalendarKey], "New instance changed the durable row.");
        }
        Require(disk.Disk["training-result"] == "preserve training"
            && disk.Disk["lifestyle-result"] == "preserve lifestyle"
            && disk.Disk["current-day"] == "2081-03-19"
            && disk.Disk["sr5.career.mutation-owner.v1"] == legacyOwner
            && disk.Disk["unrelated-calendar-owner"] == "preserve other owner", "Unrelated rows changed.");
        File.WriteAllText(path + ".expected", disk.Disk.GetValueOrDefault(CalendarKey, "null"));
        Console.WriteLine($"PASS {mode}; commits={disk.CommitCount}; MAUI-apply={disk.ApplyCount}");
    }
}
