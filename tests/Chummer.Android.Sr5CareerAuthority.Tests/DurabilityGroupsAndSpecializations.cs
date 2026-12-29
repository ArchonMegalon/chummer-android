// Extends the existing managed durability mode with the real group and specialization
// pages, journals and coordinators. Authority services/appearance are explicit seams.
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class Program
{
    private static Sr5CareerSkillGroupDraft GroupDraft()
    {
        var input = new CharacterCareerSkillGroupAdvanceInput(new(SkillId), true, "sr5", true, true,
            "Stealth", 2, 1, 6, 40, false, false, new(5, 5),
            [new(SkillId, 3, true, "Physical Active"), new(SourceSkillId, 3, true, "Physical Active")],
            [], "<skills><group name='Stealth' /></skills>", "<settings />");
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(input, out var quote), "Invalid group quote.");
        Require(Sr5CareerSkillGroupDraft.TryCreate(new(WorkspaceId, 41, [quote], 0), quote,
            OwnerId, ActionId, SerializedExpenseDate, out var draft, out var blocker), blocker);
        return draft;
    }

    private static Fixture GroupFixture(string mode)
    {
        var draft = GroupDraft();
        var presenter = new GroupPresenter { Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
        var session = Session(presenter.Binding); var owner = new MutableOwnerAuthority(OwnerId);
        var authority = new Sr5CareerSkillGroupLiveCheckpointAuthority(owner, new(WorkspaceId, 41, [draft.Quote], 0), () => presenter.Binding,
            CaptureAccountCurrent(session), CaptureJournalOwner(session, WorkspaceId));
        var store = Sr5CareerSkillGroupCheckpointStore.CreateDefault(authority);
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, authority);
        Sr5CareerSkillGroupCheckpoint reviewed;
        if (mode == "reopen") Require(store.TryRead(out reviewed, out _), "Group checkpoint missing after restart.");
        else Require(store.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(draft), out reviewed, out _), "Group review failed.");
        const string key = "sr5.career.skill-group.draft.v1";
        presenter.Dispatch = command =>
        {
            Require(command == draft.ToCommand(), "The reviewed group command changed."); AssertDiskApplying(key);
        };
        NativePageBase page = mode == "reopen" ? new EmptyPage(session)
            : new Sr5CareerSkillGroupReviewPage(session, draft, reviewed, coordinator, store, authority);
        return new(page, key, () => presenter.Calls,
            () => store.TryRead(out var saved, out _) ? saved.Phase : null,
            () => store.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out _, out _),
            () => store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out _),
            async () => { await coordinator.ResolveAsync(reviewed, store); Require(presenter.Lookups == 1, "Group recovery did not use Lookup."); },
            () => owner.CurrentOwnerId = Guid.NewGuid(),
            kind =>
            {
                if (ChangeOwnerAdmission(session, kind)) return;
                presenter.Binding = Changed(presenter.Binding, kind); SetBinding(session, presenter.Binding);
            }, () => presenter.Failure);
    }

    private sealed class GroupPresenter : ISr5CareerSkillGroupPresenter
    {
        public required Sr5CareerRunnerBinding Binding { get; set; }
        public Action<CharacterCareerSkillGroupAdvanceCommand>? Dispatch;
        public int Calls, Lookups;
        public Exception? Failure;
        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
            => Task.FromResult<CareerSkillGroupAdvanceEditorState?>(null);
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        { Calls++; try { Dispatch?.Invoke(command); } catch (Exception e) { Failure = e; } return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null); }
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        {
            Lookups++;
            LastLookup = command;
            return LookupReply?.Task ?? Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        }
        public TaskCompletionSource<CharacterCareerSkillGroupAdvanceResult?>? LookupReply;
        public CharacterCareerSkillGroupAdvanceCommand? LastLookup;
    }

    private static async Task GroupRecoveryPageAsync(string mode)
    {
        var draft = GroupDraft();
        var presenter = new GroupPresenter { Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
        var owner = new MutableOwnerAuthority(OwnerId);
        var session = Session(presenter.Binding);
        var authority = new Sr5CareerSkillGroupLiveCheckpointAuthority(owner,
            new(WorkspaceId, 41, [draft.Quote], 0), () => presenter.Binding,
            CaptureAccountCurrent(session), CaptureJournalOwner(session, WorkspaceId));
        var store = Sr5CareerSkillGroupCheckpointStore.CreateDefault(authority);
        Require(store.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(draft), out var review, out var error), error);
        Require(store.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(review), out var applying, out error), error);
        presenter.Binding = Changed(presenter.Binding, "revision");
        SetBinding(session, presenter.Binding);
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, authority);
        var next = GroupSuccessor(draft);
        var editor = new CareerSkillGroupAdvanceEditorState(WorkspaceId, 42,
            mode == "concurrent-save" ? [] : [next], 0);
        var page = new Sr5CareerSkillGroupWizardPage(session, editor, coordinator, store, authority);
        var check = Field<Button>(page, "_resolve");
        if (mode == "concurrent-save")
        {
            // The chooser captured Applying, but a departed confirmation finished first.
            await page.ModelAppearance();
            Require(check.IsEnabled && presenter.Lookups == 1, "The original result was still unknown.");

            var saved = SavedGroupResult(draft, next);
            var outcome = Sr5CareerSkillGroupCoordinator.ResolveServiceResult(applying, presenter.Binding, saved);
            Require(store.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(applying), outcome,
                out var applied, out error), error);
            presenter.LookupReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            presenter.LookupReply.SetResult(saved);
            ((IButtonController)check).SendClicked();
            await page.LastAction.WaitAsync(TimeSpan.FromSeconds(10));
            var current = Field<Sr5CareerSkillGroupCheckpoint>(page, "_checkpoint");
            Require(current.Phase == Sr5CareerCheckpointPhase.Applied && current.Receipt == applied.Receipt,
                "The chooser kept the outdated Applying checkpoint.");
            Require(page.Navigation.NavigationStack.LastOrDefault() is Sr5CareerSkillGroupReceiptPage,
                "The already committed advancement did not reach its original receipt.");
        }
        else
        {
            presenter.LookupReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task showing = page.ModelAppearance();
            await Until(() => presenter.Lookups == 1);
            var summary = Field<Label>(page, "_pendingSummary");
            Require(summary.IsVisible && summary.Text == $"Stealth · 3 → 4 · {draft.Quote.KarmaCost} Karma"
                && !Field<VerticalStackLayout>(page, "_choices").IsVisible && !Field<Button>(page, "_review").IsVisible,
                "The original request was replaced by the next quote.");
            Require(!check.IsEnabled && check.Text == "Checking saved advancement…", "Missing pending feedback.");
            if (mode == "owner-left") owner.CurrentOwnerId = Guid.NewGuid();
            presenter.LookupReply.SetResult(null);
            await showing.WaitAsync(TimeSpan.FromSeconds(10));
            if (mode == "owner-left")
                Require(!summary.IsVisible && string.IsNullOrEmpty(summary.Text) && !check.IsVisible,
                    "Old owner details remained on screen.");
            else
                Require(check.IsVisible && check.IsEnabled && check.Text == "Check whether the group advanced",
                    "An unknown outcome must allow another read.");
            Require(store.TryRead(out var pending, out error) && pending.Phase == Sr5CareerCheckpointPhase.Applying,
                "An uncertain result consumed the pending request.");
        }
        Require(presenter.Lookups == (mode == "concurrent-save" ? 2 : 1)
            && presenter.LastLookup == draft.ToCommand() && presenter.Calls == 0,
            "Each check must look up the original operation once and never advance.");
        Console.WriteLine($"PASS group {mode}");
    }

    private static CharacterCareerSkillGroupAdvanceQuote GroupSuccessor(Sr5CareerSkillGroupDraft draft)
    {
        var input = new CharacterCareerSkillGroupAdvanceInput(draft.Quote.Identity, true, "sr5", true, true,
            "Stealth", 2, draft.Plan.SavedGroupKarmaPoints, 6, draft.Plan.SavedCharacterKarma, false, false, new(5, 5),
            [new(SkillId, 4, true, "Physical Active"), new(SourceSkillId, 4, true, "Physical Active")],
            [], "<skills><group name='Stealth' karma='2' /></skills>", "<settings />");
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(input, out var next), "Invalid successor quote.");
        return next;
    }

    private static CharacterCareerSkillGroupAdvanceResult SavedGroupResult(
        Sr5CareerSkillGroupDraft draft, CharacterCareerSkillGroupAdvanceQuote next)
    {
        var p = draft.Plan;
        var expense = new CharacterCareerSkillGroupExpenseObservation(1, p.ExpenseId, p.ExpenseDateLocal,
            p.ExpenseAmount, p.ExpenseReason, "Karma", false, true, p.KarmaUndoType, p.NuyenUndoType,
            p.UndoObjectId, p.UndoQuantity, p.UndoExtra);
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateReceipt(p.ExpenseId, draft.Quote, p, next, expense,
            out var receipt), "Could not create the saved group receipt.");
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(draft.ToCommand(), out var digest),
            "Could not bind the original command.");
        var result = new CharacterCareerSkillGroupAdvanceResult(CharacterCareerSkillGroupAdvanceServiceSchemas.ResultV1,
            CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed, WorkspaceId, 41, 42, draft.Quote.Identity,
            p.TransactionId, digest, draft.Quote, receipt, [], string.Empty);
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeResultDigest(result, out var proof),
            "Could not verify the saved result.");
        return result with { ResultDigest = proof };
    }

    private static CharacterCareerSkillSpecializationInput SpecializationInput()
        => new(new(SkillId, SourceSkillId, CharacterCareerSkillKind.Active), true, true, false, true, true, false,
            "Sneaking", "Physical Active", "Sneaking", "Stealth", 4, 0, 20, 2, false, false,
            new(7, 3, true), [], [], new("Urban", CharacterCareerSkillSpecializationOptionKind.Custom, null),
            "character-before", "source-state", "rule-state");
    private static readonly Guid SpecId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid SpecExpenseId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly OwnerContextStamp SpecOwner = new(OwnerScope.LocalSingleUser, "test-authority", 4);
    private static CharacterCareerSpecializationCommand SpecializationPreview()
    {
        var input = SpecializationInput();
        Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(input, out var quote), "Invalid specialization quote.");
        string digest = new('a', 64), generation = SkillId.ToString("N");
        return new(new(WorkspaceId, ActionId, input.Identity, quote.Selection, SpecId, SpecExpenseId, SerializedExpenseDate),
            new(SpecOwner.Owner.NormalizedValue, true, WorkspaceId, 41, 41, digest, digest, digest, digest, generation, generation)
            { OwnerAuthorityInstanceId = SpecOwner.AuthorityInstanceId, OwnerTransitionRevision = SpecOwner.TransitionRevision }, quote);
    }
    private static Sr5CareerSpecializationCheckpoint LegacySpecialization()
    {
        var preview = SpecializationPreview(); var q = preview.Quote;
        var editor = new CareerSkillSpecializationEditorState(WorkspaceId, 41,
            [new(q.Identity, q.SkillName, q.SkillCategory, q.SkillGroup, q.TotalBaseRating, q.ExistingSpecializationCount, [])], 0);
        Require(Sr5CareerSpecializationDraft.TryCreate(editor, q, OwnerId, SpecId, SpecExpenseId, SerializedExpenseDate,
            out var draft, out var failure), failure);
        return Sr5CareerSpecializationCheckpoint.FromDraft(draft);
    }
    private sealed class SpecializationHost : ISpecializationNativeHost
    {
        public Sr5CareerRunnerBinding Binding { get; set; } = new(true, "SR5", WorkspaceId, 41, 41, false, null);
        public Guid LocalOwnerId { get; set; } = OwnerId;
        public long RunnerSelectionGeneration { get; set; }
        public OwnerContextStamp? DisplayOwner { get; set; } = SpecOwner;
        public bool Authorized { get; set; } = true;
        public bool TryAcquire(OwnerContextStamp expected, CharacterWorkspaceId workspace, out IDisposable? lease)
        {
            bool valid = Authorized && DisplayOwner == expected && Binding.WorkspaceId == workspace;
            lease = valid ? new EmptyLease() : null; return valid;
        }
        public Task RefreshAsync(CharacterWorkspaceId workspace, OwnerContextStamp owner, long selection, CancellationToken token) => Task.CompletedTask;
    }
    private sealed class EmptyLease : IDisposable { public void Dispose() { } }
    private sealed class SpecializationService : ICharacterCareerSpecializationService
    {
        public int Commits, Lookups;
        public Exception? Failure;
        public Action? OnCommit;
        public CharacterCareerSpecializationCatalog? Catalog;
        public readonly List<CharacterCareerSpecializationRequest> PreviewRequests = [];
        public CharacterCareerSpecializationReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
            => new(CharacterCareerSpecializationOutcome.Available,
                Catalog ?? new(SpecializationPreview().Binding, [SpecializationInput()], 0));
        public CharacterCareerSpecializationPreviewResult Preview(OwnerContextStamp owner, CharacterCareerSpecializationBinding binding, CharacterCareerSpecializationRequest request)
        {
            if (Catalog is null)
                return new(CharacterCareerSpecializationOutcome.Available, SpecializationPreview() with { Request = request });
            PreviewRequests.Add(request);
            var input = Catalog.Skills.Single(skill => skill.Identity == request.SkillIdentity) with { Selection = request.Selection };
            Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(input, out var quote) && quote.CanAdd,
                "Invalid selected specialization quote.");
            return new(CharacterCareerSpecializationOutcome.Available, new(request, binding, quote));
        }
        public CharacterCareerSpecializationCommand Confirm(CharacterCareerSpecializationCommand preview)
        {
            var confirmed = preview with { ExplicitlyConfirmed = true };
            Require(CharacterCareerSpecializationTransaction.IsConfirmedCommand(confirmed), "Invalid confirmed specialization fixture."); return confirmed;
        }
        public CharacterCareerSpecializationResult Commit(OwnerContextStamp owner, CharacterCareerSpecializationCommand command, CancellationToken token)
        { Commits++; try { OnCommit?.Invoke(); } catch (Exception e) { Failure = e; } return new(CharacterCareerSpecializationOutcome.Pending); }
        public CharacterCareerSpecializationResult Lookup(OwnerContextStamp owner, string originalOwner, bool local, CharacterWorkspaceId workspace,
            Guid operationId, string digest, string incarnation, string slot)
        { Lookups++; return new(CharacterCareerSpecializationOutcome.NotFound); }
    }
    private static T Field<T>(object source, string name) => (T)source.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(source)!;
    private const string SpecKey = "sr5.specialization.test-command.v2";
    private static Sr5CareerSpecializationJournal SpecJournal(ISr5CareerCheckpointBackend? legacy = null)
        => new(new SpecializationPreferenceBackend(SpecKey), new SpecializationPreferenceBackend(SpecKey + ".witness"),
            legacy ?? new PreferencesSr5CareerSpecializationCheckpointBackend(), Sr5CareerMutationOwnerStore.CreateDefault());

    private static async Task SpecializationDurabilityAsync(string mode)
    {
        if (mode == "legacy-load") { await LegacyLoadAsync("specialization"); return; }
        if (mode == "categories") { await SpecializationCategoriesAsync(); return; }
        var disk = global::Android.Preferences.PreferenceManager.Store;
        if (mode is "legacy-write" or "legacy-write-false" or "legacy-remove" or "legacy-remove-false")
        {
            var backend = new PreferencesSr5CareerSpecializationCheckpointBackend();
            string payload = JsonSerializer.Serialize(LegacySpecialization());
            if (mode.StartsWith("legacy-remove")) await Task.Run(() => backend.Write(payload));
            if (mode.EndsWith("false")) disk.BeforeCommit = (_, _) => false;
            bool success = true;
            try { await Task.Run(() => { if (mode.StartsWith("legacy-remove")) backend.Remove(); else backend.Write(payload); }); }
            catch (InvalidOperationException) { success = false; }
            Require(success == !mode.EndsWith("false"), "Legacy storage ignored disk failure.");
            Require(disk.ApplyCount == 0, "Legacy storage used MAUI Apply.");
            Require(disk.Disk.ContainsKey("sr5.career.specialization.draft.v1") == (mode == "legacy-write" || mode == "legacy-remove-false"), "Legacy key/bytes changed.");
            if (!success) { try { backend.Read(); throw new Exception("Uncertain cache accepted."); } catch (InvalidOperationException) { } }
            Console.WriteLine($"PASS specialization {mode}"); return;
        }
        var host = new SpecializationHost(); var service = new SpecializationService(); var journal = SpecJournal();
        var coordinator = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, SpecOwner, WorkspaceId);
        var preview = SpecializationPreview();
        if (mode == "blocked")
        {
            Require(coordinator.IsCurrent && journal.TryRead(out var before, out _) && before is null,
                "The saved runner must start with an empty specialization journal.");
            host.RunnerSelectionGeneration++;
            await coordinator.ConfirmAndCommitAsync(preview, () => true);
            Require(!coordinator.IsCurrent && service.Commits == 0 && service.Lookups == 0
                && journal.TryRead(out var after, out _) && after is null,
                "A previous selection could still submit the old specialization quote.");
            coordinator = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, SpecOwner, WorkspaceId);
        }
        var page = new Sr5CareerSpecializationWizardPage(Session(host.Binding), coordinator);
        if (mode == "reopen")
        {
            Require(journal.TryRead(out var saved, out _) && saved?.Phase == SpecializationJournalPhase.Applying, "Specialization Applying lost on restart.");
            var resolved = await coordinator.ResolveAsync();
            Require(!resolved.CanAcknowledge && service.Lookups == 1 && service.Commits == 0, "Recovery did not remain read-only.");
            await coordinator.ConfirmAndCommitAsync(preview, () => true);
            Require(service.Commits == 0, "Recovered purchase was replayed.");
            Console.WriteLine("PASS specialization fresh-process reopen without dispatch"); return;
        }
        await page.ModelAppearance();
        Field<Entry>(page, "_custom").Text = "Urban";
        var previewButton = Field<Button>(page, "_previewButton");
        Require(previewButton.IsEnabled, "Specialization preview was not available.");
        ((IButtonController)previewButton).SendClicked(); await page.LastAction;
        preview = Field<CharacterCareerSpecializationCommand?>(page, "_preview")
            ?? throw new InvalidOperationException("Specialization preview was not returned.");
        var apply = Field<Button>(page, "_confirm");
        Require(apply.IsEnabled, "Specialization confirmation was not available.");
        int uiThread = Environment.CurrentManagedThreadId;
        bool committedOnUi = false;
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        bool block = mode is "blocked" or "depart" or "switch-owner" or "switch-workspace" or "switch-revision" or "stale-lease" or "switch-local-owner";
        bool failure = mode is "owner-false" or "checkpoint-false" or "checkpoint-throw";
        disk.BeforeCommit = (key, remove) =>
        {
            committedOnUi |= Environment.CurrentManagedThreadId == uiThread;
            Require(!committedOnUi, "Specialization disk commit ran on UI.");
            if (mode == "owner-false" && key.StartsWith("sr5.career.mutation-owner.")) return false;
            if (key == SpecKey)
            {
                if (mode == "checkpoint-false") return false;
                if (mode == "checkpoint-throw") throw new IOException("Modeled disk unavailable");
                if (block) { entered.Set(); Require(release.Wait(TimeSpan.FromSeconds(10)), "UI never released specialization commit."); }
            }
            return true;
        };
        service.OnCommit = () =>
        {
            Require(disk.Disk.ContainsKey(SpecKey) && disk.Disk.Keys.Any(k => k.StartsWith("sr5.career.mutation-owner.")), "Specialization escaped durable command/owner fence.");
            Require(journal.TryRead(out var saved, out _) && saved is not null
                && CharacterCareerSpecializationTransaction.Same(saved.Command, preview with { ExplicitlyConfirmed = true }), "Confirmed bytes changed.");
        };
        try
        {
            ((IButtonController)apply).SendClicked(); Task action = page.LastAction;
            Require(!committedOnUi, "Specialization disk commit ran on UI.");
            ((IButtonController)apply).SendClicked();
            if (block)
            {
                await Until(() => entered.IsSet);
                Require(!action.IsCompleted && service.Commits == 0, "Specialization dispatched while commit blocked.");
                var heartbeat = new TaskCompletionSource(); var input = new Entry(); bool changed = false;
                input.TextChanged += (_, _) => changed = true;
                SynchronizationContext.Current!.Post(_ => { input.Text = "responsive"; heartbeat.SetResult(); }, null);
                await heartbeat.Task; Require(changed, "Input blocked behind specialization persistence.");
                if (mode == "depart") page.ModelDeparture();
                if (mode == "switch-owner") host.DisplayOwner = SpecOwner with { TransitionRevision = 5 };
                if (mode == "switch-workspace") host.Binding = Changed(host.Binding, "workspace");
                if (mode == "switch-revision") host.Binding = Changed(host.Binding, "revision");
                if (mode == "stale-lease") host.Authorized = false;
                if (mode == "switch-local-owner") host.LocalOwnerId = Guid.NewGuid();
                release.Set();
            }
            await action.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!committedOnUi, "Specialization disk commit ran on UI after a wait.");
            Require(service.Failure is null, service.Failure?.ToString() ?? "");
            bool stale = mode.StartsWith("switch-") || mode == "stale-lease";
            Require(service.Commits == (failure || stale ? 0 : 1), "Wrong specialization commit count.");
            if (mode == "depart") Require(Field<SpecializationNativeOutcome?>(page, "_outcome") is null, "Departed page displayed result.");
            else if (!stale)
            {
                var shown = Field<SpecializationNativeOutcome?>(page, "_outcome");
                Require(shown is not null && Field<Label>(page, "_status").Text == Sr5CareerFlowStrings.Text(
                    "The result could not be verified. Do not buy this specialization again. Reopen this runner with the same account and check the result."),
                    "Current page did not keep its completed error/result.");
                Require(!Field<bool>(page, "_busy"), "Current page remained busy after completion.");
            }
            Require(disk.ApplyCount == 0, "Specialization used MAUI Apply.");
            if (failure)
            {
                Require(!journal.TryRead(out _, out _), "Uncertain specialization cache accepted.");
                Require(!Sr5CareerMutationOwnerStore.CreateDefault().TryRunWhenUnowned(() => (true, ""), out _), "Uncertain storage opened another lane.");
            }
            await coordinator.ConfirmAndCommitAsync(preview, () => true);
            Require(service.Commits == (failure || stale ? 0 : 1), "Second confirmation replayed purchase.");
            if (!failure && !stale && mode != "depart")
            {
                Require(journal.TryRead(out var saved, out _) && saved is not null, "Missing specialization command.");
                await SpecializationResultDisplayAsync(page, saved!);
                Require(service.Commits == 1, "Displaying a result replayed the specialization purchase.");
                Require(journal.TryRead(out var kept, out _) && kept is not null && kept.Phase == saved!.Phase
                    && kept.Version == saved.Version && CharacterCareerSpecializationTransaction.Same(kept.Command, saved.Command),
                    "Displaying or failing to finish a result changed the durable purchase.");
            }
            Console.WriteLine($"PASS specialization {mode}: actual page confirmation, disk fence, dispatch and replay guards");
        }
        finally { release.Set(); }
    }

    private static async Task SpecializationCategoriesAsync()
    {
        var academic = SpecializationInput() with
        {
            Identity = new(Guid.Parse("77777777-7777-7777-7777-777777777777"), null, CharacterCareerSkillKind.Knowledge),
            SkillName = "History", SkillCategory = "Academic", DictionaryKey = "History",
            SkillGroup = string.Empty, EnabledSkillGroupMemberCount = 0
        };
        var interests = academic with
        {
            Identity = new(Guid.Parse("88888888-8888-8888-8888-888888888888"), null, CharacterCareerSkillKind.Knowledge),
            SkillCategory = "Interests"
        };
        var duplicate = interests with
        {
            Identity = new(Guid.Parse("99999999-9999-9999-9999-999999999999"), null, CharacterCareerSkillKind.Knowledge)
        };
        CharacterCareerSkillSpecializationInput[] skills = [academic, interests, duplicate];
        foreach (var skill in skills)
            Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(skill, out var quote) && quote.CanAdd,
                "Invalid Knowledge specialization catalog row.");

        var host = new SpecializationHost();
        var service = new SpecializationService { Catalog = new(SpecializationPreview().Binding, skills, 0) };
        var journal = SpecJournal();
        var coordinator = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, SpecOwner, WorkspaceId);
        var page = new Sr5CareerSpecializationWizardPage(Session(host.Binding), coordinator);
        await page.ModelAppearance();
        var picker = Field<Picker>(page, "_skills");
        var labels = picker.ItemsSource?.Cast<string>().ToArray() ?? [];
        Require(labels.Length == skills.Length && labels.Distinct(StringComparer.Ordinal).Count() == skills.Length,
            "Same-name Knowledge skills were conflated in the specialization picker.");
        for (int i = 0; i < skills.Length; i++)
            Require(labels[i].Contains(skills[i].SkillName, StringComparison.Ordinal)
                && labels[i].Contains(skills[i].SkillCategory, StringComparison.Ordinal)
                && !labels[i].Contains(i == 0 ? interests.SkillCategory : academic.SkillCategory, StringComparison.Ordinal),
                "The specialization picker did not distinguish each Knowledge category.");

        void RequireNoIdentities(string text)
        {
            foreach (var skill in skills)
                Require(!text.Contains(skill.Identity.SkillId.ToString("D"), StringComparison.OrdinalIgnoreCase)
                    && !text.Contains(skill.Identity.SkillId.ToString("N"), StringComparison.OrdinalIgnoreCase),
                    "A hidden skill GUID was exposed as a specialization label.");
        }
        foreach (string label in labels) RequireNoIdentities(label);

        async Task<string> PreviewSkillAsync(int index)
        {
            picker.SelectedIndex = index;
            Field<Entry>(page, "_custom").Text = "Urban";
            var button = Field<Button>(page, "_previewButton");
            Require(button.IsEnabled, "The selected Knowledge skill did not allow a custom specialization preview.");
            int before = service.PreviewRequests.Count;
            ((IButtonController)button).SendClicked();
            await page.LastAction.WaitAsync(TimeSpan.FromSeconds(10));
            Require(service.PreviewRequests.Count == before + 1, "The page did not request exactly one preview.");
            var request = service.PreviewRequests[^1];
            Require(request.SkillIdentity == skills[index].Identity
                && request.Selection == new CharacterCareerSkillSpecializationSelection("Urban", CharacterCareerSkillSpecializationOptionKind.Custom, null),
                "The custom specialization request targeted a different typed skill identity or selection.");
            var preview = Field<CharacterCareerSpecializationCommand?>(page, "_preview");
            Require(preview is not null && preview.Request == request && preview.Quote.Identity == skills[index].Identity,
                "The page did not retain the selected Knowledge skill preview.");
            string review = Field<Label>(page, "_review").Text ?? string.Empty;
            Require(review.Contains(skills[index].SkillCategory, StringComparison.Ordinal)
                && !review.Contains(academic.SkillCategory, StringComparison.Ordinal),
                "The specialization preview lost the selected category or showed another category.");
            RequireNoIdentities(review);
            Require(service.Commits == 0 && service.Lookups == 0,
                "Selecting or previewing a specialization dispatched a purchase or recovery lookup.");
            return review.Split('\n')[0];
        }

        string secondReview = await PreviewSkillAsync(1);
        string duplicateReview = await PreviewSkillAsync(2);
        Require(secondReview != duplicateReview, "Same-category duplicate skills shared a specialization preview label.");
        Require(await PreviewSkillAsync(1) == secondReview, "Returning to the second skill changed its specialization preview label.");
        Require(journal.TryRead(out var saved, out _) && saved is null,
            "Previewing Knowledge specializations created a durable purchase.");
        Console.WriteLine("PASS specialization categories: actual page labels, typed custom previews and same-category duplicates without commit");
    }

    private static async Task SpecializationResultDisplayAsync(Sr5CareerSpecializationWizardPage page,
        SpecializationJournalEntry saved)
    {
        var show = typeof(Sr5CareerSpecializationWizardPage).GetMethod("ShowOutcome", BindingFlags.NonPublic | BindingFlags.Instance)!;
        SpecializationNativeOutcome[] outcomes =
        [
            new(saved, new(CharacterCareerSpecializationOutcome.Pending), false, "Internal pending operation"),
            new(saved, new(CharacterCareerSpecializationOutcome.NotFound), false, "Internal lookup failure"),
            new(saved, null, false, "Internal storage failure"),
            // A terminal label alone is insufficient: both results lack original-operation proof.
            new(saved, new(CharacterCareerSpecializationOutcome.Applied), true, "Unverified saved result"),
            new(saved, new(CharacterCareerSpecializationOutcome.NeverApplied), true, "Unverified cancellation")
        ];
        foreach (var outcome in outcomes)
        {
            show.Invoke(page, [outcome]);
            string expected = outcome.Authority?.Outcome == CharacterCareerSpecializationOutcome.Pending
                ? "The result is still pending. Do not buy this specialization again. Check the result later."
                : "The result could not be verified. Do not buy this specialization again. Reopen this runner with the same account and check the result.";
            Require(Field<Label>(page, "_status").Text == Sr5CareerFlowStrings.Text(expected), "Unverified result lost its player-facing warning.");
            Require(Field<Label>(page, "_review").Text == string.Empty, "Unverified result showed a saved cost or cancellation.");
            Require(!Field<Button>(page, "_acknowledge").IsVisible && !Field<VerticalStackLayout>(page, "_receiptStep").IsVisible,
                "Unverified result offered completion.");
            Require(Field<Button>(page, "_resolve").IsVisible && Field<Button>(page, "_resolve").IsEnabled, "Result checking was unavailable.");
            Require(!Field<Button>(page, "_previewButton").IsEnabled && !Field<Button>(page, "_confirm").IsVisible,
                "Unverified result invited another purchase.");
            Require(!Sr5CareerSpecializationWizardPage.HasVerifiedResult(outcome)
                && Sr5CareerSpecializationWizardPage.VerifiedReceipt(outcome) is null, "Unverified authority was accepted.");
        }

        var command = saved.Command;
        var applied = CharacterCareerSpecializationTransaction.Seal(command, CharacterCareerSpecializationOutcome.Applied,
            command.Binding.ContentRevision + 1, "saved-runner");
        var rejected = CharacterCareerSpecializationTransaction.Seal(command, CharacterCareerSpecializationOutcome.Rejected,
            command.Binding.ContentRevision, rejection: "Specialization unavailable");
        var pending = CharacterCareerSpecializationTransaction.Seal(command, CharacterCareerSpecializationOutcome.Pending,
            command.Binding.ContentRevision);
        var canceled = CharacterCareerSpecializationTransaction.Original(pending) with { Outcome = CharacterCareerSpecializationOutcome.NeverApplied };
        (CharacterCareerSpecializationResult Result, string Status, bool Applied)[] verified =
        [
            (new(CharacterCareerSpecializationOutcome.Applied, applied, applied.CommittedRevision,
                Original: CharacterCareerSpecializationTransaction.Original(applied)), "Specialization saved", true),
            (new(CharacterCareerSpecializationOutcome.Recorded, applied, applied.CommittedRevision + 1,
                Original: CharacterCareerSpecializationTransaction.Original(applied)), "Specialization saved", true),
            (new(CharacterCareerSpecializationOutcome.Rejected, rejected, rejected.RecordedRevision,
                Original: CharacterCareerSpecializationTransaction.Original(rejected)), "Specialization purchase rejected.", false),
            (new(CharacterCareerSpecializationOutcome.NeverApplied, Original: canceled), "Specialization purchase canceled.", false)
        ];
        foreach (var (result, status, isApplied) in verified)
        {
            var resolved = saved with { Version = 3, Phase = SpecializationJournalPhase.Resolved,
                Resolution = isApplied ? CharacterCareerSpecializationOutcome.Applied : result.Outcome };
            var outcome = new SpecializationNativeOutcome(resolved, result, true, "Internal acknowledgement instructions");
            show.Invoke(page, [outcome]);
            Require(Sr5CareerSpecializationWizardPage.HasVerifiedResult(outcome), "Verified result was hidden.");
            Require(Sr5CareerSpecializationWizardPage.VerifiedReceipt(outcome) == result.Receipt, "Verified receipt changed.");
            Require(Field<Label>(page, "_status").Text == Sr5CareerFlowStrings.Text(status), "Verified outcomes were not distinguished.");
            var quote = command.Quote;
            string expected = isApplied
                ? Sr5CareerFlowStrings.Format("{0}: {1}\nKarma spent: {2} (charged once)", quote.SkillName, quote.Selection.Name,
                    quote.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : Sr5CareerFlowStrings.Format("{0}: {1}\nNo specialization added. No Karma spent.", quote.SkillName, quote.Selection.Name);
            Require(Field<Label>(page, "_review").Text == expected, "Result lost the exact specialization or Karma cost.");
            Require(!Field<VerticalStackLayout>(page, "_choiceStep").IsVisible && !Field<Button>(page, "_previewButton").IsVisible
                && !Field<Button>(page, "_resolve").IsVisible && !Field<Button>(page, "_confirm").IsVisible
                && !Field<Button>(page, "_exclude").IsVisible,
                "Verified result showed purchase or recovery choices.");
            var done = Field<Button>(page, "_acknowledge");
            Require(done.IsVisible && done.IsEnabled && done.Text == Sr5CareerFlowStrings.Text("Done")
                && Field<VerticalStackLayout>(page, "_receiptStep").IsVisible, "Verified result could not be finished.");
        }
        // Done rechecks the durable operation; the modeled lookup still returns NotFound.
        ((IButtonController)Field<Button>(page, "_acknowledge")).SendClicked(); await page.LastAction;
        Require(Field<Label>(page, "_status").Text == Sr5CareerFlowStrings.Text(
            "Could not close this result. Reopen this runner and check the result."), "Failed completion was hidden.");
        Require(!Field<bool>(page, "_busy") && !Field<ActivityIndicator>(page, "_loading").IsRunning,
            "Failed completion left the result busy.");
    }

    private sealed class ReadProbe(ISr5CareerCheckpointBackend inner, Action read) : ISr5CareerCheckpointBackend
    {
        public string Read() { read(); return inner.Read(); }
        public void Write(string payload) => inner.Write(payload);
        public void Remove() => inner.Remove();
    }
    private static async Task LegacyLoadAsync(string feature)
    {
        var disk = global::Android.Preferences.PreferenceManager.Store;
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        int uiThread = Environment.CurrentManagedThreadId;
        void BlockRead()
        {
            Require(Environment.CurrentManagedThreadId != uiThread, "First legacy disk load ran on UI.");
            entered.Set(); Require(release.Wait(TimeSpan.FromSeconds(10)), "Legacy read blocked UI.");
        }
        NativePageBase page;
        string key, payload;
        if (feature == "group")
        {
            var draft = GroupDraft(); var editor = new CareerSkillGroupAdvanceEditorState(WorkspaceId, 41, [draft.Quote], 0);
            var presenter = new GroupPresenter { Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
            var session = Session(presenter.Binding);
            var authority = new Sr5CareerSkillGroupLiveCheckpointAuthority(new MutableOwnerAuthority(OwnerId), editor, () => presenter.Binding,
                CaptureAccountCurrent(session), CaptureJournalOwner(session, WorkspaceId));
            var store = new Sr5CareerSkillGroupCheckpointStore(new ReadProbe(new PreferencesSr5CareerSkillGroupCheckpointBackend(), BlockRead), authority, Sr5CareerMutationOwnerStore.CreateDefault());
            key = "sr5.career.skill-group.draft.v1"; payload = JsonSerializer.Serialize(Sr5CareerSkillGroupCheckpoint.FromDraft(draft));
            disk.Memory[key] = payload; disk.PersistSetup();
            page = new Sr5CareerSkillGroupWizardPage(session, editor,
                new Sr5CareerSkillGroupCoordinator(presenter, authority), store, authority);
            Require(!Field<Button>(page, "_review").IsEnabled, "New review enabled before legacy read.");
        }
        else
        {
            key = "sr5.career.specialization.draft.v1"; payload = JsonSerializer.Serialize(LegacySpecialization());
            disk.Memory[key] = payload; disk.PersistSetup();
            var host = new SpecializationHost();
            var journal = SpecJournal(new ReadProbe(new PreferencesSr5CareerSpecializationCheckpointBackend(), BlockRead));
            var coordinator = new Sr5CareerSpecializationDurableCoordinator(new SpecializationService(), host, journal, SpecOwner, WorkspaceId);
            page = new Sr5CareerSpecializationWizardPage(Session(host.Binding), coordinator);
        }
        try
        {
            Task load = page.ModelAppearance(); await Until(() => entered.IsSet);
            Require(!load.IsCompleted, "Legacy read did not block.");
            var beat = new TaskCompletionSource(); SynchronizationContext.Current!.Post(_ => beat.SetResult(), null); await beat.Task;
            release.Set(); await load.WaitAsync(TimeSpan.FromSeconds(10));
            Require(disk.Disk[key] == payload && disk.CommitCount == 0 && disk.ApplyCount == 0, "First load rewrote legacy evidence.");
            if (feature == "group") Require(Field<Button>(page, "_resume").IsVisible, "Legacy group review not rendered.");
            else Require(Field<Button>(page, "_abandon").IsVisible, "Legacy specialization review not rendered.");
            Console.WriteLine($"PASS {feature} first-load legacy data: background read, unchanged bytes, current UI");
        }
        finally { release.Set(); }
    }
}
