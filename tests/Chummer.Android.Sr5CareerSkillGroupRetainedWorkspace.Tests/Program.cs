using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--apply", var applyRoot]) await ApplyAndLoseReply(applyRoot);
            else if (args is ["--apply-later-karma", var rewardRoot]) await ApplyAndLoseReply(rewardRoot, awardLaterKarma: true);
            else if (args is ["--recover", var recoveryRoot]) await Recover(recoveryRoot);
            else if (args is ["--training", var trainingRoot]) await ReopenTraining(trainingRoot);
            else if (args.Length == 0)
            {
                foreach (string applyMode in new[] { "--apply", "--apply-later-karma" })
                {
                    string root = Path.Combine(Path.GetTempPath(), "android-skill-group-retained-" + Guid.NewGuid().ToString("N"));
                    if (OperatingSystem.IsWindows()) Directory.CreateDirectory(root);
                    else Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    try
                    {
                        await Child(applyMode, root);
                        await Child("--recover", root);
                        await Child("--training", root);
                        Console.WriteLine(applyMode == "--apply"
                            ? "PASS: lost SR5 group reply recovered after restart, acknowledged in Career and linked on a second restart from Downtime. One advance, one debit."
                            : "PASS: lost SR5 group reply recovered after an unrelated +5 Karma reward and restarts in Career and Downtime. Original 10 Karma charge once, 35 live Karma, R+2.");
                    }
                    finally { Directory.Delete(root, recursive: true); }
                }
            }
            else throw new ArgumentException("Run without arguments; child modes are private fixture transport.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static async Task Child(string mode, string root)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Missing process path.");
        var start = new ProcessStartInfo(executable)
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add(mode);
        start.ArgumentList.Add(root);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Child process did not start.");
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        // Full retained-source admission is deliberately kept intact. No build occurs here.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            throw;
        }
        Verify.Equal(0, child.ExitCode, mode + "\n" + await stdout + "\n" + await stderr);
    }

    private static async Task ApplyAndLoseReply(string root, bool awardLaterKarma = false)
    {
        Verify.True(Path.IsPathFullyQualified(root) && Directory.Exists(root)
            && !Directory.EnumerateFileSystemEntries(root).Any(), "Apply requires a new empty private fixture directory.");
        var runner = new RetainedRunner(root);
        var before = runner.Read();
        Verify.True(!Directory.Exists(runner.Sources), "Original source files must be gone before advancement.");
        var identity = new CharacterCareerSkillGroupIdentity(Guid.Parse(XElement.Parse(before.Document.Content)
            .Element("newskills")!.Element("groups")!.Elements("group")
            .Single(group => group.Element("name")!.Value == "Athletics").Element("id")!.Value));
        var presenter = new CorePresenter(runner, identity);
        presenter.CheckGroupPreview(before);
        var editor = (await presenter.LoadSkillGroupsAsync(default))!;
        var quote = editor.SkillGroups.Single();
        Verify.True(quote.CanAdvance, "Real retained-source quote is blocked: " + quote.Blocker);
        Verify.Equal(1, quote.GroupRating);
        Verify.Equal(40, quote.AvailableKarma);
        Verify.Equal(10, quote.KarmaCost);
        var owner = new Sr5CareerSkillGroupOwnerAuthority(runner.Owners, new PreferencesSr5CareerCheckpointOwnerAuthority());
        Verify.True(Sr5CareerSkillGroupDraft.TryCreate(editor, quote, owner.CurrentOwnerId, Guid.NewGuid(),
            new DateOnly(2081, 6, 3).ToDateTime(TimeOnly.MinValue), out var draft, out var blocker), blocker);
        // The plan must hold the original reviewed action before any checkpoint or debit exists.
        var calendar = CareerCalendarEditorProjector.Project(before.Document.Content, runner.Id, before.ContentRevision);
        var binding = Sr5DowntimeCalendarPhoneProjection.CreateBinding(
            new(runner.Id.Value, before.ContentRevision, before.SavedRevision,
                Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(before.Document))),
                Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before.Document.Content)))),
            calendar);
        _ = new Sr5DowntimeCalendarDesktopSession().Bind(binding, calendar);
        var plans = Sr5DowntimeTrainingStore.CreateDefault(root);
        var account = runner.Owners.Current.NormalizedValue;
        var schedule = plans.Review(account, binding, Sr5TrainingSubject.SkillGroup, "Athletics 2",
            new DateOnly(2081, 5, 1), new DateOnly(2081, 6, 3), "GM-approved schedule");
        var plan = plans.Confirm(schedule, account, binding);
        var frozen = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        var linked = plans.LinkSkillGroup(plan, account, binding.WorkspaceId,
            new(binding, frozen, new DateOnly(2081, 6, 3), "GM approved completion"));
        Verify.True(linked.IsExact() && linked.SkillGroupAdvancement is { Receipt: null });
        var checkpoints = Checkpoints(root, presenter, editor, owner);
        Verify.True(checkpoints.TryCreate(frozen, out var reviewed, out blocker), blocker);
        Verify.True(checkpoints.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out var applying, out blocker), blocker);
        presenter.DropAppliedReply = true;
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        var unknown = await coordinator.ApplyAsync(draft, applying, checkpoints);
        Verify.Equal(Sr5CareerSkillGroupApplyStatus.OutcomeUnknown, unknown.Status, unknown.Message);
        Verify.True(unknown.Receipt is null, "The Android caller must not receive the lost receipt.");
        Verify.Equal(1, presenter.AdvanceCalls);
        Verify.Equal(0, presenter.LookupCalls);
        Verify.NotNull(presenter.LastResult, "The real commit must complete before fault injection.");
        Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Applied, presenter.LastResult!.Outcome);
        Verify.True(checkpoints.TryRead(out var pending, out blocker), blocker);
        Verify.Equal(Sr5CareerCheckpointPhase.Applying, pending.Phase);
        Verify.True(pending.Receipt is null && pending.Version == applying.Version, "Lost reply must leave Applying unchanged.");
        AssertSavedOnce(runner.Read(), before.Document.Content, draft, presenter.LastResult.Receipt!);
        CharacterAfterRunRewardReceipt? reward = null;
        if (awardLaterKarma)
        {
            var journal = new CheckpointFile(Path.Combine(root, "checkpoint.json"));
            var mutation = new CheckpointFile(Path.Combine(root, "mutation-owner.json"));
            string pendingBytes = journal.Read(), mutationBytes = mutation.Read();
            // A separate production transaction advances the saved runner, while Android still has no purchase reply.
            reward = runner.CommitUnrelatedKarmaReward();
            Verify.True(reward.OperationId != draft.Plan.TransactionId && reward.RewardId != draft.Plan.TransactionId);
            Verify.Equal(pendingBytes, journal.Read(), "The unrelated reward must not resolve the lost Career reply.");
            Verify.Equal(mutationBytes, mutation.Read(), "The unrelated reward must not clear the Android mutation owner.");
            Verify.Equal(1, presenter.AdvanceCalls);
            Verify.Equal(0, presenter.LookupCalls);
            AssertSavedOnce(runner.Read(), before.Document.Content, draft, presenter.LastResult.Receipt!, reward);
        }
        // Oracle only: recovery must use Core Lookup and the real Applying journal, never this receipt as authority.
        var oracle = new Oracle(Environment.ProcessId, runner.Id, runner.Owners.Capture(), before.Document.Content,
            presenter.LastResult, WorkspaceBytes(runner.State), reward);
        new CheckpointFile(Path.Combine(root, "oracle.json")).Write(JsonSerializer.Serialize(oracle));
        Verify.True(new CheckpointFile(Path.Combine(root, "mutation-owner.json")).Read().Length > 0,
            "Applying must retain the durable mutation owner across process exit.");
    }

    private static async Task Recover(string root)
    {
        var oracle = JsonSerializer.Deserialize<Oracle>(File.ReadAllText(Path.Combine(root, "oracle.json")))!;
        Verify.True(oracle.ProcessId != Environment.ProcessId, "A second object in the same process does not prove restart recovery.");
        var journal = new CheckpointFile(Path.Combine(root, "checkpoint.json"));
        var pending = JsonSerializer.Deserialize<Sr5CareerSkillGroupCheckpoint>(journal.Read())!;
        Verify.Equal(Sr5CareerCheckpointPhase.Applying, pending.Phase);
        Verify.True(pending.Receipt is null, "Cold entry must not start from a local Applied receipt.");
        var runner = new RetainedRunner(root, pending.Draft.WorkspaceId);
        Verify.True(runner.Owners.Capture() != oracle.WriterOwner, "Cold process must issue a new owner authority stamp.");
        Verify.Equal(oracle.WriterOwner.Owner, runner.Owners.Current);
        Verify.True(!Directory.Exists(runner.Sources), "Recovery must have no original sources.");
        Verify.True(!runner.Store.Get(runner.Owners.Current, runner.Id).Success,
            "Ordinary reads must not bypass current retained-source admission.");
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
        var presenter = new CorePresenter(runner, pending.Draft.Quote.Identity);
        // The live authority checks the saved current binding; the old editor is only the reviewed draft context.
        var oldEditor = new CareerSkillGroupAdvanceEditorState(runner.Id, pending.Draft.ExpectedContentRevision, [pending.Draft.Quote], 0);
        var owner = new Sr5CareerSkillGroupOwnerAuthority(runner.Owners, new PreferencesSr5CareerCheckpointOwnerAuthority());
        Verify.Equal(pending.Draft.OwnerId, owner.CurrentOwnerId);
        var checkpoints = Checkpoints(root, presenter, oldEditor, owner);
        Verify.True(checkpoints.TryRead(out pending, out var blocker), blocker);
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        var recovered = await coordinator.ResolveAsync(pending, checkpoints);
        Verify.Equal(Sr5CareerSkillGroupRecoveryStatus.AppliedVerified, recovered.Status, recovered.Message);
        Verify.Equal(0, presenter.AdvanceCalls, "Recovery must never redispatch advancement.");
        Verify.Equal(1, presenter.LookupCalls);
        Verify.Equal(pending.Draft.ToCommand(), presenter.LastLookupCommand);
        Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed, presenter.LastResult!.Outcome);
        Verify.Equal(oracle.Applied.CommandDigest, presenter.LastResult.CommandDigest);
        AssertLookupRevision(presenter.LastResult, pending.Draft, oracle);
        Verify.Equal(oracle.Applied.Receipt, recovered.Receipt, "Lookup must recover the exact committed Core receipt.");
        AssertSavedOnce(runner.Read(), oracle.BeforeXml, pending.Draft, recovered.Receipt!, oracle.Reward);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
        Verify.True(checkpoints.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(pending),
            recovered, out var applied, out blocker), blocker);
        Verify.True(checkpoints.TryRead(out var persisted, out blocker), blocker);
        Verify.Equal(Sr5CareerCheckpointPhase.Applied, persisted.Phase);
        Verify.Equal(pending.Version + 1, applied.Version);
        Verify.Equal(oracle.Applied.Receipt, persisted.Receipt);
        Verify.Equal(string.Empty, new CheckpointFile(Path.Combine(root, "mutation-owner.json")).Read());

        // Another read of Applied still resolves authoritatively and cannot purchase a second level.
        var repeated = await coordinator.ResolveAsync(persisted, checkpoints);
        Verify.Equal(Sr5CareerSkillGroupRecoveryStatus.AppliedVerified, repeated.Status, repeated.Message);
        Verify.Equal(oracle.Applied.Receipt, repeated.Receipt);
        Verify.Equal(0, presenter.AdvanceCalls);
        Verify.Equal(2, presenter.LookupCalls);
        AssertLookupRevision(presenter.LastResult!, pending.Draft, oracle);
        var reopenedQuote = (await presenter.LoadSkillGroupsAsync(default))!.SkillGroups.Single();
        Verify.Equal(2, reopenedQuote.GroupRating);
        Verify.Equal(1, reopenedQuote.KarmaPoints);
        Verify.Equal(oracle.Reward is null ? 30 : 35, reopenedQuote.AvailableKarma);
        AssertSavedOnce(runner.Read(), oracle.BeforeXml, pending.Draft, repeated.Receipt!, oracle.Reward);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);

        // Acknowledging a standalone Career receipt removes the ordinary checkpoint.
        // Leave the training plan untouched, then terminate before opening Downtime.
        Verify.True(checkpoints.TryDeleteApplied(Sr5CareerSkillGroupCheckpointCas.From(persisted),
            persisted.Receipt!, out blocker), blocker);
        Verify.Equal(string.Empty, journal.Read());
        new CheckpointFile(Path.Combine(root, "ack-process")).Write(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
    }

    private static async Task ReopenTraining(string root)
    {
        var oracle = JsonSerializer.Deserialize<Oracle>(File.ReadAllText(Path.Combine(root, "oracle.json")))!;
        Verify.True(Environment.ProcessId != oracle.ProcessId
            && Environment.ProcessId.ToString(CultureInfo.InvariantCulture) != File.ReadAllText(Path.Combine(root, "ack-process")));
        var checkpoint = new CheckpointFile(Path.Combine(root, "checkpoint.json"));
        var mutation = new CheckpointFile(Path.Combine(root, "mutation-owner.json"));
        Verify.Equal(string.Empty, checkpoint.Read());
        Verify.Equal(string.Empty, mutation.Read());

        // Reopen by the selected workspace. Only the durable plan supplies the reviewed command.
        var runner = new RetainedRunner(root, oracle.Workspace);
        Verify.True(runner.Owners.Capture() != oracle.WriterOwner);
        Verify.Equal(oracle.WriterOwner.Owner, runner.Owners.Current);
        var plans = Sr5DowntimeTrainingStore.CreateDefault(root);
        var account = runner.Owners.Current.NormalizedValue;
        Verify.Equal(0, plans.Read("unrelated-owner", runner.Id.Value).Count);
        Verify.Equal(0, plans.Read(account, "unrelated-runner").Count);
        var plan = plans.Read(account, runner.Id.Value).Single();
        Verify.True(plan.IsExact() && plan.SkillGroupAdvancement is { Receipt: null });
        var link = plan.SkillGroupAdvancement!;
        Verify.Equal(Sr5CareerCheckpointPhase.Reviewed, link.Checkpoint.Phase);
        var draft = link.Checkpoint.Draft;
        var presenter = new CorePresenter(runner, draft.Quote.Identity);
        var owner = new Sr5CareerSkillGroupOwnerAuthority(runner.Owners, new PreferencesSr5CareerCheckpointOwnerAuthority());
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
        var receipt = await coordinator.LookupTrainingReceiptAsync(link.Checkpoint);
        Verify.NotNull(receipt, "The original training review must recover its exact saved receipt.");
        Verify.Equal(oracle.Applied.Receipt, receipt);
        Verify.Equal(draft.ToCommand(), presenter.LastLookupCommand);
        Verify.Equal(0, presenter.AdvanceCalls);
        Verify.Equal(1, presenter.LookupCalls);
        AssertLookupRevision(presenter.LastResult!, draft, oracle);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
        var accepted = plans.LinkSkillGroup(plan, account, runner.Id.Value, link with { Receipt = receipt });
        var reopened = Sr5DowntimeTrainingStore.CreateDefault(root).Read(account, runner.Id.Value).Single();
        Verify.True(reopened.IsExact() && accepted.Digest == reopened.Digest);
        Verify.Equal(plan.OperationId, reopened.OperationId);
        Verify.Equal(oracle.Applied.Receipt, reopened.SkillGroupAdvancement!.Receipt);
        Verify.Equal(link.GmDecision, reopened.SkillGroupAdvancement.GmDecision);
        Verify.Equal(link.CompletedOn, reopened.SkillGroupAdvancement.CompletedOn);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
        var repeated = await coordinator.LookupTrainingReceiptAsync(reopened.SkillGroupAdvancement.Checkpoint);
        Verify.Equal(receipt, repeated, "Repeated Downtime lookup must preserve the original purchase receipt.");
        Verify.Equal(draft.ToCommand(), presenter.LastLookupCommand);
        Verify.Equal(0, presenter.AdvanceCalls);
        Verify.Equal(2, presenter.LookupCalls);
        AssertLookupRevision(presenter.LastResult!, draft, oracle);
        Verify.Equal(string.Empty, checkpoint.Read());
        Verify.Equal(string.Empty, mutation.Read());
        AssertSavedOnce(runner.Read(), oracle.BeforeXml, draft, receipt!, oracle.Reward);
        AssertWorkspaceBytes(oracle.WorkspaceBytes, runner.State);
    }

    private static void AssertLookupRevision(CharacterCareerSkillGroupAdvanceResult result,
        Sr5CareerSkillGroupDraft draft, Oracle oracle)
    {
        Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed, result.Outcome);
        Verify.Equal(draft.WorkspaceId, result.WorkspaceId);
        Verify.Equal(draft.Quote.Identity, result.Identity);
        Verify.Equal(draft.Plan.TransactionId, result.TransactionId);
        Verify.Equal(draft.ExpectedContentRevision, result.ExpectedWorkspaceRevision);
        Verify.Equal(draft.ExpectedContentRevision + (oracle.Reward is null ? 1 : 2), result.CurrentWorkspaceRevision);
        Verify.Equal(oracle.Applied.CommandDigest, result.CommandDigest);
        Verify.Equal(oracle.Applied.Receipt, result.Receipt);
    }

    private static Sr5CareerSkillGroupCheckpointStore Checkpoints(string root, CorePresenter presenter,
        CareerSkillGroupAdvanceEditorState editor, ISr5CareerCheckpointOwnerAuthority owner)
        => new(new CheckpointFile(Path.Combine(root, "checkpoint.json")),
            new Sr5CareerSkillGroupLiveCheckpointAuthority(owner, editor, () => presenter.Binding),
            new Sr5CareerMutationOwnerStore(new CheckpointFile(Path.Combine(root, "mutation-owner.json"))));

    private static void AssertSavedOnce(WorkspaceStoredDocument saved, string beforeXml,
        Sr5CareerSkillGroupDraft draft, CharacterCareerSkillGroupAdvanceReceipt receipt,
        CharacterAfterRunRewardReceipt? reward = null)
    {
        Verify.True(CharacterCareerSkillGroupAdvanceRules.IsCoherent(receipt), "Receipt must be Core-coherent.");
        Verify.Equal(draft.ExpectedContentRevision + (reward is null ? 1 : 2), saved.ContentRevision);
        Verify.Equal(saved.ContentRevision, saved.SavedRevision);
        var before = XElement.Parse(beforeXml);
        var after = XElement.Parse(saved.Document.Content);
        XElement Group(XElement root) => root.Element("newskills")!.Element("groups")!.Elements("group")
            .Single(group => Guid.Parse(group.Element("id")!.Value) == draft.Quote.Identity.InternalId);
        Verify.Equal(reward is null ? "30" : "35", after.Element("karma")!.Value);
        Verify.Equal("1", Group(after).Element("karma")!.Value);
        Verify.Equal(1, receipt.GroupRatingBefore);
        Verify.Equal(2, receipt.GroupRatingAfter);
        Verify.Equal(draft.Quote.KarmaPoints + 1, receipt.GroupKarmaAfter);
        Verify.Equal(40, receipt.CharacterKarmaBefore);
        Verify.Equal(30, receipt.CharacterKarmaAfter, "The original receipt must not absorb the later reward.");
        Verify.Equal(draft.Quote.AvailableKarma - draft.Quote.KarmaCost, receipt.CharacterKarmaAfter);
        var expenses = after.Element("expenses")!.Elements("expense").ToArray();
        Verify.Equal(before.Element("expenses")!.Elements("expense").Count() + (reward is null ? 1 : 2), expenses.Length);
        var expense = expenses.Single(row => Guid.Parse(row.Element("guid")!.Value) == draft.Plan.ExpenseId);
        Verify.Equal(draft.Plan.ExpenseAmount.ToString(CultureInfo.InvariantCulture), expense.Element("amount")!.Value);
        Verify.Equal(-10, receipt.ExpenseAmount);
        Verify.Equal(draft.Plan.ExpenseId, receipt.ExpenseId);
        Verify.Equal(draft.Plan.TransactionId, receipt.TransactionId);
        var ledger = after.Element("androidcareerskillgroupadvanceledger")!;
        Verify.Equal(1, ledger.Elements("entry").Count());
        Verify.True(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(draft.ToCommand(), out var digest), "Command digest unavailable.");
        var entry = ledger.Element("entry")!;
        Verify.Equal(digest, entry.Element("commanddigest")!.Value);
        Verify.Equal(draft.Binding.BindingDigest, entry.Element("bindingdigest")!.Value);
        Verify.Equal(receipt, JsonSerializer.Deserialize<CharacterCareerSkillGroupAdvanceReceipt>(entry.Element("receiptjson")!.Value));
        if (reward is not null)
        {
            Verify.Equal(draft.ExpectedContentRevision + 1, reward.ExpectedWorkspaceRevision);
            Verify.Equal(saved.ContentRevision, reward.CommittedWorkspaceRevision);
            Verify.Equal(30, reward.KarmaBefore);
            Verify.Equal(35, reward.KarmaAfter);
            Verify.Equal(5, reward.Command.KarmaAmount);
            Verify.Equal(0, reward.Command.NuyenAmount);
            Verify.Equal(reward.NuyenBefore, reward.NuyenAfter);
            Verify.True(reward.NuyenExpenseId is null && reward.KarmaExpenseId is not null
                && reward.KarmaExpenseId != receipt.ExpenseId);
            var rewardExpense = expenses.Single(row => Guid.Parse(row.Element("guid")!.Value) == reward.KarmaExpenseId);
            Verify.Equal("5", rewardExpense.Element("amount")!.Value);
            Verify.Equal("Karma", rewardExpense.Element("type")!.Value);
            Verify.Equal("ManualAdd", rewardExpense.Element("undo")!.Element("karmatype")!.Value);
            Verify.Equal(reward.Command.Reason, rewardExpense.Element("reason")!.Value);
            var rewards = saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts!;
            Verify.Equal(1, rewards.Count);
            Verify.Equal(JsonSerializer.Serialize(reward), JsonSerializer.Serialize(rewards.Single()),
                "Recovery must preserve the separate reward receipt exactly.");
            // Normalize only this parsed assertion copy; no saved document is edited or written.
            rewardExpense.Remove();
        }
        // Everything outside the purchase and optional independent reward is preserved.
        after.Element("karma")!.Value = before.Element("karma")!.Value;
        Group(after).Element("karma")!.Value = Group(before).Element("karma")!.Value;
        expense.Remove();
        ledger.Remove();
        Verify.True(XNode.DeepEquals(before, after), "Advancement altered unrelated runner content.");
    }

    private static Dictionary<string, string> WorkspaceBytes(string root)
        => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".json" or ".bin")
            .OrderBy(file => file, StringComparer.Ordinal).ToDictionary(file => Path.GetRelativePath(root, file),
                file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
    private static void AssertWorkspaceBytes(Dictionary<string, string> expected, string root)
        => Verify.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(WorkspaceBytes(root)),
            "Lookup/checkpoint recovery must not change workspace records or retained source bytes.");

    private sealed record Oracle(int ProcessId, CharacterWorkspaceId Workspace, Chummer.Application.Owners.OwnerContextStamp WriterOwner,
        string BeforeXml, CharacterCareerSkillGroupAdvanceResult Applied, Dictionary<string, string> WorkspaceBytes,
        CharacterAfterRunRewardReceipt? Reward = null);

    private sealed class CorePresenter : ISr5CareerSkillGroupPresenter
    {
        private readonly RetainedRunner _runner;
        private readonly CharacterCareerSkillGroupIdentity _identity;
        private readonly CharacterCareerSkillGroupAdvanceService _service;
        public int AdvanceCalls { get; private set; }
        public int LookupCalls { get; private set; }
        public bool DropAppliedReply { get; set; }
        public CharacterCareerSkillGroupAdvanceResult? LastResult { get; private set; }
        public CharacterCareerSkillGroupAdvanceCommand? LastLookupCommand { get; private set; }
        public CorePresenter(RetainedRunner runner, CharacterCareerSkillGroupIdentity identity)
        {
            _runner = runner; _identity = identity;
            _service = new(new AndroidCharacterCareerSkillGroupAdvanceWorkspace(runner.Store,
                runner.Resolver(), new RejectLegacyCatalog(), runner.Owners));
        }
        public Sr5CareerRunnerBinding Binding
        {
            get
            {
                var saved = _runner.Read();
                var xml = XElement.Parse(saved.Document.Content);
                return new(bool.Parse(xml.Element("created")!.Value), xml.Element("gameedition")!.Value,
                    saved.Id, saved.ContentRevision, saved.SavedRevision, saved.ContentRevision != saved.SavedRevision, null);
            }
        }
        public void CheckGroupPreview(WorkspaceStoredDocument saved)
        {
            var bytes = WorkspaceBytes(_runner.State);
            var stealth = new CharacterCareerSkillGroupIdentity(Guid.Parse(XElement.Parse(saved.Document.Content)
                .Element("newskills")!.Element("groups")!.Elements("group")
                .Single(group => group.Element("name")!.Value == "Stealth").Element("id")!.Value));
            var missing = new CharacterCareerSkillGroupIdentity(Guid.NewGuid());
            var results = _service.QuoteGroups(_runner.Id, [stealth, missing, _identity]);
            Verify.Equal(3, results.Count);
            Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Unavailable, results[1].Outcome);
            Verify.True(results[1].Binding is null);
            foreach (var (index, id) in new[] { (0, stealth), (2, _identity) })
            {
                var single = _service.Quote(new(_runner.Id, id));
                Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Available, single.Outcome);
                Verify.Equal(saved.ContentRevision, results[index].Binding!.WorkspaceRevision);
                Verify.Equal(JsonSerializer.Serialize(single), JsonSerializer.Serialize(results[index]),
                    "The group list and individual quote must preserve the same cost and binding.");
            }
            AssertWorkspaceBytes(bytes, _runner.State);
        }

        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
        {
            var result = _service.Quote(new(_runner.Id, _identity), token);
            Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Available, result.Outcome, string.Join(",", result.Blockers));
            var binding = result.Binding!;
            return Task.FromResult<CareerSkillGroupAdvanceEditorState?>(new(_runner.Id, binding.WorkspaceRevision, [binding.Quote], 0));
        }
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        {
            AdvanceCalls++;
            LastResult = _service.Advance(command, token);
            Verify.Equal(CharacterCareerSkillGroupAdvanceServiceOutcome.Applied, LastResult.Outcome, string.Join(",", LastResult.Blockers));
            if (DropAppliedReply) throw new IOException("Synthetic reply loss after real commit, before Android Applied checkpoint.");
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(LastResult);
        }
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        {
            LookupCalls++; LastLookupCommand = command;
            LastResult = _service.Lookup(command, token);
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(LastResult);
        }
    }

    private sealed class RejectLegacyCatalog : IAndroidCareerSkillGroupSettingsCatalog
    {
        public string ReadCatalogJson() => throw new InvalidOperationException("Retained current capability must never read device settings.");
    }
}

internal static class Verify
{
    internal static void True(bool condition, string? message = null)
    { if (!condition) throw new InvalidOperationException(message ?? "Assertion failed."); }
    internal static void NotNull(object? value, string? message = null) => True(value is not null, message);
    internal static void Equal<T>(T expected, T actual, string? message = null)
        => True(EqualityComparer<T>.Default.Equals(expected, actual), $"{message} Expected {expected}; actual {actual}.");
}
