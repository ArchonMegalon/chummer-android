using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // --local-play-armed-manual starts with a weapon and an empty ordinary basket.
    // --local-play-armed-mixed buys two transceivers before the same weapon.
    // --local-play-armed-stun adds one live Stun to that mixed ten-round journey.
    // All take a content root and verify the full path through the Fire checkpoint.
    // Fresh disposable guest only. Core issues every creation/purchase receipt;
    // Play owns one reload and one confirmed Fire; recovery checkpoints each.
    // The AI Completion exercise remains --local-play-armed-native.
    public static async Task RunLocalManualArmedPlayAsync(string contentRoot, bool mixedGear = false,
        bool stunCondition = false)
    {
        Require(!stunCondition || mixedGear, "SETUP: Stun reproduction requires the mixed ten-round fixture.");
        VerifyArmedPlayDiagnosticCodes();
        using var ui = new IssuedPageUiContext();
        await RunArmedPlaySafelyAsync(() => ui.RunAsync(async () =>
        {
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            using var account = new ActualAccountFixture();
            var shell = DispatchProxy.Create<IShellPresenter, LearningRecoveryShellProbe>();
            var shellProbe = (LearningRecoveryShellProbe)(object)shell;
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                coordinatorShell: inner =>
                {
                    shellProbe.Inner = inner;
                    return shell;
                },
                durablePlay: true, beforeRunGear: true, careerGearPurchases: true, runContacts: true,
                creationFinalization: true, productionCreationOverview: true,
                accountService: account.Account, linkedOwners: account.Owner, realNaturalRecovery: true);
            var coordinator = runtime.Coordinator;
            await VerifyManualArmedPlayUiFixtureAsync(ui, coordinator);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            string stage = "empty-guest";
            void Progress(string next)
            {
                stage = next;
                Console.WriteLine("INFO armed-play-manual stage=" + stage);
            }
            void Check([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool success, string code)
            {
                if (!success) Console.WriteLine("FAIL armed-play-manual stage=" + stage + "; code=" + code);
                Require(success, "SETUP: manual armed Play stopped at " + code);
            }
            // Test-boundary timings include awaited UI/readback work. No runtime
            // internals or timing thresholds are needed to reproduce slow saves.
            async Task<T> MeasureAsync<T>(string operation, Func<Task<T>> action)
            {
                if (!stunCondition) return await action();
                var watch = Stopwatch.StartNew();
                bool completed = false;
                Console.WriteLine($"INFO armed-play-stun timing={operation}; started=true");
                try
                {
                    var result = await action();
                    completed = true;
                    return result;
                }
                finally
                {
                    Console.WriteLine($"INFO armed-play-stun timing={operation}; elapsed-ms={watch.ElapsedMilliseconds}; completed={completed}");
                }
            }
            async Task MeasureActionAsync(string operation, Func<Task> action)
            {
                await MeasureAsync(operation, async () => { await action(); return true; });
            }
            T Field<T>(object target, string name) => (T)target.GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
            T Control<T>(Element page, string id) where T : Element
            {
                var matches = IssuedElements(page).OfType<T>().Where(x => x.AutomationId == id).ToArray();
                Check(matches.Length == 1, "control-missing-or-ambiguous; control=" + ManualArmedPlayControlId(id));
                return matches[0];
            }
            Task Click(Element page, string id, bool startsAsyncVoid = true)
            {
                return ManualArmedPlayUiAsync(ui, () =>
                {
                    var button = Control<Button>(page, id);
                    Check(button.IsEnabled && button.IsVisible, "control-unavailable; control=" + ManualArmedPlayControlId(id));
                    ((IButtonController)button).SendClicked();
                }, startsAsyncVoid, stage, page as NativePageBase);
            }
            Task Appear(NativePageBase page) => ManualArmedPlayUiAsync(ui,
                () => IssuedPageLifecycle(page, "OnAppearing"), startsAsyncVoid: true, stage: stage, page: page);
            void Attach(Page page)
            {
                // The managed fixture has no native handler to finish scrolling.
                foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
                    scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
            }
            string Token(string value) => new(value.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());

            await coordinator.InitializeAsync();
            await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            var owner = account.Owner.Capture();
            Check(owner.Owner.IsLocalSingleUser && coordinator.State.OpenWorkspaces.Count == 0
                && account.Requests == 0, "fresh-local-guest-required");
            Progress("manual-creation");
            var initial = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true);
            Progress("load-created-draft");
            await runtime.Shell.InitializeAsync(default);
            await runtime.Presenter.InitializeAsync(default);
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            Check(coordinator.State.DisplayOwnerContext == owner && coordinator.State.Profile?.Created == false,
                "creation-owner-unavailable");

            const string ordinaryGearId = "gear:d1fca845-ae01-4b39-a176-1506da699e0e";
            const string lightPistolId = "weapon:67474de7-d29b-4b31-a6ae-1e2e981fa5d2";
            var beforeLoadout = initial;
            decimal mixedStartingNuyen = 0;
            string? ordinaryGearDraftDigest = null;
            if (mixedGear) await SaveOrdinaryGearAsync();

            var gearPresenter = new CharacterCreationGearInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());
            var gearPage = new CreationGearPage(coordinator, gearPresenter, runtime.Presenter);
            Attach(gearPage);
            Progress("open-loadout");
            var creation = new NavigationPage(new ContentPage());
            application.Window.Page = creation;
            await creation.PushAsync(gearPage, animated: false);
            try
            {
                using var alerts = new IssuedPageAlerts(gearPage, application.Window);
                Progress("attach-loadout");
                await Appear(gearPage);
                await ui.DrainDispatchedAsyncVoidAsync();
                Progress("find-light-pistol");
                var loadout = Field<CharacterCreationLoadoutState>(gearPage, "_loadoutState");
                Check(loadout is not null, "manual-loadout-catalog-unavailable");
                var pistol = loadout!.Inputs.Authority.Options.Where(row => row.Kind == CharacterCreationLoadoutKinds.Weapon
                        && row.Category == "Light Pistols" && row.IsSelectable && row.PricingIsExact
                        && row.AvailabilityIsExact && row.Blockers.Count == 0 && row.UnitCost > 0
                        && (!mixedGear || row.OptionId == lightPistolId))
                    .OrderBy(row => row.UnitCost).ThenBy(row => row.OptionId, StringComparer.Ordinal).FirstOrDefault();
                Check(pistol is not null, "light-pistol-catalog-unavailable");
                if (mixedGear)
                    Check(pistol!.Name == "Ares Light Fire 70" && pistol.UnitCost == 200,
                        "mixed-light-pistol-option-unverified");
                var files = CompletionFiles(runtime);
                Control<Picker>(gearPage, "creation-loadout-type").SelectedIndex = 0;
                // Category-first navigation is required: the initial catalog does
                // not expose weapon rows, and a search would reset its category.
                await Click(gearPage, "creation-loadout-category-" + Token(pistol!.Category), startsAsyncVoid: false);
                await Click(gearPage, "creation-loadout-add-" + Token(pistol.OptionId), startsAsyncVoid: false);
                Progress("review-pistol");
                await Click(gearPage, "creation-loadout-preview");
                var prepared = Field<CharacterCreationLoadoutPreparedPreview>(gearPage, "_loadoutPrepared");
                Check(prepared is not null, "manual-loadout-review-unavailable");
                if (mixedGear)
                    Check(prepared!.Preview.TotalStartingNuyen == mixedStartingNuyen
                        && prepared.Preview.TotalPurchaseCost == 400
                        && prepared.Preview.RemainingNuyen == mixedStartingNuyen - 400,
                        "mixed-cumulative-quote-unverified");
                AssertCompletionFilesUnchanged(runtime, files);
                Progress("confirm-pistol");
                await Click(gearPage, "creation-loadout-confirm");
                var purchased = store.Get(runtime.Id).Value!;
                var receipts = purchased.Document.AuxiliaryState.CharacterCreationLoadoutReceipts;
                Check(purchased.ContentRevision == beforeLoadout.ContentRevision + 1
                    && purchased.SavedRevision == purchased.ContentRevision
                    && purchased.Document.Content == initial.Document.Content
                    && receipts is { Count: 1 }
                    && receipts[0].PreviewDigest == prepared!.Preview.PreviewDigest
                    && receipts[0].Draft.Lines.Single().OptionId == pistol.OptionId,
                    "manual-loadout-receipt-unverified");
                if (mixedGear)
                {
                    var retained = runtime.Services.GetRequiredService<ICharacterCreationGearService>()
                        .Load(new(runtime.Id));
                    Check(retained.Outcome == CharacterCreationGearOutcomes.Available
                        && retained.Value?.PendingDraft is { } retainedDraft
                        && retainedDraft.DraftDigest == ordinaryGearDraftDigest
                        && retainedDraft.Lines is { Count: 1 }
                        && retainedDraft.Lines[0].OptionId == ordinaryGearId
                        && retainedDraft.Lines[0].Quantity == 2
                        && retainedDraft.Lines[0].TotalCost == 200
                        && purchased.Document.AuxiliaryState.CharacterCreationGearReceipts is { Count: 1 }
                        && purchased.Document.AuxiliaryState.CharacterCreationGearReceipts[0].Receipt.ReceiptDigest
                            == beforeLoadout.Document.AuxiliaryState.CharacterCreationGearReceipts![0].Receipt.ReceiptDigest
                        && receipts is { Count: 1 } && receipts[0].Draft.PurchaseCost == 200,
                        "mixed-purchases-not-retained");
                    Console.WriteLine("PASS armed-play-manual code=mixed-gear-loadout-retained; managed-maui-only");
                }
            }
            finally { IssuedPageLifecycle(gearPage, "OnDisappearing"); }

            // Seal the empty ordinary Gear basket through the same actual service
            // used by ReadyContext. The pistol is the separate, saved loadout receipt.
            if (!mixedGear)
            {
                Progress("confirm-empty-gear");
                var gear = runtime.Services.GetRequiredService<ICharacterCreationGearService>();
                var gearPreview = gear.Preview(new(gear.Load(new(runtime.Id)).Value!.Binding, [])).Value!;
                var gearReceipt = gear.Confirm(new(gearPreview.Binding, [], gearPreview.PreviewDigest,
                    "manual-armed-empty-gear", true));
                Check(gearReceipt.Outcome == CharacterCreationGearOutcomes.Applied, "gear-stage-unconfirmed");
            }
            Progress("manual-finalization");
            await runtime.Shell.InitializeAsync(default);
            await runtime.Presenter.InitializeAsync(default);
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            var ready = coordinator.LoadCreationFinalization().Value;
            Check(ready is { CanReview: true }, "finalization-unavailable");
            var finalization = await coordinator.ReviewCreationFinalizationAsync(ready!.Binding, FinalizationFixtureCash(ready));
            Check(finalization.Value is { CanConfirm: true }, "finalization-review-blocked");
            var finalized = await coordinator.ConfirmCreationFinalizationAsync(finalization.Value!, "manual-armed-play");
            Check(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "finalization-not-applied");
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            Check(coordinator.State.Profile?.Created == true && !coordinator.State.IsDirty
                && coordinator.State.ContentRevision == coordinator.State.SavedRevision,
                "clean-saved-career-required");
            Check(shellProbe.SyncCalls > 0 && shell.State.ActiveWorkspaceId == runtime.Id
                && shell.State.OwnerContext == owner, "active-runner-shell-sync-required");
            Console.WriteLine("PASS armed-play-manual code=manual-loadout-finalized; managed-maui-only");

            Progress("regular-ammunition-purchase");
            var entry = coordinator.CaptureBeforeRunEntry();
            Check(entry is not null && entry.Owner == owner, "gear-purchase-entry-unavailable");
            var shop = new CareerGearPurchasePage(coordinator, entry!);
            Attach(shop);
            var beforeRun = new NavigationPage(new ContentPage());
            application.Window.Page = beforeRun;
            await beforeRun.PushAsync(shop, animated: false);
            Guid ammunitionId = Guid.Empty;
            decimal purchasedRounds = 0;
            try
            {
                using var alerts = new IssuedPageAlerts(shop, application.Window);
                await Appear(shop);
                var screen = Field<CareerGearPurchaseScreen>(shop, "_screen");
                Check(screen?.CatalogResult?.Catalog is not null && screen.Pending is null,
                    "gear-purchase-catalog-unavailable");
                var catalog = screen!.CatalogResult!.Catalog!;
                var row = catalog.Rows.SingleOrDefault(row => CareerGearPurchaseScreen.CanSelect(row)
                    && row.Name == "Ammo: Regular Ammo"
                    && row.AmmunitionChoices?.Any(choice => choice.WeaponCategory == "Light Pistols") == true);
                Check(row is not null, "compatible-regular-ammunition-unavailable");
                Control<Entry>(shop, "sr5-career-gear-search").Text = row!.Name;
                await Click(shop, "sr5-career-gear-find");
                // Find finishes before its tracked catalog preparation. Click joins
                // that work; read the actual presentation instead of assuming row zero
                // or duplicating the product's culture-sensitive sorting rules.
                var presentation = Field<object>(shop, "_catalogPresentation");
                Check(presentation is not null, "ammunition-catalog-presentation-unavailable");
                object? Presented(string property) => presentation.GetType().GetProperty(property)!.GetValue(presentation);
                Check(ReferenceEquals(Presented("Screen"), screen)
                    && ReferenceEquals(Presented("Catalog"), catalog)
                    && Equals(Presented("Search"), row.Name) && screen.Input is null,
                    "ammunition-catalog-presentation-mismatch");
                var presentedRows = ((CharacterCareerGearPurchaseCatalogRow Row, bool Available)[])Presented("Rows")!;
                VerifyManualArmedPlayGearSelection(row, catalog.Rows.First(other => !ReferenceEquals(other, row)));
                int selectionIndex = ManualArmedPlayGearSelectionIndex(presentedRows, row);
                Check(selectionIndex >= 0, "ammunition-catalog-row-missing-or-ambiguous");
                // Selection IDs use the absolute index across forty-row pages.
                for (int pageIndex = 0; pageIndex < selectionIndex / 40; pageIndex++)
                    await Click(shop, "sr5-career-gear-next");
                await Click(shop, "sr5-career-gear-select-" + selectionIndex.ToString(CultureInfo.InvariantCulture));
                Check(ReferenceEquals(screen.Input?.Row, row), "ammunition-catalog-selection-mismatch");
                Control<Picker>(shop, "sr5-career-gear-ammunition-category").SelectedIndex =
                    row.AmmunitionChoices!.ToList().FindIndex(choice => choice.WeaponCategory == "Light Pistols");
                // Keep the ordinary path on the catalog default. The mixed runner
                // explicitly buys the stock ten-round pack used in the phone journey.
                purchasedRounds = mixedGear ? 10 : row.Quantity!.DefaultValue;
                Check(purchasedRounds > 0 && decimal.Truncate(purchasedRounds) == purchasedRounds,
                    "ammunition-quantity-unavailable");
                Control<Entry>(shop, "sr5-career-gear-quantity").Text = purchasedRounds.ToString(CultureInfo.CurrentCulture);
                Check(screen.Input!.TryValues(out var quantity, out _) && quantity == purchasedRounds,
                    "ammunition-input-incomplete");
                var files = CompletionFiles(runtime);
                await Click(shop, "sr5-career-gear-preview");
                var review = Field<CareerGearPurchaseReview>(shop, "_review");
                Check(review is not null && review.Preview.Command.Request.Ammunition?.WeaponCategory == "Light Pistols"
                    && review.Preview.Command.Request.Quantity == purchasedRounds, "ammunition-quote-unavailable");
                AssertCompletionFilesUnchanged(runtime, files);
                await Click(shop, "sr5-career-gear-confirm");
                var completed = Field<CareerGearPurchaseResolution>(shop, "_completedPurchase");
                Check(completed is { Status: CareerGearPurchaseStatus.Saved, Pending: null, Receipt: not null }
                    && completed.Receipt.Command.Request == review!.Preview.Command.Request,
                    "ammunition-purchase-unverified");
                var quote = completed.Receipt!.Quote;
                Check(!mixedGear || (quote.TotalCost == 20 && quote.NuyenAfter == quote.NuyenBefore - 20
                    && review!.Preview.Quote.TotalCost == quote.TotalCost && review.Preview.Quote.NuyenAfter == quote.NuyenAfter),
                    "mixed-regular-ammunition-cost-mismatch");
                ammunitionId = quote.GearId;
            }
            finally { IssuedPageLifecycle(shop, "OnDisappearing"); }
            Check(ammunitionId != Guid.Empty && !coordinator.State.IsDirty
                && coordinator.State.ContentRevision == coordinator.State.SavedRevision, "ammunition-save-unverified");
            Console.WriteLine("PASS armed-play-manual code=compatible-ammunition-purchased; managed-maui-only");

            var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
            int conditionOperations = stunCondition ? 1 : 0;
            int Operations() => ledger.Inspect(owner.Owner, runtime.Id.Value, reader => reader?.ReadOperations().Count ?? 0);
            int Transfers() => ledger.Inspect(owner.Owner, runtime.Id.Value, reader => reader?.ReadConditionTransfers().Count ?? 0);
            string FreshLedger()
            {
                var cold = new FileSessionLedgerStore(runtime.StateDirectory);
                return cold.Inspect(owner.Owner, runtime.Id.Value, reader => JsonSerializer.Serialize(new
                {
                    Operations = reader?.ReadOperations().ToArray() ?? [],
                    Transfers = reader?.ReadConditionTransfers().ToArray() ?? []
                }));
            }
            void CheckStun(Sr5LocalPlayFrame? frame, string code)
                => Check(frame?.Snapshot.Play?.Condition5412?.Current is { Stun: 1, Physical: 0 }, code);
            // Play enrolls this runner in the current rule environment. Reopen
            // from disk under the original owner for each comparison.
            Task<string> SavedAsync()
            {
                var revision = coordinator.State.SavedRevision;
                var cold = FileWorkspaceStore.CreateWithRetainedRuleSources(
                    runtime.StateDirectory, runtime.Services.GetRequiredService<ICharacterFileQueries>(),
                    new FileWorkspaceStore.OriginTrustDomain(Path.Combine(runtime.StateDirectory, "app-no-backup", "workspace-origin-custody")));
                return MeasureAsync("fresh-workspace-read", () => account.Owner.RunReadAsync(owner, () =>
                    cold.WithCurrentRuleEnvironment(account.Owner, owner, runtime.Id, (saved, _) =>
                    {
                        Check(saved.Id == runtime.Id && saved.ContentRevision == saved.SavedRevision
                            && saved.SavedRevision == revision, "saved-ammunition-runner-mismatch");
                        return JsonSerializer.Serialize(saved);
                    }), default));
            }
            async Task CheckFreshStunPlayAsync(Sr5LocalPlayFrame expected, string operation)
            {
                string saved = await SavedAsync();
                string receipts = FreshLedger();
                var files = CompletionFiles(runtime);
                // A new presenter reads the durable session through the normal
                // coordinator gates; it does not reuse the UI's in-memory frame.
                var fresh = coordinator.CreateLocalPlayPresenter(() =>
                    coordinator.CaptureLocalPlayContext(expected.Context.Appearance));
                Check(fresh is not null, "stun-fresh-presenter-unavailable");
                await MeasureActionAsync(operation, () => fresh!.LoadAsync(default));
                var frame = fresh!.Screen.Frame;
                Check(frame is not null && fresh.IsCurrent(frame) && frame.Context == expected.Context
                    && fresh.Screen.Pending is null && fresh.Screen.CommittedActionSnapshot is null
                    && SessionAmmunitionSettlementRules5712.SameQuantities(
                        frame.Snapshot.Play!.Ammunition, expected.Snapshot.Play!.Ammunition),
                    "stun-fresh-play-ammunition-mismatch");
                CheckStun(frame, "stun-fresh-play-condition-mismatch");
                Check(FreshLedger() == receipts && await SavedAsync() == saved,
                    "stun-fresh-play-replayed-or-saved");
                AssertCompletionFilesUnchanged(runtime, files);
            }
            async Task LoadEquipment(Element page, Sr5LocalPlayPanel currentPanel,
                Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
            {
                Check(Field<CharacterWeaponsSection?>(currentPanel, "_quickWeapons") is null
                    && Field<object?>(currentPanel, "_quickWeaponsContext") is null
                    && Field<CancellationTokenSource?>(currentPanel, "_equipmentLifetime") is null
                    && Field<Task>(currentPanel, "_equipmentRead").IsCompleted,
                    "equipment-loaded-without-request");
                var overview = Control<Element>(page, "sr5-local-play-overview");
                Check(Control<Label>(overview, "sr5-local-play-overview-ammo-unavailable").IsVisible
                    && !IssuedElements(overview).Any(e => e.AutomationId == "sr5-local-play-overview-no-ammo"
                        || e.AutomationId?.StartsWith("sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true
                            && e.AutomationId != "sr5-local-play-overview-ammo-unavailable"),
                    "unrequested-equipment-displayed-ammunition");
                string before = ArmedPlayPersistence(runtime, owner);
                var files = CompletionFiles(runtime);
                await Click(page, "sr5-local-play-equipment-load");
                Check(ReferenceEquals(presenter.Screen.Frame, frame) && presenter.IsCurrent(frame)
                    && Field<Task>(currentPanel, "_equipmentRead").IsCompleted
                    && Field<CancellationTokenSource?>(currentPanel, "_equipmentLifetime") is null
                    && ArmedPlayPersistence(runtime, owner) == before,
                    "equipment-observation-changed-state-or-did-not-join");
                AssertCompletionFilesUnchanged(runtime, files);
            }
            Sr5LocalPlayPanel? panel = null;
            Guid weaponId = Guid.Empty;
            int rounds = 0;
            string? reloadOperationId = null;
            SessionPlayAmmunition reloadExpected;
            Progress("play-reload");
            try
            {
                var page = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.Playtime);
                Attach(page);
                application.Window.Page = new NavigationPage(page);
                using var alerts = new IssuedPageAlerts(page, application.Window, confirm: args => args.SetResult(true));
                panel = Field<Sr5LocalPlayPanel>(page, "_durablePlay");
                await ui.DrainDispatchedAsyncVoidAsync();
                Check(await MeasureAsync("play-open", () => panel.AppearAsync(CancellationToken.None,
                    openAllActions: true, offerEarlyEdgeReview: false)),
                    "play-admission-unavailable");
                await ui.DrainDispatchedAsyncVoidAsync();
                var presenter = Field<Sr5LocalPlayPresenter>(panel, "_presenter");
                Console.WriteLine("INFO armed-play-manual stage=projection; " + ArmedPlayRefusal(presenter));
                var frame = presenter.Screen.Frame;
                Check(frame is not null && presenter.IsCurrent(frame) && frame.Context.Owner == owner
                    && frame.Context.CleanSaved && frame.Snapshot.BaseCharacterVersion.RulesetId == "sr5"
                    && presenter.Screen.Pending is null, "current-sr5-play-unavailable");
                if (stunCondition)
                {
                    Progress("play-add-one-stun");
                    Check(Operations() == 0 && Transfers() == 0
                        && frame!.Snapshot.Play?.Condition5412?.Current is { Stun: 0, Physical: 0 },
                        "stun-fresh-healthy-journal-required");
                    string beforeStun = await SavedAsync();
                    var damage = frame!.Actions.SingleOrDefault(action => action.EventType == SessionEventTypes.TrackerIncrement
                        && action.Payload.TryGetValue("trackerId", out var tracker) && tracker.StringValue == "stun");
                    Check(damage is not null, "stun-admitted-increment-unavailable");
                    await MeasureActionAsync("stun-apply", () => Click(page, "sr5-local-play-" + damage!.Id));
                    frame = presenter.Screen.Frame;
                    Check(frame is not null && presenter.IsCurrent(frame) && presenter.Screen.Pending is null
                        && alerts.Messages.Count == 1 && Operations() == 1 && Transfers() == 0
                        && await SavedAsync() == beforeStun, "stun-single-live-operation-unverified");
                    CheckStun(frame, "stun-live-condition-mismatch");
                    await CheckFreshStunPlayAsync(frame!, "stun-before-reload-fresh-read");
                    Console.WriteLine("PASS armed-play-stun code=one-stun-fresh-read; managed-maui-only");
                    Progress("play-reload");
                }
                await LoadEquipment(page, panel, presenter, frame!);
                var ammunition = frame!.Snapshot.Play?.Ammunition;
                var equipment = Field<CharacterWeaponsSection>(panel, "_quickWeapons");
                Check(ammunition is { Weapons.Count: 1, Inventory.Count: 1 } && equipment is { Weapons.Count: 1 },
                    "equipped-ammunition-authority-unavailable");
                weaponId = ammunition!.Weapons.Single().WeaponId;
                Check(equipment.Weapons.Single().Equipped && Guid.Parse(equipment.Weapons.Single().Guid) == weaponId
                    && Equals(Field<object>(panel, "_quickWeaponsContext"), frame.Context)
                    && ammunition.Weapons.Single().LoadedRounds == 0
                    && ammunition.Weapons.Single().CompatibleGearIds.Contains(ammunitionId)
                    && ammunition.Inventory.Single().GearId == ammunitionId
                    && ammunition.Inventory.Single().TotalRounds == purchasedRounds
                    && ammunition.Inventory.Single().AvailableRounds == purchasedRounds,
                    "purchased-ammunition-not-compatible-or-equipped");
                Check(Operations() == conditionOperations && Transfers() == 0, "fresh-run-journal-required");
                var choices = Sr5LocalPlayAmmoChoice.Project(frame.Snapshot).ToList();
                int choiceIndex = choices.FindIndex(choice => choice.Transfer.WeaponId == weaponId
                    && choice.Transfer.GearId == ammunitionId && choice.Transfer.Kind != SessionPlayAmmoTransferKind.Unload);
                Check(choiceIndex >= 0 && choices[choiceIndex].MaximumRounds > 0, "reload-choice-unavailable");
                rounds = (int)Math.Min(3, choices[choiceIndex].MaximumRounds);
                Check(!mixedGear || rounds == 3, "mixed-three-round-reload-unavailable");
                Control<Picker>(page, "sr5-local-play-ammo-choice").SelectedIndex = choiceIndex;
                Control<Entry>(page, "sr5-local-play-ammo-rounds").Text = rounds.ToString(CultureInfo.InvariantCulture);
                string savedBefore = await SavedAsync();
                string persistenceBefore = ArmedPlayPersistence(runtime, owner);
                var files = CompletionFiles(runtime);
                await MeasureActionAsync("reload-review", () => Click(page, "sr5-local-play-ammo-review"));
                var reload = presenter.Screen.AmmunitionReview5706;
                Check(reload is not null && reload.Request.Events.Count == 1
                    && reload.Request.Events.Single().EventType != SessionPlayEventTypes.WeaponFire
                    && reload.Request.Events.Single().EventType != SessionPlayEventTypes.WeaponUnload
                    && Guid.Parse(reload.Request.Events.Single().Payload["weaponId"].StringValue!) == weaponId
                    && reload.Before.Weapons.Single().LoadedRounds == 0
                    && reload.After.Weapons.Single().WeaponId == weaponId
                    && reload.After.Weapons.Single().LoadedGearId == ammunitionId
                    && reload.After.Weapons.Single().LoadedRounds == rounds
                    && reload.After.Inventory.Single().AvailableRounds == purchasedRounds - rounds
                    && reload.After.Inventory.Single().TotalRounds == purchasedRounds,
                    "reload-review-unavailable-or-wrong-quantities");
                Check(ArmedPlayPersistence(runtime, owner) == persistenceBefore && presenter.Screen.Pending is null,
                    "reload-review-mutated-state");
                AssertCompletionFilesUnchanged(runtime, files);
                if (stunCondition) CheckStun(presenter.Screen.Frame, "stun-reload-review-condition-mismatch");
                reloadOperationId = reload!.Request.OperationId;
                await MeasureActionAsync("reload-confirm", () => Click(page, "sr5-local-play-ammo-confirm"));
                Console.WriteLine("INFO armed-play-manual stage=reload-result; " + ArmedPlayRefusal(presenter));
                var reloaded = presenter.Screen.Frame;
                Check(alerts.Messages.Count == 1 + conditionOperations && presenter.Screen.Pending is null
                    && presenter.Screen.AmmunitionReview5706 is null && reloaded is not null && presenter.IsCurrent(reloaded)
                    && reloaded.Snapshot.Play!.Ammunition!.Weapons.Single().LoadedRounds == rounds
                    && reloaded.Snapshot.Play.Ammunition.Inventory.Single().AvailableRounds == purchasedRounds - rounds
                    && reloaded.Snapshot.Play.Ammunition.Inventory.Single().TotalRounds == purchasedRounds
                    && Operations() == 1 + conditionOperations && Transfers() == 0 && await SavedAsync() == savedBefore,
                    "reload-journal-unverified");
                if (stunCondition)
                {
                    CheckStun(reloaded, "stun-reload-changed-condition");
                    await CheckFreshStunPlayAsync(reloaded!, "stun-after-reload-fresh-read");
                }
                reloadExpected = reload!.After;
                Console.WriteLine("PASS armed-play-manual code=single-reload-journaled; managed-maui-only");
            }
            finally { panel?.Disappear(); }

            // The live overlay precedes the saved checkpoint. Compare the actual
            // quantities and identities because the saved revision can change.
            async Task<SessionPlayAmmunition> CheckpointAsync(SessionPlayAmmunition expected, int count)
            {
                var recoveryEntry = coordinator.CaptureNaturalRecoveryEntry();
                Check(recoveryEntry is not null && recoveryEntry.Owner == owner, "checkpoint-entry-unavailable");
                var recovery = await MeasureAsync($"checkpoint-{count}-load", () =>
                    coordinator.LoadNaturalRecoveryAsync(recoveryEntry!, () => true, default));
                Check(recovery is { Pending: null, TransferPending: null,
                    Session: { HasJournal: true, NeedsTransfer: true, Blocker: null, AmmunitionCheckpointPending: true } },
                    "ammunition-checkpoint-unavailable");
                if (stunCondition)
                    Check(recovery!.Session!.Live is { Stun: 1, Physical: 0 }
                        && recovery.Session.Canonical is { Physical: 0 } canonical
                        && canonical.Stun == (count == 1 ? 0 : 1), "stun-checkpoint-condition-mismatch");
                string beforeCheckpoint = ArmedPlayPersistence(runtime, owner);
                var checkpointFiles = CompletionFiles(runtime);
                var transfer = await MeasureAsync($"checkpoint-{count}-review", () =>
                    coordinator.PreviewRecoveryConditionTransferAsync(recovery!, () => true, default));
                Check(transfer?.Review.Ammunition is not null && ArmedPlayPersistence(runtime, owner) == beforeCheckpoint,
                    "ammunition-checkpoint-review-unavailable");
                AssertCompletionFilesUnchanged(runtime, checkpointFiles);
                if (stunCondition)
                    Check(transfer!.Review.Condition?.Current is { Stun: 1, Physical: 0 }
                        && SessionAmmunitionSettlementRules5712.SameQuantities(transfer.Review.Ammunition!.After, expected),
                        "stun-combined-condition-ammunition-review-mismatch");
                int syncs = shellProbe.SyncCalls;
                long revision = coordinator.State.SavedRevision;
                var recoveryJournal = Field<Sr5NaturalRecoveryJournal>(coordinator, "_naturalRecoveryJournal");
                int clearedNotifications = 0;
                void ThrowAfterTransferCleared(object? sender, EventArgs args)
                {
                    // Earlier refresh notifications still have the original intent.
                    // Exercise the final Changed callback only after durable clearance.
                    if (coordinator.State.SavedRevision != revision + 1
                        || recoveryJournal.ReadTransfer(owner, runtime.Id) is not null) return;
                    clearedNotifications++;
                    throw new InvalidOperationException("The checkpoint presentation subscriber failed.");
                }
                var checkpointWatch = stunCondition ? Stopwatch.StartNew() : null;
                NativeConditionTransferResolution? resolution;
                if (stunCondition) coordinator.Changed += ThrowAfterTransferCleared;
                try
                {
                    resolution = await MeasureAsync($"checkpoint-{count}-save", () =>
                        coordinator.ConfirmRecoveryConditionTransferAsync(transfer!, () => true, default,
                            stageChanged: stunCondition ? phase => Console.WriteLine(
                                $"INFO armed-play-stun checkpoint={count}; stage={phase}; elapsed-ms={checkpointWatch!.ElapsedMilliseconds}") : null));
                }
                finally
                {
                    if (stunCondition) coordinator.Changed -= ThrowAfterTransferCleared;
                }
                if (stunCondition)
                    Check(clearedNotifications == 1 && recoveryJournal.ReadTransfer(owner, runtime.Id) is null,
                        "stun-checkpoint-cleared-notification-not-exercised");
                Check(resolution is { Pending: false, NotDispatched: false }, "ammunition-checkpoint-unverified");
                Check(shellProbe.SyncCalls == syncs && shell.State.OwnerContext == owner
                    && shell.State.ActiveWorkspaceId == runtime.Id && coordinator.State.WorkspaceId == runtime.Id
                    && coordinator.State.SavedRevision == revision + 1
                    && coordinator.State.ContentRevision == coordinator.State.SavedRevision,
                    "ammunition-checkpoint-shell-refresh-mismatch");
                var readback = await MeasureAsync($"checkpoint-{count}-readback", () =>
                    coordinator.LoadNaturalRecoveryAsync(resolution!.Entry, () => true, default));
                var savedAmmo = readback?.Session?.CanonicalAmmunition;
                Check(readback is { Pending: null, TransferPending: null,
                        Session: { Blocker: null, NeedsTransfer: false, AmmunitionCheckpointPending: false } }
                    && savedAmmo is { Weapons.Count: 1, Inventory.Count: 1 }
                    && savedAmmo.Weapons.Single().WeaponId == weaponId
                    && savedAmmo.Weapons.Single().LoadedGearId == expected.Weapons.Single().LoadedGearId
                    && savedAmmo.Weapons.Single().LoadedRounds == expected.Weapons.Single().LoadedRounds
                    && savedAmmo.Inventory.Single().GearId == ammunitionId
                    && savedAmmo.Inventory.Single().TotalRounds == expected.Inventory.Single().TotalRounds
                    && savedAmmo.Inventory.Single().AvailableRounds == expected.Inventory.Single().AvailableRounds
                    && Operations() == count + conditionOperations && Transfers() == count
                    && coordinator.State.SavedRevision == recoveryEntry!.Runner.SavedRevision + 1
                    && coordinator.State.ContentRevision == coordinator.State.SavedRevision && !coordinator.State.IsDirty,
                    "saved-ammunition-readback-mismatch");
                if (stunCondition)
                {
                    Check(readback!.Session!.Canonical is { Stun: 1, Physical: 0 }
                        && readback.Session.Live == readback.Session.Canonical
                        && SessionAmmunitionSettlementRules5712.SameQuantities(readback.Session.LiveAmmunition, savedAmmo),
                        "stun-saved-condition-ammunition-mismatch");
                    string saved = await SavedAsync();
                    string receipts = FreshLedger();
                    var savedFiles = CompletionFiles(runtime);
                    // A consumed review must not issue another canonical save.
                    var repeated = await MeasureAsync($"checkpoint-{count}-consumed-review", () =>
                        coordinator.ConfirmRecoveryConditionTransferAsync(transfer!, () => true, default));
                    var freshEntry = coordinator.CaptureNaturalRecoveryEntry();
                    Check(freshEntry is not null, "stun-fresh-recovery-entry-unavailable");
                    var fresh = await MeasureAsync($"checkpoint-{count}-fresh-readback", () =>
                        coordinator.LoadNaturalRecoveryAsync(freshEntry!, () => true, default));
                    Check(repeated is null && fresh is { Pending: null, TransferPending: null,
                            Session: { Blocker: null, NeedsTransfer: false, AmmunitionCheckpointPending: false } }
                        && fresh.Session.Canonical is { Stun: 1, Physical: 0 }
                        && fresh.Session.Live == fresh.Session.Canonical
                        && SessionAmmunitionSettlementRules5712.SameQuantities(fresh.Session.CanonicalAmmunition, expected)
                        && SessionAmmunitionSettlementRules5712.SameQuantities(fresh.Session.LiveAmmunition, expected)
                        && new FileSessionLedgerStore(runtime.StateDirectory).Inspect(owner.Owner, runtime.Id.Value,
                            reader => reader!.ReadOperations().Count == count + 1 && reader.ReadConditionTransfers().Count == count)
                        && coordinator.State.SavedRevision == revision + 1
                        && FreshLedger() == receipts && await SavedAsync() == saved,
                        "stun-checkpoint-replayed-or-fresh-store-mismatch");
                    AssertCompletionFilesUnchanged(runtime, savedFiles);
                    Console.WriteLine($"PASS armed-play-stun code=checkpoint-{count}-one-save-no-replay; managed-maui-only");
                }
                return savedAmmo!;
            }

            Progress("ammunition-checkpoint");
            var savedAmmo = await CheckpointAsync(reloadExpected, 1);
            Console.WriteLine("PASS armed-play-manual code=ammunition-checkpoint-readback; managed-maui-only");

            string? savedBeforeReopen = stunCondition ? await SavedAsync() : null;
            string? receiptsBeforeReopen = stunCondition ? FreshLedger() : null;

            Progress("compact-fire-review-cancel");
            panel = null;
            try
            {
                var page = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.Playtime);
                Attach(page);
                application.Window.Page = new NavigationPage(page);
                panel = Field<Sr5LocalPlayPanel>(page, "_durablePlay");
                await ui.DrainDispatchedAsyncVoidAsync();
                Check(await MeasureAsync("play-reopen", () => panel.AppearAsync(CancellationToken.None,
                    offerEarlyEdgeReview: false)), "saved-play-reentry-unavailable");
                await ui.DrainDispatchedAsyncVoidAsync();
                var presenter = Field<Sr5LocalPlayPresenter>(panel, "_presenter");
                Console.WriteLine("INFO armed-play-manual stage=saved-projection; " + ArmedPlayRefusal(presenter));
                var frame = presenter.Screen.Frame;
                Check(frame is not null && presenter.IsCurrent(frame) && frame.Context.Owner == owner
                    && frame.Context.CleanSaved && frame.Snapshot.BaseCharacterVersion.RulesetId == "sr5",
                    "saved-play-context-mismatch");
                if (stunCondition)
                {
                    CheckStun(frame, "stun-reopened-condition-mismatch");
                    Check(frame!.Snapshot.Play!.Ammunition is { Weapons.Count: 1, Inventory.Count: 1 } reopened
                        && reopened.Weapons.Single().LoadedRounds == 3
                        && reopened.Inventory.Single().AvailableRounds == 7 && reopened.Inventory.Single().TotalRounds == 10
                        && Operations() == 2 && Transfers() == 1
                        && FreshLedger() == receiptsBeforeReopen && await SavedAsync() == savedBeforeReopen,
                        "stun-reopen-quantities-or-no-replay-mismatch");
                    await CheckFreshStunPlayAsync(frame, "stun-reopened-fresh-read");
                    Console.WriteLine("PASS armed-play-stun code=reopened-stun-1-physical-0-loaded-3-stock-7; managed-maui-only");
                }
                var unprovedFire = frame!.Actions.Where(action => action.EventType == SessionPlayEventTypes.WeaponFire)
                    .Select(action => "sr5-local-play-" + action.Id).ToHashSet();
                Check(!IssuedElements(page).OfType<Button>().Any(button => button.AutomationId is not null
                    && unprovedFire.Contains(button.AutomationId)), "unrequested-equipment-exposed-compact-fire");
                await LoadEquipment(page, panel, presenter, frame);
                var equipment = Field<CharacterWeaponsSection>(panel, "_quickWeapons");
                var weapon = frame!.Snapshot.Play!.Weapons.Single();
                Check(equipment is { Weapons.Count: 1 } && equipment.Weapons.Single().Equipped
                    && Guid.Parse(equipment.Weapons.Single().Guid) == weaponId
                    && Equals(Field<object>(panel, "_quickWeaponsContext"), frame.Context)
                    && weapon.Identity.WeaponId == weaponId && weapon.AmmoRemaining == savedAmmo!.Weapons.Single().LoadedRounds
                    && weapon.AmmoRemaining > 0, "saved-loaded-equipped-weapon-mismatch");
                void CheckOverview()
                {
                    var overview = Control<Element>(page, "sr5-local-play-overview");
                    var labels = IssuedElements(overview).OfType<Label>().Where(label => label.AutomationId?.StartsWith(
                        "sr5-local-play-overview-ammo-", StringComparison.Ordinal) == true).ToArray();
                    Check(labels.Length == 1 && labels[0].IsVisible
                        && labels[0].Text == Sr5LocalPlayDisplayText.Loaded(weapon.DisplayName, weapon.AmmoRemaining)
                        && !IssuedElements(page).Any(e => e.AutomationId is "sr5-local-play-overview-no-ammo" or "sr5-local-play-note"),
                        "compact-ammunition-display-mismatch");
                }
                CheckOverview();
                var actions = frame.Actions.Where(action => action.EventType == SessionPlayEventTypes.WeaponFire)
                    .ToDictionary(action => "sr5-local-play-" + action.Id);
                var fire = IssuedElements(page).OfType<Button>().SingleOrDefault(button =>
                    button.AutomationId is not null && actions.ContainsKey(button.AutomationId));
                Check(fire is not null && fire.IsEnabled
                    && Guid.Parse(actions[fire.AutomationId!].Payload["weaponId"].StringValue!) == weaponId,
                    "compact-fire-action-unavailable");
                string State() => JsonSerializer.Serialize(new
                {
                    Context = presenter.Screen.Frame?.Context, Snapshot = presenter.Screen.Frame?.Snapshot,
                    Persistence = ArmedPlayPersistence(runtime, owner), Transfers = Transfers()
                });
                string before = State();
                var files = CompletionFiles(runtime);
                string fireId = fire!.AutomationId!;
                var expectedFire = Sr5LocalPlayDisplayText.Fire(weapon.DisplayName,
                    CharacterWeaponFireMode.SingleShot, 1, rounds, rounds - 1);
                Check(fire.Text == Sr5CareerFlowStrings.Format("Review {0}", expectedFire),
                    "compact-single-shot-label-mismatch");
                if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "en" or "iv")
                    Check(expectedFire.Contains(" · 1 round · ", StringComparison.Ordinal), "singular-round-label-mismatch");

                void CheckSingleShotReview(SessionPlayAmmunitionReview5701 current)
                {
                    var request = current.Request.Events.Single();
                    var loaded = current.Before.Weapons.Single();
                    var stock = current.Before.Inventory.Single();
                    var gun = current.After.Weapons.Single();
                    var ammo = current.After.Inventory.Single();
                    Check(request.EventType == SessionPlayEventTypes.WeaponFire
                        && Guid.Parse(request.Payload["weaponId"].StringValue!) == weaponId
                        && request.Payload["mode"].StringValue == nameof(CharacterWeaponFireMode.SingleShot)
                        && JsonSerializer.Serialize(current.Before) == JsonSerializer.Serialize(frame.Snapshot.Play!.Ammunition)
                        && loaded.WeaponId == weaponId && loaded.LoadedGearId == ammunitionId && loaded.LoadedRounds == rounds
                        && stock.GearId == ammunitionId && stock.AvailableRounds == purchasedRounds - rounds
                        && stock.TotalRounds == purchasedRounds
                        && gun.WeaponId == weaponId && gun.LoadedRounds == rounds - 1
                        && gun.LoadedGearId == ammunitionId
                        && ammo.GearId == ammunitionId && ammo.AvailableRounds == purchasedRounds - rounds
                        && ammo.TotalRounds == purchasedRounds - 1,
                        "single-shot-quantity-or-source-mismatch");
                    var displayedGun = Control<Label>(page, "sr5-local-play-ammo-reviewed-loaded");
                    var displayedAmmo = Control<Label>(page, "sr5-local-play-ammo-reviewed-inventory");
                    Check(displayedGun.IsVisible && displayedAmmo.IsVisible
                        && displayedGun.Text == Sr5LocalPlayDisplayText.LoadedReview(
                            $"{gun.DisplayName} [{weaponId.ToString("N")[..8]}]", rounds, rounds - 1)
                        && displayedAmmo.Text == Sr5LocalPlayDisplayText.InventoryReview(
                            $"{ammo.DisplayName} [{ammunitionId.ToString("N")[..8]}]", ammo.AvailableRounds,
                            ammo.AvailableRounds, (int)purchasedRounds, (int)purchasedRounds - 1),
                        "single-shot-visible-ammunition-mismatch");
                }

                async Task<SessionPatchRequest> ReviewAndCancelAsync()
                {
                    await Click(page, fireId);
                    var review = presenter.Screen.AmmunitionReview5706;
                    Check(review is not null, "actual-fire-review-unavailable");
                    CheckSingleShotReview(review!);
                    Check(presenter.Screen.Pending is null && presenter.Screen.CommittedActionSnapshot is null && State() == before,
                        "fire-review-spent-ammunition-or-changed-ledger");
                    AssertCompletionFilesUnchanged(runtime, files);
                    Check(Control<Button>(page, "sr5-local-play-ammo-confirm").IsEnabled, "fire-review-confirm-unavailable");
                    await Click(page, "sr5-local-play-ammo-cancel");
                    Check(presenter.Screen.AmmunitionReview5706 is null && presenter.Screen.Pending is null
                        && presenter.Screen.CommittedActionSnapshot is null && presenter.IsCurrent(frame) && State() == before
                        && Operations() == 1 + conditionOperations && Transfers() == 1,
                        "fire-cancel-changed-quantities-ledger-or-saved-bytes");
                    AssertCompletionFilesUnchanged(runtime, files);
                    CheckOverview();
                    Check(Control<Button>(page, fireId).IsEnabled
                        && !IssuedElements(page).Any(e => e.AutomationId == "sr5-local-play-ammo-confirm"),
                        "fire-cancel-did-not-restore-compact-action");
                    Check(account.Owner.Capture() == owner && account.Requests == 0, "guest-owner-or-provider-request-changed");
                    return review!.Request;
                }

                var first = await ReviewAndCancelAsync();
                Console.WriteLine("PASS armed-play-manual code=manual-gear-reload-checkpoint-fire-cancel-unchanged; managed-maui-only");
                // Stay on the same display. Click resolves the freshly rendered button.
                Progress("compact-fire-review-again");
                var second = await ReviewAndCancelAsync();
                Check(!string.IsNullOrEmpty(first.OperationId) && !string.IsNullOrEmpty(second.OperationId)
                    && first.OperationId != second.OperationId
                    && first.Events.Single().EventId != second.Events.Single().EventId,
                    "fire-reused-cancelled-intent");
                Console.WriteLine("PASS armed-play-manual code=fresh-second-fire-cancel-unchanged; managed-maui-only");

                Progress("compact-third-fire-confirm");
                using var fireAlerts = new IssuedPageAlerts(page, application.Window, confirm: args => args.SetResult(true));
                var reloadOperation = ledger.Inspect(owner.Owner, runtime.Id.Value,
                    reader => reader!.ReadOperations().Single(operation => operation.Intent.OperationId == reloadOperationId));
                string reloadReceipt = JsonSerializer.Serialize(reloadOperation);
                string reloadTransfer = ledger.Inspect(owner.Owner, runtime.Id.Value,
                    reader => JsonSerializer.Serialize(reader!.ReadConditionTransfers().Single()));
                string savedBeforeFire = await SavedAsync();
                await Click(page, fireId);
                var third = presenter.Screen.AmmunitionReview5706;
                Check(third is not null && !string.IsNullOrEmpty(third.Request.OperationId)
                    && third.Request.OperationId != first.OperationId && third.Request.OperationId != second.OperationId
                    && third.Request.Events.Single().EventId != first.Events.Single().EventId
                    && third.Request.Events.Single().EventId != second.Events.Single().EventId,
                    "fresh-third-fire-review-unavailable");
                CheckSingleShotReview(third!);
                Check(State() == before && presenter.Screen.Pending is null
                    && presenter.Screen.CommittedActionSnapshot is null, "third-fire-review-mutated-state");
                AssertCompletionFilesUnchanged(runtime, files);
                await MeasureActionAsync("fire-confirm", () => Click(page, "sr5-local-play-ammo-confirm"));
                var fired = presenter.Screen.Frame;
                var operations = ledger.Inspect(owner.Owner, runtime.Id.Value,
                    reader => reader!.ReadOperations().ToArray());
                var fireOperation = operations.SingleOrDefault(operation => operation.Intent.OperationId == third!.Request.OperationId);
                var journal = Field<Sr5LocalPlayJournal>(coordinator, "_localPlayJournal");
                Check(fireAlerts.Messages.Count == 1 && presenter.Screen.Pending is null
                    && presenter.Screen.AmmunitionReview5706 is null && fired is not null && presenter.IsCurrent(fired)
                    && fired.Context.Owner == owner && fired.Context.CleanSaved
                    && JsonSerializer.Serialize(fired.Snapshot.Play!.Ammunition) == JsonSerializer.Serialize(third!.After)
                    && fired.Snapshot.Play.Weapons.Single().AmmoRemaining == third.After.Weapons.Single().LoadedRounds
                    && operations.Length == 2 + conditionOperations && Transfers() == 1
                    && JsonSerializer.Serialize(operations.Single(operation => operation.Intent.OperationId == reloadOperation.Intent.OperationId)) == reloadReceipt
                    && fireOperation is not null && fireOperation.Intent.PayloadDigest == third.PayloadDigest
                    && JsonSerializer.Serialize(fireOperation.Intent.Events) == JsonSerializer.Serialize(third.Request.Events)
                    && fireOperation.Result is { Failure: null, Snapshot: not null }
                    && JsonSerializer.Serialize(fireOperation.Result.Snapshot.Play!.Ammunition) == JsonSerializer.Serialize(third.After)
                    && journal.ReadPending(owner.Owner.NormalizedValue, runtime.Id.Value) is null
                    && await SavedAsync() == savedBeforeFire && account.Owner.Capture() == owner && account.Requests == 0,
                    "third-fire-exactly-once-journal-unverified");
                if (stunCondition)
                {
                    CheckStun(fired, "stun-fire-changed-condition");
                    await CheckFreshStunPlayAsync(fired!, "stun-after-fire-fresh-read");
                }
                Console.WriteLine("PASS armed-play-manual code=fresh-third-fire-confirmed-once; managed-maui-only");

                panel.Disappear();
                panel = null;
                Progress("fire-ammunition-checkpoint");
                await CheckpointAsync(third!.After, 2);
                string freshSaved = await SavedAsync();
                Check(ledger.Inspect(owner.Owner, runtime.Id.Value, reader => reader!.ReadConditionTransfers()
                        .Count(receipt => JsonSerializer.Serialize(receipt) == reloadTransfer)) == 1
                    && JsonSerializer.Serialize(ledger.Inspect(owner.Owner, runtime.Id.Value,
                        reader => reader!.ReadOperations().ToArray())) == JsonSerializer.Serialize(operations)
                    && journal.ReadPending(owner.Owner.NormalizedValue, runtime.Id.Value) is null
                    && freshSaved != savedBeforeFire
                    && account.Owner.Capture() == owner && coordinator.State.DisplayOwnerContext == owner && account.Requests == 0,
                    "fire-checkpoint-fresh-store-readback-mismatch");
                Console.WriteLine("PASS armed-play-manual code=third-fire-checkpoint-fresh-store-readback; managed-maui-only");
            }
            finally { panel?.Disappear(); }

            async Task SaveOrdinaryGearAsync()
            {
                Progress("confirm-ordinary-gear");
                var ordinaryGear = runtime.Services.GetRequiredService<ICharacterCreationGearService>();
                var state = ordinaryGear.Load(new(runtime.Id));
                Check(state.Outcome == CharacterCreationGearOutcomes.Available
                    && state.Value is { CanEdit: true }, "ordinary-gear-unavailable");
                var option = state.Value!.Authority.Options.SingleOrDefault(row => row.OptionId == ordinaryGearId);
                Check(option is not null && option.Name == "Micro-Transceiver"
                    && option.SourceId == Guid.Parse("d1fca845-ae01-4b39-a176-1506da699e0e")
                    && option.IsSelectable && option.PricingIsExact && option.AvailabilityIsExact
                    && option.Blockers.Count == 0, "ordinary-gear-option-unavailable");
                CharacterCreationGearSelection[] basket = [new(ordinaryGearId, 2)];
                var files = CompletionFiles(runtime);
                var review = ordinaryGear.Preview(new(state.Value.Binding, basket));
                Check(review.Outcome == CharacterCreationGearOutcomes.Available
                    && review.Value is { CanConfirm: true } && review.Value.Blockers.Count == 0,
                    "ordinary-gear-review-unavailable");
                var preview = review.Value!;
                Check(preview.After.Lines is { Count: 1 }
                    && preview.After.Lines[0].OptionId == ordinaryGearId
                    && preview.After.Lines[0].Quantity == 2 && preview.After.Lines[0].TotalCost == 200
                    && preview.BudgetAfter.IsExact && preview.BudgetAfter.BasketCost == 200
                    && preview.BudgetAfter.Overspend == 0,
                    "ordinary-gear-quote-unverified");
                mixedStartingNuyen = preview.BudgetAfter.TotalStartingNuyen;
                Check(preview.BudgetAfter.RemainingNuyen == mixedStartingNuyen - 200,
                    "ordinary-gear-budget-unverified");
                AssertCompletionFilesUnchanged(runtime, files);
                var confirmed = ordinaryGear.Confirm(new(preview.Binding, basket, preview.PreviewDigest,
                    "manual-armed-mixed-gear", true));
                Check(confirmed.Outcome == CharacterCreationGearOutcomes.Applied
                    && confirmed.Value is not null && confirmed.Value.PreviewDigest == preview.PreviewDigest
                    && confirmed.Value.LineCount == 1 && confirmed.Value.BasketCost == 200,
                    "ordinary-gear-receipt-unverified");
                beforeLoadout = store.Get(runtime.Id).Value!;
                var savedGear = ordinaryGear.Load(new(runtime.Id));
                ordinaryGearDraftDigest = confirmed.Value!.DraftDigest;
                Check(beforeLoadout.ContentRevision == initial.ContentRevision + 1
                    && beforeLoadout.SavedRevision == beforeLoadout.ContentRevision
                    && beforeLoadout.Document.Content == initial.Document.Content
                    && beforeLoadout.Document.AuxiliaryState.CharacterCreationGearReceipts is { Count: 1 }
                    && beforeLoadout.Document.AuxiliaryState.CharacterCreationGearReceipts[0].Receipt.ReceiptDigest
                        == confirmed.Value.ReceiptDigest
                    && savedGear.Outcome == CharacterCreationGearOutcomes.Available
                    && savedGear.Value?.PendingDraft is { } savedDraft
                    && savedDraft.DraftDigest == ordinaryGearDraftDigest
                    && savedDraft.Lines is { Count: 1 }
                    && savedDraft.Lines[0].OptionId == ordinaryGearId
                    && savedDraft.Lines[0].Quantity == 2
                    && savedDraft.Lines[0].TotalCost == 200,
                    "ordinary-gear-save-unverified");
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                Check(coordinator.State.DisplayOwnerContext == owner && !coordinator.State.IsDirty
                    && coordinator.State.ContentRevision == beforeLoadout.ContentRevision
                    && coordinator.State.SavedRevision == beforeLoadout.SavedRevision,
                    "ordinary-gear-display-stale");
            }
        }));
    }

    private static int ManualArmedPlayGearSelectionIndex(
        (CharacterCareerGearPurchaseCatalogRow Row, bool Available)[] rows, CharacterCareerGearPurchaseCatalogRow expected)
    {
        var matches = rows.Select((item, index) => (item.Row, item.Available, Index: index))
            .Where(item => ReferenceEquals(item.Row, expected)).ToArray();
        return matches is [{ Available: true } match] ? match.Index : -1;
    }

    private static void VerifyManualArmedPlayGearSelection(CharacterCareerGearPurchaseCatalogRow expected,
        CharacterCareerGearPurchaseCatalogRow other)
    {
        Require(ManualArmedPlayGearSelectionIndex([(other, true), (expected, true)], expected) == 1
            && ManualArmedPlayGearSelectionIndex(Enumerable.Repeat((other, true), 41)
                .Append((expected, true)).ToArray(), expected) == 41
            && ManualArmedPlayGearSelectionIndex([(other, true)], expected) == -1
            && ManualArmedPlayGearSelectionIndex([(expected, false)], expected) == -1
            && ManualArmedPlayGearSelectionIndex([(expected, true), (expected, true)], expected) == -1,
            "SETUP: manual ammunition selection must require one available exact catalog identity, not the first row.");
    }

    private static string ManualArmedPlayControlId(string id) => id switch
    {
        "sr5-career-gear-search" or "sr5-career-gear-find" or "sr5-career-gear-next"
            or "sr5-career-gear-select-0" or "sr5-career-gear-ammunition-category"
            or "sr5-career-gear-quantity" or "sr5-career-gear-preview" or "sr5-career-gear-confirm"
            or "creation-loadout-type" or "creation-loadout-preview" or "creation-loadout-confirm"
            or "sr5-local-play-overview" or "sr5-local-play-overview-ammo-unavailable"
            or "sr5-local-play-equipment-load" or "sr5-local-play-ammo-choice" or "sr5-local-play-ammo-rounds"
            or "sr5-local-play-ammo-reviewed-loaded" or "sr5-local-play-ammo-reviewed-inventory"
            or "sr5-local-play-ammo-confirm" or "sr5-local-play-ammo-cancel" => id,
        _ when id.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) => "sr5-career-gear-select",
        _ when id.StartsWith("creation-loadout-category-", StringComparison.Ordinal) => "creation-loadout-category",
        _ when id.StartsWith("creation-loadout-add-", StringComparison.Ordinal) => "creation-loadout-add",
        // Dynamic creation/Play identities must never enter diagnostic output.
        _ => "unlisted-control"
    };

    private static async Task ManualArmedPlayUiAsync(IssuedPageUiContext ui, Action action,
        bool startsAsyncVoid, string stage, NativePageBase? page = null)
    {
        string guard = "drain-before-entry";
        try
        {
            // Navigation can leave real async-void work queued. Join it before
            // BeginAsyncVoid's exclusive admission, as hot-reentry does before
            // its first click. Never retry an action.
            await ui.DrainDispatchedAsyncVoidAsync();
            guard = "page-work-before-entry";
            if (page is not null) await JoinIssuedPageAsync(page.JoinPageWorkAsync());
            await ui.DrainDispatchedAsyncVoidAsync();
            guard = "callback-entry";
            if (startsAsyncVoid) await JoinIssuedPageAsync(ui.BeginAsyncVoid(action));
            else action(); // Category and basket edits have synchronous handlers.
            guard = "drain-after-entry";
            await ui.DrainDispatchedAsyncVoidAsync();
            // Catalog Find deliberately ends its async-void handler before the
            // background presentation is published. Drain alone cannot join it.
            guard = "page-work-after-entry";
            if (page is not null) await JoinIssuedPageAsync(page.JoinPageWorkAsync());
            guard = "drain-after-page-work";
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        catch (Exception error)
        {
            // Only fixed codes and pump predicates cross this boundary. The
            // outer armed-Play wrapper still sanitizes the original exception.
            Console.WriteLine("FAIL armed-play-manual stage=" + ArmedPlayDiagnosticCode(stage)
                + "; guard=" + guard + "; code=" + ManualArmedPlayUiGuardCode(error)
                + "; ui-context=" + ReferenceEquals(SynchronizationContext.Current, ui)
                + "; ui-thread=" + !ui.IsDispatchRequired);
            throw;
        }
    }

    private static string ManualArmedPlayUiGuardCode(Exception error) => error switch
    {
        InvalidOperationException when error.Message.StartsWith(
            "SETUP: overlapping or off-context async-void admission (", StringComparison.Ordinal) => "async-void-admission",
        InvalidOperationException when error.Message == "SETUP: callback was not an actual async-void page entry." => "async-void-entry",
        InvalidOperationException when error.Message == "SETUP: drain must run on the managed UI pump." => "ui-drain-context",
        IssuedPageUnjoinedException => "page-callback-unjoined",
        _ => "ui-stage-failed"
    };

    private sealed class ManualArmedPlayWorkPage(RunnerSessionCoordinator coordinator) : NativePageBase(coordinator)
    {
        internal void Track(Task work) => TrackPageWork(work);
        protected override void Refresh() { }
    }

    private static async Task VerifyManualArmedPlayUiFixtureAsync(IssuedPageUiContext ui,
        RunnerSessionCoordinator coordinator)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool priorJoined = false;
        async void PriorNotification()
        {
            await release.Task;
            priorJoined = true;
        }
        Task prior = ui.BeginAsyncVoid(PriorNotification);
        ui.Dispatch(() => release.SetResult());
        int synchronousClicks = 0;
        await ManualArmedPlayUiAsync(ui, () =>
        {
            Require(priorJoined, "SETUP: manual UI entry overlapped an earlier notification.");
            synchronousClicks++;
        }, startsAsyncVoid: false, stage: "fixture-synchronous-entry");
        await JoinIssuedPageAsync(prior);
        Require(synchronousClicks == 1, "SETUP: manual synchronous UI entry was repeated.");

        int asynchronousClicks = 0;
        bool dispatchedJoined = false;
        async void DispatchedNotification()
        {
            await Task.Yield();
            dispatchedJoined = true;
        }
        async void AsynchronousClick()
        {
            asynchronousClicks++;
            await Task.Yield();
            ui.Dispatch(DispatchedNotification);
        }
        await ManualArmedPlayUiAsync(ui, AsynchronousClick,
            startsAsyncVoid: true, stage: "fixture-asynchronous-entry");
        Require(asynchronousClicks == 1 && dispatchedJoined,
            "SETUP: manual asynchronous UI entry was repeated or left dispatched work unjoined.");

        // A faulted tracked task is deterministic: the callback itself succeeds,
        // but the UI boundary must still observe page work before the next click.
        var workPage = new ManualArmedPlayWorkPage(coordinator);
        int trackedClicks = 0;
        var trackedFailure = new InvalidOperationException("private fixture detail");
        async void TrackedClick()
        {
            trackedClicks++;
            await Task.Yield();
            workPage.Track(Task.FromException(trackedFailure));
        }
        bool trackedObserved = false;
        using var diagnostic = new StringWriter(CultureInfo.InvariantCulture);
        var originalOutput = Console.Out;
        try
        {
            // Capture this deliberately failing fixture so a successful run does
            // not emit a false FAIL, and prove that its private detail stays out.
            Console.SetOut(diagnostic);
            await ManualArmedPlayUiAsync(ui, TrackedClick, startsAsyncVoid: true,
                stage: "fixture-tracked-work", page: workPage);
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, trackedFailure)) { trackedObserved = true; }
        finally { Console.SetOut(originalOutput); }
        Require(trackedObserved && trackedClicks == 1
            && diagnostic.ToString().Contains("guard=page-work-after-entry", StringComparison.Ordinal)
            && !diagnostic.ToString().Contains("private fixture detail", StringComparison.Ordinal),
            "SETUP: manual UI must join tracked page work without repeating the click.");

        Require(ManualArmedPlayControlId("sr5-career-gear-find") == "sr5-career-gear-find"
            && ManualArmedPlayControlId("sr5-career-gear-select-private fixture detail") == "sr5-career-gear-select"
            && ManualArmedPlayControlId("private fixture detail") == "unlisted-control",
            "SETUP: manual control diagnostics must contain only fixed identifiers.");

        Require(ManualArmedPlayUiGuardCode(new InvalidOperationException(
                "SETUP: overlapping or off-context async-void admission (private fixture detail)")) == "async-void-admission"
            && ManualArmedPlayUiGuardCode(new InvalidOperationException(
                "SETUP: callback was not an actual async-void page entry.")) == "async-void-entry"
            && ManualArmedPlayUiGuardCode(new InvalidOperationException(
                "SETUP: drain must run on the managed UI pump.")) == "ui-drain-context"
            && ManualArmedPlayUiGuardCode(new InvalidOperationException("private fixture detail")) == "ui-stage-failed",
            "SETUP: manual UI guard diagnostics must return fixed codes only.");
    }
}
