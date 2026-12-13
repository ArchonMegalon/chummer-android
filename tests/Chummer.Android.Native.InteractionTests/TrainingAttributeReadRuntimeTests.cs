using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;

// Keep the real typed advancement and owner/display capabilities when intercepting a read.
public interface ITrainingAttributeReadClient : IChummerClient, IOwnerBoundWorkspaceMutationClient,
    IOwnerBoundWorkspaceDisplayObservationClient, IOwnerBoundShellStateClient, IWorkspaceWizardMutationClient { }

public class TrainingAttributeReadProxy : DispatchProxy
{
    public IChummerClient Inner = null!;
    public Func<int, Task<bool>>? BeforeRead;
    public int Reads, Observations;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "GetWorkspaceAsync") return Read(method, args, ++Reads);
        if (method.Name == "ObserveWorkspaceDisplayAsync") ++Observations;
        return Forward(method, args);
    }
    private object? Forward(MethodInfo method, object?[]? args)
    {
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
    private async Task<CommandResult<WorkspaceDocumentSnapshot>> Read(MethodInfo method, object?[]? args, int read)
    {
        if (BeforeRead is not null && !await BeforeRead(read))
            return new(false, null, "PRIVATE injected path /account/secret", WorkspaceOperationOutcome.Unavailable);
        return await (Task<CommandResult<WorkspaceDocumentSnapshot>>)Forward(method, args)!;
    }
}

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyTrainingReceiptRetention(CareerAttributeAdvanceEditorState editor,
        CharacterCareerAttributeAdvanceQuote quote, Sr5CareerWizardBinding binding)
    {
        // Use the fixture quote and a separate training ledger. No runner write is needed.
        var root = Directory.CreateTempSubdirectory("chummer-attribute-training-");
        try
        {
            var plans = Sr5DowntimeTrainingStore.CreateDefault(root.FullName);
            const string owner = "training-owner";
            var day = new DateOnly(2080, 4, 12);
            var plan = plans.Confirm(plans.Review(owner, binding, Sr5TrainingSubject.Attribute,
                "Body practice", day.AddDays(-7), day, "GM review"), owner, binding);
            Require(Sr5CareerAttributeDraft.TryCreate(editor, quote, Guid.NewGuid(), Guid.NewGuid(),
                day.ToDateTime(TimeOnly.MinValue), out var draft, out var error), error);
            var reviewed = Sr5CareerAttributeCheckpoint.FromDraft(draft);
            var linked = plans.LinkAttribute(plan, owner, binding.WorkspaceId,
                new(binding, reviewed, day, "Training completed"));
            var applied = reviewed with { Phase = Sr5CareerCheckpointPhase.Applied, Version = reviewed.Version + 2 };
            Require(CharacterCareerAttributeAdvanceRules.TryCreateReceipt(draft.Plan.ExpenseId,
                quote, draft.Plan, draft.Plan.SavedAttributeKarmaPoints, draft.Plan.SavedCharacterKarma,
                draft.Plan.SavedBurnedEdgePoints, expenseExistsExactlyOnce: true, out var receipt),
                "Fixture must describe one coherent saved attribute purchase.");
            int calls = 0;
            Require(!plans.RetainReceipt("other-owner", () => true, applied, receipt)
                && !plans.RetainReceipt(owner, () => ++calls == 1, applied, receipt)
                && !plans.RetainReceipt(owner, () => true, reviewed, receipt)
                && !plans.RetainReceipt(owner, () => true, applied, receipt with { ExpenseId = Guid.NewGuid() })
                && !plans.RetainReceipt(owner, () => true,
                    applied with { Draft = draft with { ExpectedContentRevision = binding.WorkspaceRevision + 1 } }, receipt)
                && plans.Read(owner, binding.WorkspaceId).Single().Digest == linked.Digest,
                "A stale, foreign or mismatched receipt changed the training link.");
            Require(!plans.HasLinkedReceipt(linked), "An unpurchased review cannot release a Career checkpoint.");
            Require(plans.RetainReceipt(owner, () => true, applied, receipt), "Could not retain the exact receipt.");
            var reopened = Sr5DowntimeTrainingStore.CreateDefault(root.FullName);
            var saved = reopened.Read(owner, binding.WorkspaceId).Single();
            Require(saved.AttributeAdvancement?.Receipt == receipt && saved.OperationId == plan.OperationId
                && saved.AttributeAdvancement.Checkpoint.Draft.ExpectedContentRevision == binding.WorkspaceRevision,
                "A reopened training plan lost its historical receipt or original revision.");
            Require(reopened.HasLinkedReceipt(saved)
                && !reopened.HasLinkedReceipt(linked)
                && !reopened.HasLinkedReceipt(saved with { OwnerId = "other-owner" })
                && !reopened.HasLinkedReceipt(Sr5DowntimeTrainingPlan.Sign(saved with { OperationId = Guid.NewGuid() }))
                && !reopened.HasLinkedReceipt(Sr5DowntimeTrainingPlan.Sign(saved with { Goal = "Changed goal" })),
                "Only the original, exactly retained purchase can release the shared Career checkpoint.");
            Require(reopened.RetainReceipt(owner, () => true, applied, receipt)
                && reopened.Read(owner, binding.WorkspaceId).Single().Digest == saved.Digest,
                "An interrupted acknowledgement changed an already linked purchase.");
        }
        finally { root.Delete(recursive: true); }
    }

    // Caller supplies a PRIVATE COPY of the retained synthetic runner and its rule closure.
    // This never claims to be the original device's training journal or UI execution.
    internal static async Task CheckTrainingAttributeReadFeedbackAsync(string contentRoot, string stateDirectory)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account,
                retainedStateDirectory: stateDirectory, retainedRuleSources: true);
            var record = Directory.GetFiles(Path.Combine(stateDirectory, "workspaces"), "*.json")
                .Single(p => !p.Contains(".v1."));
            var original = File.ReadAllBytes(record);
            var id = new CharacterWorkspaceId(Path.GetFileNameWithoutExtension(record));
            await runtime.Presenter.LoadAsync(id, default);
            Require(runtime.Coordinator.State.WorkspaceId == id && runtime.Coordinator.State.Error is null,
                "Held runner did not reopen.");
            var presenter = new RunnerSessionSr5CareerAttributePresenter(runtime.Coordinator);
            var calendar = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            var direct = await presenter.LoadAttributesAsync(default);
            var loaded = await calendar.LoadAsync();
            var body = direct!.Attributes.Single(q => q.Identity.Abbreviation == "BOD");
            Require(loaded.IsReady && body.EffectiveValue == 2 && body.TargetValue == 3 && body.KarmaCost == 15
                && body.AvailableKarma == 30 && body.CanAdvance, "Direct Body quote must remain Core-backed 2→3, 15 of 30.");
            Console.WriteLine("PASS actual typed direct Body 2→3, 15 of 30 Karma; calendar available.");

            VerifyTrainingReceiptRetention(direct!, body, loaded.Binding!);

            var plans = Sr5DowntimeTrainingStore.CreateDefault(stateDirectory);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var plan = plans.Confirm(plans.Review(owner.Owner.NormalizedValue, loaded.Binding!, Sr5TrainingSubject.Attribute,
                "Body training", new(2080, 4, 5), new(2080, 4, 12), "GM approves training"),
                owner.Owner.NormalizedValue, loaded.Binding!);
            var planFiles = Directory.GetFiles(stateDirectory, "*", SearchOption.AllDirectories)
                .Where(p => !p.Contains(".lock", StringComparison.Ordinal)).ToDictionary(p => p, File.ReadAllBytes);
            void Unchanged()
            {
                Require(original.SequenceEqual(File.ReadAllBytes(record)), "Read changed the character record.");
                Require(plans.Read(plan.OwnerId, id.Value).Single().Digest == plan.Digest, "Read changed the saved plan.");
                foreach (var pair in planFiles)
                    Require(File.Exists(pair.Key) && pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key)),
                        "Read changed retained state bytes.");
            }
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            var client = DispatchProxy.Create<ITrainingAttributeReadClient, TrainingAttributeReadProxy>();
            var probe = (TrainingAttributeReadProxy)(object)client;
            probe.Inner = runtime.Client;
            typeof(RunnerSessionCoordinator).GetField("_client", fields)!.SetValue(runtime.Coordinator, client);
            typeof(CharacterOverviewPresenter).GetField("_client", fields)!.SetValue(runtime.Presenter, client);
            Sr5DowntimeTrainingCompletionPage Page() => new(runtime.Coordinator, plans, plan);
            T Field<T>(Sr5DowntimeTrainingCompletionPage page, string name) =>
                (T)typeof(Sr5DowntimeTrainingCompletionPage).GetField(name, fields)!.GetValue(page)!;
            async Task Read(Sr5DowntimeTrainingCompletionPage page, CancellationToken token = default)
            {
                probe.Reads = probe.Observations = 0;
                await InvokeTokenPageActionAsync(page, "PrepareForAppearanceRefreshAsync", token);
            }
            void Refused(Sr5DowntimeTrainingCompletionPage page)
            {
                Require(!Field<Button>(page, "_review").IsEnabled && !Field<Button>(page, "_apply").IsEnabled
                    && !Field<Picker>(page, "_skills").IsVisible, "Failed read enabled advancement.");
                Require(!Field<Label>(page, "_status").Text.Contains("PRIVATE"), "Failure leaked raw read text.");
                Unchanged();
            }

            // Same real read sequence, alternating independent invocations; timing is diagnostic only.
            for (int i = 0; i < 3; i++)
            {
                var watch = Stopwatch.StartNew();
                var baselineEditor = await presenter.LoadAttributesAsync(default);
                var attributeMs = watch.Elapsed.TotalMilliseconds;
                var baselineCalendar = await calendar.LoadAsync();
                var baselineMs = watch.Elapsed.TotalMilliseconds;
                Require(baselineEditor is not null && baselineCalendar.IsReady, "Baseline sequential read failed.");
                var page = Page();
                int admissions = 0;
                using var listener = new ActivityListener
                {
                    ShouldListenTo = source => source.Name == "Chummer.Startup.Shell8910",
                    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                    ActivityStarted = activity =>
                    {
                        if (activity.OperationName == "admission-evaluate") Interlocked.Increment(ref admissions);
                    }
                };
                ActivitySource.AddActivityListener(listener);
                watch.Restart();
                await Read(page);
                var scopedMs = watch.Elapsed.TotalMilliseconds;
                listener.Dispose();
                // One display admission plus one complete advancement admission.
                // The validated private history must not trigger a second full
                // advancement evaluation within this same synchronous read.
                Require(admissions == 2, "Training repeated retained-rule admission for incomplete advancement history.");
                Require(Field<Label>(page, "_status").Text == string.Empty
                    && Field<Picker>(page, "_skills").ItemsSource.Count == direct.Attributes.Count
                    && JsonSerializer.Serialize(Field<CareerAttributeAdvanceEditorState>(page, "_attributeEditor")) == JsonSerializer.Serialize(direct)
                    && Field<Sr5CareerWizardBinding>(page, "_binding") == loaded.Binding,
                    "Shared read changed typed costs or binding.");
                Require(probe.Reads == 6 && probe.Observations == 2, "Expected six reads, enclosing and nested calendar observations.");
                Console.WriteLine($"TIMING iteration={i} separate_attribute_ms={attributeMs:F3} separate_calendar_ms={baselineMs-attributeMs:F3} separate_total_ms={baselineMs:F3} shared_page_ms={scopedMs:F3}");
                Unchanged();
            }

            var deniedPage = Page();
            probe.BeforeRead = n => Task.FromResult(n != 2); // Attribute succeeds; first Calendar capture refuses.
            await Read(deniedPage);
            Require(Field<Label>(deniedPage, "_status").Text.Contains("Saved attributes are available, but the calendar could not be read.")
                && Field<Label>(deniedPage, "_status").Text.Contains("Save this SR5 Career runner"),
                "Calendar denial was misreported as missing attributes or lost the typed blocker.");
            Refused(deniedPage);
            Console.WriteLine("PASS direct-available/calendar-denied page feedback, typed blocker, hidden advancement, unchanged bytes.");
            probe.BeforeRead = null;
            var reload = Field<Button>(deniedPage, "_reloadAttributes");
            Require(reload.IsVisible && reload.IsEnabled, "Read failure needs an explicit reload.");
            await ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            Require(!reload.IsVisible && Field<Label>(deniedPage, "_status").Text == string.Empty
                && Field<Picker>(deniedPage, "_skills").ItemsSource.Count == direct.Attributes.Count,
                "Explicit retry did not recover the same saved attributes.");
            Unchanged();
            Console.WriteLine("PASS explicit retry after calendar recovery; same plan, character and typed quotes.");

            var missingPage = Page();
            probe.BeforeRead = n => Task.FromResult(n != 1);
            await Read(missingPage);
            Require(Field<Label>(missingPage, "_status").Text.Contains("Saved attributes could not be read."),
                "Missing attribute editor needs distinct feedback.");
            Refused(missingPage);
            probe.BeforeRead = null;
            await presenter.LoadAttributesAsync(default); // Fresh read clears the synthetic read refusal.
            Console.WriteLine("PASS missing editor has distinct safe feedback.");

            // Exercise all binding/typed feedback distinctions without forging a product authority.
            string Failure(Sr5DowntimeCalendarPhoneLoadResult result, bool current = true) =>
                Sr5DowntimeTrainingCompletionPage.AttributeLoadFailure(direct, result, current)!;
            Require(Failure(loaded with { Binding = null }).Contains("could not be tied")
                && Failure(loaded with { Binding = loaded.Binding! with { WorkspaceRevision = loaded.Binding.WorkspaceRevision + 1 } }).Contains("different runner revisions")
                && Failure(loaded with { Binding = loaded.Binding! with { WorkspaceId = "another-runner" } }).Contains("different runner revisions")
                && Failure(loaded, false).Contains("changed while training was loading"), "Binding feedback was conflated.");
            Require(!Failure(new(null, null, "PRIVATE unknown exception /account/secret")).Contains("PRIVATE")
                && Failure(new(null, null, "The runner changed while the typed Downtime Calendar was projected.")).Contains("runner changed while the calendar")
                && Failure(new(null, null, "The typed Downtime Calendar projection did not match its exact runtime, source, and content authority.")).Contains("saved rules could not be verified"),
                "Calendar typed refusal mapping leaked text or omitted reason.");
            foreach (var culture in new[] { "de", "es" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                Require(!Failure(loaded, false).StartsWith("Your training plan"), "Missing localized feedback.");
            }
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            Console.WriteLine("PASS missing/mismatched/stale bindings, typed calendar reasons, unknown-text suppression and de/es localization.");

            using (var cancel = new CancellationTokenSource())
            {
                var page = Page();
                probe.BeforeRead = n => { if (n == 2) cancel.Cancel(); return Task.FromResult(true); };
                bool canceled = false;
                try { await Read(page, cancel.Token); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { canceled = true; }
                Require(canceled && Field<CareerAttributeAdvanceEditorState?>(page, "_attributeEditor") is null,
                    "Canceled read populated attribute state.");
                Unchanged();
            }
            Console.WriteLine("PASS cancellation between attribute and calendar reads propagates without writes.");

            // A same-revision change between the two projections must poison the shared read.
            var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(original)
                .Replace("Attribute training fixture", "Attribute training fixturE"));
            Require(changed.Length == original.Length && !changed.SequenceEqual(original), "Race fixture did not change bytes.");
            var timestamp = File.GetLastWriteTimeUtc(record);
            var racePage = Page();
            probe.BeforeRead = n =>
            {
                if (n == 2) { File.WriteAllBytes(record, changed); File.SetLastWriteTimeUtc(record, timestamp); }
                return Task.FromResult(true);
            };
            try { await Read(racePage); }
            finally { File.WriteAllBytes(record, original); File.SetLastWriteTimeUtc(record, timestamp); }
            Refused(racePage);
            probe.BeforeRead = null;
            await presenter.LoadAttributesAsync(default);
            await Read(racePage);
            Require(Field<Label>(racePage, "_status").Text == string.Empty, "Restored inputs could not start a fresh read.");
            Unchanged();
            Console.WriteLine("PASS same-revision/size/timestamp change between reads refuses; fresh invocation recovers.");

            // Source metadata is not authority: changing retained bytes with
            // the same length and timestamp must retire the current read too.
            var sourcePath = Directory.GetFiles(Path.Combine(stateDirectory, "workspaces", ".retained-rule-sources"),
                "*.bin", SearchOption.AllDirectories).Single();
            var sourceBytes = File.ReadAllBytes(sourcePath);
            var sourceTimestamp = File.GetLastWriteTimeUtc(sourcePath);
            var changedSource = sourceBytes.ToArray();
            changedSource[^1] ^= 1;
            var sourcePage = Page();
            probe.BeforeRead = n =>
            {
                if (n == 2)
                {
                    File.WriteAllBytes(sourcePath, changedSource);
                    File.SetLastWriteTimeUtc(sourcePath, sourceTimestamp);
                }
                return Task.FromResult(true);
            };
            try { await Read(sourcePage); }
            finally
            {
                File.WriteAllBytes(sourcePath, sourceBytes);
                File.SetLastWriteTimeUtc(sourcePath, sourceTimestamp);
            }
            Refused(sourcePage);
            probe.BeforeRead = null;
            await presenter.LoadAttributesAsync(default);
            await Read(sourcePage);
            Require(Field<Label>(sourcePage, "_status").Text == string.Empty,
                "Restored source bytes could not start a fresh read.");
            Unchanged();
            Console.WriteLine("PASS same-size/timestamp retained-source change refuses; fresh invocation recovers.");

            var ownerPage = Page();
            probe.BeforeRead = async n =>
            {
                if (n == 2) await account.LinkAsync("native-account-B", "native-grant-B");
                return true;
            };
            bool ownerRejected = false;
            try { await Read(ownerPage); }
            catch (InvalidOperationException) { ownerRejected = true; }
            Require(account.Owner.Capture() != owner && (ownerRejected
                || ownerPage.Content?.AutomationId == "sr5-training-completion-expired"),
                "Stale owner read was accepted.");
            Require(Field<CareerAttributeAdvanceEditorState?>(ownerPage, "_attributeEditor") is null,
                "Stale owner populated the previous runner's attributes.");
            // Account metadata changes are expected; character, rule archive and plan are not.
            Require(original.SequenceEqual(File.ReadAllBytes(record))
                && plans.Read(plan.OwnerId, id.Value).Single().Digest == plan.Digest, "Owner switch wrote character or plan.");
            Console.WriteLine("PASS actual local test account-owner transition during load refuses previous-owner data and writes.");
        });
    }
}
