using System.Globalization;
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

    private static CharacterCareerGearSaleNode GearDisplayNode(Guid id, string xml, bool cost = true, string name = "Medkit")
        => new(id, name, "node-" + id.ToString("D"), xml,
            cost ? new(6, 2.5m, "40", 1m, false, 1, []) : null, 1000m, []) { RemovalBlockers = [] };

    private static async Task GearDuplicateItemsAsync(CharacterCareerGearOperationKind kind)
    {
        // Same prefix and identical descriptors: neither names, short GUID prefixes nor list positions select a copy.
        var firstId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var secondId = Guid.Parse("11111111-1111-1111-1111-111111111112");
        var first = GearDisplayNode(firstId, $"<gear><guid>{firstId:D}</guid><location>Go bag</location><children /></gear>");
        var second = GearDisplayNode(secondId, $"<gear><guid>{secondId:D}</guid><location>Go bag</location><children /></gear>");
        var coordinator = new RunnerSessionCoordinator();
        CareerGearSaleScreen Screen(params CharacterCareerGearSaleNode[] rows)
            => new(coordinator.Current, coordinator.Current.Owner, null, new(null!, rows), OperationKind: kind);
        void Read(CareerGearSaleScreen screen)
            => coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(screen));
        coordinator.GearPreview = (screen, row, percent) =>
        {
            var request = kind == CharacterCareerGearOperationKind.Remove
                ? CharacterCareerGearSaleRequest.ForRemoval(default, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision)
                : new CharacterCareerGearSaleRequest(default, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision,
                    percent, Guid.NewGuid(), new DateTimeOffset(2042, 3, 17, 12, 0, 0, TimeSpan.Zero));
            var quote = new CharacterCareerGearSaleQuote(row, 100m, 0m, 37.5m, 1037.5m,
                "<expense><reason>Sale: Medkit</reason><amount>37.5</amount></expense>")
            {
                RemovedItems = kind == CharacterCareerGearOperationKind.Remove
                    ? [new(row.InstanceId!.Value, row.Name, 2.5m, row.NodeRevision)] : null
            };
            return new(request, null!, quote);
        };
        Read(Screen(first, second));
        var page = new CareerGearSalePage(coordinator, coordinator.Current, kind);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        string Label(Guid id) => Find<Label>(page, GearId(kind, "item-label-" + id.ToString("D"))).Text!;
        string firstLabel = Label(firstId), secondLabel = Label(secondId);
        Check(firstLabel != secondLabel && firstLabel.Contains(Sr5CareerFlowStrings.Format("Copy {0}", 1))
            && secondLabel.Contains(Sr5CareerFlowStrings.Format("Copy {0}", 2)), "identical saved names have distinct copy labels");
        Check(secondLabel.Contains(Sr5CareerFlowStrings.Format("Location: {0}", "Go bag"))
            && secondLabel.Contains(Sr5CareerFlowStrings.Format("Rating: {0}", 6)), "chooser shows actual location and rating");
        Equal(Sr5CareerFlowStrings.Format("Whole stack: {0}", 2.5m),
            Find<Label>(page, GearId(kind, "quantity-" + secondId.ToString("D"))).Text!, "both operations show actual stack quantity");
        Check(!VisibleText(page).Contains(firstId.ToString("D")) && !VisibleText(page).Contains(secondId.ToString("D")),
            "full saved IDs do not occupy the default chooser");
        var identity = Find<Label>(page, GearId(kind, "item-" + secondId.ToString("D")));
        var oldToggle = Button(page, identity.AutomationId + "-toggle");
        Equal(Sr5CareerFlowStrings.Text("Show saved item ID"), oldToggle.Text!, "saved-ID disclosure is localized");
        await ClickAsync(page, oldToggle);
        Check(identity.IsVisible && identity.Text!.Contains(secondId.ToString("D")), "full exact identity remains accessible");
        var oldRow = Button(page, GearId(kind, "review-" + secondId.ToString("D")));
        Read(Screen(second, first));
        await ClickAsync(page, Button(page, GearId(kind, "reload")));
        Equal(firstLabel, Label(firstId), "reordering preserves first copy label");
        Equal(secondLabel, Label(secondId), "reordering preserves second copy label");
        await ClickAsync(page, oldRow);
        await ClickAsync(page, oldToggle);
        Check(identity.IsVisible, "detached disclosure cannot toggle an old identity");
        Equal(0, coordinator.GearPrepared.Count, "detached row cannot prepare a review");
        if (kind == CharacterCareerGearOperationKind.Sale)
            Find<Entry>(page, GearId(kind, "percent")).Text = 37.5m.ToString(CultureInfo.CurrentCulture);
        await ClickAsync(page, Button(page, GearId(kind, "review-" + secondId.ToString("D"))));
        var original = coordinator.GearPrepared.Single();
        Equal(secondId, coordinator.GearSelections.Last()!.Value, "draft targets exact selected saved instance");
        Equal(secondId, original.Request.InstanceId, "review targets exact selected saved instance");
        Equal(second.NodeRevision, original.Request.ExpectedNodeRevision, "review preserves selected node revision");
        string reviewIdentity = GearId(kind, kind == CharacterCareerGearOperationKind.Remove
            ? "identity-" + secondId.ToString("D") : "identity");
        if (kind == CharacterCareerGearOperationKind.Remove)
        {
            Equal(Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", secondLabel, 2.5m),
                Find<Label>(page, GearId(kind, "item-" + secondId.ToString("D"))).Text!, "removal review preserves copy and whole-stack witness");
            Check(GearHas(page, kind, "consequences"), "removal consequences remain visible");
        }
        else
        {
            Equal(secondLabel, Find<Label>(page, GearId(kind, "item-label")).Text!, "sale review preserves the chooser copy label");
            Equal(37.5m, original.Request.ResalePercent, "review retains explicit percentage");
            Equal(Sr5CareerFlowStrings.Format("Entire stack: {0} · resale: {1}%", 2.5m, 37.5m),
                Find<Label>(page, GearId(kind, "terms")).Text!, "review preserves quantity and percentage");
            Equal(Sr5CareerFlowStrings.Format("Stack cost: {0} · sale proceeds: {1}", 100m, 37.5m),
                Find<Label>(page, GearId(kind, "proceeds")).Text!, "review preserves cost and proceeds");
            Equal(Sr5CareerFlowStrings.Format("Nuyen: {0} → {1}", 1000m, 1037.5m),
                Find<Label>(page, GearId(kind, "nuyen")).Text!, "review preserves balance consequence");
            Check(GearHas(page, kind, "expense") && GearHas(page, kind, "consequences"), "expense and consequences remain visible");
            Check(!VisibleText(page).Contains(original.Request.ExpenseId.ToString("D")), "expense ID is disclosed on demand");
            await ClickAsync(page, Button(page, GearId(kind, "expense-id-toggle")));
            Check(Find<Label>(page, GearId(kind, "expense-id")).Text!.Contains(original.Request.ExpenseId.ToString("D"))
                && GearHas(page, kind, "expense-id"), "full expense identity remains accessible");
        }
        Check(!Find<Label>(page, reviewIdentity).IsVisible, "review starts with full saved identity collapsed");
        await ClickAsync(page, Button(page, reviewIdentity + "-toggle"));
        Check(Find<Label>(page, reviewIdentity).Text!.Contains(secondId.ToString("D"))
            && Find<Label>(page, reviewIdentity).IsVisible, "review discloses the same full saved identity");
        Equal(0, coordinator.GearConfirmed.Count, "review and disclosure never confirm");
        var oldConfirm = Button(page, GearId(kind, "confirm"));
        var oldCancel = Button(page, GearId(kind, "cancel-review"));
        Read(Screen(first, second));
        await ClickAsync(page, oldCancel);
        Equal(1, coordinator.GearCanceled.Count, "cancel consumes only its captured review");
        if (kind == CharacterCareerGearOperationKind.Sale)
            Find<Entry>(page, GearId(kind, "percent")).Text = 37.5m.ToString(CultureInfo.CurrentCulture);
        await ClickAsync(page, Button(page, GearId(kind, "review-" + firstId.ToString("D"))));
        Equal(firstId, coordinator.GearPrepared.Last().Request.InstanceId, "new review targets the other duplicate");
        Equal(kind == CharacterCareerGearOperationKind.Remove
                ? Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", firstLabel, 2.5m) : firstLabel,
            Find<Label>(page, GearId(kind, kind == CharacterCareerGearOperationKind.Remove
                ? "item-" + firstId.ToString("D") : "item-label")).Text!, "new review retains the other copy label after another reorder");
        await ClickAsync(page, oldConfirm);
        await ClickAsync(page, oldCancel);
        Equal(0, coordinator.GearConfirmed.Count, "old confirm cannot confirm a new review");
        Equal(1, coordinator.GearCanceled.Count, "old cancel cannot cancel a new review");
        Read(Screen(second, first));
        await ClickAsync(page, Button(page, GearId(kind, "confirm")));
        Check(ReferenceEquals(coordinator.GearPrepared.Last(), coordinator.GearConfirmed.Single().Preview),
            "explicit confirmation dispatches exactly the current immutable command");
    }

    private static Task GearDisplayEvidenceAsync()
    {
        var childId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var parent = GearDisplayNode(Guid.NewGuid(), $"<gear><children><gear><guid>{childId:D}</guid></gear></children></gear>", name: "Case");
        var child = GearDisplayNode(childId, "<gear><rating>7</rating><qty>2.75</qty></gear>", cost: false);
        var displays = CareerGearSaleModel.DisplayItems([parent, child]);
        Check(displays[1].Label.Contains(Sr5CareerFlowStrings.Format("Stored in: {0}", "Case"))
            && displays[1].Label.Contains(Sr5CareerFlowStrings.Format("Rating: {0}", 7)), "saved parent and rating are available without a sale cost");
        Equal<decimal?>(2.75m, displays[1].Quantity, "saved quantity is available for cost-free removal");
        var absent = child with { InstalledXml = "<gear />" };
        var malformed = child with { InstalledXml = "<gear>" };
        var ambiguous = child with { InstalledXml = $"<gear><location>{Guid.NewGuid():D}</location><rating>3</rating><rating>4</rating><qty>unknown</qty></gear>" };
        foreach (var node in new[] { absent, malformed, ambiguous })
        {
            var display = CareerGearSaleModel.DisplayItems([node]).Single();
            Equal(node.Name, display.Label, "unavailable or ambiguous descriptors are not invented");
            Check(display.Quantity is null, "unavailable quantity is not replaced with a default");
        }
        Check(CareerGearSaleModel.CanReview(child, CharacterCareerGearOperationKind.Remove)
            && !CareerGearSaleModel.CanReview(child, CharacterCareerGearOperationKind.Sale), "display evidence never grants sale eligibility");
        return Task.CompletedTask;
    }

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
