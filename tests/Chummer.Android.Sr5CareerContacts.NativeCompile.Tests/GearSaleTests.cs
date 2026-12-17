using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Characters;

internal static partial class Program
{
    private static readonly CharacterCareerGearOperationKind[] GearKinds =
        [CharacterCareerGearOperationKind.Sale, CharacterCareerGearOperationKind.Remove];

    private static Task DamagedGearSelectionAsync(CharacterCareerGearOperationKind kind)
    {
        var root = Directory.CreateTempSubdirectory("chummer-gear-selection-");
        try
        {
            var owner = new OwnerContextStamp(OwnerScope.LocalSingleUser, "gear-selection", 1);
            var workspace = new CharacterWorkspaceId("runner");
            var binding = new CharacterCareerGearSaleBinding(owner.Owner.NormalizedValue, true, workspace,
                12, 12, "source", "aux", "rules", "runtime", "incarnation", "slot");
            var selection = new CareerGearSaleDraft(binding.OwnerId, true, workspace, binding.IncarnationId,
                binding.SlotGeneration, Guid.NewGuid(), kind == CharacterCareerGearOperationKind.Sale ? "37.5" : "")
                { OperationKind = kind };
            string key = CareerGearSaleJournal.Identity(owner, workspace);
            string suffix = kind == CharacterCareerGearOperationKind.Remove ? ".remove.json" : ".json";
            string path = Path.Combine(root.CreateSubdirectory("drafts").FullName, key + suffix);
            string digest = CharacterCareerGearSaleTransaction.Hash(JsonSerializer.Serialize(selection));
            byte[] Envelope(string hash) => JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Draft = selection, Digest = hash });
            var journal = new CareerGearSaleJournal(root.FullName);
            File.WriteAllBytes(path, Envelope(digest));
            Check(journal.ReadDraft(binding, kind) == selection, "valid gear selection reopens");
            Check(journal.ReadDraft(binding with { SlotGeneration = "later" }, kind) is null,
                "a replacement runner cannot inherit the selection");

            string pending = Path.Combine(root.FullName, key + ".json");
            File.WriteAllText(pending, "unresolved");
            File.WriteAllText(pending + ".intent", "retained");
            foreach (byte[] bytes in new[] { Envelope(new string('0', 64)), "{"u8.ToArray(), Array.Empty<byte>(), new byte[8193] })
            {
                File.WriteAllBytes(path, bytes);
                Check(journal.ReadDraft(binding, kind) is null, "unverified selection starts empty");
                var reopened = new CareerGearSaleJournal(root.FullName);
                Check(reopened.ReadDraft(binding, kind) is null, "reopen remains possible");
                Check(File.ReadAllBytes(path).SequenceEqual(bytes), "a read never replaces the draft");
                Check(File.ReadAllText(pending) == "unresolved" && File.ReadAllText(pending + ".intent") == "retained",
                    "neither pending copy is touched");
                try
                {
                    reopened.Read(owner, workspace);
                    throw new InvalidOperationException("Damaged pending work must still block a new operation.");
                }
                catch (JsonException) { }
            }
        }
        finally { root.Delete(recursive: true); }
        return Task.CompletedTask;
    }

    private static string GearId(CharacterCareerGearOperationKind kind, string suffix) =>
        (kind == CharacterCareerGearOperationKind.Remove ? "sr5-career-gear-remove-" : "sr5-career-gear-sale-") + suffix;

    private static bool GearHas(CareerGearSalePage page, CharacterCareerGearOperationKind kind, string suffix) =>
        Views(page).OfType<VisualElement>().Any(x => x.IsVisible && x.AutomationId == GearId(kind, suffix));

    private static async Task<CareerGearSalePage> OpenGearAsync(RunnerSessionCoordinator coordinator,
        CharacterCareerGearOperationKind kind)
    {
        var page = new CareerGearSalePage(coordinator, coordinator.Current, kind);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(1, coordinator.GearCalls.Count, "appearance and navigation share the initial catalog read");
        Check(GearHas(page, kind, "pending"), "the original operation starts unresolved");
        return page;
    }

    private static void FailGearCatalog(RunnerSessionCoordinator coordinator,
        CharacterCareerGearOperationKind kind, string refresh)
    {
        if (refresh == "throw")
            coordinator.GearReads.Enqueue(() => throw new IOException("private catalog failure"));
        else if (refresh == "missing")
            coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(coordinator.GearScreen(kind, catalog: false)));
    }

    private static void GearSavedResult(CareerGearSalePage page, CharacterCareerGearOperationKind kind)
    {
        Check(GearHas(page, kind, "saved"), "confirmed saved resolution must stay visible");
        Equal(Sr5CareerFlowStrings.Text(kind == CharacterCareerGearOperationKind.Remove ? "Gear removed." : "Gear sale saved."),
            Find<Label>(page, GearId(kind, "saved")).Text!, "saved status describes the outcome without claiming a catalog refresh");
        Check(!GearHas(page, kind, "not-applied") && !GearHas(page, kind, "pending"), "resolved save is not uncertain or refused");
    }

    private static void GearInventoryUnavailable(CareerGearSalePage page, CharacterCareerGearOperationKind kind)
    {
        Check(GearHas(page, kind, "inventory-refresh"), "unavailable catalog has its own refresh notice");
        Equal(Sr5CareerFlowStrings.Text("Couldn’t load your inventory. Refresh to see your saved gear."),
            Find<Label>(page, GearId(kind, "inventory-refresh")).Text!, "refresh notice explains the unavailable inventory");
        Check(!GearHas(page, kind, "select") && !GearHas(page, kind, "empty"), "missing catalog is neither a refreshed list nor an empty inventory");
        Check(!VisibleText(page).Contains("Current inventory is shown below.", StringComparison.OrdinalIgnoreCase)
            && !VisibleText(page).Contains(Sr5CareerFlowStrings.Text("Current inventory is shown below."), StringComparison.OrdinalIgnoreCase),
            "failed refresh must not claim that current inventory is displayed");
        Check(!VisibleText(page).Contains("private catalog failure"), "private read exception stays hidden");
        var reload = Button(page, GearId(kind, "reload"));
        Check(reload.IsVisible && reload.IsEnabled, "read-only catalog reload is available");
        Equal(Sr5CareerFlowStrings.Text("Refresh saved gear"), reload.Text!, "reload label explains the read action");
    }

    private static void GearNoMutation(RunnerSessionCoordinator coordinator)
    {
        Equal(0, coordinator.GearMutationAttempts, "refresh cannot prepare, confirm, cancel, or write another operation");
        Equal(1, coordinator.GearCalls.Count(x => x == "recover"), "retry must not look up or replay the original operation again");
    }

    private static async Task GearSavedAsync(CharacterCareerGearOperationKind kind, string refresh)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenGearAsync(coordinator, kind);
        var recover = Button(page, GearId(kind, "recover"));
        FailGearCatalog(coordinator, kind, refresh);
        await ClickAsync(page, recover);
        Check(coordinator.GearCalls.SequenceEqual(new[] { "catalog", "recover", "catalog" }), "saved resolution refreshes exactly once");
        GearSavedResult(page, kind);
        if (refresh != "success") GearInventoryUnavailable(page, kind);
        else
        {
            Check(GearHas(page, kind, "empty"), "a readable empty catalog is displayed");
            Check(!GearHas(page, kind, "inventory-refresh"), "successful catalog read has no failure notice");
        }

        var reload = Button(page, GearId(kind, "reload"));
        int calls = coordinator.GearCalls.Count;
        await ClickAsync(page, reload);
        Check(coordinator.GearCalls.Skip(calls).SequenceEqual(new[] { "catalog" }), "retry performs only one catalog read");
        GearSavedResult(page, kind);
        Check(GearHas(page, kind, "empty") && !GearHas(page, kind, "inventory-refresh"), "successful retry replaces the refresh notice with the catalog");
        calls = coordinator.GearCalls.Count;
        await ClickAsync(page, reload);
        await ClickAsync(page, recover);
        Equal(calls, coordinator.GearCalls.Count, "detached reload and recovery controls stay retired");
        GearNoMutation(coordinator);
    }

    private static async Task GearUnsuccessfulAsync(CharacterCareerGearOperationKind kind, CareerGearSaleStatus status)
    {
        var coordinator = new RunnerSessionCoordinator { GearOutcome = status };
        var page = await OpenGearAsync(coordinator, kind);
        FailGearCatalog(coordinator, kind, "throw");
        await ClickAsync(page, Button(page, GearId(kind, "recover")));
        Check(!GearHas(page, kind, "saved"), "uncertain and refused operations never display success after a failed read");
        if (status == CareerGearSaleStatus.NotApplied)
        {
            Check(GearHas(page, kind, "not-applied"), "refusal stays visible after the failed catalog read");
            GearInventoryUnavailable(page, kind);
        }
        int calls = coordinator.GearCalls.Count;
        await ClickAsync(page, Button(page, GearId(kind, "reload")));
        Check(coordinator.GearCalls.Skip(calls).SequenceEqual(new[] { "catalog" }), "retry after uncertainty or refusal only reads the catalog");
        Check(!GearHas(page, kind, "saved"), "readable catalog cannot turn uncertainty or refusal into success");
        Check(GearHas(page, kind, status == CareerGearSaleStatus.Pending ? "pending" : "not-applied"), "original outcome survives read-only retry");
        if (status == CareerGearSaleStatus.Pending)
            Check(GearHas(page, kind, "recover") && !GearHas(page, kind, "select"), "unresolved operation still requires original-result lookup");
        GearNoMutation(coordinator);
    }

    private static async Task GearOwnerSwitchAsync(CharacterCareerGearOperationKind kind, bool failure)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenGearAsync(coordinator, kind);
        FailGearCatalog(coordinator, kind, "missing");
        await ClickAsync(page, Button(page, GearId(kind, "recover")));
        GearSavedResult(page, kind);
        var previous = coordinator.GearScreen(kind);
        var delayed = new TaskCompletionSource<CareerGearSaleScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.GearReads.Enqueue(() => delayed.Task);
        var reload = Button(page, GearId(kind, "reload"));
        ((IButtonController)reload).SendClicked();
        var pending = page.LastAction;
        Check(!pending.IsCompleted, "catalog reload is held in flight");
        int calls = coordinator.GearCalls.Count;
        ((IButtonController)reload).SendClicked();
        Equal(calls, coordinator.GearCalls.Count, "double click cannot start a second catalog read");
        coordinator.Current = coordinator.Current with { OwnerKey = "owner-b" };
        page.NotifyCoordinatorChanged();
        Check(!GearHas(page, kind, "saved") && !GearHas(page, kind, "inventory-refresh"), "owner switch retires old outcome and refresh notice");
        if (failure) delayed.SetException(new IOException("private catalog failure"));
        else delayed.SetResult(previous);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!GearHas(page, kind, "saved") && !GearHas(page, kind, "empty") && !GearHas(page, kind, "inventory-refresh"),
            "late catalog completion cannot restore the previous owner's receipt or inventory");
        await ClickAsync(page, reload);
        Equal(calls, coordinator.GearCalls.Count, "previous owner's reload stays retired");
        GearNoMutation(coordinator);
    }
}
