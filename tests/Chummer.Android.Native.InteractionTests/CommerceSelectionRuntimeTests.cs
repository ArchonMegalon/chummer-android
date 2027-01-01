using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Storage;

internal static class CommerceSelectionRuntimeTests
{
    public static void VerifyProductionOwnerStores()
    {
        // This is the real production adapter and Core store, not the catalog
        // fake below. Equal IDs in two owner namespaces must never alias.
        using var state = new CommerceTestDirectory();
        var store = new FileWorkspaceStore(state.Path);
        var owners = new AfterRunAuthorityHarness.ControlledLinkedOwner();
        var linked = new OwnerScope("commerce-owner-a");
        var id = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
        const string localXml = "<character><name>Local synthetic runner</name></character>";
        const string linkedXml = "<character><name>Linked synthetic runner</name></character>";
        Require(store.CreateWorkspaceDocument(id, new(localXml, "sr5")).Success, "Local fixture failed.");
        Require(store.CreateWorkspaceDocument(linked, id, new(linkedXml, "sr5")).Success, "Linked fixture failed.");
        owners.Set(linked);
        using var provider = new ServiceCollection()
            .AddSingleton<IWorkspaceStore>(store)
            .AddSingleton<IOwnerContextAccessor>(owners)
            .AddSingleton<IOwnerContextLeaseAccessor>(owners)
            .AddSingleton<CareerCommerceOwnerAdmission>()
            .AddSingleton<AndroidSr5CareerCyberwareWorkspaceStore>()
            .AddSingleton<AndroidSr5CareerCustomDrugWorkspaceStore>()
            .BuildServiceProvider();
        var admission = provider.GetRequiredService<CareerCommerceOwnerAdmission>();
        var cyberStore = provider.GetRequiredService<AndroidSr5CareerCyberwareWorkspaceStore>();
        var drugStore = provider.GetRequiredService<AndroidSr5CareerCustomDrugWorkspaceStore>();
        Reject(() => cyberStore.Read(id));
        Reject(() => drugStore.Read(id));
        OwnerContextStamp firstOwner = owners.Capture();
        Require(admission.TryEnter(owners.Capture(), id, out var lease), "Owner fixture lease unavailable.");
        Sr5CareerCyberwareWorkspaceSnapshot oldCyber;
        Sr5CareerCustomDrugWorkspaceSnapshot oldDrug;
        using (lease)
        {
            var cyber = cyberStore.Read(id);
            var drug = drugStore.Read(id);
            Require(cyber?.Document.Content == linkedXml && drug?.Document.Content == linkedXml,
                "Production commerce adapters read LocalSingleUser despite an admitted linked owner with the same workspace ID.");
            oldCyber = cyber!;
            oldDrug = drug!;
            Require(!admission.TryEnter(firstOwner, id, out _), "Nested non-reentrant owner lease admitted.");
            Reject(() => cyberStore.Read(new("another-workspace")));
            Task.Run(() => Reject(() => drugStore.Read(id))).GetAwaiter().GetResult();
            Require(cyberStore.ReplaceAndCheckpoint(cyber!, linkedXml.Replace("Linked", "Changed")).Applied,
                "Scoped Cyberware CAS failed.");
            Require(drugStore.ReplaceAndCheckpoint(drugStore.Read(id)!, linkedXml).Applied,
                "Scoped drug CAS failed.");
        }
        Require(store.Get(id).Value!.Document.Content == localXml, "Scoped CAS modified the local runner.");
        var reopened = new FileWorkspaceStore(state.Path);
        Require(reopened.Get(linked, id).Value is { ContentRevision: 3, SavedRevision: 3 } persisted
            && persisted.Document.Content == linkedXml && reopened.Get(id).Value!.Document.Content == localXml,
            "Scoped writes failed exact save/reopen or changed another owner.");
        owners.Set(OwnerScope.LocalSingleUser);
        Require(admission.TryEnter(owners.Capture(), id, out lease), "Trusted local lease failed.");
        using (lease)
        {
            Require(cyberStore.Read(id)?.Document.Content == localXml && drugStore.Read(id)?.Document.Content == localXml,
                "Trusted local route stopped reading legacy workspace.");
            Require(drugStore.ReplaceAndCheckpoint(drugStore.Read(id)!, localXml).Applied,
                "Trusted local atomic checkpoint failed.");
        }
        var other = new OwnerScope("commerce-owner-b");
        Require(store.CreateWorkspaceDocument(other, id, new(linkedXml, "sr5")).Success, "Owner B fixture failed.");
        owners.Set(other);
        Require(admission.TryEnter(owners.Capture(), id, out lease), "Owner B lease failed.");
        using (lease)
        {
            Reject(() => cyberStore.ReplaceAndCheckpoint(oldCyber, localXml));
            Reject(() => drugStore.ReplaceAndCheckpoint(oldDrug, localXml));
        }
        owners.Set(linked);
        Require(!admission.TryEnter(firstOwner, id, out _), "Owner ABA admitted a stale stamp.");
        Require(admission.TryEnter(owners.Capture(), id, out lease), "Restored owner lease failed.");
        using (lease)
        {
            Reject(() => cyberStore.ReplaceAndCheckpoint(oldCyber, localXml));
            Reject(() => drugStore.ReplaceAndCheckpoint(oldDrug, localXml));
        }
        Require(owners.ActiveLeases == 0, "Production stores leaked owner lease.");
        VerifyProductionDrafts(admission, owners, id, linked, other);
        Console.WriteLine("PASS production commerce owner-store isolation.");
    }

    private static void VerifyProductionDrafts(CareerCommerceOwnerAdmission admission,
        AfterRunAuthorityHarness.ControlledLinkedOwner owners, CharacterWorkspaceId id,
        OwnerScope linked, OwnerScope other)
    {
        IPreferences previous = Preferences.Default;
        var settings = new AfterRunAuthorityHarness.RuntimePreferences();
        MethodInfo setter = typeof(Preferences).GetMethod("SetDefault", BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic)!;
        setter.Invoke(null, [settings]);
        try
        {
            var cyberStore = new PreferencesSr5CareerCyberwarePurchaseCheckpointStore(admission);
            var drugStore = new PreferencesSr5CareerCustomDrugRecipeCheckpointStore(admission);
            Reject(() => cyberStore.Read(id));
            Reject(() => drugStore.Clear(id));
            string digest = new('a', 64);
            var cyber = new Sr5CareerCyberwarePurchaseCheckpoint(Sr5CareerCyberwarePurchaseSchemas.CheckpointV1,
                id, 1, digest, digest, Sr5CareerCyberwarePurchaseService.EmptySelection,
                Sr5CareerCyberwarePurchasePhase.Editing, null, null);
            var drug = new Sr5CareerCustomDrugRecipeCheckpoint(Sr5CareerCustomDrugRecipeSchemas.CheckpointV1,
                id, 1, digest, digest, digest, Sr5CareerCustomDrugRecipeService.EmptySelection,
                Sr5CareerCustomDrugRecipePhase.Editing, null, null);
            owners.Set(OwnerScope.LocalSingleUser);
            Require(admission.TryEnter(owners.Capture(), id, out var scope), "Local draft lease failed.");
            using (scope)
            {
                cyberStore.Write(cyber);
                drugStore.Write(drug);
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.Value))).ToLowerInvariant();
                Require(settings.ContainsKey("chummer.android.sr5-career-cyberware-purchase.v1." + hash)
                    && settings.ContainsKey("chummer.android.sr5-career-custom-drug-recipe.v1." + hash),
                    "Legacy local draft keys changed.");
            }
            owners.Set(linked);
            Require(admission.TryEnter(owners.Capture(), id, out scope), "Linked draft lease failed.");
            using (scope)
            {
                Require(cyberStore.Read(id) is null && drugStore.Read(id) is null, "Linked owner adopted local drafts.");
                cyberStore.Write(cyber with { Selection = cyber.Selection with { MarkupPercent = 42 } });
                drugStore.Write(drug with { Selection = drug.Selection with { Name = "linked draft" } });
            }
            owners.Set(other);
            Require(admission.TryEnter(owners.Capture(), id, out scope), "Other draft lease failed.");
            using (scope)
            {
                Require(cyberStore.Read(id) is null && drugStore.Read(id) is null, "Owner B adopted owner A drafts.");
                cyberStore.Clear(id);
                drugStore.Clear(id);
            }
            owners.Set(linked);
            Require(admission.TryEnter(owners.Capture(), id, out scope), "Linked restore lease failed.");
            using (scope)
            {
                Require(cyberStore.Read(id)?.Selection.MarkupPercent == 42
                    && drugStore.Read(id)?.Selection.Name == "linked draft", "Linked draft failed to restore.");
                string recipeKey = admission.CheckpointKey("chummer.android.sr5-career-custom-drug-recipe.v1.", id);
                using var fixture = new Fixture();
                var recipes = new Sr5CareerCustomDrugRecipeService(fixture, fixture, drugStore);
                var loaded = recipes.Load(id);
                var editing = recipes.UpdateSelection(id, loaded.Selection with
                {
                    Name = "checkpoint recovery fixture",
                    Components = [new(fixture.FoundationId, 1)]
                }).Checkpoint!;
                var reviewed = recipes.Review(id).Checkpoint!;

                // Structural round trips do not claim that an Applied receipt is valid.
                foreach (var checkpoint in new[]
                {
                    editing, reviewed,
                    reviewed with { Phase = Sr5CareerCustomDrugRecipePhase.Applying },
                    reviewed with { Phase = Sr5CareerCustomDrugRecipePhase.Applied },
                    reviewed with { Phase = Sr5CareerCustomDrugRecipePhase.RecoveryUnknown }
                })
                {
                    drugStore.Write(checkpoint);
                    string payload = settings.Get(recipeKey, string.Empty);
                    Require(JsonSerializer.Serialize(drugStore.Read(id)) == payload
                        && settings.Get(recipeKey, string.Empty) == payload,
                        "Reading a structurally bound recipe changed its checkpoint or bytes.");
                }

                (string Name, string Payload)[] damaged =
                [
                    ("empty", ""), ("whitespace", " \r\n\t"), ("null", "null"),
                    ("malformed JSON", "{"), ("non-object", "[]"), ("missing fields", "{}"),
                    ("wrong workspace", JsonSerializer.Serialize(reviewed with { WorkspaceId = new("another-runner") })),
                    ("wrong pending workspace", JsonSerializer.Serialize(reviewed with
                    {
                        WorkspaceId = new("another-runner"), Phase = Sr5CareerCustomDrugRecipePhase.Applying
                    })),
                    ("wrong schema", JsonSerializer.Serialize(reviewed with { SchemaId = "unknown-schema" })),
                    ("unknown phase", JsonSerializer.Serialize(reviewed with { Phase = (Sr5CareerCustomDrugRecipePhase)999 })),
                    ("invalid editing", JsonSerializer.Serialize(reviewed with { Phase = Sr5CareerCustomDrugRecipePhase.Editing })),
                    ("invalid review", JsonSerializer.Serialize(reviewed with { Command = null })),
                    ("null selection", JsonSerializer.Serialize(editing with { Selection = null! })),
                    ("null components", JsonSerializer.Serialize(editing with { Selection = editing.Selection with { Components = null! } })),
                    ("null component", JsonSerializer.Serialize(editing with { Selection = editing.Selection with { Components = [null!] } })),
                    ("malformed Applied", JsonSerializer.Serialize(reviewed with
                    {
                        Phase = Sr5CareerCustomDrugRecipePhase.Applied, Selection = null!
                    }))
                ];
                foreach (var (name, payload) in damaged)
                {
                    settings.Set(recipeKey, payload);
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        var checkpoint = drugStore.Read(id);
                        Require(checkpoint is { Phase: Sr5CareerCustomDrugRecipePhase.RecoveryUnknown,
                                Command: null, Receipt: null }
                            && checkpoint.BelongsTo(id), name + ": damaged recipe acquired checkpoint authority.");
                        var snapshot = recipes.Load(id);
                        Require(snapshot.IsReady && snapshot.IsRecoveryUnknown
                            && snapshot.Notice == Sr5CareerCustomDrugRecipeNotices.RecoveryUnknown
                            && !snapshot.CanReview && !snapshot.CanConfirm && !snapshot.CanUndo && !snapshot.HasAppliedReceipt,
                            name + ": damaged recipe became actionable after load.");
                        Reject(() => recipes.UpdateSelection(id, reviewed.Selection));
                        Reject(() => recipes.Review(id));
                        Reject(() => recipes.Confirm(id));
                        Reject(() => recipes.Undo(id));
                        Reject(() => recipes.Reopen(id));
                        Require(settings.ContainsKey(recipeKey) && settings.Get(recipeKey, string.Empty) == payload,
                            name + ": recovery erased or rewrote the original bytes.");
                        Require(fixture.RuleMutations == 0 && fixture.WorkspaceWrites == 0,
                            name + ": recovery attempted a rule or workspace mutation.");
                    }
                }

                foreach (var phase in new[] { Sr5CareerCustomDrugRecipePhase.Applying, Sr5CareerCustomDrugRecipePhase.RecoveryUnknown })
                {
                    var pending = reviewed with
                    {
                        SchemaId = "damaged-schema", BoundContentRevision = -1,
                        BoundCharacterDigest = null!, Phase = phase,
                        Selection = reviewed.Selection with { Components = [null!, .. reviewed.Selection.Components] }
                    };
                    string payload = JsonSerializer.Serialize(pending);
                    settings.Set(recipeKey, payload);
                    var salvaged = drugStore.Read(id);
                    Require(salvaged is { Phase: Sr5CareerCustomDrugRecipePhase.RecoveryUnknown, BoundContentRevision: 0 }
                        && salvaged.BelongsTo(id) && salvaged.BoundCharacterDigest == string.Empty
                        && salvaged.Selection.Components.SequenceEqual(reviewed.Selection.Components)
                        && JsonSerializer.Serialize(salvaged.Command) == JsonSerializer.Serialize(reviewed.Command)
                        && settings.Get(recipeKey, string.Empty) == payload,
                        "Same-workspace pending recipe lost its safe selection, recovery command, or original bytes.");
                }
                cyberStore.Clear(id);
                drugStore.Clear(id);
                Require(drugStore.Read(id) is null && recipes.Load(id).Checkpoint is null && !settings.ContainsKey(recipeKey),
                    "An actually absent recipe checkpoint became a recovery lock.");
            }
            owners.Set(OwnerScope.LocalSingleUser);
            Require(admission.TryEnter(owners.Capture(), id, out scope), "Local restore lease failed.");
            using (scope)
                Require(cyberStore.Read(id)?.Selection.MarkupPercent == 0
                    && drugStore.Read(id)?.Selection.Name == "", "Linked clearing damaged local drafts.");
        }
        finally { setter.Invoke(null, [previous]); }
        Require(owners.ActiveLeases == 0, "Draft store leaked owner lease.");
        Console.WriteLine("PASS production preference namespaces and legacy local draft preservation.");
    }

    public static async Task RunOwnerActionsAsync()
    {
        foreach (string change in new[] { "owner", "owner-aba", "forged", "draft", "phase", "command" })
        {
            using var fixture = new Fixture();
            fixture.PrepareDrugReview();
            if (change == "command") fixture.Change("phase");
            var cyber = fixture.Coordinator.LoadCareerCyberwarePurchase();
            var drug = fixture.Coordinator.LoadCareerCustomDrugRecipe();
            if (change == "forged") { cyber = cyber with { }; drug = drug with { }; }
            else fixture.Change(change);
            int writes = fixture.Writes;
            Reject(() => fixture.Coordinator.UpdateCareerCyberwarePurchaseSelection(cyber, cyber.Selection));
            Reject(() => fixture.Coordinator.ReviewCareerCyberwarePurchase(cyber));
            Reject(() => fixture.Coordinator.ReopenCareerCyberwarePurchase(cyber));
            Reject(() => fixture.Coordinator.UpdateCareerCustomDrugRecipeSelection(drug, drug.Selection));
            Reject(() => fixture.Coordinator.ReviewCareerCustomDrugRecipe(drug));
            Reject(() => fixture.Coordinator.ReopenCareerCustomDrugRecipe(drug));
            await RejectAsync(() => fixture.Coordinator.ConfirmCareerCyberwarePurchaseAsync(cyber));
            await RejectAsync(() => fixture.Coordinator.UndoCareerCyberwarePurchaseAsync(cyber));
            await RejectAsync(() => fixture.Coordinator.ConfirmCareerCustomDrugRecipeAsync(drug));
            await RejectAsync(() => fixture.Coordinator.UndoCareerCustomDrugRecipeAsync(drug));
            Require(fixture.Writes == writes && fixture.WorkspaceWrites == 0 && fixture.RuleMutations == 0,
                change + ": old rendered action reached a write/commit/undo.");
            Require(fixture.Owners.ActiveLeases == 0, "Rejected action leaked owner lease.");
            if (change is "owner" or "owner-aba")
            {
                var freshCyber = fixture.Coordinator.LoadCareerCyberwarePurchase();
                var freshDrug = fixture.Coordinator.LoadCareerCustomDrugRecipe();
                fixture.Coordinator.UpdateCareerCyberwarePurchaseSelection(freshCyber,
                    freshCyber.Selection with { MarkupPercent = 1 });
                fixture.Coordinator.UpdateCareerCustomDrugRecipeSelection(freshDrug,
                    freshDrug.Selection with { Name = "current account" });
                Require(fixture.Writes == writes + 2 && fixture.WorkspaceWrites == 0,
                    "Fresh current-owner pages stopped accepting draft edits.");
            }
            Console.WriteLine("PASS all commerce gestures rejected: " + change);
        }
        using var mutable = new Fixture();
        mutable.PrepareDrugReview();
        var issued = mutable.Coordinator.LoadCareerCustomDrugRecipe();
        ((CharacterCustomDrugComponentSelection[])issued.Selection.Components)[0] = new(mutable.FoundationId, 2);
        Reject(() => mutable.Coordinator.ReviewCareerCustomDrugRecipe(issued));
        Console.WriteLine("PASS issued component-list mutation rejected.");

        static async Task RejectAsync(Func<Task> action)
        {
            try { await action(); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Stale async commerce action was accepted.");
        }
    }

    private static void VerifyImplantRefunds()
    {
        var binding = new CharacterCareerImplantCommerceBinding("local", true, "local", 1,
            new CharacterWorkspaceId("refund"), 1, 1, "doc", "aux", "catalog", "settings", "source", "runtime");
        var catalog = new CharacterCareerImplantCommerceCatalog(binding, [],
            CharacterCyberwareCommerceRules.MinimumRefundPercentage, CharacterCyberwareCommerceRules.MaximumRefundPercentage,
            CharacterCyberwareCommerceRules.RefundPercentageDecimalPlaces, CharacterCyberwareCommerceRules.DefaultRefundPercentage);
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "de-DE", "en-US" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                Check("2.5", 2.5m);
                Check("2,5", culture == "de-DE" ? 2.5m : null);
                Check("0", 0m);
                Check("9999.99", 9999.99m);
                Check("1,234.50", null);
                Check("1.234,50", null);
                Check("2.5001", null);
                Check("10000", null);
                Check("-1", null);
                Check("", null);
                Require(!CareerImplantCommercePage.TryReadRefund("2.57", catalog with { RefundDecimalPlaces = 1 }, out _)
                    && !CareerImplantCommercePage.TryReadRefund("2.5", catalog with { RefundMaximum = 2m }, out _),
                    "The review must honor the active catalog limits.");
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
        VerifyImplantPresentation(catalog);

        void Check(string text, decimal? expected)
        {
            bool career = CareerImplantCommercePage.TryReadRefund(text, catalog, out decimal reviewed);
            bool editor = CyberwareCommercePage.TryReadPercentage(text, out decimal edited);
            Require(career == expected.HasValue && editor == expected.HasValue
                && (!career || (reviewed == expected && edited == expected
                    && CharacterCyberwareCommerceRules.TryNormalizeRefundPercentage(reviewed, out decimal ratio)
                    && ratio == expected / 100m)),
                $"Incorrect implant refund for '{text}' in {CultureInfo.CurrentCulture.Name}.");
        }
    }

    private static void VerifyImplantPresentation(CharacterCareerImplantCommerceCatalog emptyCatalog)
    {
        var first = new CharacterCareerImplantCommerceRow(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Cat's Eyes", [], []);
        var second = first with { InstanceId = Guid.Parse("11111111-1111-4111-8111-222222222222") };
        var unique = first with { InstanceId = Guid.Parse("33333333-3333-4333-8333-333333333333"), Name = "Data Lock" };
        var catalog = emptyCatalog with { Rows = [second, first, unique] };
        const string known = "Additional Essence loss or sub-centi-Essence rounding needs the full special-attribute authority.";
        const string explanation = "This change is unavailable because its effects on Essence and special attributes cannot be verified for this runner.";
        const string fallback = "This implant action is unavailable. Refresh and review again.";
        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string locale in new[] { "en-US", "de-DE", "es-ES" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                string firstLabel = CareerImplantCommercePage.InstalledLabel(catalog, first);
                string secondLabel = CareerImplantCommercePage.InstalledLabel(catalog, second);
                string expectedFirst = locale switch
                {
                    "de-DE" => "Cat's Eyes · Exemplar 1 von 2",
                    "es-ES" => "Cat's Eyes · Copia 1 de 2",
                    _ => "Cat's Eyes · Copy 1 of 2"
                };
                Require(firstLabel == expectedFirst, locale + ": incorrect localized copy number: " + firstLabel);
                Require(firstLabel.Contains(first.Name, StringComparison.Ordinal) && firstLabel != secondLabel
                    && CareerImplantCommercePage.InstalledLabel(catalog, unique) == unique.Name
                    && !firstLabel.Contains(first.InstanceId!.Value.ToString("D"), StringComparison.Ordinal)
                    && CareerImplantCommercePage.InstalledLabel(catalog with { Rows = [unique, first, second] }, first) == firstLabel,
                    locale + ": installed implant labels lost names, copy distinction, stable order or UUID privacy.");
                var request = new CharacterCareerImplantCommerceRequest(catalog.Binding.WorkspaceId,
                    Guid.Parse("44444444-4444-4444-8444-444444444444"), first.InstanceId!.Value,
                    "sell", 25m, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
                string pending = CareerImplantCommercePage.PendingIdentity(request);
                Require(pending.Contains(CareerImplantCommercePage.DisplayReference(request.InstanceId), StringComparison.Ordinal)
                    && pending.Contains(CareerImplantCommercePage.DisplayReference(request.OperationId), StringComparison.Ordinal)
                    && pending.Contains(Sr5CareerFlowStrings.Text("Sell implant"), StringComparison.Ordinal)
                    && !pending.Contains(request.InstanceId.ToString("D"), StringComparison.Ordinal)
                    && !pending.Contains(request.OperationId.ToString("D"), StringComparison.Ordinal)
                    && pending != CareerImplantCommercePage.PendingIdentity(request with { InstanceId = second.InstanceId!.Value })
                    && pending != CareerImplantCommercePage.PendingIdentity(request with { OperationId = Guid.NewGuid() }),
                    locale + ": pending recovery lost item/action distinction or exposed a UUID.");
                foreach (var (actionId, label) in new[] { ("grade:retained-id", "Upgrade implant grade"),
                    ("rating:2", "Upgrade implant rating"), ("UnknownImplementationAction", "Implant action") })
                {
                    string action = CareerImplantCommercePage.PendingIdentity(request with { ActionId = actionId });
                    Require(action.Contains(Sr5CareerFlowStrings.Text(label), StringComparison.Ordinal)
                        && !action.Contains(actionId, StringComparison.Ordinal), locale + ": pending action lost its readable operation label.");
                }
                Require(CareerImplantCommercePage.PlayerBlocker(known) == Sr5CareerFlowStrings.Text(explanation)
                    && CareerImplantCommercePage.PlayerBlocker("InternalException: workspace=" + request.InstanceId) == Sr5CareerFlowStrings.Text(fallback)
                    && CareerImplantCommercePage.PlayerBlocker(known + " InternalException") == Sr5CareerFlowStrings.Text(fallback)
                    && CareerImplantCommercePage.PlayerBlocker(null) == Sr5CareerFlowStrings.Text(fallback),
                    locale + ": blocker copy exposed unknown diagnostics or lost the known explanation.");
                foreach (string source in new[] { "{0} · Copy {1} of {2}", "Selected implant: {0} · reference: {1}",
                    "Pending action: {0} · implant reference: {1} · action reference: {2}", "Implant action", "Upgrade implant rating",
                    explanation, "Enter a valid refund percentage.",
                    "Use {0}% to {1}%, with at most {2} decimal places. Do not use thousands separators." })
                    Require(locale == "en-US" || Sr5CareerFlowStrings.Text(source) != source,
                        locale + ": implant presentation copy fell back to English: " + source);
            }
        }
        finally { CultureInfo.CurrentCulture = original; CultureInfo.CurrentUICulture = originalUi; }
    }

    internal static async Task VerifyInstalledImplantDraftAsync(AfterRunAuthorityHarness.IssuedPageUiContext ui,
        RunnerSessionCoordinator coordinator, Func<Task> changeRevisionAsync,
        string stateDirectory, bool loseSaleResponse)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("Expected a saved implanted Career runner.");
        var page = new CareerImplantCommercePage(coordinator, entry);
        var navigation = new NavigationPage(page);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const string prefix = "sr5-career-implant-commerce-";
        const string exactRefund = "02,50";
        T Find<T>(string suffix) where T : View
            => body.Children.OfType<T>().Single(view => view.AutomationId == prefix + suffix);
        CareerImplantCommerceScreen Screen()
            => (CareerImplantCommerceScreen)typeof(CareerImplantCommercePage).GetField("_screen", flags)!.GetValue(page)!;
        void Lifecycle(string name) => typeof(CareerImplantCommercePage).GetMethod(name, flags, Type.EmptyTypes)!.Invoke(page, null);
        void Refresh() => Lifecycle("Refresh");
        string DefaultRefund() => Screen().Catalog!.RefundDefault.ToString(CultureInfo.CurrentCulture);
        Button Sell(int index = 0) => Find<Button>("review-" + Screen().Catalog!.Rows[index].InstanceId!.Value.ToString("D") + "-sell");
        async Task ClickAsync(Button button)
        {
            Require(button.IsEnabled, "Expected an eligible installed implant action.");
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(30));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task AppearAsync()
        {
            await ui.BeginAsyncVoid(() => Lifecycle("OnAppearing")).WaitAsync(TimeSpan.FromSeconds(30));
            await page.CompleteInitialNavigationAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        void RequireDefault(string reason)
        {
            Require(Find<Entry>("refund").Text == DefaultRefund(), reason);
            Require(!Find<Label>("refund-error").IsVisible && !Find<Label>("refund-limits").IsVisible,
                "A fresh refund draft exposed validation or technical limits.");
            Require(!Find<Button>("stop").IsVisible, "Idle implant page offered Stop waiting.");
        }
        try
        {
            await AppearAsync();
            var rows = Screen().Catalog!.Rows;
            Require(rows.Count == 2 && rows.Select(row => row.Name).Distinct().Count() == 1,
                "Draft fixture must contain two same-name installed implants.");
            foreach (var row in rows)
            {
                string label = Find<Label>("item-" + row.InstanceId!.Value.ToString("D")).Text!;
                Require(label.Contains(row.Name, StringComparison.Ordinal)
                    && !label.Contains(row.InstanceId.Value.ToString("D"), StringComparison.Ordinal),
                    "Same-name implants need readable labels while keeping exact automation identities.");
                foreach (var action in row.Actions.Where(action => !action.Supported || action.Blocker is { Length: > 0 }))
                {
                    string suffix = "review-" + row.InstanceId.Value.ToString("D") + "-" + action.Id;
                    Require(Find<Button>(suffix).IsEnabled == CareerImplantCommerceModel.CanReview(row, action)
                        && Find<Label>(suffix + "-blocker").Text == CareerImplantCommercePage.PlayerBlocker(action.Blocker),
                        "Presenting an implant blocker changed eligibility or exposed raw diagnostics.");
                }
            }
            Require(rows.Select(row => Find<Label>("item-" + row.InstanceId!.Value.ToString("D")).Text).Distinct().Count() == 2,
                "Same-name implant copies have indistinguishable labels.");
            RequireDefault("Initial refund did not use the live catalog default.");

            var serviceField = typeof(RunnerSessionCoordinator).GetField("_careerImplantCommerce", flags)!;
            var service = (ICharacterCareerImplantCommerceService)serviceField.GetValue(coordinator)!;
            var delayedService = DispatchProxy.Create<ICharacterCareerImplantCommerceService, CommerceImplantPreviewService>();
            var delayed = (CommerceImplantPreviewService)(object)delayedService;
            delayed.Inner = service;
            serviceField.SetValue(coordinator, delayedService);
            try
            {
                foreach (string change in new[] { "none", "edit", "edit-back" })
                {
                    var refund = Find<Entry>("refund");
                    refund.Text = "50";
                    using var release = new ManualResetEventSlim();
                    var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    delayed.AfterPreview = () =>
                    {
                        prepared.TrySetResult();
                        Require(release.Wait(TimeSpan.FromSeconds(10)), "Implant preview was not released.");
                    };
                    Task pending = ui.BeginAsyncVoid(() => ((IButtonController)Sell()).SendClicked());
                    try
                    {
                        await prepared.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(refund.IsEnabled && Find<Button>("stop").IsVisible,
                            "Delayed implant preview did not keep the refund editable and cancellation available.");
                        if (change != "none") refund.Text = "60";
                        if (change == "edit-back") refund.Text = "50";
                    }
                    finally
                    {
                        release.Set();
                        await pending.WaitAsync(TimeSpan.FromSeconds(10));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        delayed.AfterPreview = null;
                    }
                    var delayedReview = (CareerImplantCommerceReview?)typeof(CareerImplantCommercePage)
                        .GetField("_review", flags)!.GetValue(page);
                    var activeReview = typeof(RunnerSessionCoordinator).GetField("_activeImplantCommerceReview", flags)!
                        .GetValue(coordinator);
                    if (change == "none")
                    {
                        Require(delayedReview?.Preview.Quote.Canonical.RefundPercentage == 50m
                            && ReferenceEquals(activeReview, delayedReview) && Find<Button>("confirm").IsEnabled,
                            "An unchanged delayed implant preview lost its quote or confirmation authority.");
                        await ClickAsync(Find<Button>("cancel-review"));
                    }
                    else
                    {
                        Require(delayedReview is null && activeReview is null
                            && !body.Children.OfType<Button>().Any(button => button.AutomationId == prefix + "confirm")
                            && Find<Entry>("refund").Text == (change == "edit" ? "60" : "50"),
                            "A refund edit admitted a stale implant quote, retained authority, or lost the latest draft: " + change);
                    }
                }
            }
            finally
            {
                serviceField.SetValue(coordinator, service);
            }

            var replaced = Find<Entry>("refund");
            replaced.Text = exactRefund;
            Refresh();
            Require(Find<Entry>("refund").Text == exactRefund, "Refresh normalized or reset the refund draft.");
            replaced.Text = "99";
            Refresh();
            Require(Find<Entry>("refund").Text == exactRefund, "A replaced refund Entry changed the current draft.");
            // Preview and cancellation reload the catalog. Compare the review with the label the player selected.
            string selectedLabel = Find<Label>("item-" + rows[1].InstanceId!.Value.ToString("D")).Text!;
            await ClickAsync(Sell(1));
            var review = (CareerImplantCommerceReview)typeof(CareerImplantCommercePage).GetField("_review", flags)!.GetValue(page)!;
            Require(review.Preview.Quote.Canonical.RefundPercentage == 2.5m
                && review.Preview.Command.Request.InstanceId == rows[1].InstanceId
                && review.Preview.Quote.Item.InstanceId == rows[1].InstanceId
                && !body.Children.OfType<Entry>().Any(), "Review lost the entered percentage or retained editable terms.");
            Require(!string.IsNullOrWhiteSpace(selectedLabel)
                && Find<Label>("identity").Text!.Contains(selectedLabel, StringComparison.Ordinal)
                && !Find<Label>("identity").Text!.Contains(rows[1].InstanceId!.Value.ToString("D"), StringComparison.Ordinal),
                "Review lost the selected copy's readable identity or exposed its UUID.");
            foreach (string suffix in new[] { "identity", "source", "action", "grade", "terms", "nuyen", "cost", "credit",
                "essence", "bookkeeping", "consequences" })
                Require(!string.IsNullOrWhiteSpace(Find<Label>(suffix).Text), "Review lost implant quote detail: " + suffix);
            Require(Find<Label>("grade").Text!.Contains(review.Preview.Quote.Item.Snapshot.CurrentGradeName, StringComparison.Ordinal)
                && Find<Label>("terms").Text!.Contains(review.Preview.Quote.Item.Snapshot.CurrentRating.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal),
                "Review omitted available grade or rating details for the selected implant copy.");
            await ClickAsync(Find<Button>("cancel-review"));
            Require(Find<Entry>("refund").Text == exactRefund
                && !body.Children.OfType<Button>().Any(button => button.AutomationId == prefix + "confirm"),
                "Cancel review reset the raw refund or retained confirmation.");
            Require(await coordinator.ConfirmCareerImplantCommerceAsync(review, () => true, CancellationToken.None) is null,
                "Canceled implant review retained confirmation authority.");
            await ClickAsync(Sell(1));
            var repeated = (CareerImplantCommerceReview)typeof(CareerImplantCommercePage).GetField("_review", flags)!.GetValue(page)!;
            Require(!ReferenceEquals(repeated, review) && repeated.Preview.Command.Request.InstanceId == rows[1].InstanceId
                && repeated.Preview.Quote.Canonical.RefundPercentage == 2.5m,
                "Re-review did not bind the same implant and preserved refund to a new review.");
            await ClickAsync(Find<Button>("cancel-review"));
            Require(Find<Entry>("refund").Text == exactRefund, "Repeated review cancellation reset the refund draft.");

            foreach (string invalid in new[] { "", "2,5001", "10000", "not a percentage" })
            {
                Find<Entry>("refund").Text = invalid;
                await ClickAsync(Sell());
                Require(Find<Label>("refund-error").IsVisible && Find<Entry>("refund").Text == invalid
                    && Find<Label>("refund-limits").IsVisible
                    && Find<Label>("refund-error").Text == Sr5CareerFlowStrings.Text("Enter a valid refund percentage.")
                    && Find<Label>("refund-limits").Text == Sr5CareerFlowStrings.Format(
                        "Use {0}% to {1}%, with at most {2} decimal places. Do not use thousands separators.",
                        Screen().Catalog!.RefundMinimum, Screen().Catalog!.RefundMaximum, Screen().Catalog!.RefundDecimalPlaces)
                    && !body.Children.OfType<Button>().Any(button => button.AutomationId == prefix + "confirm"),
                    "Invalid refund was replaced or admitted to review: " + invalid);
                await ClickAsync(Find<Button>("reload"));
                Require(Find<Entry>("refund").Text == invalid, "Catalog refresh replaced invalid raw input: " + invalid);
                await ClickAsync(Sell());
                Require(Find<Label>("refund-error").IsVisible
                    && Find<Label>("refund-limits").IsVisible
                    && !body.Children.OfType<Button>().Any(button => button.AutomationId == prefix + "confirm"),
                    "Restored refund draft bypassed validation against the reloaded catalog.");
            }

            Find<Entry>("refund").Text = "63,25";
            Require(!Find<Label>("refund-error").IsVisible && !Find<Label>("refund-limits").IsVisible,
                "Correcting a refund left stale inline validation visible.");
            await changeRevisionAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
            // A new appearance refreshes the same selection's revision without a test-injected entry.
            await AppearAsync();
            Require(Screen().Entry.Runner.SavedRevision > entry.Runner.SavedRevision,
                "Fixture did not advance the same runner through Core.");
            RequireDefault("An external runner revision retained the old refund draft.");

            Find<Entry>("refund").Text = "37,50";
            var soldId = Screen().Catalog!.Rows[0].InstanceId;
            var remaining = rows.Single(row => row.InstanceId != soldId);
            await ClickAsync(Sell());
            var saleReview = (CareerImplantCommerceReview)typeof(CareerImplantCommercePage)
                .GetField("_review", flags)!.GetValue(page)!;
            var saleCommand = saleReview.Preview.Command with { ExplicitlyConfirmed = true };
            var expectedPending = new CareerImplantCommercePending(saleCommand,
                CharacterCareerImplantCommerceTransaction.CommandDigest(saleCommand));
            Require(saleCommand.Request.InstanceId == soldId
                && saleReview.Preview.Quote.Item.InstanceId == soldId,
                "Lost-response sale must use the actual checked copy of the same-name implants.");
            string journalDirectory = Path.Combine(stateDirectory, "career-implant-commerce");
            var reopenedJournal = new CareerImplantCommerceJournal(journalDirectory);
            var beforeSale = new FileWorkspaceStore(stateDirectory).Get(saleCommand.Request.WorkspaceId).Value!;
            Require(reopenedJournal.Read(saleReview.Screen.Entry.Owner, saleCommand.Request.WorkspaceId) is null,
                "Canceled reviews left a durable implant command.");
            if (!loseSaleResponse)
            {
                await ClickAsync(Find<Button>("confirm"));
            }
            else
            {
                var journalField = typeof(RunnerSessionCoordinator).GetField("_careerImplantCommerceJournal", flags)!;
                var originalJournal = journalField.GetValue(coordinator);
                delayed.LoseCommitResponse = true;
                delayed.LoseLookupResponse = true;
                serviceField.SetValue(coordinator, delayedService);
                try
                {
                    await ClickAsync(Find<Button>("confirm"));
                    Require(delayed.CommitCalls == 1 && delayed.CommitResponseLost
                        && delayed.CommitReceipt is { NeverApplied: false }
                        && Screen() is { Catalog: null } unresolved && unresolved.Pending == expectedPending
                        && !body.Children.OfType<View>().Any(view => view.AutomationId is
                            "sr5-career-implant-commerce-saved" or "sr5-career-implant-commerce-confirm"
                            or "sr5-career-implant-commerce-acknowledge"),
                        "A lost successful commit response must leave only the original pending action.");
                    Require(reopenedJournal.Read(saleReview.Screen.Entry.Owner, saleCommand.Request.WorkspaceId) == expectedPending,
                        "The original command was not durable after Core committed and the response was lost.");
                    var committed = new FileWorkspaceStore(stateDirectory).Get(saleCommand.Request.WorkspaceId).Value!;
                    var committedXml = System.Xml.Linq.XElement.Parse(committed.Document.Content);
                    Require(committed.ContentRevision > beforeSale.ContentRevision
                        && committed.SavedRevision == committed.ContentRevision
                        && committed.ContentRevision == delayed.CommitReceipt!.CommittedRevision
                        && saleReview.Preview.Quote.NuyenAfter > decimal.Parse(
                            System.Xml.Linq.XElement.Parse(beforeSale.Document.Content).Element("nuyen")!.Value,
                            CultureInfo.InvariantCulture)
                        && decimal.Parse(committedXml.Element("nuyen")!.Value, CultureInfo.InvariantCulture)
                            == saleReview.Preview.Quote.NuyenAfter
                        && !committedXml.Descendants("cyberware").Any(item =>
                            Guid.TryParse(item.Element("guid")?.Value, out var id) && id == soldId)
                        && committedXml.Descendants("cyberware").Count(item =>
                            Guid.TryParse(item.Element("guid")?.Value, out var id) && id == remaining.InstanceId) == 1,
                        "The real commit must save the quoted refund and remove only the checked implant copy.");

                    // Reopen the real journal and page, discarding the coordinator's warm pending cache.
                    // The existing owner/presenter still supplies authority; this is not a process restart.
                    Lifecycle("OnDisappearing");
                    journalField.SetValue(coordinator, new CareerImplantCommerceJournal(journalDirectory));
                    ((System.Collections.Concurrent.ConcurrentDictionary<string, CareerImplantCommercePending>)
                        typeof(RunnerSessionCoordinator).GetField("_implantCommercePending", flags)!.GetValue(coordinator)!).Clear();
                    page = new CareerImplantCommercePage(coordinator, coordinator.CaptureCareerSocialEntry()!);
                    navigation = new NavigationPage(page);
                    body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
                    await AppearAsync();
                    Require(Screen() is { Catalog: null } reopened && reopened.Pending == expectedPending
                        && Find<Button>("recover").IsEnabled && delayed.CommitCalls == 1,
                        "Reopening must recover the disk intent without another commit or catalog action.");
                    delayed.LoseLookupResponse = false;
                    await ClickAsync(Find<Button>("recover"));
                    var recoveredReceipt = (CharacterCareerImplantCommerceReceipt?)typeof(CareerImplantCommercePage)
                        .GetField("_receipt", flags)!.GetValue(page);
                    string receiptJson = JsonSerializer.Serialize(delayed.CommitReceipt);
                    Require(recoveredReceipt is { NeverApplied: false }
                        && JsonSerializer.Serialize(recoveredReceipt) == receiptJson
                        && recoveredReceipt.Command == saleCommand
                        && recoveredReceipt.CommandDigest == expectedPending.CommandDigest,
                        "Lookup must recover exactly the receipt returned by the original real commit.");
                    var recoveredAgain = await coordinator.RecoverCareerImplantCommerceAsync(Screen(), () => true, CancellationToken.None);
                    Require(recoveredAgain is { Status: CareerImplantCommerceStatus.Saved }
                        && JsonSerializer.Serialize(recoveredAgain.Receipt) == receiptJson
                        && delayed.CommitCalls == 1 && delayed.FinalizeDispatchCalls == 0
                        && delayed.Lookups.Count >= 3 && delayed.Lookups.All(lookup =>
                            lookup.WorkspaceId == saleCommand.Request.WorkspaceId
                            && lookup.OperationId == saleCommand.Request.OperationId
                            && lookup.CommandDigest == expectedPending.CommandDigest)
                        && reopenedJournal.Read(saleReview.Screen.Entry.Owner, saleCommand.Request.WorkspaceId) == expectedPending,
                        "Repeated recovery must only look up the original receipt and retain intent until acknowledgement.");
                    var afterRecovery = new FileWorkspaceStore(stateDirectory).Get(saleCommand.Request.WorkspaceId).Value!;
                    Require(afterRecovery.Document.Content == committed.Document.Content
                        && afterRecovery.ContentRevision == committed.ContentRevision
                        && afterRecovery.SavedRevision == committed.SavedRevision,
                        "Receipt recovery duplicated a sale/removal, refund, or workspace write.");
                }
                finally
                {
                    serviceField.SetValue(coordinator, service);
                    journalField.SetValue(coordinator, originalJournal);
                    delayed.LoseCommitResponse = false;
                    delayed.LoseLookupResponse = false;
                }
            }
            Require(Screen() is { Pending: { } pendingSale, Catalog: null }
                && pendingSale.Command.Request.InstanceId == soldId
                && !string.IsNullOrWhiteSpace(Find<Label>("saved").Text)
                && !body.Children.OfType<Button>().Any(b => b.AutomationId == prefix + "confirm"),
                "Confirmed sale must retain the selected implant receipt and withhold further purchases.");
            var recoveredWorkspace = new FileWorkspaceStore(stateDirectory).Get(saleCommand.Request.WorkspaceId).Value!;
            await ClickAsync(Find<Button>("acknowledge"));
            Require(reopenedJournal.Read(saleReview.Screen.Entry.Owner, saleCommand.Request.WorkspaceId) is null,
                "Acknowledging the recovered original receipt did not retire the durable journal.");
            Require(Screen() is { Pending: null, Catalog.Rows.Count: 1 } settled
                && settled.Catalog.Rows[0].InstanceId == remaining.InstanceId
                && !body.Children.OfType<Button>().Any(b => b.AutomationId == prefix + "acknowledge"),
                "Acknowledging the receipt must return to the other installed implant.");
            Require(Find<Label>("item-" + remaining.InstanceId!.Value.ToString("D")).Text == remaining.Name,
                "The surviving unique implant retained an unnecessary copy label or identifier.");
            RequireDefault("A completed implant action retained its refund draft.");

            var departed = Find<Entry>("refund");
            departed.Text = "43,25";
            Lifecycle("OnDisappearing");
            departed.Text = "91,25";
            await AppearAsync();
            RequireDefault("Leaving and returning retained a refund draft or admitted a departed callback.");
            var afterDeparture = new FileWorkspaceStore(stateDirectory).Get(saleCommand.Request.WorkspaceId).Value!;
            Require(afterDeparture.Document.Content == recoveredWorkspace.Document.Content
                && afterDeparture.ContentRevision == recoveredWorkspace.ContentRevision
                && afterDeparture.SavedRevision == recoveredWorkspace.SavedRevision,
                "Acknowledgement or page reentry repeated the implant sale or refund.");
            ui.AssertHealthy();
        }
        finally
        {
            Lifecycle("OnDisappearing");
            CultureInfo.CurrentCulture = originalCulture;
            GC.KeepAlive(navigation);
        }
        Console.WriteLine(loseSaleResponse
            ? "PASS installed implant lost sale response, durable original receipt and no duplicate refund."
            : "PASS installed implant delayed preview edits, unchanged review, raw refund refresh, cancellation, invalid input, revision, sale and departure boundaries.");
    }

    private static void VerifyCustomDrugPurchaseQuantities()
    {
        string digest = new('a', 64);
        var binding = new CharacterCareerCustomDrugPurchaseBinding("local",
            new CharacterWorkspaceId("custom-drug-quantity-runner"), 7,
            digest, digest, digest, digest, digest, "sr5-test", digest, digest);
        Guid target = Guid.Parse("88888888-8888-4888-8888-888888888888");
        var descriptor = new CharacterCareerCustomDrugPurchaseCatalogQuantity(
            CharacterCareerCustomDrugPurchaseQuantityUnit.Dose, 2, 0.25m, 10m, 0.25m, 1.25m, 100m);
        var row = new CharacterCareerCustomDrugPurchaseCatalogRow(target, "Saved recipe", "Standard",
            2m, true, descriptor, [], new(target, binding));
        Require(CareerCustomDrugPurchaseScreen.CanSelect(row), "Quantity fixture must be an admitted catalog row.");

        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (CultureInfo culture in new[] { original, CultureInfo.GetCultureInfo("de-DE"),
                CultureInfo.GetCultureInfo("en-US") })
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;
                string separator = culture.NumberFormat.NumberDecimalSeparator;
                string group = culture.NumberFormat.NumberGroupSeparator;
                string negative = culture.NumberFormat.NegativeSign;
                var initial = CareerCustomDrugPurchaseInput.From(row);
                Require(ReferenceEquals(initial.Row, row)
                    && initial.Quantity == descriptor.DefaultValue.ToString(culture)
                    && initial.TryQuantity(out decimal defaultQuantity) && defaultQuantity == descriptor.DefaultValue,
                    culture.Name + ": catalog default or row selection changed.");

                Check($"1{separator}25", 1.25m);
                Check($" \t{culture.NumberFormat.PositiveSign}1{separator}25 \r\n", 1.25m);
                Check($"{separator}25", 0.25m);
                Check($"1{separator}", 1m);
                if (separator == ".") Check("1,25", null);
                if (separator == ",") Check("1.25", null);
                Check($"1{separator}250" + new string('0', 60), 1.25m);
                Check($"0{separator}" + new string('0', 60), 0m);
                // Native preserves exact values; Core decides bounds and increments.
                Check($"{negative}1{separator}25", -1.25m);
                Check("0", 0m);
                Check($"10{separator}01", 10.01m);
                Check(decimal.MaxValue.ToString(culture), decimal.MaxValue);
                if (group.Length > 0)
                {
                    Check($"1{group}234", null);
                    Check($"{negative}1{group}234", null);
                    Check($"1{group}234{separator}50", null);
                    Check($"{negative}1{group}234{separator}50", null);
                }

                Check($"1{separator}125", null);
                Check($"1{separator}2501", null);
                Check($"0{separator}" + new string('9', 32), null);
                Check($"1{separator}" + new string('0', 29) + "1", null);
                Check($"10000000000000000000000000000{separator}01", null);
                Check("79228162514264337593543950336", null);
                Check($"1{separator}20", 1.2m, row with { Quantity = descriptor with { DecimalPlaces = 1 } });
                Check($"1{separator}25", null, row with { Quantity = descriptor with { DecimalPlaces = 1 } });
                Check($"1{separator}125000", 1.125m, row with { Quantity = descriptor with { DecimalPlaces = 3 } });
                // Even a descriptor allowing more precision cannot authorize parser rounding.
                Check($"0{separator}" + new string('9', 32), null,
                    row with { Quantity = descriptor with { DecimalPlaces = 32 } });

                foreach (string malformed in new[] { "", " \t", separator, "--1", "1e0", "1/2", "1_25",
                    "1,234.50", "1.234,50", $"1{separator}2{separator}5", "\0", "\0" + "1", "1\0",
                    "1\0" + "0", $"1{separator}25\0" })
                    Check(malformed, null);
                Check(null!, null);
                Check("1", null, row with { Supported = false });
                Check("1", null, row with { Blockers = ["blocked"] });
                Check("1", null, row with { Quantity = null });
                Check("1", null, row with { Selection = null });
                Check("1", null, row with { Selection = row.Selection! with { TargetDrugId = Guid.Empty } });
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
        Console.WriteLine("PASS exact localized custom-drug purchase quantities and catalog selection.");

        void Check(string text, decimal? expected, CharacterCareerCustomDrugPurchaseCatalogRow? selectedRow = null)
        {
            var selected = selectedRow ?? row;
            var selection = selected.Selection;
            var input = new CareerCustomDrugPurchaseInput(selected, text);
            bool accepted = input.TryQuantity(out decimal actual);
            Require(accepted == expected.HasValue && actual == (expected ?? 0m),
                CultureInfo.CurrentCulture.Name + ": quantity acceptance/value changed for " + text);
            Require(ReferenceEquals(input.Row, selected) && ReferenceEquals(input.Row.Selection, selection)
                && input.Quantity == text, "Quantity parsing changed the original row, selection, or input.");
        }
    }

    private static void VerifyCyberwareReceiptIdentity()
    {
        using var fixture = new Fixture();
        var current = fixture.Coordinator.LoadCareerCyberwarePurchase();
        var catalog = current.Preparation!;
        var item = catalog.Entries[1];
        var grade = item.Grades[1];
        // Isolate display of an older purchase. This is a synthetic receipt,
        // never submitted for approval or undo. The live selection is different.
        var original = current.Selection with { SourceId = item.SourceId, GradeId = grade.Id, Rating = 2 };
        string digest = new('c', 64);
        var receipt = new CharacterCyberwarePurchaseUndoReceipt(
            2, digest, 1, catalog.CharacterDigest, 100000m, 100, null, catalog.CatalogDigest,
            digest, item.SourceId, grade.Id, original, new(Guid.NewGuid()), Guid.NewGuid(),
            DateTimeOffset.UnixEpoch, -6000m, digest, digest, digest);
        var checkpoint = new Sr5CareerCyberwarePurchaseCheckpoint(
            Sr5CareerCyberwarePurchaseSchemas.CheckpointV1, current.WorkspaceId, 2, digest,
            catalog.CatalogDigest, original, Sr5CareerCyberwarePurchasePhase.Applied, null, receipt);
        var saved = current with { Checkpoint = checkpoint };
        var helper = typeof(Sr5CareerCyberwarePurchasePage).GetMethod("ReceiptPurchaseDescription",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        string Read(Sr5CareerCyberwarePurchaseSnapshot snapshot) =>
            (string)helper.Invoke(null, [snapshot])!;
        var prior = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, rating) in new[] { ("en-GB", "Rating"), ("de-AT", "Stufe"), ("es-MX", "Nivel") })
            {
                CultureInfo.CurrentUICulture = new(culture);
                Require(Read(saved) == $"Other · {rating} 2 · Alpha",
                    "Receipt did not identify the original rated purchase and grade in " + culture);
                var unknown = Sr5CareerFlowStrings.Text("Grade unavailable");
                foreach (var changed in new[]
                {
                    catalog with { CatalogDigest = new string('d', 64) },
                    catalog with { Entries = [item, item] },
                    catalog with { Entries = [] }
                })
                {
                    string label = Read(saved with { Preparation = changed });
                    Require(label.Contains(unknown) && label.Contains(rating + " 2")
                        && !label.Contains("Alpha") && !label.Contains("Other") && !label.Contains("Simrig"),
                        "Unverified catalog entries must not supply a receipt name or grade.");
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = prior; }
        Require(fixture.Writes == 0, "Reading the receipt changed the draft.");
    }

    public static Task RunAsync()
    {
        VerifyGearNuyenDisplay();
        VerifyCyberwareReceiptIdentity();
        VerifyImplantRefunds();
        VerifyCustomDrugPurchaseQuantities();
        foreach (string selector in new[] { "cyberware", "cyberware-grade", "drug-grade", "drug-component" })
        {
            using var fixture = new Fixture();
            ContentPage page = selector switch
            {
                "cyberware" => new Sr5CareerCyberwareCatalogPage(fixture.Coordinator),
                "cyberware-grade" => new Sr5CareerCyberwareGradePage(fixture.Coordinator),
                "drug-grade" => new Sr5CareerCustomDrugGradePage(fixture.Coordinator),
                _ => new Sr5CareerCustomDrugComponentPage(fixture.Coordinator)
            };
            var navigation = CommerceSelectionNavigation.Create();
            ((NavigationProxy)page.Navigation).Inner = (INavigation)navigation;
            object snapshot = selector.StartsWith("cyberware", StringComparison.Ordinal)
                ? fixture.Coordinator.LoadCareerCyberwarePurchase()
                : fixture.Coordinator.LoadCareerCustomDrugRecipe();
            page.GetType().GetMethod("RenderCatalog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [snapshot]);
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
            Button[] choices = body.Children.OfType<Border>()
                .Select(card => card.Content).OfType<Grid>()
                .SelectMany(row => row.Children.OfType<Button>()).ToArray();
            Require(choices.Length >= 2, selector + ": missing distinct real choices");

            ((IButtonController)choices[0]).SendClicked();
            Require(navigation.PopCalls == 1 && fixture.Writes == 1, selector + ": first choice not saved/popped");
            object? accepted = fixture.CyberCheckpoint ?? (object?)fixture.DrugCheckpoint;
            string acceptedId = selector switch
            {
                "cyberware" => $"career-cyberware-source-{fixture.CyberCheckpoint!.Selection.SourceId.Value:N}",
                "cyberware-grade" => $"career-cyberware-grade-{fixture.CyberCheckpoint!.Selection.GradeId.Value:N}",
                "drug-grade" => $"career-custom-drug-grade-{fixture.DrugCheckpoint!.Selection.GradeId.Value:N}",
                _ => $"career-custom-drug-component-{fixture.DrugCheckpoint!.Selection.Components.Single().ComponentId.Value:N}-{fixture.DrugCheckpoint.Selection.Components.Single().Level}"
            };
            Require(choices[0].AutomationId == acceptedId, selector + ": wrong exact source/grade/effect saved");
            ((IButtonController)choices[1]).SendClicked();
            ((IButtonController)choices[0]).SendClicked();
            Require(navigation.PopCalls == 1 && fixture.Writes == 1, selector + ": overlap replayed save or pop");
            Require(Equals(accepted, fixture.CyberCheckpoint ?? (object?)fixture.DrugCheckpoint),
                selector + ": rejected tap changed the saved draft");
            navigation.Complete(page);
            Require(fixture.WorkspaceWrites == 0, selector + ": selecting a draft must not commit a character");
            Console.WriteLine("PASS exclusive native selector: " + selector);
        }

        foreach (string change in new[] { "workspace", "revision", "character", "catalog", "rules", "draft", "phase" })
        {
            using var fixture = new Fixture();
            if (change == "phase") fixture.PrepareDrugReview();
            var cyber = fixture.Coordinator.LoadCareerCyberwarePurchase();
            var drug = fixture.Coordinator.LoadCareerCustomDrugRecipe();
            fixture.Change(change);
            int writes = fixture.Writes;
            if (change != "rules") // Cyberware has no separate rules digest.
                Reject(() => fixture.Coordinator.UpdateCareerCyberwarePurchaseSelection(
                    cyber, cyber.Selection with { MarkupPercent = 37m }));
            Reject(() => fixture.Coordinator.UpdateCareerCustomDrugRecipeSelection(
                drug, drug.Selection with { Name = "stale-tap" }));
            Require(fixture.CyberCheckpoint?.Selection.MarkupPercent != 37m
                && fixture.DrugCheckpoint?.Selection.Name != "stale-tap"
                && fixture.WorkspaceWrites == 0, change + ": stale selection escaped");
            if (change is "workspace" or "draft" or "phase")
                Require(fixture.Writes == writes, change + ": stale tap wrote a draft");
            Console.WriteLine("PASS stale selector rejection: " + change);
        }

        using (var fixture = new Fixture())
        {
            // Preferences restoration allocates new component lists. Equal
            // values must still be selectable after a service/process restart.
            var initial = fixture.Coordinator.LoadCareerCustomDrugRecipe();
            var selected = fixture.Coordinator.UpdateCareerCustomDrugRecipeSelection(initial,
                initial.Selection with { Components = [new(fixture.FoundationId, 1)] });
            var restarted = new Sr5CareerCustomDrugRecipeService(fixture, fixture, fixture);
            var updated = restarted.UpdateSelection(selected, selected.Selection with { Name = "restored" });
            Require(updated.Selection.Name == "restored"
                && updated.Selection.Components.SequenceEqual(selected.Selection.Components)
                && fixture.WorkspaceWrites == 0, "equal restored selection was rejected or committed");
            Console.WriteLine("PASS value-equal restored component selection");
        }
        Console.WriteLine("Commerce selector regressions passed: 12 scenarios.");
        return Task.CompletedTask;
    }

    private static void VerifyGearNuyenDisplay()
    {
        using var fixture = new Fixture();
        CharacterOverviewState Gear(long content, long saved, decimal? nuyen)
        {
            var state = Program.NewCreationOverview(fixture.Overview.WorkspaceId!.Value, content, saved);
            // Supply only a synthetic progress projection, never a quote or receipt.
            var progress = nuyen is null ? null : JsonSerializer.Deserialize<CharacterOverviewState>(
                "{\"Progress\":{\"Nuyen\":" + nuyen.Value.ToString(CultureInfo.InvariantCulture) + "}}")!.Progress;
            return state with
            {
                Profile = fixture.Overview.Profile,
                Rules = fixture.Overview.Rules,
                DisplayOwnerContext = fixture.Owners.Capture(),
                Session = state.Session with { OwnerContext = fixture.Owners.Capture() },
                Progress = progress,
                ActiveSectionId = "gear",
                ActiveCollectionEditor = new("gear", WorkspaceCollectionKind.Gear, null,
                [new(new(WorkspaceCollectionKind.Gear, "gear-a"), 0, "Gear A", [], null, null, [], [],
                    CanDelete: false, CanMove: false)])
            };
        }

        fixture.Overview = Gear(7, 7, 1000.25m);
        var target = fixture.Overview.ActiveCollectionEditor!.Items.Single().Target;
        var list = new BuildSectionPage(fixture.Coordinator, "gear", "Gear");
        var detail = new CollectionItemEditorPage(fixture.Coordinator, target);
        void Check(NativePageBase page, decimal? expected)
        {
            page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            var scroll = (ScrollView)page.Content!;
            var body = (VerticalStackLayout)scroll.Content;
            Label[] amounts = body.Children.OfType<Label>()
                .Where(label => label.AutomationId == "career-gear-available-nuyen").ToArray();
            Require(amounts.Length == (expected is null ? 0 : 1), "Gear balance was missing, duplicated, or stale.");
            if (expected is { } amount)
            {
                string text = PhoneStrings.Get("GearAvailableNuyen", "Available nuyen")
                    + ": " + amount.ToString(CultureInfo.CurrentCulture);
                Require(amounts[0].Text == text && SemanticProperties.GetDescription(amounts[0]) == text,
                    "Gear balance lost its current exact value or accessible caption.");
            }
        }
        void Both(decimal? expected) { Check(list, expected); Check(detail, expected); }

        CultureInfo priorCulture = CultureInfo.CurrentCulture;
        CultureInfo priorUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, caption) in new[]
            {
                ("en-US", "Available nuyen"), ("de-DE", "Verfügbare Nuyen"), ("es-ES", "Nuyen disponibles")
            })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                Require(PhoneStrings.Get("GearAvailableNuyen", "Available nuyen") == caption,
                    "Gear balance caption was not localized.");
                Both(1000.25m);
            }
        }
        finally { CultureInfo.CurrentCulture = priorCulture; CultureInfo.CurrentUICulture = priorUi; }

        var listScroll = list.Content;
        var detailScroll = detail.Content;
        fixture.Overview = Gear(8, 8, 875.25m); // Loaded overview after a saved purchase.
        Both(875.25m);
        fixture.Overview = Gear(9, 9, 925.75m); // Loaded overview after a saved sale/removal.
        Both(925.75m);
        fixture.Overview = Gear(10, 10, 0m);
        Both(0m);
        Require(ReferenceEquals(list.Content, listScroll) && ReferenceEquals(detail.Content, detailScroll)
            && detail.AutomationId == "collection-editor-gear-gear-a"
            && list.ToolbarItems.Count == 1
            && ((VerticalStackLayout)((ScrollView)list.Content!).Content).Children.OfType<Border>()
                .Select(card => card.Content).OfType<Grid>().SelectMany(row => row.Children.OfType<Button>())
                .Any(button => button.AutomationId == "collection-item-gear-gear-a")
            && ((VerticalStackLayout)((ScrollView)detail.Content!).Content).Children.OfType<Button>()
                .Any(button => button.AutomationId == "collection-save-gear-a"),
            "Refreshing Gear balance replaced scrolling, item identity, or Save navigation.");

        CharacterOverviewState clean = fixture.Overview;
        fixture.ShellOwnerOverride = new(new OwnerScope("gear-shell-owner"), "synthetic-shell", 1);
        Both(null);
        fixture.ShellOwnerOverride = null;
        Both(0m);
        var otherWorkspace = clean.ActiveWorkspace! with { Id = new("other-gear-runner") };
        foreach (var unavailable in new[]
        {
            clean with { Progress = null },
            clean with { IsBusy = true },
            clean with { Error = "Saved balance refresh failed." },
            clean with { DisplayOwnerContext = null },
            clean with { Session = clean.Session with { OwnerContext = null } },
            clean with { Session = clean.Session with { ActiveWorkspaceId = otherWorkspace.Id, OpenWorkspaces = [otherWorkspace] } },
            clean with { Profile = clean.Profile! with { Created = false } },
            clean with { Rules = clean.Rules! with { GameEdition = "SR6" } },
            clean with { ActiveSectionId = "armor" },
            clean with { ActiveCollectionEditor = clean.ActiveCollectionEditor! with { Kind = WorkspaceCollectionKind.Armor } },
            clean with { ActiveCollectionEditor = null }
        })
        {
            fixture.Overview = unavailable;
            Both(null);
            fixture.Overview = clean;
            Both(0m);
        }

        fixture.Overview = Gear(9, 9, 1000.25m); // A previously observed revision must not return.
        Both(null);
        fixture.Overview = Gear(11, 10, 42m); // Unsaved content must not expose the previous saved balance.
        Both(null);

        // A later clean saved frame restores the amount; absence never means zero.
        fixture.Overview = Gear(12, 12, 17.5m);
        Both(17.5m);
        Check(new BuildSectionPage(fixture.Coordinator, "armor", "Armor"), null);
        var armor = target with { Kind = WorkspaceCollectionKind.Armor };
        fixture.Overview = fixture.Overview with
        {
            ActiveCollectionEditor = fixture.Overview.ActiveCollectionEditor! with
            { Items = [fixture.Overview.ActiveCollectionEditor!.Items.Single() with { Target = armor }] }
        };
        Check(new CollectionItemEditorPage(fixture.Coordinator, armor), null);
        fixture.Overview = Gear(12, 12, 17.5m);

        // Keep equal item IDs, balances and revisions across a runner switch.
        clean = fixture.Overview;
        fixture.Overview = clean with
        {
            WorkspaceId = otherWorkspace.Id,
            Session = clean.Session with { ActiveWorkspaceId = otherWorkspace.Id, OpenWorkspaces = [otherWorkspace] }
        };
        Both(null);
        fixture.Overview = clean;
        Both(null); // Returning to A must not revive pages from the earlier activation.
        Check(new BuildSectionPage(fixture.Coordinator, "gear", "Gear"), 17.5m);
        Check(new CollectionItemEditorPage(fixture.Coordinator, target), 17.5m);

        var ownerList = new BuildSectionPage(fixture.Coordinator, "gear", "Gear");
        var ownerDetail = new CollectionItemEditorPage(fixture.Coordinator, target);
        fixture.Owners.Set(new OwnerScope("gear-owner-b"));
        Check(ownerList, null); Check(ownerDetail, null); // Old display frame under a new live owner.
        fixture.Owners.Set(OwnerScope.LocalSingleUser);
        fixture.Overview = Gear(12, 12, 17.5m);
        Check(ownerList, null); Check(ownerDetail, null); // Equal owner name, different generation.
        Check(new BuildSectionPage(fixture.Coordinator, "gear", "Gear"), 17.5m);
        Check(new CollectionItemEditorPage(fixture.Coordinator, target), 17.5m);

        // A newly constructed coordinator/page uses the reopened projection immediately.
        CharacterOverviewState reopened = fixture.Overview;
        using var cold = new Fixture();
        cold.Overview = reopened with
        {
            DisplayOwnerContext = cold.Owners.Capture(),
            Session = reopened.Session with { OwnerContext = cold.Owners.Capture() }
        };
        Check(new BuildSectionPage(cold.Coordinator, "gear", "Gear"), 17.5m);
        Check(new CollectionItemEditorPage(cold.Coordinator, target), 17.5m);
        Require(fixture.Writes == 0 && fixture.WorkspaceWrites == 0 && fixture.RuleMutations == 0
            && cold.Writes == 0 && cold.WorkspaceWrites == 0 && cold.RuleMutations == 0,
            "Rendering a Gear balance performed commerce work.");
        Console.WriteLine("PASS Gear list/detail current, zero, stale, selection, owner, revision and reopened balances.");
    }

    public static async Task RunBackgroundAsync()
    {
        using var ui = new AfterRunAuthorityHarness.IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await VerifyCyberwareOutcomeVisibilityAsync(ui);
            await VerifyCatalogRetryAsync(ui);
            await VerifyCyberwareSearchAsync(ui);
            foreach (bool drug in new[] { false, true })
            foreach (string change in new[] { "none", "workspace", "revision", "character", "owner-aba", "page", "cancel", "throw", "draft", "preparation-revision" })
            {
                using var fixture = new Fixture(ownerBound: true);
                using var release = new ManualResetEventSlim();
                using var cancel = new CancellationTokenSource();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool currentPage = true;
                fixture.BeforePrepare = () =>
                {
                    Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Core preparation ran on UI thread.");
                    Require(fixture.Owners.ActiveLeases == 0, "Owner lease crossed background preparation.");
                    entered.TrySetResult();
                    Require(release.Wait(TimeSpan.FromSeconds(10)), "Test did not release Core preparation.");
                    if (change == "throw") throw new InvalidOperationException("injected preparation failure");
                };
                MethodInfo load = typeof(RunnerSessionCoordinator).GetMethod(drug
                    ? "LoadCareerCustomDrugRecipeAsync" : "LoadCareerCyberwarePurchaseAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                Task pending = (Task)load.Invoke(fixture.Coordinator,
                    [cancel.Token, (Func<bool>)(() => currentPage)])!;
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!pending.IsCompleted, "Load completed before preparation was released.");
                    // This continuation itself is a UI heartbeat while Core is
                    // blocked. Account changes must not wait on a worker lease.
                    Require(ReferenceEquals(SynchronizationContext.Current, ui), "Test lost UI context.");
                    if (change == "page") currentPage = false;
                    else if (change == "cancel") cancel.Cancel();
                    else if (change is not ("none" or "throw"))
                    {
                        fixture.BeforePrepare = null;
                        fixture.Change(change);
                    }
                }
                finally { release.Set(); }
                int writes = fixture.Writes;
                try
                {
                    await pending;
                    Require(change is not ("cancel" or "throw"), "Preparation failure/cancellation was swallowed.");
                    object result = pending.GetType().GetProperty("Result")!.GetValue(pending)!;
                    bool ready = (bool)result.GetType().GetProperty("IsReady")!.GetValue(result)!;
                    Require(ready == (change is "none" or "draft"), "Stale background result admitted: " + change);
                    if (change == "draft")
                        Require(drug
                            ? ((Sr5CareerCustomDrugRecipeSnapshot)result).Selection.Name == "newer"
                            : ((Sr5CareerCyberwarePurchaseSnapshot)result).Selection.FreeCost,
                            "Completion replaced the newer saved draft.");
                }
                catch (OperationCanceledException) when (change == "cancel") { }
                catch (InvalidOperationException ex) when (change == "throw" && ex.Message == "injected preparation failure") { }
                Require(fixture.Writes == writes && fixture.WorkspaceWrites == 0,
                    "Background load changed a draft or runner after stale/canceled preparation.");
                Require(fixture.Owners.ActiveLeases == 0, "Load leaked an owner lease.");
                Console.WriteLine("PASS background commerce: " + (drug ? "drug/" : "cyberware/") + change);
            }

            foreach (string kind in new[] { "purchase", "cyberware", "cyberware-grade", "recipe", "drug-grade", "drug-component" })
            {
                using var fixture = new Fixture(ownerBound: true);
                // These tests exercise the actual page lifecycle, not account
                // startup. The injected presenters already contain the runner.
                typeof(RunnerSessionCoordinator).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(fixture.Coordinator, true);
                ContentPage page = kind switch
                {
                    "purchase" => new Sr5CareerCyberwarePurchasePage(fixture.Coordinator),
                    "cyberware" => new Sr5CareerCyberwareCatalogPage(fixture.Coordinator),
                    "cyberware-grade" => new Sr5CareerCyberwareGradePage(fixture.Coordinator),
                    "recipe" => new Sr5CareerCustomDrugRecipePage(fixture.Coordinator),
                    "drug-grade" => new Sr5CareerCustomDrugGradePage(fixture.Coordinator),
                    _ => new Sr5CareerCustomDrugComponentPage(fixture.Coordinator)
                };
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                using var release = new ManualResetEventSlim();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.BeforePrepare = () =>
                {
                    entered.TrySetResult();
                    Require(release.Wait(TimeSpan.FromSeconds(10)), "Page preparation was not released.");
                    prepared.TrySetResult();
                };
                void Lifecycle(string name) => page.GetType().GetMethod(name,
                    BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!.Invoke(page, null);
                int offUi = 0;
                body.ChildAdded += (_, _) => { if (!ReferenceEquals(SynchronizationContext.Current, ui)) offUi++; };
                Task firstAppearance = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!body.IsEnabled && body.Children.OfType<ActivityIndicator>().Any(),
                        kind + ": loading did not keep old controls inert.");
                    Lifecycle("OnDisappearing");
                }
                finally { release.Set(); }
                await prepared.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await firstAppearance.WaitAsync(TimeSpan.FromSeconds(10));
                fixture.BeforePrepare = null;
                var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                body.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(body.IsEnabled) && body.IsEnabled) rendered.TrySetResult();
                };
                Task secondAppearance = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
                try
                {
                    await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!body.Children.OfType<ActivityIndicator>().Any() && body.Children.Count > 1,
                        kind + ": reopened page retained loading state.");
                    Require(offUi == 0, kind + ": visual tree touched outside UI context.");
                    Require(fixture.Writes == 0 && fixture.WorkspaceWrites == 0,
                        kind + ": page appearance mutated a draft or runner.");
                    Console.WriteLine("PASS real commerce page disappear/reappear: " + kind);
                }
                finally { Lifecycle("OnDisappearing"); }
                await secondAppearance.WaitAsync(TimeSpan.FromSeconds(10));
            }
        });
    }


    private static async Task VerifyCyberwareOutcomeVisibilityAsync(AfterRunAuthorityHarness.IssuedPageUiContext ui)
    {
        foreach (string scenario in new[]
        {
            "results", "departure-before-layout", "departure-queued", "owner", "owner-aba",
            "workspace", "new-render", "edit"
        })
        {
            using var fixture = new Fixture();
            typeof(RunnerSessionCoordinator).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(fixture.Coordinator, true);
            var page = new Sr5CareerCyberwarePurchasePage(fixture.Coordinator);
            var scroll = (ScrollView)page.Content!;
            var body = (VerticalStackLayout)scroll.Content!;
            var controller = (IScrollViewController)scroll;
            var requests = new List<(double X, double Y)>();
            controller.ScrollToRequested += (_, request) =>
            {
                Require(ReferenceEquals(SynchronizationContext.Current, ui), "Outcome scroll left the UI context.");
                requests.Add((request.ScrollX, request.ScrollY));
                controller.SendScrollFinished();
            };
            object? Invoke(string method, params object?[] args)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                MethodInfo member = args.Length == 0
                    ? page.GetType().GetMethod(method, flags, null, Type.EmptyTypes, null)!
                    : page.GetType().GetMethod(method, flags)!;
                return member.Invoke(page, args);
            }
            var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            body.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(body.IsEnabled) && body.IsEnabled) rendered.TrySetResult();
            };
            Task appearance = ui.BeginAsyncVoid(() => Invoke("OnAppearing"));
            try
            {
                await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await appearance.WaitAsync(TimeSpan.FromSeconds(10));
                var draft = fixture.Coordinator.LoadCareerCyberwarePurchase();
                var catalog = draft.Preparation!;
                object entry = Invoke("CaptureOutcomeContext")!;
                Require(entry is not null, "SETUP: outcome display needs a current owner/runner entry.");
                object generation = Invoke("CaptureAppearanceGeneration")!;

                // Synthetic display results only: never approve or submit these
                // receipts. Keep the fixture's commit/undo/write traps intact.
                Sr5CareerCyberwarePurchaseSnapshot Saved(string notice)
                {
                    var receipt = new CharacterCyberwarePurchaseUndoReceipt(
                        catalog.ContentRevision, catalog.CharacterDigest, catalog.ContentRevision - 1,
                        catalog.CharacterDigest, 100000m, 100, null, catalog.CatalogDigest,
                        new('c', 64), draft.Selection.SourceId, draft.Selection.GradeId, draft.Selection,
                        new(Guid.NewGuid()), Guid.NewGuid(), DateTimeOffset.UnixEpoch, -5000m,
                        new('c', 64), new('c', 64), new('c', 64));
                    var checkpoint = new Sr5CareerCyberwarePurchaseCheckpoint(
                        Sr5CareerCyberwarePurchaseSchemas.CheckpointV1, draft.WorkspaceId,
                        catalog.ContentRevision, catalog.CharacterDigest, catalog.CatalogDigest,
                        draft.Selection, Sr5CareerCyberwarePurchasePhase.Applied, null, receipt);
                    return draft with { Checkpoint = checkpoint, Notice = notice };
                }
                void Render(Sr5CareerCyberwarePurchaseSnapshot snapshot)
                {
                    // Register the synthetic display frame with the same current
                    // overview as the issued draft; no mutation action is invoked.
                    typeof(RunnerSessionCoordinator).GetMethod("IssueCommerceSnapshot",
                        BindingFlags.Instance | BindingFlags.NonPublic)!
                        .MakeGenericMethod(typeof(Sr5CareerCyberwarePurchaseSnapshot))
                        .Invoke(fixture.Coordinator, [snapshot, fixture.Coordinator.State]);
                    Invoke("RenderCatalog", snapshot);
                    body.IsEnabled = true;
                }
                void SetNotice(Sr5CareerCyberwarePurchaseSnapshot result)
                    => Invoke("SetOperationNotice", result, entry, generation);
                void LayoutResult()
                {
                    // Managed MAUI has no Android layout pass. Supply dimensions
                    // explicitly and observe only requests, never device motion.
                    ((Microsoft.Maui.IView)scroll).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, 400, 600));
                    typeof(ScrollView).GetProperty(nameof(ScrollView.ContentSize))!.SetValue(scroll,
                        new Microsoft.Maui.Graphics.Size(400, 3000));
                    foreach (var card in body.Children.OfType<Border>().Take(2))
                        ((Microsoft.Maui.IView)card).Arrange(new Microsoft.Maui.Graphics.Rect(20, 18, 360, 480));
                }
                Entry Markup() => body.Children.OfType<VerticalStackLayout>()
                    .SelectMany(field => field.Children.OfType<Entry>())
                    .Single(field => field.AutomationId == "career-cyberware-purchase-markup");
                int writes = fixture.Writes;
                controller.SetScrolledPosition(0, 735);
                Require(requests.Count == 0, "Initial draft requested a scroll.");

                if (scenario == "results")
                {
                    foreach (string notice in new[]
                    {
                        Sr5CareerCyberwarePurchaseNotices.DraftUpdated,
                        Sr5CareerCyberwarePurchaseNotices.DraftRestored,
                        Sr5CareerCyberwarePurchaseNotices.ReviewReady,
                        Sr5CareerCyberwarePurchaseNotices.Reopened
                    })
                    {
                        Render(draft with { Notice = notice });
                        LayoutResult();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(requests.Count == 0, "Draft, review or browsing feedback stole scroll: " + notice);
                    }
                    Markup().Text = "1";
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.Count == 0, "A price edit stole scroll.");

                    var saved = Saved(Sr5CareerCyberwarePurchaseNotices.CommitApplied);
                    SetNotice(saved);
                    Render(saved);
                    Require(body.Children[0] is Border { Content: Label { AutomationId: "career-cyberware-purchase-notice" } }
                        && body.Children[1] is Border { AutomationId: "career-cyberware-purchase-receipt" },
                        "Purchase result did not put notice before its receipt.");
                    Require(requests.Count == 0, "Purchase scrolled before the new result was laid out.");
                    LayoutResult();
                    // Replace a laid-out render before its dispatcher callback.
                    // Only the fresh result tree may request the one scroll.
                    Render(saved with { });
                    LayoutResult();
                    LayoutResult();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.SequenceEqual([(0d, 0d)]), "Purchase did not request exactly one scroll to its notice.");

                    // A canceled Undo and unrelated refresh load the same receipt.
                    // The notice may become DraftRestored; its identity is unchanged.
                    Render(saved with { Notice = Sr5CareerCyberwarePurchaseNotices.DraftRestored,
                        Checkpoint = saved.Checkpoint! with { BoundCatalogDigest = new('d', 64) } });
                    LayoutResult();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.Count == 1, "Unchanged receipt replayed the outcome scroll.");

                    var undone = draft with { Notice = Sr5CareerCyberwarePurchaseNotices.UndoApplied };
                    SetNotice(undone);
                    // The follow-up load no longer carries the ephemeral Undo notice.
                    Render(draft with { Notice = Sr5CareerCyberwarePurchaseNotices.DraftRestored });
                    Require(body.Children[0] is Border { Content: Label { Text: var message } }
                        && message == Sr5CareerFlowStrings.Text("Purchase undone. The implant and its expense were removed, and nuyen and Essence hole values were restored.")
                        && body.Children[1] is Border { AutomationId: "career-cyberware-purchase-binding", Content: VerticalStackLayout funds }
                        && funds.Children.OfType<Grid>().Single().Children.OfType<Label>().Select(label => label.Text)
                            .SequenceEqual([Sr5CareerFlowStrings.Text("Available nuyen"),
                                Sr5CareerFlowStrings.Format("{0} nuyen", catalog.AvailableNuyen.ToString("0.##", CultureInfo.CurrentCulture))]),
                        "Undo feedback did not precede the restored available funds.");
                    Require(requests.Count == 1, "Undo scrolled before layout.");
                    LayoutResult();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.Count == 2 && requests[^1] == (0d, 0d), "Undo did not reveal restored funds once.");
                    Render(draft with { Notice = Sr5CareerCyberwarePurchaseNotices.DraftRestored,
                        Checkpoint = new(Sr5CareerCyberwarePurchaseSchemas.CheckpointV1, draft.WorkspaceId,
                            catalog.ContentRevision, catalog.CharacterDigest, catalog.CatalogDigest,
                            draft.Selection, Sr5CareerCyberwarePurchasePhase.Editing, null, null) });
                    LayoutResult();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.Count == 2, "Undo scroll repeated on refresh.");

                    Invoke("SelectionUpdated", draft);
                    foreach (string notice in new[]
                    {
                        Sr5CareerCyberwarePurchaseNotices.CommitApplied,
                        Sr5CareerCyberwarePurchaseNotices.CommitRecovered,
                        Sr5CareerCyberwarePurchaseNotices.CommitNotApplied,
                        Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown
                    })
                    {
                        int before = requests.Count;
                        var result = notice is Sr5CareerCyberwarePurchaseNotices.CommitApplied
                            or Sr5CareerCyberwarePurchaseNotices.CommitRecovered
                            ? Saved(notice) : draft with { Notice = notice };
                        if (notice == Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown)
                            result = result with { Checkpoint = Saved(notice).Checkpoint! with
                                { Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown, Receipt = null } };
                        Render(result);
                        Require(requests.Count == before, "Recovery scrolled before layout.");
                        LayoutResult();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(requests.Count == before + 1 && requests[^1] == (0d, 0d),
                            "New purchase/recovery outcome was not revealed: " + notice);
                        Render(result with { Notice = result.HasAppliedReceipt
                            ? Sr5CareerCyberwarePurchaseNotices.DraftRestored : notice });
                        LayoutResult();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(requests.Count == before + 1, "Recovery outcome scrolled twice: " + notice);
                    }
                }
                else
                {
                    var result = scenario == "edit"
                        ? draft with { Notice = Sr5CareerCyberwarePurchaseNotices.UndoApplied }
                        : Saved(Sr5CareerCyberwarePurchaseNotices.CommitApplied);
                    SetNotice(result);
                    Render(result);
                    if (scenario != "departure-before-layout") LayoutResult();
                    if (scenario.StartsWith("departure", StringComparison.Ordinal)) Invoke("OnDisappearing");
                    else if (scenario == "new-render")
                    {
                        Invoke("SelectionUpdated", draft);
                        Render(draft with { });
                    }
                    else if (scenario == "edit") Markup().Text = "1";
                    else fixture.Change(scenario);
                    if (scenario == "departure-before-layout") LayoutResult();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(requests.Count == 0, "Stale result callback scrolled after " + scenario);
                    if (scenario is "owner" or "owner-aba" or "workspace" || scenario.StartsWith("departure", StringComparison.Ordinal))
                    {
                        SetNotice(result); // An old async completion arrives late.
                        var fresh = fixture.Coordinator.LoadCareerCyberwarePurchase();
                        Invoke("RenderCatalog", fresh);
                        Require(!body.Children.OfType<Border>().Any(card => card.Content is Label
                            { AutomationId: "career-cyberware-purchase-notice" }),
                            "Old operation notice survived " + scenario);
                    }
                }
                Require(fixture.Writes == writes && fixture.WorkspaceWrites == 0 && fixture.RuleMutations == 0,
                    "Outcome visibility changed a draft, runner or transaction.");
                Require(fixture.Owners.ActiveLeases == 0, "Outcome visibility retained an owner lease.");
                Console.WriteLine("PASS managed cyberware outcome visibility: " + scenario);
            }
            finally { Invoke("OnDisappearing"); }
        }
    }

    private static async Task VerifyCyberwareSearchAsync(AfterRunAuthorityHarness.IssuedPageUiContext ui)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (locale, placeholder, emptyText) in new[]
            {
                ("en-US", "Search by name, category, book or page", "No matching cyberware."),
                ("de-DE", "Nach Name, Kategorie, Buch oder Seite suchen", "Keine passende Cyberware."),
                ("es-ES", "Buscar por nombre, categoría, libro o página", "No se encontró ciberware.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                using var fixture = new Fixture { UseSearchCatalog = true };
                typeof(RunnerSessionCoordinator).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(fixture.Coordinator, true);
                int preparations = 0;
                fixture.BeforePrepare = () => Interlocked.Increment(ref preparations);
                var page = new Sr5CareerCyberwareCatalogPage(fixture.Coordinator);
                var navigation = CommerceSelectionNavigation.Create();
                ((NavigationProxy)page.Navigation).Inner = (INavigation)navigation;
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                body.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(body.IsEnabled) && body.IsEnabled) rendered.TrySetResult();
                };
                void Lifecycle(string name) => page.GetType().GetMethod(name,
                    BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!.Invoke(page, null);
                Task appearance = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
                try
                {
                    await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    var mounted = body.Children.ToArray();
                    SearchBar search = body.Children.OfType<SearchBar>().Single();
                    Label empty = body.Children.OfType<Label>().Single(label => label.AutomationId == "career-cyberware-catalog-no-results");
                    Label[] headings = body.Children.OfType<Label>().Where(label => label != empty).ToArray();
                    Border[] rows = body.Children.OfType<Border>().ToArray();
                    Button[] choices = rows.Select(row => row.Content).OfType<Grid>()
                        .SelectMany(row => row.Children.OfType<Button>()).ToArray();
                    string[] sourceIds =
                    [
                        "99999999999949998999999999999999", "88888888888848888888888888888888",
                        "66666666666646668666666666666666", "11111111111141118111111111111111"
                    ];
                    Require(ReferenceEquals(mounted[0], search) && search.Placeholder == placeholder && empty.Text == emptyText,
                        locale + ": catalog search/empty copy or placement changed.");
                    Require(headings.Select(label => label.Text).SequenceEqual(["BODYWARE", "HEADWARE"])
                        && choices.Select(button => button.AutomationId).SequenceEqual(sourceIds.Select(id => "career-cyberware-source-" + id)),
                        "Catalog grouping, order or exact source identities changed.");
                    int prepared = preparations;
                    search.Text = " sIM ";
                    Require(rows.Select(row => row.IsVisible).SequenceEqual([false, true, false, true])
                        && headings.All(label => label.IsVisible) && !empty.IsVisible && search.Text == " sIM ",
                        "Partial name filtering did not trim and ignore case, or collapsed duplicate identities.");
                    search.Text = " bOdY ";
                    Require(rows.Select(row => row.IsVisible).SequenceEqual([true, true, false, false])
                        && headings[0].IsVisible && !headings[1].IsVisible && !empty.IsVisible,
                        "Category search did not preserve the matching group or hide the empty group.");
                    foreach (string reference in new[] { " cf ", "76" })
                    {
                        search.Text = reference;
                        Require(rows.Select(row => row.IsVisible).SequenceEqual([true, false, false, false])
                            && headings[0].IsVisible && !headings[1].IsVisible && !empty.IsVisible,
                            "Book or page search returned the wrong source.");
                    }
                    search.Text = "no-such-implant";
                    Require(empty.IsVisible && rows.All(row => !row.IsVisible) && headings.All(label => !label.IsVisible),
                        "No-match search retained choices or omitted its empty state.");
                    search.Text = "   ";
                    Require(rows.All(row => row.IsVisible) && headings.All(label => label.IsVisible) && !empty.IsVisible,
                        "Whitespace search did not restore all categories.");
                    search.Text = null;
                    Require(rows.All(row => row.IsVisible) && headings.All(label => label.IsVisible) && !empty.IsVisible
                        && body.Children.SequenceEqual(mounted) && ReferenceEquals(search.Parent, body),
                        "Clearing search replaced the input/rows, changed order or failed to restore choices.");
                    Require(prepared > 0 && preparations == prepared && fixture.Writes == 0
                        && fixture.WorkspaceWrites == 0 && fixture.RuleMutations == 0 && navigation.PopCalls == 0,
                        "Typing reloaded Core, edited a draft, committed or navigated.");
                    search.Text = "sim";
                    ((IButtonController)choices[1]).SendClicked();
                    Require(fixture.CyberCheckpoint?.Selection.SourceId.Value.ToString("N") == sourceIds[1]
                        && fixture.Writes == 1 && navigation.PopCalls == 1 && fixture.WorkspaceWrites == 0,
                        "Filtered duplicate-name row selected the wrong source or committed the runner.");
                    navigation.Complete(page);
                    bool[] visibility = rows.Select(row => row.IsVisible).ToArray();
                    page.GetType().GetMethod("RenderCatalog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page,
                        [Sr5CareerCyberwarePurchaseSnapshot.Blocked(default, CharacterCyberwarePurchaseBlockers.SourceAuthorityUnavailable)]);
                    search.Text = "body";
                    Require(rows.Select(row => row.IsVisible).SequenceEqual(visibility)
                        && !body.Children.OfType<SearchBar>().Any()
                        && body.Children.OfType<Border>().Count() == 1,
                        "Unavailable catalog added search or a detached input filtered its former snapshot.");
                    Lifecycle("OnDisappearing");
                    search.Text = "no-such-implant";
                    Require(rows.Select(row => row.IsVisible).SequenceEqual(visibility),
                        "Departed catalog input still filtered its retained rows.");
                    Console.WriteLine("PASS snapshot-only native cyberware search: " + locale);
                }
                finally { Lifecycle("OnDisappearing"); }
                await appearance.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    private static async Task VerifyCatalogRetryAsync(AfterRunAuthorityHarness.IssuedPageUiContext ui)
    {
        foreach (string kind in new[] { "purchase", "cyberware", "cyberware-grade", "recipe", "drug-grade", "drug-component" })
        {
            using var fixture = new Fixture(ownerBound: true);
            typeof(RunnerSessionCoordinator).GetField("_initialized", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(fixture.Coordinator, true);
            ContentPage page = kind switch
            {
                "purchase" => new Sr5CareerCyberwarePurchasePage(fixture.Coordinator),
                "cyberware" => new Sr5CareerCyberwareCatalogPage(fixture.Coordinator),
                "cyberware-grade" => new Sr5CareerCyberwareGradePage(fixture.Coordinator),
                "recipe" => new Sr5CareerCustomDrugRecipePage(fixture.Coordinator),
                "drug-grade" => new Sr5CareerCustomDrugGradePage(fixture.Coordinator),
                _ => new Sr5CareerCustomDrugComponentPage(fixture.Coordinator)
            };
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            void Lifecycle(string name) => page.GetType().GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)!.Invoke(page, null);
            int preparations = 0;
            fixture.BeforePrepare = () =>
            {
                Interlocked.Increment(ref preparations);
                throw new IOException("injected-private-document-detail");
            };
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            body.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(body.IsEnabled) && body.IsEnabled) failed.TrySetResult();
            };
            int offUi = 0;
            body.ChildAdded += (_, _) => { if (!ReferenceEquals(SynchronizationContext.Current, ui)) offUi++; };
            Task appearance = ui.BeginAsyncVoid(() => Lifecycle("OnAppearing"));
            try
            {
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await appearance.WaitAsync(TimeSpan.FromSeconds(10));
                Button Retry()
                {
                    Require(body.IsEnabled && body.Children.Count == 2
                        && body.Children.OfType<Label>().Single().AutomationId == "career-commerce-load-failed",
                        kind + ": failed load left disabled or stale controls.");
                    Require(!body.Children.OfType<Label>().Single().Text.Contains("injected-private-document-detail"),
                        kind + ": raw exception leaked into purchase feedback.");
                    return body.Children.OfType<Button>().Single(button => button.AutomationId == "career-commerce-retry");
                }
                Button first = Retry();
                await ui.BeginAsyncVoid(() => ((IButtonController)first).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                Require(preparations == 2, kind + ": retry did not reload exactly once after another failure.");
                Button second = Retry();
                // A retained callback from the previous failed render cannot supersede the current one.
                await ui.BeginAsyncVoid(() => ((IButtonController)first).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                Require(preparations == 2, kind + ": stale retry started a load.");

                fixture.BeforePrepare = () => Interlocked.Increment(ref preparations);
                await ui.BeginAsyncVoid(() =>
                {
                    ((IButtonController)second).SendClicked();
                    ((IButtonController)second).SendClicked();
                }).WaitAsync(TimeSpan.FromSeconds(10));
                Require(preparations == 3 && body.IsEnabled && body.Children.Count > 1
                    && !body.Children.OfType<ActivityIndicator>().Any()
                    && !body.Children.OfType<Button>().Any(button => button.AutomationId == "career-commerce-retry"),
                    kind + ": successful retry did not render once.");
                Require(fixture.Writes == 0 && fixture.WorkspaceWrites == 0 && fixture.RuleMutations == 0,
                    kind + ": retry mutated a draft, runner, or transaction.");
                Require(offUi == 0 && fixture.Owners.ActiveLeases == 0,
                    kind + ": retry left UI context or retained an owner lease.");
                Lifecycle("OnDisappearing");
                await ui.BeginAsyncVoid(() => ((IButtonController)second).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                Require(preparations == 3 && !body.IsEnabled, kind + ": departed retry reloaded or enabled the page.");
                Console.WriteLine("PASS commerce catalog retry/repeated failure/double tap/stale callback: " + kind);
            }
            finally { Lifecycle("OnDisappearing"); }
            await appearance.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Stale selector was accepted.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private sealed class CommerceTestDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("chummer-commerce-owners-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

    private sealed class Fixture : IDisposable, ICharacterCyberwarePurchaseAuthority,
        ICharacterCustomDrugAuthority, ISr5CareerCyberwareWorkspaceStore, ISr5CareerCustomDrugWorkspaceStore,
        ISr5CareerCyberwarePurchaseCheckpointStore, ISr5CareerCustomDrugRecipeCheckpointStore
    {
        private static readonly CharacterWorkspaceId Workspace = new("commerce-selector-runner");
        private string _xml = "<character><created>True</created><nuyen>100000</nuyen><cyberwares/><expenses/></character>";
        private long _revision = 7;
        private string _catalog = new('a', 64);
        private string _rules = new('c', 64);
        private CharacterOverviewState _state;
        public CharacterOverviewState Overview { get => _state; set => _state = value; }
        public OwnerContextStamp? ShellOwnerOverride { get; set; }
        public RunnerSessionCoordinator Coordinator { get; }
        public int Writes { get; private set; }
        public int WorkspaceWrites { get; private set; }
        public int RuleMutations { get; private set; }
        public AfterRunAuthorityHarness.ControlledLinkedOwner Owners { get; } = new();
        public Action? BeforePrepare { get; set; }
        public bool UseSearchCatalog { get; set; }
        private bool _wrongPreparationRevision;
        public Sr5CareerCyberwarePurchaseCheckpoint? CyberCheckpoint { get; private set; }
        public Sr5CareerCustomDrugRecipeCheckpoint? DrugCheckpoint { get; private set; }
        private readonly CharacterCyberwareSourceId _source = new(Guid.Parse("11111111-1111-4111-8111-111111111111"));
        private readonly CharacterCyberwareGradeId _grade = new(Guid.Parse("22222222-2222-4222-8222-222222222222"));
        private readonly CharacterCustomDrugGradeId _drugGrade = new(Guid.Parse("33333333-3333-4333-8333-333333333333"));
        public CharacterCustomDrugComponentId FoundationId { get; } = new(Guid.Parse("44444444-4444-4444-8444-444444444444"));

        public Fixture(bool ownerBound = true)
        {
            var creation = Program.NewCreationOverview(Workspace, _revision, _revision);
            _state = creation with
            {
                Profile = creation.Profile! with { Created = true },
                Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, [])
            };
            if (ownerBound)
                _state = _state with
                {
                    DisplayOwnerContext = Owners.Capture(),
                    Session = _state.Session with { OwnerContext = Owners.Capture() }
                };
            Coordinator = new RunnerSessionCoordinator(
                StrictPageProxy.Create<ICharacterOverviewPresenter>(() => _state),
                ownerBound ? CommerceOwnerClient.Create(Owners) : null!, null!, null!, null!, null!, null!,
                StrictPageProxy.Create<IShellPresenter>(() => ShellState.Empty with { OwnerContext = ShellOwnerOverride ?? _state.DisplayOwnerContext }),
                null!, null!, null!, null!, null!,
                StrictPageProxy.Create<Chummer.Android.Platform.IAndroidAccountLinkService>(), null!, null!,
                careerCyberwarePurchaseService: new(this, this, this),
                careerCustomDrugRecipeService: new(this, this, this),
                damageJournalOwnerAccessor: ownerBound ? Owners : null,
                commerceOwnerAdmission: ownerBound ? new CareerCommerceOwnerAdmission(Owners) : null);
        }

        public void Dispose() => Coordinator.Dispose();

        public void Change(string change)
        {
            switch (change)
            {
                case "preparation-revision": _wrongPreparationRevision = true; break;
                case "owner":
                    Owners.Set(new OwnerScope("another-owner"));
                    _state = _state with { DisplayOwnerContext = Owners.Capture(),
                        Session = _state.Session with { OwnerContext = Owners.Capture() } };
                    break;
                case "owner-aba":
                    Owners.Set(new OwnerScope("another-owner"));
                    Owners.Set(OwnerScope.LocalSingleUser);
                    _state = _state with { DisplayOwnerContext = Owners.Capture(),
                        Session = _state.Session with { OwnerContext = Owners.Capture() } };
                    break;
                case "command":
                    CyberCheckpoint = CyberCheckpoint! with { Command = CyberCheckpoint!.Command! with
                        { NewInstanceId = new(Guid.NewGuid()) } };
                    DrugCheckpoint = DrugCheckpoint! with { Command = DrugCheckpoint!.Command! with
                        { NewDrugInstanceId = new(Guid.NewGuid()) } };
                    break;
                case "workspace": _state = _state with { WorkspaceId = new("another-runner") }; break;
                case "revision": _revision++; break;
                case "character": _xml = _xml.Replace("100000", "99999", StringComparison.Ordinal); break;
                case "catalog": _catalog = new('b', 64); break;
                case "rules": _rules = new('d', 64); break;
                case "draft":
                    var cyber = Coordinator.LoadCareerCyberwarePurchase();
                    Coordinator.UpdateCareerCyberwarePurchaseSelection(cyber, cyber.Selection with { FreeCost = true });
                    var drug = Coordinator.LoadCareerCustomDrugRecipe();
                    Coordinator.UpdateCareerCustomDrugRecipeSelection(drug, drug.Selection with { Name = "newer" });
                    break;
                case "phase":
                    Coordinator.ReviewCareerCustomDrugRecipe(Coordinator.LoadCareerCustomDrugRecipe());
                    Coordinator.ReviewCareerCyberwarePurchase(Coordinator.LoadCareerCyberwarePurchase());
                    break;
                default: throw new InvalidOperationException(change);
            }
        }

        public void PrepareDrugReview()
        {
            var original = Coordinator.LoadCareerCustomDrugRecipe();
            Coordinator.UpdateCareerCustomDrugRecipeSelection(original, original.Selection with
                { Name = "ready", Components = [new(FoundationId, 1)] });
        }

        public CharacterCyberwarePurchasePreparation Prepare(string xml, long revision)
        {
            BeforePrepare?.Invoke();
            if (_wrongPreparationRevision) revision++;
            CharacterCyberwarePurchaseGrade[] grades =
            [
                new(_grade, "Standard", 1m, 1m, 0),
                new(new(Guid.Parse("55555555-5555-4555-8555-555555555555")), "Alpha", 1.2m, 0.8m, 2)
            ];
            var entry = new CharacterCyberwarePurchaseCatalogEntry(_source, "Simrig", "Headware",
                "0.1", "[0]", "6", "5000", "SR5", "452", true, "", [], grades);
            CharacterCyberwarePurchaseCatalogEntry[] entries =
            [entry, entry with { SourceId = new(Guid.Parse("66666666-6666-4666-8666-666666666666")), Name = "Other" }];
            if (UseSearchCatalog)
                entries = [.. entries,
                    entry with { SourceId = new(Guid.Parse("88888888-8888-4888-8888-888888888888")), Category = "Bodyware" },
                    entry with { SourceId = new(Guid.Parse("99999999-9999-4999-8999-999999999999")), Name = "Datajack", Category = "Bodyware", SourceBook = "CF", Page = "76" }];
            return new(true, [], revision, CharacterCyberwarePurchaseRules.ComputeCharacterDigest(xml),
                _catalog, "sr5-test", new('b', 64), 100000m, false, null, null,
                new(false, false, 1m, false, 1m, 2, false, []),
                entries, []);
        }

        public CharacterCyberwarePurchaseQuote Quote(CharacterCyberwarePurchasePreparation preparation, CharacterCyberwarePurchaseSelection selection)
            => CharacterCyberwarePurchaseRules.Quote(preparation, selection);
        public CharacterCyberwarePurchaseCommitResult Commit(string xml, long revision, CharacterCyberwarePurchaseCommand command)
        { RuleMutations++; throw new InvalidOperationException("Selector must not commit."); }
        public CharacterCyberwarePurchaseCommitResult Undo(string xml, long revision, CharacterCyberwarePurchaseUndoCommand command)
        { RuleMutations++; throw new InvalidOperationException("Selector must not undo."); }

        public CharacterCustomDrugPreparation Prepare(string xml, long revision, CharacterCustomDrugContext context)
        {
            BeforePrepare?.Invoke();
            if (_wrongPreparationRevision) revision++;
            var foundation = new CharacterCustomDrugComponentSource(FoundationId, "Foundation",
                CharacterCustomDrugComponentCategory.Foundation, 1, 2, CharacterCustomDrugLegality.Restricted,
                100m, 1, 1, "SR5", "414", new('f', 64), ["source-anchor"],
                [new(1, [], [], [], [], 0, 0, 0, 0, 1), new(2, [], [], [], [], 0, 0, 0, 0, 1)]);
            var grade = new CharacterCustomDrugGrade(_drugGrade, "Standard", 1m, 0, "SR5", new('d', 64), ["grade"]);
            return new(true, [], context, CharacterCustomDrugQuotePurpose.RecipeDefinition, revision,
                CharacterCustomDrugRules.ComputeCharacterDigest(xml), _catalog, _rules, "sr5-test", 100000m,
                new(true, false, false, 8, 100m, 2),
                [grade, grade with { Id = new(Guid.Parse("77777777-7777-4777-8777-777777777777")), Name = "Other" }],
                [foundation]);
        }
        public CharacterCustomDrugQuote Quote(CharacterCustomDrugPreparation preparation, CharacterCustomDrugSelection selection)
            => CharacterCustomDrugRules.Quote(preparation, selection);
        public CharacterCustomDrugCommitResult Commit(string xml, long revision, CharacterCustomDrugContext context, CharacterCustomDrugCommitCommand command)
        { RuleMutations++; throw new InvalidOperationException("Selector must not commit."); }
        public CharacterCustomDrugCommitResult LookupReceipt(string xml, long revision, CharacterCustomDrugContext context, CharacterCustomDrugCommitCommand command)
            => throw new InvalidOperationException("Unexpected receipt lookup.");
        public CharacterCustomDrugCommitResult Undo(string xml, long revision, CharacterCustomDrugContext context, CharacterCustomDrugUndoCommand command)
        { RuleMutations++; throw new InvalidOperationException("Selector must not undo."); }

        Sr5CareerCyberwareWorkspaceSnapshot? ISr5CareerCyberwareWorkspaceStore.Read(CharacterWorkspaceId id)
            => new(id, _revision, _revision, new(_xml, "sr5"));
        Sr5CareerCustomDrugWorkspaceSnapshot? ISr5CareerCustomDrugWorkspaceStore.Read(CharacterWorkspaceId id)
            => new(id, _revision, _revision, new(_xml, "sr5"));
        public Sr5CareerCyberwareWorkspaceWriteResult ReplaceAndCheckpoint(Sr5CareerCyberwareWorkspaceSnapshot expected, string xml)
        { WorkspaceWrites++; throw new InvalidOperationException("Unexpected workspace write."); }
        public Sr5CareerCustomDrugWorkspaceWriteResult ReplaceAndCheckpoint(Sr5CareerCustomDrugWorkspaceSnapshot expected, string xml)
        { WorkspaceWrites++; throw new InvalidOperationException("Unexpected workspace write."); }

        Sr5CareerCyberwarePurchaseCheckpoint? ISr5CareerCyberwarePurchaseCheckpointStore.Read(CharacterWorkspaceId id)
            => CyberCheckpoint;
        Sr5CareerCustomDrugRecipeCheckpoint? ISr5CareerCustomDrugRecipeCheckpointStore.Read(CharacterWorkspaceId id)
            => DrugCheckpoint is { } checkpoint
                ? checkpoint with { Selection = checkpoint.Selection with { Components = checkpoint.Selection.Components.ToArray() } }
                : null;
        public void Write(Sr5CareerCyberwarePurchaseCheckpoint checkpoint) { CyberCheckpoint = checkpoint; Writes++; }
        public void Write(Sr5CareerCustomDrugRecipeCheckpoint checkpoint) { DrugCheckpoint = checkpoint; Writes++; }
        void ISr5CareerCyberwarePurchaseCheckpointStore.Clear(CharacterWorkspaceId id) => CyberCheckpoint = null;
        void ISr5CareerCustomDrugRecipeCheckpointStore.Clear(CharacterWorkspaceId id) => DrugCheckpoint = null;
    }
}

public interface ICommerceOwnerClient : IChummerClient, IOwnerBoundShellStateClient, IOwnerBoundWorkspaceMutationClient { }

public class CommerceImplantPreviewService : DispatchProxy
{
    public ICharacterCareerImplantCommerceService Inner { get; set; } = null!;
    public Action? AfterPreview { get; set; }
    public bool LoseCommitResponse { get; set; }
    public bool LoseLookupResponse { get; set; }
    public bool CommitResponseLost { get; private set; }
    public int CommitCalls { get; private set; }
    public int FinalizeDispatchCalls { get; private set; }
    public CharacterCareerImplantCommerceReceipt? CommitReceipt { get; private set; }
    public List<(CharacterWorkspaceId WorkspaceId, Guid OperationId, string CommandDigest)> Lookups { get; } = [];

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "Commit")
        {
            CommitCalls++;
            var committed = Inner.Commit((OwnerContextStamp)args![0]!,
                (CharacterCareerImplantCommerceCommand)args[1]!, (CancellationToken)args[2]!);
            CommitReceipt = committed.Receipt;
            if (LoseCommitResponse && committed.Outcome == CharacterCareerImplantCommerceOutcome.Applied
                && committed.Receipt is { NeverApplied: false })
            {
                CommitResponseLost = true;
                throw new IOException("Implant commit response lost after the real Core commit.");
            }
            return committed;
        }
        if (method.Name == "Lookup")
            Lookups.Add(((CharacterWorkspaceId)args![1]!, (Guid)args[2]!, (string)args[3]!));
        if (method.Name == "FinalizeDispatch") FinalizeDispatchCalls++;
        object? result = method!.Invoke(Inner, args);
        if (method.Name == "Preview") AfterPreview?.Invoke();
        if (method.Name == "Lookup" && LoseLookupResponse)
            throw new IOException("Implant lookup response unavailable until the page is reopened.");
        return result;
    }
}

public class CommerceOwnerClient : DispatchProxy
{
    private IOwnerContextLeaseAccessor _owners = null!;
    public static ICommerceOwnerClient Create(IOwnerContextLeaseAccessor owners)
    {
        var client = Create<ICommerceOwnerClient, CommerceOwnerClient>();
        ((CommerceOwnerClient)(object)client)._owners = owners;
        return client;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
        => method?.Name == "CaptureOwnerContext" ? _owners.Capture()
            : throw new InvalidOperationException("Unexpected commerce client call: " + method?.Name);
}

public class CommerceSelectionNavigation : DispatchProxy
{
    private readonly TaskCompletionSource<Page> _pop = new();
    public int PopCalls { get; private set; }
    public static CommerceSelectionNavigation Create()
    {
        INavigation proxy = Create<INavigation, CommerceSelectionNavigation>();
        return (CommerceSelectionNavigation)proxy;
    }
    public void Complete(Page page) => _pop.SetResult(page);
    protected override object? Invoke(MethodInfo? method, object?[]? args)
        => method?.Name switch
        {
            "PopAsync" => Pop(),
            "get_ModalStack" or "get_NavigationStack" => Array.Empty<Page>(),
            _ => throw new InvalidOperationException("Unexpected navigation: " + method?.Name)
        };
    private Task<Page> Pop() { PopCalls++; return _pop.Task; }
}
