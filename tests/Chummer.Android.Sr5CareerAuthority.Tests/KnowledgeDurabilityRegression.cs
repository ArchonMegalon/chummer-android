// Real Knowledge page/store/coordinator with modeled Android storage and host.
// This does not substitute for native Android or Presentation/Core save acceptance.
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

internal static partial class Program
{
    private static Fixture KnowledgeFixture(string mode)
    {
        var quote = KnowledgeQuote();
        var editor = new CareerKnowledgeSkillAdvanceEditorState(WorkspaceId, 41, [quote], 0, [], 0);
        Require(Sr5CareerKnowledgeSkillDraft.TryCreate(editor, quote, OwnerId, ActionId, ExpenseDate, out var draft, out _), "Invalid knowledge draft.");
        var presenter = new KnowledgePresenter { Editor = editor, Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
        if (mode == "reopen-applied")
        {
            Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(draft.Plan.ExpenseId, draft.Quote,
                draft.Plan, draft.Plan.SavedSkillKarmaPoints, draft.Plan.SavedCharacterKarma, true, out var receipt), "Invalid persisted receipt.");
            editor = new(WorkspaceId, 42, [], 0, [receipt], 0);
            presenter.Editor = editor;
            presenter.Binding = presenter.Binding with { ContentRevision = 42, SavedRevision = 42 };
        }
        var owner = new MutableOwnerAuthority(OwnerId);
        var session = Session(presenter.Binding);
        var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(owner, editor, () => presenter.Binding, session,
            session.State.DisplayOwnerContext, CaptureJournalOwner(session, editor.WorkspaceId));
        var store = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(authority);
        var coordinator = new Sr5CareerKnowledgeSkillCoordinator(presenter, authority);
        string key = "sr5.career.knowledge-language.draft.v1";
        var disk = global::Android.Preferences.PreferenceManager.Store;
        if (mode == "legacy")
        {
            disk.Memory[key] = JsonSerializer.Serialize(Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft));
            disk.PersistSetup();
        }
        else if (!disk.Disk.ContainsKey(key)) key += ".workspace." + authority.Scope.Key;
        Sr5CareerKnowledgeSkillCheckpoint reviewed;
        if (mode == "legacy" || mode.StartsWith("reopen")) Require(store.TryRead(out reviewed, out _), "Missing persisted knowledge checkpoint.");
        else Require(store.TryCreate(authority.BindStandaloneReview(Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft)), out reviewed, out _), "Knowledge review creation failed.");
        presenter.Apply = request =>
        {
            Require(request == draft.ToRequest(), "Dispatched knowledge action changed.");
            AssertDiskApplying(key);
            if (mode is "applied" or "depart-applied")
            {
                Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(draft.Plan.ExpenseId,
                    draft.Quote, draft.Plan, draft.Plan.SavedSkillKarmaPoints, draft.Plan.SavedCharacterKarma,
                    expenseExistsExactlyOnce: true, out var receipt), "Invalid saved knowledge receipt.");
                presenter.Binding = presenter.Binding with { ContentRevision = 42, SavedRevision = 42 };
                SetBinding(session, presenter.Binding);
                presenter.Editor = new(WorkspaceId, 42, [], 0, [receipt], 0);
            }
            else if (mode is not ("not-applied" or "owner-remove-false")) presenter.Editor = null;
            return Task.FromResult(mode is "applied" or "depart-applied");
        };
        NativePageBase page = mode.StartsWith("reopen") ? new EmptyPage(session)
            : new Sr5CareerKnowledgeSkillReviewPage(session, draft, reviewed, coordinator, store, authority);
        return new(page, key, () => presenter.Calls,
            () => store.TryRead(out var saved, out _) ? saved.Phase : null,
            () => store.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(reviewed), out _, out _),
            () => store.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(reviewed), out _),
            async () => { presenter.Editor = null; await coordinator.ResolveAsync(reviewed); },
            () => owner.CurrentOwnerId = Guid.NewGuid(),
            kind =>
            {
                if (ChangeOwnerAdmission(session, kind)) return;
                presenter.Binding = Changed(presenter.Binding, kind); SetBinding(session, presenter.Binding);
            });
    }

    private static CharacterCareerKnowledgeSkillAdvanceQuote KnowledgeQuote()
    {
        var input = new CharacterCareerKnowledgeSkillAdvanceInput(
            new(SkillId, SourceSkillId), true, CharacterCareerKnowledgeSkillAdvanceRules.RulesetId,
            IsKnowledgeSkill: true, AllowUpgrade: true, IsNativeLanguage: false,
            Name: "Matrix Security", SkillType: "Academic", SkillCategory: "Academic",
            DictionaryKey: "Matrix Security", BasePoints: 1, KarmaPoints: 2, TotalBaseRating: 3,
            RatingMaximum: 12, AvailableKarma: 50, new(2, 1), [], "runner-before", "skill-source", "settings");
        Require(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateQuote(input, out var quote), "Invalid knowledge fixture.");
        return quote;
    }

    private static async Task CheckKnowledgeScopeAsync(string mode)
    {
        var quote = KnowledgeQuote();
        var editor = new CareerKnowledgeSkillAdvanceEditorState(WorkspaceId, 41, [quote], 0, [], 0);
        Require(Sr5CareerKnowledgeSkillDraft.TryCreate(editor, quote, OwnerId, ActionId, ExpenseDate, out var draft, out _), "Invalid scope draft.");
        var presenter = new KnowledgePresenter { Editor = editor, Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
        var owner = new MutableOwnerAuthority(OwnerId);
        var session = Session(presenter.Binding);
        var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(owner, editor, () => presenter.Binding, session,
            session.State.DisplayOwnerContext, CaptureJournalOwner(session, editor.WorkspaceId));
        var coordinator = new Sr5CareerKnowledgeSkillCoordinator(presenter, authority);
        var reviewed = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft);
        if (mode.StartsWith("scope-legacy-"))
        {
            var disk = global::Android.Preferences.PreferenceManager.Store;
            const string legacy = "sr5.career.knowledge-language.draft.v1";
            string original = mode == "scope-legacy-corrupt" ? "{unreadable" : JsonSerializer.Serialize(reviewed);
            disk.Memory[legacy] = original;
            if (mode == "scope-legacy-conflict") disk.Memory[legacy + ".workspace." + authority.Scope.Key] = original;
            disk.PersistSetup();
            if (mode == "scope-legacy-foreign")
            {
                editor = editor with { WorkspaceId = new("another-runner") };
                presenter.Binding = presenter.Binding with { WorkspaceId = editor.WorkspaceId };
                SetBinding(session, presenter.Binding);
                authority = new(owner, editor, () => presenter.Binding, session,
                    session.State.DisplayOwnerContext, CaptureJournalOwner(session, editor.WorkspaceId));
                Require(Sr5CareerKnowledgeSkillDraft.TryCreate(editor, quote, OwnerId, Guid.NewGuid(), ExpenseDate, out var other, out _), "Invalid second runner draft.");
                var otherStore = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(authority);
                Require(!otherStore.TryRead(out _, out var blocker) && string.IsNullOrEmpty(blocker), "Foreign legacy slot retargeted the second runner.");
                Require(otherStore.TryCreate(Sr5CareerKnowledgeSkillCheckpoint.FromDraft(other), out _, out _), "Second runner could not use its own slot.");
                Require(disk.Disk.ContainsKey(legacy + ".workspace." + authority.Scope.Key), "Second runner did not receive a scoped slot.");
            }
            else
            {
                var store = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(authority);
                int commits = disk.CommitCount;
                Require(!store.TryRead(out _, out var blocker) && !string.IsNullOrWhiteSpace(blocker), "Unreadable/conflicting legacy checkpoint was treated as absent.");
                Require(!store.TryCreate(reviewed, out _, out _), "Unreadable/conflicting legacy lock was overwritten.");
                Require(commits == disk.CommitCount, "Legacy inspection mutated disk.");
            }
            Require(disk.Disk[legacy] == original, "Legacy bytes changed during navigation/scoped access.");
        }
        else
        {
            var pending = new TaskCompletionSource<CareerKnowledgeSkillAdvanceEditorState?>();
            presenter.Load = () => pending.Task;
            bool prepare = mode.StartsWith("scope-prepare-");
            var applying = reviewed with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 };
            Task<CareerKnowledgeSkillAdvanceEditorState?>? prepared = prepare ? coordinator.PrepareAsync() : null;
            Task<Sr5CareerKnowledgeSkillRecoveryResolution>? resolved = prepare ? null : coordinator.ResolveAsync(applying);
            if (mode.EndsWith("owner")) owner.CurrentOwnerId = Guid.NewGuid();
            else if (mode.EndsWith("account")) session.State.DisplayOwnerContext = OtherCareerAccount;
            else if (mode.EndsWith("session")) session.State.Session = (OtherCareerAccount, false);
            else if (mode.EndsWith("conflict")) session.State.ConflictState = new object();
            else presenter.Binding = Changed(presenter.Binding, "revision");
            pending.SetResult(editor);
            if (prepare) await RequireThrowsAsync<InvalidOperationException>(async () => { await prepared!; }, "Prepare accepted changed scope after projection await.");
            else Require((await resolved!).Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown, "Recovery authorized changed scope after projection await.");
            Require(presenter.Calls == 0, "Read-only recovery dispatched mutation.");
        }
        Console.WriteLine($"PASS knowledge {mode}");
    }

    private sealed class KnowledgePresenter : ISr5CareerKnowledgeSkillPresenter
    {
        public required Sr5CareerRunnerBinding Binding { get; set; }
        public CareerKnowledgeSkillAdvanceEditorState? Editor { get; set; }
        public Func<CareerKnowledgeSkillAdvanceRequest, Task<bool>> Apply { get; set; } = _ => Task.FromResult(false);
        public int Calls { get; private set; }
        public Func<Task<CareerKnowledgeSkillAdvanceEditorState?>>? Load { get; set; }
        public Task<CareerKnowledgeSkillAdvanceEditorState?> LoadKnowledgeSkillsAsync(CancellationToken token) => Load?.Invoke() ?? Task.FromResult(Editor);
        public Task<bool> ApplyAndSaveAsync(CareerKnowledgeSkillAdvanceRequest request, CancellationToken token) { Calls++; return Apply(request); }
    }
}
