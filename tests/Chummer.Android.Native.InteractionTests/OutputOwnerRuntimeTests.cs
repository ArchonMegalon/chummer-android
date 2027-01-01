using System.Reflection;
using Microsoft.Maui.Controls;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunPdfRunnerRetryAsync(string contentRoot)
    {
        RunPdfPublicationRecoveryCases();
        RunPdfHandoffCleanupCases();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            using var announcements = new PdfAnnouncements();
            var pdf = new PausedSheetShare();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: account.Owner, accountService: account.Account, pdfShare: pdf);
            await runtime.LoadRunnerAsync();
            var other = runtime.Id;
            await runtime.LoadRunnerAsync("""
                <character><name>Orchid</name><alias>Orchid</alias><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion>
                <appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <improvements/><contacts/><expenses/></character>
                """);
            var original = runtime.Id;
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            var page = new BuildPage(runtime.Coordinator);
            var scroll = (IScrollViewController)(ScrollView)page.Content!;
            scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
            var window = new Window(page);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await ui.DrainDispatchedAsyncVoidAsync();
            T Control<T>(string id) where T : VisualElement =>
                IssuedElements(page).OfType<T>().Single(x => x.AutomationId == id);
            // Retain actual controls across a departure and an in-place render.
            var staleAppearanceButton = Control<Button>("character-sheet-share-pdf");
            IssuedPageLifecycle(page, "OnDisappearing");
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await ui.DrainDispatchedAsyncVoidAsync();
            var staleRenderButton = Control<Button>("character-sheet-share-pdf");
            IssuedPageLifecycle(page, "Refresh");
            await ui.DrainDispatchedAsyncVoidAsync();
            var picker = Control<Picker>("build-workspace-picker");
            var button = Control<Button>("character-sheet-share-pdf");
            Require(!ReferenceEquals(staleAppearanceButton, staleRenderButton)
                && !ReferenceEquals(staleRenderButton, button),
                "Each appearance and render must issue a fresh PDF share control.");
            var workspaces = runtime.Coordinator.State.OpenWorkspaces.ToList();
            int originalIndex = workspaces.FindIndex(w => w.Id == original);
            int otherIndex = workspaces.FindIndex(w => w.Id == other);
            Require(originalIndex >= 0 && otherIndex >= 0 && originalIndex != otherIndex
                && picker.SelectedIndex == originalIndex && picker.IsEnabled, "Two saved runners are required.");

            void TapShare() => ((IButtonController)button).SendClicked();
            Task first = ui.BeginAsyncVoid(TapShare);
            try
            {
                await Task.WhenAny(pdf.Started.Task, first).WaitAsync(TimeSpan.FromSeconds(60));
                Require(pdf.Started.Task.IsCompletedSuccessfully && !picker.IsEnabled && button.IsEnabled,
                    "Preparing a PDF must disable switching while keeping Cancel available.");
                foreach (var stale in new[] { staleAppearanceButton, staleRenderButton })
                {
                    ((IButtonController)stale).SendClicked();
                    Require(!pdf.PreparationCancellation.IsCancellationRequested && !first.IsCompleted
                        && pdf.Sheets.Count == 1 && !picker.IsEnabled && button.IsEnabled
                        && button.Text == PhoneStrings.Get("CharacterPdfCancelAction", "Cancel PDF preparation")
                        && Control<ActivityIndicator>("character-sheet-pdf-progress").IsRunning
                        && Control<ActivityIndicator>("character-sheet-pdf-progress").IsVisible,
                        "A stale PDF share control cancelled or disturbed the current preparation.");
                }
                // Model the late native callback from a picker opened before preparation.
                picker.SelectedIndex = otherIndex;
                Require(picker.SelectedIndex == originalIndex && runtime.Coordinator.State.WorkspaceId == original,
                    "A refused switch changed the displayed runner.");
            }
            finally
            {
                if (!first.IsCompleted) TapShare();
                await JoinIssuedPageAsync(first);
            }
            Require(announcements.Messages.Count >= 2
                && announcements.Messages[^1] == Control<Label>("character-sheet-pdf-status").Text,
                "The cancellation must also be announced to assistive technology.");
            Require(pdf.Cancelled && picker.IsEnabled && picker.SelectedIndex == originalIndex,
                "Cancel must restore the picker on the runner whose sheet was prepared.");
            await ui.BeginAsyncVoid(TapShare).WaitAsync(TimeSpan.FromSeconds(60));
            await ui.DrainDispatchedAsyncVoidAsync();
            string chooserRefused = PhoneStrings.Get("CharacterPdfChooserFailed",
                "The share chooser could not be opened. Return to the sheet and try again.");
            Require(pdf.Sheets.Count == 2 && picker.SelectedIndex == originalIndex && picker.IsEnabled
                && button.IsEnabled && button.Text == PhoneStrings.Get("CharacterPdfRetryAction", "Try sharing PDF again")
                && !Control<ActivityIndicator>("character-sheet-pdf-progress").IsRunning
                && !Control<ActivityIndicator>("character-sheet-pdf-progress").IsVisible
                && Control<Label>("character-sheet-pdf-status").Text == chooserRefused
                && announcements.Messages[^1] == chooserRefused && alerts.Titles.Count == 0,
                "A typed chooser refusal must restore retry, announce its status and never resend automatically.");
            await ui.BeginAsyncVoid(TapShare).WaitAsync(TimeSpan.FromSeconds(60));
            Require(pdf.Sheets.Count == 3 && pdf.Sheets.All(html => html.Contains("Orchid", StringComparison.Ordinal))
                && picker.SelectedIndex == originalIndex && picker.IsEnabled && alerts.Titles.Count == 0,
                "Fresh retry after chooser refusal did not prepare the visible runner's sheet.");
            await ui.BeginAsyncVoid(() => picker.SelectedIndex = otherIndex);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(runtime.Coordinator.State.WorkspaceId == other
                && Control<Picker>("build-workspace-picker").IsEnabled, "Switching did not resume after sharing.");
            IssuedPageLifecycle(page, "OnDisappearing");
        });
        Console.WriteLine("PASS stale PDF share controls, live cancellation, typed chooser refusal without resend, retained runner, retry and subsequent workspace selection.");
    }

    private static void RunPdfHandoffCleanupCases()
    {
        string root = Path.Combine(Path.GetTempPath(), "chummer-pdf-handoff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // Opaque test bytes exercise publication lifetime, not PDF rendering.
            byte[] bytes = [0, 1, 2, 128, 254, 255];
            string retained = Path.Combine(root, "previous.pdf");
            File.WriteAllBytes(retained, bytes);

            void Check(Exception? failure, bool expectRetained)
            {
                string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".pdf");
                string work = Path.Combine(root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                File.WriteAllBytes(path, bytes);
                bool uncertainOrDispatched = false;
                int dispatches = 0;
                Exception? observed = null;
                try
                {
                    CharacterPdfSharePolicy.DispatchChooser(() =>
                    {
                        dispatches++;
                        Require(uncertainOrDispatched, "A native dispatch must retain its publication until its outcome is known.");
                        if (failure is not null) throw failure;
                    }, ref uncertainOrDispatched);
                }
                catch (Exception error) { observed = error; }
                finally
                {
                    CharacterPdfSharePolicy.CleanupFinishedExport(
                        () => Directory.Delete(work, recursive: true), path, uncertainOrDispatched);
                }

                Require(dispatches == 1 && ReferenceEquals(observed, failure),
                    "PDF dispatch must preserve its outcome without retrying.");
                Require(!Directory.Exists(work) && File.Exists(path) == expectRetained,
                    "PDF cleanup must remove only a definitively refused publication.");
                if (expectRetained)
                    Require(File.ReadAllBytes(path).SequenceEqual(bytes), "A possible reader lost its exact PDF bytes.");
                Require(File.ReadAllBytes(retained).SequenceEqual(bytes), "A new handoff changed a previous publication.");
            }

            // More refusals than the cache limit must still leave room for a retry.
            for (int attempt = 0; attempt <= CharacterPdfSharePolicy.MaximumPendingFiles; attempt++)
                Check(new CharacterPdfShareException(CharacterPdfShareFailure.ChooserUnavailable,
                    "No chooser activity."), expectRetained: false);
            Require(Directory.GetFiles(root).Length == 1
                && CharacterPdfSharePolicy.HasCapacity(Directory.GetFiles(root).Length, bytes.Length),
                "Confirmed chooser refusals exhausted the PDF share cache.");
            Check(new IOException("Dispatch outcome is unknown."), expectRetained: true);
            Check(new OperationCanceledException(), expectRetained: true);
            Check(null, expectRetained: true);
        }
        finally { Directory.Delete(root, recursive: true); }
        Console.WriteLine("PASS PDF chooser refusal cleanup, uncertain dispatch retention, exact bytes and path isolation.");
    }

    private static void RunPdfPublicationRecoveryCases()
    {
        string root = Path.Combine(Path.GetTempPath(), "chummer-pdf-recovery-" + Guid.NewGuid().ToString("N"));
        string published = Path.Combine(root, "published");
        string evidence = Path.Combine(root, "private-evidence");
        Directory.CreateDirectory(published);
        Directory.CreateDirectory(evidence);
        byte[] bytes = [0, 1, 2, 128, 254, 255];
        var syncs = new List<string>();
        void Sync(string directory) => syncs.Add(directory); // Acknowledgement ordering; no device fsync claim.
        string Marker(string path) => Path.Combine(evidence, Path.GetFileName(path) + ".pending");
        string NewPath() => Path.Combine(published,
            CharacterPdfSharePolicy.RecoverablePublicationPrefix + Guid.NewGuid().ToString("N") + ".pdf");
        Action? restoreUndispatched = null;
        string Prepare(bool move = true)
        {
            string path = NewPath();
            string partial = Path.Combine(root, "sheet.part");
            File.WriteAllBytes(partial, bytes);
            syncs.Clear();
            restoreUndispatched = CharacterPdfSharePolicy.CreateUndispatchedPublicationEvidence(evidence, path, partial, Sync);
            Require(syncs.SequenceEqual(new[] { root, evidence }), "Evidence was not acknowledged before publication.");
            Require(!File.ReadAllText(Marker(path)).Contains(root, StringComparison.Ordinal),
                "Private recovery evidence leaked a path.");
            if (move) File.Move(partial, path);
            return path;
        }
        void Recover(Action<string>? delete = null, string? active = null, string? handoff = null) =>
            CharacterPdfSharePolicy.CleanupUndispatchedPublications(published, evidence, Sync, delete, active, handoff);
        void Retained(string path) => Require(File.ReadAllBytes(path).SequenceEqual(bytes),
            "Recovery changed a legacy, invalid, active or possibly shared publication.");
        try
        {
            string legacy = Path.Combine(published, "character-sheet-" + Guid.NewGuid().ToString("N") + ".pdf");
            File.WriteAllBytes(legacy, bytes);
            // Even plausible evidence cannot opt a legacy filename into early removal.
            File.WriteAllText(Marker(legacy), Path.GetFileName(legacy) + "\n"
                + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
            string unmarked = NewPath();
            File.WriteAllBytes(unmarked, bytes);
            DateTime retainedAt = File.GetLastWriteTimeUtc(unmarked);

            string beforeMove = Prepare(move: false);
            string originalEvidence = File.ReadAllText(Marker(beforeMove));
            try
            {
                CharacterPdfSharePolicy.CreateUndispatchedPublicationEvidence(evidence, beforeMove,
                    Path.Combine(root, "sheet.part"), Sync);
                throw new InvalidOperationException("A publication identity reused its pending evidence.");
            }
            catch (IOException) { }
            Require(File.ReadAllText(Marker(beforeMove)) == originalEvidence, "An identity collision replaced pending evidence.");
            Recover();
            Require(!File.Exists(Marker(beforeMove)) && File.Exists(Path.Combine(root, "sheet.part")),
                "Pre-publication recovery must retire only its evidence, leaving private work to work cleanup.");

            // Crash after rename: startup has no in-memory state, but retains exact proof.
            string interrupted = Prepare();
            syncs.Clear();
            CharacterPdfSharePolicy.CleanupUndispatchedPublications(published, evidence, directory =>
            {
                Require(!File.Exists(interrupted) && File.Exists(Marker(interrupted)) == (directory == published),
                    "Evidence retirement preceded acknowledgement of publication removal.");
                Sync(directory);
            }, path =>
            {
                Require(path == interrupted && File.Exists(Marker(path)), "Unlink lost its definite-undispatched proof.");
                File.Delete(path);
            });
            Require(!File.Exists(interrupted) && !File.Exists(Marker(interrupted))
                && syncs.SequenceEqual(new[] { published, evidence }),
                "Interrupted publication was not durably removed before its evidence.");

            // Cancellation/owner rejection followed by failed unlink must remain retryable.
            for (int attempt = 0; attempt <= CharacterPdfSharePolicy.MaximumPendingFiles; attempt++)
            {
                string stale = Prepare();
                bool workAttempted = false;
                try
                {
                    CharacterPdfSharePolicy.CleanupFinishedExport(() => workAttempted = true, stale, false,
                        () => Recover(_ => throw new IOException("Injected unlink failure.")));
                    throw new InvalidOperationException("The injected unlink failure was lost.");
                }
                catch (IOException) { }
                Require(workAttempted && File.Exists(stale) && File.Exists(Marker(stale)),
                    "A failed unlink discarded recovery evidence.");
                Recover();
                Require(!File.Exists(stale) && !File.Exists(Marker(stale)), "Next admission did not retry cleanup.");
            }
            Require(Directory.GetFiles(published).Length == 2
                && CharacterPdfSharePolicy.HasCapacity(2, 2 * bytes.Length),
                "Repeated undispatched failures consumed the retained-publication allowance.");
            string workFailure = Prepare();
            try
            {
                CharacterPdfSharePolicy.CleanupFinishedExport(() => throw new IOException("Work cleanup failed."),
                    workFailure, false, () => Recover());
                throw new InvalidOperationException("The injected work failure was lost.");
            }
            catch (IOException) { }
            Require(!File.Exists(workFailure), "Work cleanup failure prevented independent publication recovery.");

            string syncFailure = Prepare();
            try
            {
                CharacterPdfSharePolicy.CleanupUndispatchedPublications(published, evidence,
                    directory => { if (directory == published) throw new IOException("Unlink not acknowledged."); });
                throw new InvalidOperationException("The injected sync failure was lost.");
            }
            catch (IOException) { }
            Require(!File.Exists(syncFailure) && File.Exists(Marker(syncFailure)),
                "An unacknowledged unlink retired its evidence.");
            Recover();
            Require(!File.Exists(Marker(syncFailure)), "Interrupted cleanup could not finish on the next admission.");

            string active = Prepare();
            string handoff = Prepare();
            Recover(active: active, handoff: handoff);
            Retained(active);
            Retained(handoff);
            Recover();
            Require(!File.Exists(active) && !File.Exists(handoff), "Excluded evidence was not usable after the lease ended.");

            string staleOwner = Prepare();
            bool staleAttempted = false;
            int staleDispatches = 0;
            try
            {
                CharacterPdfSharePolicy.DispatchChooser(() => staleDispatches++, ref staleAttempted,
                    () => throw new OperationCanceledException());
                throw new InvalidOperationException("A rejected owner reached dispatch.");
            }
            catch (OperationCanceledException) { }
            Require(!staleAttempted && staleDispatches == 0 && File.Exists(Marker(staleOwner)),
                "Pre-dispatch cancellation lost its definite-undispatched evidence.");
            Recover();
            Require(!File.Exists(staleOwner), "A rejected owner retained an undispatched publication.");

            // Only a definitive chooser refusal may re-arm cleanup after disarm.
            foreach (Exception? failure in new Exception?[] { null, new IOException("Uncertain dispatch."),
                new CharacterPdfShareException(CharacterPdfShareFailure.ChooserUnavailable, "Chooser refused.") })
            {
                string path = Prepare();
                bool attempted = false;
                int dispatches = 0;
                Exception? observed = null;
                syncs.Clear();
                try
                {
                    CharacterPdfSharePolicy.DispatchChooser(() =>
                    {
                        dispatches++;
                        Require(attempted && !File.Exists(Marker(path)) && syncs.SequenceEqual(new[] { evidence }),
                            "Dispatch preceded durable disarming.");
                        if (failure is not null) throw failure;
                    }, ref attempted, () => CharacterPdfSharePolicy.DisarmUndispatchedPublicationEvidence(evidence, path, Sync));
                }
                catch (Exception error) { observed = error; }
                bool refused = failure is CharacterPdfShareException { Failure: CharacterPdfShareFailure.ChooserUnavailable };
                Require(attempted == !refused && dispatches == 1 && ReferenceEquals(observed, failure),
                    "Dispatch outcome was misclassified or retried.");
                try
                {
                    CharacterPdfSharePolicy.CleanupFinishedExport(() => { }, path, attempted, () =>
                    {
                        restoreUndispatched!();
                        Recover(_ => throw new IOException("Refusal cleanup interrupted."));
                    });
                }
                catch (IOException) when (refused) { }
                Require(File.Exists(Marker(path)) == refused, "Only a refused handoff may restore the cleanup marker.");
                Recover();
                if (refused) Require(!File.Exists(path), "Refused publication survived cleanup retry.");
                else Retained(path);
            }

            string disarmFailure = Prepare();
            bool dispatchAttempted = false;
            int calls = 0;
            try
            {
                CharacterPdfSharePolicy.DispatchChooser(() => calls++, ref dispatchAttempted,
                    () => CharacterPdfSharePolicy.DisarmUndispatchedPublicationEvidence(evidence, disarmFailure,
                        _ => throw new IOException("Disarm not acknowledged.")));
                throw new InvalidOperationException("Unacknowledged disarming allowed dispatch.");
            }
            catch (IOException) { }
            Require(!dispatchAttempted && calls == 0, "A disarm failure crossed the dispatch boundary.");
            Recover();
            Retained(disarmFailure); // Missing evidence means uncertainty, even before a known attempt.

            string disarmedCrash = Prepare();
            CharacterPdfSharePolicy.DisarmUndispatchedPublicationEvidence(evidence, disarmedCrash, Sync);
            Recover();
            Retained(disarmedCrash);

            string invalid = Prepare();
            File.WriteAllText(Marker(invalid), "../previous.pdf\n" + new string('0', 64));
            string mismatched = Prepare();
            string validEvidence = File.ReadAllText(Marker(mismatched));
            File.WriteAllText(Marker(mismatched), validEvidence[..^64] + new string('0', 64));
            string truncated = Prepare();
            File.WriteAllText(Marker(truncated), string.Empty);
            string oversized = Prepare();
            File.WriteAllText(Marker(oversized), new string('A', 4096));
            string rebound = Prepare();
            File.WriteAllText(Marker(rebound), validEvidence);
            string invalidDigest = Prepare();
            string digestEvidence = File.ReadAllText(Marker(invalidDigest));
            File.WriteAllText(Marker(invalidDigest), digestEvidence[..^64] + new string('?', 64));
            Recover();
            foreach (string path in new[] { legacy, unmarked, invalid, mismatched, truncated, oversized, rebound, invalidDigest }) Retained(path);
            Require(File.GetLastWriteTimeUtc(unmarked) == retainedAt, "Recovery renewed an uncertain publication's lifetime.");
            try
            {
                CharacterPdfSharePolicy.CreateUndispatchedPublicationEvidence(evidence, unmarked, unmarked, Sync);
                throw new InvalidOperationException("Recovery evidence was recreated for an existing publication.");
            }
            catch (IOException) { }
            Require(!File.Exists(Marker(unmarked)), "An identity collision armed early deletion.");

            var now = DateTimeOffset.UtcNow;
            File.SetLastWriteTimeUtc(disarmedCrash, (now - CharacterPdfSharePolicy.ShareRetention).UtcDateTime);
            CharacterPdfSharePolicy.CleanupExpiredFiles(published, now, File.Delete);
            Require(!File.Exists(disarmedCrash), "Disarmed publications lost normal expiry cleanup.");
            Retained(legacy);
        }
        finally { Directory.Delete(root, recursive: true); }
        Console.WriteLine("PASS PDF private recovery evidence, interrupted publication, failed cleanup, dispatch boundary and invalid-marker isolation.");
    }

    // The managed MAUI target has no platform announcer. Keep the actual page
    // callbacks and restore the process-wide adapter even when a check fails.
    private sealed class PdfAnnouncements : Microsoft.Maui.Accessibility.ISemanticScreenReader, IDisposable
    {
        private readonly Microsoft.Maui.Accessibility.ISemanticScreenReader _previous =
            Microsoft.Maui.Accessibility.SemanticScreenReader.Default;
        private readonly MethodInfo _setDefault = typeof(Microsoft.Maui.Accessibility.SemanticScreenReader)
            .GetMethod("SetDefault", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("Screen reader adapter unavailable.");
        internal List<string> Messages { get; } = [];

        internal PdfAnnouncements() => _setDefault.Invoke(null, [this]);
        public void Announce(string text) => Messages.Add(text);
        public void Dispose() => _setDefault.Invoke(null, [_previous]);
    }

    private sealed class PausedSheetShare : IAndroidPdfShareService
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<string> Sheets = [];
        internal bool Cancelled { get; private set; }
        internal CancellationToken PreparationCancellation { get; private set; }

        public async Task<bool> ShareHtmlAsPdfAsync(string html, Func<bool> isOriginalContextCurrent,
            Func<IDisposable?> acquireOriginalOwnerLease, CancellationToken cancellationToken)
        {
            Require(isOriginalContextCurrent(), "Stale PDF request.");
            Sheets.Add(html);
            if (Sheets.Count == 1)
            {
                PreparationCancellation = cancellationToken;
                Started.SetResult();
                try { await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    Cancelled = true;
                    throw;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var ownerLease = acquireOriginalOwnerLease();
            Require(ownerLease is not null && isOriginalContextCurrent(), "PDF handoff lost its original owner.");
            // Managed boundary refusal only; this does not execute Android StartActivity.
            if (Sheets.Count == 2)
                throw new CharacterPdfShareException(CharacterPdfShareFailure.ChooserUnavailable,
                    "Return to the sheet and try sharing again.");
            return false; // No Android intent or external recipient.
        }
    }

    private static async Task RunOutputOwnerCasesAsync(string contentRoot)
    {
        await RunPdfRunnerRetryAsync(contentRoot);
        var failures = new List<string>();
        foreach (string change in new[] { "same", "b", "aba" })
        {
            try { await RunDelayedPdfOwnerAsync(contentRoot, change); }
            catch (Exception error) { failures.Add("pdf/" + change + ": " + error.Message); }
        }
        foreach (string kind in new[] { "download", "export", "print" })
        foreach (string scenario in new[] { "same", "stale-b", "stale-aba", "queued-b", "queued-aba" })
        {
            try { await RunOutputOwnerAsync(contentRoot, kind, scenario); }
            catch (Exception error) { failures.Add(kind + "/" + scenario + ": " + error.Message); }
        }
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Console.WriteLine("PASS 15 actual output original-owner cases");
        foreach (string kind in new[] { "download", "export", "print" })
        foreach (string phase in new[] { "before", "after" })
        foreach (string change in new[] { "b", "aba", "revision", "cancel" })
        {
            try { await RunDelayedOutputOwnerAsync(contentRoot, kind, phase, change); }
            catch (Exception error) { failures.Add(kind + "/" + phase + "/" + change + ": " + error.Message); }
        }
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Console.WriteLine("PASS 24 actual delayed output/reentry/cancellation cases");
    }

    private static async Task RunDelayedPdfOwnerAsync(string contentRoot, string change)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var pdf = new DelayedPdfOwnerShare(owners);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, pdfShare: pdf);
        await InitializeReputationOwnerAsync(runtime);
        var original = runtime.Coordinator.State;
        var capture = typeof(RunnerSessionCoordinator).GetMethod("CaptureCharacterPdfShare",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var share = typeof(RunnerSessionCoordinator).GetMethod("ShareCharacterPdfAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task<bool> Start()
        {
            object request = capture.Invoke(runtime.Coordinator, [runtime.Coordinator.State])!;
            return (Task<bool>)share.Invoke(runtime.Coordinator,
                [request, (Func<bool>)(() => true), CancellationToken.None])!;
        }
        Task<bool> pending = Start();
        bool sameOwner = change == "same";
        int ownerLeases = 0;
        bool shared;
        try
        {
            await Task.WhenAny(pdf.Started.Task, pending).WaitAsync(TimeSpan.FromSeconds(60));
            if (pending.IsCompleted) await pending;
            Require(pdf.Started.Task.IsCompletedSuccessfully && !pending.IsCompleted && !pdf.Release.Task.IsCompleted,
                "The PDF must wait at the delayed native handoff.");
            Require(owners.ActiveLeases == 0, "PDF preparation retained an owner lease across the handoff wait.");
            owners.AfterAcquire = () => ownerLeases++;
            if (!sameOwner)
            {
                owners.Set(ContactsOwnerB);
                if (change == "aba") owners.Set(ContactsOwnerA);
            }
            // The presenter retains its original draft. The phone must hide it as soon
            // as its full owner stamp is stale, even when A returns before handoff.
            Require(runtime.Presenter.State.DisplayOwnerContext == original.DisplayOwnerContext
                && (owners.Capture() == original.DisplayOwnerContext) == sameOwner,
                "The delayed PDF fixture did not retain the original presenter and expected live owner.");
            var visible = runtime.Coordinator.State;
            Require(sameOwner
                    ? visible.WorkspaceId == original.WorkspaceId && visible.DisplayOwnerContext == original.DisplayOwnerContext
                    : visible.WorkspaceId is null && visible.Profile is null && visible.DisplayOwnerContext is null,
                "The delayed PDF exposed an old runner or hid the current runner.");
        }
        finally
        {
            pdf.Release.TrySetResult();
            try { shared = await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { owners.AfterAcquire = null; }
        }
        int expectedLeases = sameOwner ? 1 : 0;
        Require(shared == sameOwner && pdf.ContextCurrentAtHandoff == sameOwner
            && pdf.LeaseAttempts == 1 && pdf.AcquiredLeases == expectedLeases
            && ownerLeases == expectedLeases && owners.ActiveLeases == 0,
            "The delayed PDF handoff did not respect the original owner lease.");
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        Require(runtime.Coordinator.State.WorkspaceId == original.WorkspaceId
            && runtime.Coordinator.State.ContentRevision == original.ContentRevision
            && runtime.Coordinator.State.DisplayOwnerContext == owners.Capture(),
            "The fresh PDF control must use the same workspace/revision under the current owner.");
        Require(await Start().WaitAsync(TimeSpan.FromSeconds(60))
            && pdf.ContextCurrentAtHandoff && pdf.LeaseAttempts == 2 && pdf.AcquiredLeases == expectedLeases + 1
            && owners.ActiveLeases == 0,
            "A fresh PDF failed to acquire and release its current-owner handoff lease.");
        Console.WriteLine("PASS delayed PDF owner lease: " + change + "/fresh");
    }

    private sealed class DelayedPdfOwnerShare(ControlledLinkedOwner owners) : IAndroidPdfShareService
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool ContextCurrentAtHandoff { get; private set; }
        internal int LeaseAttempts { get; private set; }
        internal int AcquiredLeases { get; private set; }

        public async Task<bool> ShareHtmlAsPdfAsync(string html, Func<bool> isOriginalContextCurrent,
            Func<IDisposable?> acquireOriginalOwnerLease, CancellationToken cancellationToken)
        {
            Require(!string.IsNullOrWhiteSpace(html) && isOriginalContextCurrent(),
                "The coordinator did not prepare a current PDF before the handoff wait.");
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            ContextCurrentAtHandoff = isOriginalContextCurrent();
            // Exercise the coordinator's lease guard even when the earlier context check fails.
            LeaseAttempts++;
            using var lease = acquireOriginalOwnerLease();
            if (lease is null) return false;
            Require(owners.ActiveLeases == 1, "The PDF handoff did not hold the actual owner lease.");
            AcquiredLeases++;
            return true; // Simulated handoff only; no Android intent or external recipient.
        }
    }

    private static async Task RunDelayedOutputOwnerAsync(string contentRoot, string kind, string phase, string change)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var output = new OutputProbe();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            outputDocuments: output, outputSystem: output);
        await InitializeReputationOwnerAsync(runtime);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        async Task Block()
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        if (phase == "before") output.BeforeRead = Block; else output.AfterRead = Block;
        Task Start(CancellationToken ct) => kind switch
        {
            "download" => runtime.Presenter.DownloadAsync(ct),
            "export" => runtime.Coordinator.ExportAsync(ct),
            _ => runtime.Coordinator.PrintAsync(ct)
        };
        Task pending = Start(cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            if (change == "cancel") cancellation.Cancel();
            else
            {
                if (change == "revision")
                    Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, 1, PersistenceMetadata(), default)).Success,
                        "Revision control mutation failed.");
                else
                {
                    owners.Set(ContactsOwnerB);
                    if (change == "aba") owners.Set(ContactsOwnerA);
                }
                await runtime.Presenter.LoadAsync(runtime.Id, default);
            }
        }
        finally { release.TrySetResult(); }
        try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (OperationCanceledException) when (change == "cancel") { }
        var outputGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_outputGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Require(await outputGate.WaitAsync(TimeSpan.FromSeconds(5)), "Late output failed to drain.");
        outputGate.Release();
        Require(output.Deliveries == (phase == "before" ? 0 : 1), "Delayed output crossed a revoked context or replayed.");
        string? notice = (string?)typeof(RunnerSessionCoordinator).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(runtime.Coordinator);
        Require(notice is null || (!notice.StartsWith("Saved ", StringComparison.Ordinal)
            && notice != "Print dialog opened."), "Late output published a success notice after its context changed.");
        output.BeforeRead = null;
        output.AfterRead = null;
        await Start(default).WaitAsync(TimeSpan.FromSeconds(10));
        Require(await outputGate.WaitAsync(TimeSpan.FromSeconds(5)), "Fresh output failed to drain.");
        outputGate.Release();
        Require(output.Deliveries == (phase == "before" ? 1 : 2), "A fresh current-owner output was suppressed by old output identity.");
        Console.WriteLine("PASS delayed output: " + kind + "/" + phase + "/" + change);
    }

    private static async Task RunOutputOwnerAsync(string contentRoot, string kind, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        var roaming = new PersistenceRoamingProbe(owners);
        var output = new OutputProbe();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            persistenceRoaming: roaming, outputDocuments: output, outputSystem: output);
        await InitializeReputationOwnerAsync(runtime);
        var before = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        void ChangeOwner()
        {
            owners.Set(ContactsOwnerB);
            if (scenario.EndsWith("aba", StringComparison.Ordinal)) owners.Set(ContactsOwnerA);
        }
        if (scenario.StartsWith("stale-", StringComparison.Ordinal)) ChangeOwner();
        Task? blocker = null;
        if (scenario.StartsWith("queued-", StringComparison.Ordinal))
        {
            roaming.BlockInbound = true;
            blocker = runtime.Client.ListWorkspacesAsync(default);
            await roaming.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Task pending = kind switch
        {
            "download" => runtime.Presenter.DownloadAsync(default),
            "export" => runtime.Coordinator.ExportAsync(),
            _ => runtime.Coordinator.PrintAsync()
        };
        if (blocker is not null)
        {
            ChangeOwner();
            roaming.BlockInbound = false;
            roaming.Release.TrySetResult();
            try { await blocker.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (InvalidOperationException) { }
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(20));
        var outputGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_outputGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.Coordinator)!;
        Require(await outputGate.WaitAsync(TimeSpan.FromSeconds(5)), "Output delivery did not drain.");
        outputGate.Release();
        var after = PersistencePartitionSnapshots(new FileWorkspaceStore(runtime.StateDirectory), runtime.Id);
        Require(before.All(pair => after[pair.Key] == pair.Value), "Output mutated a workspace partition.");
        bool same = scenario == "same";
        Require(same ? output.Deliveries == 1 : output.Deliveries == 0,
            $"Expected {(same ? 1 : 0)} original-authorized output deliveries; got {output.Deliveries}. {runtime.Presenter.State.Error}");
        if (!same)
            Require(runtime.Presenter.State.PendingDownload is null && runtime.Presenter.State.PendingExport is null
                && runtime.Presenter.State.PendingPrint is null, "A stale output remained available in a replacement context.");
        Require(owners.ActiveLeases == 0, "Output leaked the owner lease.");
        Console.WriteLine("PASS actual output owner: " + kind + "/" + scenario);
    }

    private sealed class OutputProbe : IAndroidDocumentService, IAndroidSystemService
    {
        public int Deliveries { get; private set; }
        public Func<Task>? BeforeRead { get; set; }
        public Func<Task>? AfterRead { get; set; }
        public Task<AndroidDocument?> OpenAsync(CancellationToken ct) => throw new InvalidOperationException("No input expected.");
        public async Task<bool> SaveAsAsync(string name, string mediaType, Stream content, Func<bool> isCurrent, CancellationToken ct)
        {
            if (BeforeRead is not null) await BeforeRead();
            if (!isCurrent()) throw new OperationCanceledException("Original output context changed.");
            return await ConsumeAsync(content, ct);
        }
        public async Task<bool> SaveAsAsync(string name, string mediaType, Stream content, CancellationToken ct)
        {
            if (BeforeRead is not null) await BeforeRead();
            return await ConsumeAsync(content, ct);
        }
        private async Task<bool> ConsumeAsync(Stream content, CancellationToken ct)
        {
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes, ct);
            Require(bytes.Length > 0, "Original export bytes missing.");
            Deliveries++;
            if (AfterRead is not null) await AfterRead();
            return true;
        }
        public Task<bool> PrintPdfAsync(string name, string content, string title, CancellationToken ct)
        {
            Require(Convert.FromBase64String(content).Length > 0, "Original print bytes missing.");
            Deliveries++;
            return Task.FromResult(true);
        }
        public async Task<bool> PrintPdfAsync(string name, string content, string title, Func<bool> isCurrent, CancellationToken ct)
        {
            if (BeforeRead is not null) await BeforeRead();
            if (!isCurrent()) return false;
            bool result = await PrintPdfAsync(name, content, title, ct);
            if (AfterRead is not null) await AfterRead();
            return result;
        }
        public Task<bool> OpenUriAsync(Uri uri) => throw new InvalidOperationException("No external URI expected.");
        public Task<AndroidUpdateCheckResult> CheckForUpdatesAsync() => throw new InvalidOperationException("No update expected.");
        public Task ShareTextAsync(string text) => throw new InvalidOperationException("No share expected.");
    }
}
