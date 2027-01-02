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
        foreach (string reload in new[] { "same", "changed", "pending" })
            await GearRejectedDraftAsync(kind, reload);
        foreach (string result in new[] { "saved", "saved-copy-2", "request", "quote", "historical", "owner", "operation", "canceled" })
            await GearDuplicateItemsAsync(kind, result);
    }

    private static async Task GearRejectedDraftAsync(CharacterCareerGearOperationKind kind, string reload)
    {
        bool removal = kind == CharacterCareerGearOperationKind.Remove;
        var first = GearDisplayNode(Guid.NewGuid(), "<gear />");
        var second = GearDisplayNode(Guid.NewGuid(), "<gear />");
        var coordinator = new RunnerSessionCoordinator();
        CareerGearSaleScreen Screen(string slot = "slot")
        {
            var binding = new CharacterCareerGearSaleBinding(coordinator.Current.Owner.Owner.NormalizedValue, true,
                new CharacterWorkspaceId("runner"), coordinator.Current.Revision, coordinator.Current.Revision,
                "source", "aux", "rules", "runtime", "incarnation", slot);
            var draft = new CareerGearSaleDraft(binding.OwnerId, true, binding.WorkspaceId,
                binding.IncarnationId, binding.SlotGeneration, first.InstanceId,
                removal ? "" : 12.5m.ToString(CultureInfo.CurrentCulture)) { OperationKind = kind };
            return new(coordinator.Current, coordinator.Current.Owner, null, new(binding, [first, second]),
                Draft: draft, OperationKind: kind);
        }
        coordinator.GearPreview = (screen, row, percent) =>
        {
            var request = removal
                ? CharacterCareerGearSaleRequest.ForRemoval(screen.Catalog!.Binding.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision)
                : new CharacterCareerGearSaleRequest(screen.Catalog!.Binding.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value,
                    row.NodeRevision, percent, Guid.NewGuid(), new DateTimeOffset(2042, 3, 17, 12, 0, 0, TimeSpan.Zero));
            var quote = new CharacterCareerGearSaleQuote(row, 100m, 0m, percent, 1000m + percent,
                $"<expense><reason>Sale: Medkit</reason><amount>{percent.ToString(CultureInfo.InvariantCulture)}</amount></expense>")
            {
                RemovedItems = removal ? [new(row.InstanceId!.Value, row.Name, 2.5m, row.NodeRevision)] : null
            };
            return new(request, screen.Catalog!.Binding, quote);
        };
        coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(Screen()));
        var page = new CareerGearSalePage(coordinator, coordinator.Current, kind);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();

        coordinator.GearDraftAccepted = false;
        Entry? oldPercent = removal ? null : Find<Entry>(page, GearId(kind, "percent"));
        if (oldPercent is not null) oldPercent.Text = 37.5m.ToString(CultureInfo.CurrentCulture);
        var delayed = new TaskCompletionSource<CareerGearSaleScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.GearReads.Enqueue(() => delayed.Task);
        var oldReview = Button(page, GearId(kind, "review-" + second.InstanceId!.Value.ToString("D")));
        ((IButtonController)oldReview).SendClicked();
        var waiting = page.LastAction;
        Check(!waiting.IsCompleted && GearHas(page, kind, "stop"), "rejected draft still checks durable intent before allowing another review");
        Check(oldPercent is null || !oldPercent.IsEnabled, "percentage cannot change while the rejected draft reload waits");
        int selections = coordinator.GearSelections.Count;
        ((IButtonController)oldReview).SendClicked();
        Equal(selections, coordinator.GearSelections.Count, "waiting cannot write another draft");
        Equal(0, coordinator.GearPrepared.Count, "draft rejection never prepares a command");
        var loaded = Screen(reload == "changed" ? "replacement" : "slot");
        if (reload == "pending") loaded = loaded with { Pending = coordinator.GearScreen(kind).Pending, Catalog = null };
        delayed.SetResult(loaded);
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));

        if (reload == "pending")
        {
            Check(GearHas(page, kind, "pending") && !GearHas(page, kind, "select") && !GearHas(page, kind, "confirm"),
                "retained original request takes precedence over rejected local edits");
            coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(Screen()));
            await ClickAsync(page, Button(page, GearId(kind, "recover")));
            GearSavedResult(page, kind);
            Equal(1, coordinator.GearCalls.Count(x => x == "recover"), "retained request is recovered once");
            Equal(0, coordinator.GearPrepared.Count, "recovering the retained request never prepares the rejected edits");
        }
        else
        {
            if (!removal)
                Equal((reload == "same" ? 37.5m : 12.5m).ToString(CultureInfo.CurrentCulture),
                    Find<Entry>(page, GearId(kind, "percent")).Text!, "only the same binding retains the rejected percentage");
            var selected = Find<Label>(page, GearId(kind, "selected"));
            Equal(Sr5CareerFlowStrings.Text(reload == "same"
                    ? "Your gear draft could not be saved. Reopen this page before reviewing a change."
                    : "Selected in your saved draft"), selected.Text!, "unsaved selection is not described as saved");
            Guid expected = (reload == "same" ? second : first).InstanceId!.Value;
            var views = Views(page).ToList();
            Check(views.IndexOf(Find<Label>(page, GearId(kind, "item-label-" + expected.ToString("D")))) < views.IndexOf(selected)
                && views.IndexOf(selected) < views.IndexOf(Button(page, GearId(kind, "review-" + expected.ToString("D")))),
                "the selected marker stays with the exact edited copy only on the same binding");
            await ClickAsync(page, oldReview);
            if (oldPercent is not null) oldPercent.Text = "88";
            Equal(selections, coordinator.GearSelections.Count, "detached controls cannot replace the retained draft");
            coordinator.GearDraftAccepted = true;
            await ClickAsync(page, Button(page, GearId(kind, "review-" + second.InstanceId.Value.ToString("D"))));
            var preview = coordinator.GearPrepared.Single();
            Equal(second.InstanceId.Value, preview.Request.InstanceId, "retry reviews the exact second copy");
            Equal(removal ? 0m : reload == "same" ? 37.5m : 12.5m, preview.Request.ResalePercent,
                "retry reviews the percentage actually displayed after the rejection");
        }
        Equal(0, coordinator.GearConfirmed.Count, "rejected edits and recovery never dispatch a confirmation");
    }

    private static async Task GearDuplicateItemsAsync(CharacterCareerGearOperationKind kind, string result)
    {
        // Same prefix and identical descriptors: neither names, short GUID prefixes nor list positions select a copy.
        bool saved = result is "saved" or "saved-copy-2";
        int firstCopy = result == "saved-copy-2" ? 2 : 1;
        var firstId = Guid.Parse(firstCopy == 1 ? "11111111-1111-1111-1111-111111111111" : "11111111-1111-1111-1111-111111111112");
        var secondId = Guid.Parse(firstCopy == 1 ? "11111111-1111-1111-1111-111111111112" : "11111111-1111-1111-1111-111111111111");
        var childId = Guid.Parse("22222222-2222-2222-2222-222222222221");
        var otherChildId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        bool removal = kind == CharacterCareerGearOperationKind.Remove;
        string Children(Guid id) => removal ? $"<children><gear><guid>{id:D}</guid></gear></children>" : "<children />";
        var first = GearDisplayNode(firstId, $"<gear><guid>{firstId:D}</guid><location>Go bag</location>{Children(childId)}</gear>");
        var second = GearDisplayNode(secondId, $"<gear><guid>{secondId:D}</guid><location>Go bag</location>{Children(otherChildId)}</gear>");
        var child = GearDisplayNode(childId, "<gear><rating>3</rating><qty>2.5</qty></gear>", name: "Patch");
        var otherChild = GearDisplayNode(otherChildId, "<gear><rating>3</rating><qty>2.5</qty></gear>", name: "Patch");
        var coordinator = new RunnerSessionCoordinator();
        CareerGearSaleScreen Screen(params CharacterCareerGearSaleNode[] rows)
        {
            var nodes = rows.ToList();
            if (removal && rows.Contains(first)) nodes.Add(child);
            if (removal && rows.Contains(second)) nodes.Add(otherChild);
            var binding = new CharacterCareerGearSaleBinding(coordinator.Current.Owner.Owner.NormalizedValue, true,
                new CharacterWorkspaceId("runner"), coordinator.Current.Revision, coordinator.Current.Revision,
                "source", "aux", "rules", "runtime", "incarnation", "slot");
            return new(coordinator.Current, coordinator.Current.Owner, null, new(binding, nodes), OperationKind: kind);
        }
        void Read(CareerGearSaleScreen screen)
            => coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(screen));
        coordinator.GearPreview = (screen, row, percent) =>
        {
            var request = kind == CharacterCareerGearOperationKind.Remove
                ? CharacterCareerGearSaleRequest.ForRemoval(screen.Catalog!.Binding.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision)
                : new CharacterCareerGearSaleRequest(screen.Catalog!.Binding.WorkspaceId, Guid.NewGuid(), row.InstanceId!.Value, row.NodeRevision,
                    percent, Guid.NewGuid(), new DateTimeOffset(2042, 3, 17, 12, 0, 0, TimeSpan.Zero));
            var quote = new CharacterCareerGearSaleQuote(row, 100m, 0m, 37.5m, 1037.5m,
                "<expense><reason>Sale: Medkit</reason><amount>37.5</amount></expense>")
            {
                RemovedItems = kind == CharacterCareerGearOperationKind.Remove
                    ? [new(row.InstanceId!.Value, row.Name, 2.5m, row.NodeRevision),
                        new(row.InstanceId == firstId ? childId : otherChildId, child.Name, 2.5m,
                            row.InstanceId == firstId ? child.NodeRevision : otherChild.NodeRevision)] : null
            };
            return new(request, screen.Catalog!.Binding, quote);
        };
        Read(Screen(first, second));
        var page = new CareerGearSalePage(coordinator, coordinator.Current, kind);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        string Label(Guid id) => Find<Label>(page, GearId(kind, "item-label-" + id.ToString("D"))).Text!;
        void AssertIdle() => Check(!GearHas(page, kind, "progress") && !GearHas(page, kind, "stop"),
            "idle gear does not present waiting controls");
        AssertIdle();
        if (!removal && result == "saved")
        {
            coordinator.GearDraftAccepted = false;
            Find<Entry>(page, GearId(kind, "percent")).Text = "1";
            Check(GearHas(page, kind, "progress") && !GearHas(page, kind, "stop")
                && !string.IsNullOrWhiteSpace(Find<Label>(page, GearId(kind, "progress")).Text),
                "a failed draft still shows the error without offering cancellation");
            coordinator.GearDraftAccepted = true;
        }
        string firstLabel = Label(firstId), secondLabel = Label(secondId);
        string? childLabel = removal ? Label(childId) : null;
        if (removal)
            Check(childLabel!.Contains(Sr5CareerFlowStrings.Format("Copy {0}", 1))
                && childLabel.Contains(Sr5CareerFlowStrings.Format("Stored in: {0}",
                    "Medkit · " + Sr5CareerFlowStrings.Format("Copy {0}", firstCopy))), "child label includes its exact parent copy");
        Check(firstLabel != secondLabel && firstLabel.Contains(Sr5CareerFlowStrings.Format("Copy {0}", firstCopy))
            && secondLabel.Contains(Sr5CareerFlowStrings.Format("Copy {0}", 3 - firstCopy)), "identical saved names have distinct copy labels");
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
        AssertIdle();
        Equal(firstLabel, Label(firstId), "reordering preserves first copy label");
        Equal(secondLabel, Label(secondId), "reordering preserves second copy label");
        await ClickAsync(page, oldRow);
        await ClickAsync(page, oldToggle);
        Check(identity.IsVisible, "detached disclosure cannot toggle an old identity");
        Equal(0, coordinator.GearPrepared.Count, "detached row cannot prepare a review");
        if (kind == CharacterCareerGearOperationKind.Sale)
            Find<Entry>(page, GearId(kind, "percent")).Text = 37.5m.ToString(CultureInfo.CurrentCulture);
        await ClickAsync(page, Button(page, GearId(kind, "review-" + secondId.ToString("D"))));
        AssertIdle();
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
        if (removal)
            Equal(Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", childLabel, 2.5m),
                Find<Label>(page, GearId(kind, "item-" + childId.ToString("D"))).Text!,
                "removal review preserves the exact child and parent copy labels");
        await ClickAsync(page, oldConfirm);
        await ClickAsync(page, oldCancel);
        Equal(0, coordinator.GearConfirmed.Count, "old confirm cannot confirm a new review");
        Equal(1, coordinator.GearCanceled.Count, "old cancel cannot cancel a new review");
        bool sawProgress = false;
        coordinator.GearConfirmation = review =>
        {
            sawProgress = GearHas(page, kind, "progress")
                && !string.IsNullOrWhiteSpace(Find<Label>(page, GearId(kind, "progress")).Text)
                && GearHas(page, kind, "stop") && Button(page, GearId(kind, "stop")).IsEnabled;
            var command = review.Preview with { ExplicitlyConfirmed = true };
            if (result == "request") command = command with { Request = command.Request with { OperationId = Guid.NewGuid() } };
            if (result == "quote") command = command with { Quote = command.Quote with { Proceeds = command.Quote.Proceeds + 1m } };
            if (result == "canceled") ((IButtonController)Button(page, GearId(kind, "stop"))).SendClicked();
            coordinator.Current = coordinator.Current with { Revision = coordinator.Current.Revision + 1 };
            // Presentation fixture only: the coordinator owns real receipt coherence/settlement checks.
            var receipt = new CharacterCareerGearSaleReceipt(command, CharacterCareerGearSaleTransaction.CommandDigest(command),
                CharacterCareerGearSaleOutcome.Applied, coordinator.Current.Revision, coordinator.Current.Revision,
                null, null, "test-receipt");
            return new(result == "historical" ? CareerGearSaleStatus.HistoricalSaved : CareerGearSaleStatus.Saved,
                result == "owner" ? coordinator.Current with { OwnerKey = "other-owner" } : coordinator.Current,
                null, receipt, result == "operation"
                    ? (removal ? CharacterCareerGearOperationKind.Sale : CharacterCareerGearOperationKind.Remove) : kind);
        };
        coordinator.GearReads.Enqueue(() => Task.FromResult<CareerGearSaleScreen?>(Screen(second)));
        await ClickAsync(page, Button(page, GearId(kind, "confirm")));
        Check(sawProgress, "in-flight confirmation shows progress and allows stopping the wait");
        AssertIdle();
        Check(ReferenceEquals(coordinator.GearPrepared.Last(), coordinator.GearConfirmed.Single().Preview),
            "explicit confirmation dispatches exactly the current immutable command");
        if (result == "owner")
            Check(!GearHas(page, kind, "saved") && !VisibleText(page).Contains(firstLabel),
                "changed result owner cannot retain reviewed labels or receipt");
        else
        {
            string ReceiptItem(Guid id) => Find<Label>(page, GearId(kind,
                removal ? "receipt-item-" + id.ToString("D") : "receipt-item-label")).Text!;
            string expected = saved ? firstLabel : CareerGearSaleModel.DisplayItems([first]).Single().Label;
            Equal(removal ? Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", expected, 2.5m) : expected,
                ReceiptItem(firstId), "only the exact immediate success keeps its reviewed copy label: " + result);
            if (removal)
                Equal(Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", saved ? childLabel : child.Name, 2.5m),
                    ReceiptItem(childId), "only exact immediate success keeps the reviewed child and parent labels: " + result);
            if (saved)
            {
                Check(!GearHas(page, kind, "item-label-" + firstId.ToString("D")), "refreshed inventory no longer has the confirmed stack");
                string receiptIdentity = GearId(kind, removal ? "receipt-identity-" + firstId.ToString("D") : "receipt-identity");
                await ClickAsync(page, Button(page, receiptIdentity + "-toggle"));
                Check(Find<Label>(page, receiptIdentity).Text!.Contains(firstId.ToString("D")), "receipt still discloses the full exact identity");
                Read(Screen(second));
                await ClickAsync(page, Button(page, GearId(kind, "reload")));
                Equal(removal ? Sr5CareerFlowStrings.Format("{0} · entire stack: {1}", firstLabel, 2.5m) : firstLabel,
                    ReceiptItem(firstId), "later inventory reads cannot renumber the immediate receipt");
                if (!removal) Find<Entry>(page, GearId(kind, "percent")).Text = 37.5m.ToString(CultureInfo.CurrentCulture);
                await ClickAsync(page, Button(page, GearId(kind, "review-" + secondId.ToString("D"))));
                Check(!GearHas(page, kind, "receipt-item-label") && !GearHas(page, kind, "receipt-items"),
                    "later review retires the earlier receipt labels");
                coordinator.Current = coordinator.Current with { OwnerKey = "other-owner" };
                page.NotifyCoordinatorChanged();
                Check(!VisibleText(page).Contains(firstLabel), "owner change retires reviewed labels");
            }
        }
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

    private static async Task GearStopInventoryWaitAsync(CharacterCareerGearOperationKind kind, CareerGearSaleStatus status)
    {
        var coordinator = new RunnerSessionCoordinator { GearOutcome = status };
        var page = await OpenGearAsync(coordinator, kind);
        var delayed = new TaskCompletionSource<CareerGearSaleScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.GearReads.Enqueue(() => delayed.Task);
        var recover = Button(page, GearId(kind, "recover"));
        ((IButtonController)recover).SendClicked();
        var action = page.LastAction;
        Check(!action.IsCompleted && !GearHas(page, kind, "recover") && !GearHas(page, kind, "confirm"),
            "inventory read replaces the previous action controls");
        Equal(Sr5CareerFlowStrings.Text("Checking saved gear…"),
            Find<Label>(page, GearId(kind, "progress")).Text!, "the waiting phase identifies the read");
        if (status == CareerGearSaleStatus.Saved) GearSavedResult(page, kind);
        else Check(GearHas(page, kind, "not-applied") && !GearHas(page, kind, "saved"),
            "the refusal stays visible during the read");
        var stop = Button(page, GearId(kind, "stop"));
        ((IButtonController)stop).SendClicked();
        await action.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!delayed.Task.IsCompleted, "stop releases the page before the catalog finishes");
        GearInventoryUnavailable(page, kind);
        if (status == CareerGearSaleStatus.Saved) GearSavedResult(page, kind);
        else Check(GearHas(page, kind, "not-applied"), "stopping a read preserves the refusal");
        delayed.SetResult(coordinator.GearScreen(kind));
        ((IButtonController)stop).SendClicked();
        await ClickAsync(page, recover);
        GearInventoryUnavailable(page, kind);
        await ClickAsync(page, Button(page, GearId(kind, "reload")));
        Check(GearHas(page, kind, "empty") && !GearHas(page, kind, "inventory-refresh"),
            "explicit fresh read alone restores the inventory");
        Check(coordinator.GearCalls.SequenceEqual(new[] { "catalog", "recover", "catalog", "catalog" }),
            "stopping and refreshing never resend a request");
        GearNoMutation(coordinator);
        Lifecycle(page, "OnDisappearing");
        Check(!GearHas(page, kind, "saved") && !GearHas(page, kind, "not-applied") && !GearHas(page, kind, "empty"),
            "a departed page does not retain receipt or inventory controls");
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
