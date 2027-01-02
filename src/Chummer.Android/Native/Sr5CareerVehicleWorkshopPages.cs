using System.Globalization;
using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public abstract class Sr5CareerVehicleWorkshopReadPage : NativePageBase
{
    private CancellationTokenSource? _workshopRead;

    private protected Sr5CareerVehicleWorkshopReadPage(RunnerSessionCoordinator coordinator)
        : base(coordinator) { }

    protected override void OnDisappearing()
    {
        _workshopRead?.Cancel();
        base.OnDisappearing();
    }

    private protected void ReadWorkshop(VerticalStackLayout body,
        Action<Sr5CareerVehicleWorkshopSnapshot, CareerSocialEntry> render)
    {
        _workshopRead?.Cancel();
        body.Clear();
        var entry = Coordinator.CaptureCareerSocialEntry();
        if (entry is null || !Coordinator.IsCareerGearSaleIdentityCurrent(entry))
        {
            ShowUnavailable(body);
            return;
        }
        var pending = _workshopRead = new CancellationTokenSource();
        var progress = new ActivityIndicator { AutomationId = "career-vehicle-workshop-reading", IsRunning = true };
        body.Add(progress);
        body.Add(NativeTheme.Body(Text("Loading vehicle and drone workshop…"), NativeTheme.Muted));
        TrackPageWork(LoadAsync());

        async Task LoadAsync()
        {
            long appearance = CaptureAppearanceGeneration();
            bool Current() => ReferenceEquals(_workshopRead, pending)
                && !pending.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance);
            try
            {
                var snapshot = await Coordinator.LoadCareerVehicleWorkshopAsync(entry, pending.Token);
                if (!Current()) return;
                body.Clear();
                if (snapshot.WorkspaceId != entry.Runner.WorkspaceId
                    || !Coordinator.IsCareerSocialEntryCurrent(entry)
                    || !Coordinator.IsCareerGearSaleIdentityCurrent(entry))
                {
                    ShowUnavailable(body);
                    return;
                }
                render(snapshot, entry);
            }
            catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (Current())
                {
                    body.Clear();
                    ShowUnavailable(body);
                }
            }
            finally
            {
                progress.IsRunning = false;
                if (ReferenceEquals(_workshopRead, pending)) _workshopRead = null;
                pending.Dispose();
            }
        }
    }

    private static void ShowUnavailable(VerticalStackLayout body)
        => body.Add(NativeTheme.Body(
            Text("The runner or available options changed. Check your choices again."), NativeTheme.Danger));
}

public sealed class Sr5CareerVehicleWorkshopPage : Sr5CareerVehicleWorkshopReadPage
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private string? _operationNotice;
    private long _confirmationRenderGeneration;

    public Sr5CareerVehicleWorkshopPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Vehicle and drone workshop");
        AutomationId = "sr5-career-vehicle-workshop-page";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        long appearance = CaptureAppearanceGeneration(), render = ++_confirmationRenderGeneration;
        string? operationNotice = _operationNotice;
        _operationNotice = null;
        ReadWorkshop(_body, (snapshot, entry) =>
            RenderWorkshop(snapshot, entry, appearance, render, operationNotice));
    }

    private void RenderWorkshop(Sr5CareerVehicleWorkshopSnapshot snapshot,
        CareerSocialEntry entry, long appearance, long render, string? operationNotice)
    {
        bool CurrentPage() => IsCurrentAppearanceGeneration(appearance)
            && render == _confirmationRenderGeneration && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        AddNotice(operationNotice ?? snapshot.Notice);
        if (snapshot.RequiresPresenterRefresh)
        {
            var action = new Sr5CareerVehicleWorkshopPresenterRefreshAction(snapshot);
            Button refresh = NativeTheme.PrimaryButton(Text("Reload saved runner"));
            refresh.AutomationId = "career-vehicle-workshop-refresh-saved";
            refresh.Clicked += async (_, _) => await RunAsync(async () =>
            {
                var result = await Coordinator.RefreshCareerVehicleWorkshopPresenterAsync(action, entry, CurrentPage);
                if (entry is not null && CurrentPage() && Coordinator.IsCareerGearSaleIdentityCurrent(entry))
                    _operationNotice = result.Notice;
            });
            _body.Add(refresh);
            return;
        }
        if (!snapshot.IsReady || snapshot.Preparation is not { } preparation)
        {
            AddBlockers(snapshot.Blockers);
            return;
        }
        AddBinding(preparation);
        if (snapshot.IsRecoveryUnknown)
        {
            Label locked = NativeTheme.Body(
                Text("We could not verify this purchase. It is locked to prevent a second charge."),
                NativeTheme.Danger);
            locked.AutomationId = "career-vehicle-workshop-recovery-unknown";
            _body.Add(NativeTheme.Card(locked));
            return;
        }
        if (snapshot.HasAppliedReceipt)
        {
            AddReceipt(snapshot, entry, CurrentPage);
            return;
        }
        if (snapshot.CanConfirm)
        {
            AddQuote(snapshot);
            AddReviewedActions(snapshot, entry, CurrentPage);
            return;
        }

        Entry customName = AddComposition(snapshot, entry, CurrentPage);
        AddQuote(snapshot);
        AddActions(snapshot, customName, entry, CurrentPage);
    }

    private void AddBinding(CharacterVehicleWorkshopPreparation preparation)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Metric(Text("Available nuyen"), Nuyen(preparation.AvailableNuyen)));
        if (preparation.Binding.MultiplyRestrictedCost)
            card.Add(NativeTheme.Metric(Text("Restricted price multiplier"),
                preparation.Binding.RestrictedCostMultiplier.ToString("0.##×", CultureInfo.CurrentCulture)));
        if (preparation.Binding.MultiplyForbiddenCost)
            card.Add(NativeTheme.Metric(Text("Forbidden price multiplier"),
                preparation.Binding.ForbiddenCostMultiplier.ToString("0.##×", CultureInfo.CurrentCulture)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-vehicle-workshop-binding";
        _body.Add(border);
    }

    private Entry AddComposition(Sr5CareerVehicleWorkshopSnapshot snapshot,
        CareerSocialEntry? entry, Func<bool> currentPage)
    {
        bool canEdit = snapshot.Checkpoint?.Phase is null or Sr5CareerVehicleWorkshopPhase.Editing;
        CharacterVehicleWorkshopChassisEntry? chassis = snapshot.Preparation!.Chassis.SingleOrDefault(
            candidate => candidate.SourceId == snapshot.Selection.ChassisSourceId);
        string kind = chassis?.Kind == CharacterVehicleChassisKind.Drone
            ? Text("Drone")
            : Text("Vehicle");
        Entry customName = NativeTheme.TextField(
            "career-vehicle-workshop-name",
            snapshot.Selection.CustomName,
            Text("Optional name"));
        customName.MaxLength = CharacterVehicleWorkshopRules.MaximumCustomNameLength;
        customName.IsEnabled = canEdit;

        Task OpenOptions(Func<ContentPage> createPage) => RunAsync(async () =>
        {
            if (!canEdit || !currentPage() || entry is null || !Coordinator.IsCareerSocialEntryCurrent(entry))
                return;
            if (!string.Equals(customName.Text ?? string.Empty, snapshot.Selection.CustomName, StringComparison.Ordinal))
            {
                var draft = Coordinator.UpdateCareerVehicleWorkshopName(snapshot, customName.Text, entry, currentPage);
                if (draft.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                    || !draft.IsReady || draft.Checkpoint?.Phase != Sr5CareerVehicleWorkshopPhase.Editing)
                {
                    _operationNotice = draft.Notice;
                    return;
                }
            }
            if (currentPage() && Coordinator.IsCareerSocialEntryCurrent(entry))
                await Navigation.PushAsync(createPage());
        });

        _body.Add(NativeTheme.NavigationRow(
            Text("Chassis"),
            chassis is null ? Text("Choose a vehicle or drone")
                : Format("{0} · {1} · {2}", kind, chassis.Name, Nuyen(chassis.Cost)),
            () => OpenOptions(() => new Sr5CareerVehicleChassisPage(Coordinator)),
            canEdit,
            "career-vehicle-workshop-chassis-route"));

        VerticalStackLayout field = new() { Spacing = 5 };
        field.Add(NativeTheme.FieldLabel(Text("Custom vehicle name")));
        field.Add(customName);
        _body.Add(field);

        _body.Add(NativeTheme.NavigationRow(
            Text("Modifications"),
            snapshot.Selection.Modifications.Count == 0
                ? Text("Add compatible modifications")
                : Format("{0} modifications selected", snapshot.Selection.Modifications.Count),
            () => OpenOptions(() => new Sr5CareerVehicleModificationPage(Coordinator)),
            canEdit && chassis is not null,
            "career-vehicle-workshop-modifications-route"));
        int completeMounts = snapshot.Selection.WeaponMounts.Count(mount =>
            HasExactFourKinds(snapshot.Preparation!, mount));
        _body.Add(NativeTheme.NavigationRow(
            Text("Weapon mounts"),
            snapshot.Selection.WeaponMounts.Count == 0
                ? Text("Add weapon mounts")
                : Format("{0} weapon mounts · {1} complete",
                    snapshot.Selection.WeaponMounts.Count, completeMounts),
            () => OpenOptions(() => new Sr5CareerVehicleWeaponMountsPage(Coordinator)),
            canEdit && chassis is not null
                && snapshot.Preparation!.WeaponMountComponents.Any(candidate =>
                    candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact),
            "career-vehicle-workshop-weapon-mounts-route"));

        if (!canEdit)
            return customName;
        Button update = NativeTheme.SecondaryButton(Text("Update quote"));
        update.AutomationId = "career-vehicle-workshop-update";
        update.Clicked += async (_, _) => await RunAsync(() =>
        {
            _operationNotice = Coordinator.UpdateCareerVehicleWorkshopName(
                snapshot, customName.Text, entry, currentPage).Notice;
            return Task.CompletedTask;
        });
        _body.Add(update);
        return customName;
    }

    private void AddQuote(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        CharacterVehicleWorkshopQuote? quote = snapshot.Quote;
        if (quote is not { Exact: true })
        {
            string reason = quote?.Blockers.FirstOrDefault()
                ?? CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable;
            Label blocker = NativeTheme.Body(reason, NativeTheme.Danger);
            blocker.AutomationId = "career-vehicle-workshop-quote-blocker";
            _body.Add(NativeTheme.Card(blocker));
            return;
        }
        VerticalStackLayout card = new() { Spacing = 6 };
        if (snapshot.CanConfirm)
            AddVehicleName(card, snapshot);
        card.Add(NativeTheme.Metric(Text("Cost"), Nuyen(quote.TotalCost)));
        card.Add(NativeTheme.Metric(Text("Availability"),
            Format("{0} · {1}", quote.Availability.Value, Legality(quote.Availability.Legality))));
        card.Add(NativeTheme.Metric(Text("Modification slots"),
            Format("{0} used · {1} remaining", quote.SlotsUsed, quote.SlotsRemaining)));
        card.Add(NativeTheme.Metric(Text("Modification capacity"),
            Format("{0} used · {1} remaining", quote.CapacityUsed, quote.CapacityRemaining)));
        foreach (var modification in quote.Lines.Where(line => line.Kind == "modification"))
            card.Add(NativeTheme.Metric(modification.Name,
                Format("Rating {0} · {1}", modification.Rating, Nuyen(modification.Cost))));
        foreach (CharacterVehicleWorkshopQuoteLine line in quote.Lines
                     .Where(candidate => candidate.Kind == "weapon-mount-component"))
        {
            card.Add(NativeTheme.Metric(
                Text("Weapon-mount component"),
                Format("{0} · {1} · {2}", line.Name, Nuyen(line.Cost),
                    Legality(line.Availability.Legality))));
        }
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-vehicle-workshop-quote";
        _body.Add(border);
    }

    private void AddActions(Sr5CareerVehicleWorkshopSnapshot snapshot, Entry customName,
        CareerSocialEntry? entry, Func<bool> currentPage)
    {
        if (!snapshot.CanReview) return;
        Button review = NativeTheme.PrimaryButton(Text("Review purchase"));
        review.AutomationId = "career-vehicle-workshop-review";
        review.Clicked += async (_, _) => await RunAsync(() =>
        {
            _operationNotice = Coordinator.ReviewCareerVehicleWorkshop(
                snapshot, customName.Text, entry, currentPage).Notice;
            return Task.CompletedTask;
        });
        _body.Add(review);
    }

    private static void AddVehicleName(VerticalStackLayout card, Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        var chassis = snapshot.Preparation!.Chassis.SingleOrDefault(
            row => row.SourceId == snapshot.Selection.ChassisSourceId);
        if (chassis is not null)
            card.Add(NativeTheme.Metric(Text("Vehicle or drone"), chassis.Name));
        if (!string.IsNullOrWhiteSpace(snapshot.Selection.CustomName))
            card.Add(NativeTheme.Metric(Text("Custom vehicle name"), snapshot.Selection.CustomName));
    }

    private void AddReviewedActions(Sr5CareerVehicleWorkshopSnapshot snapshot,
        CareerSocialEntry? entry, Func<bool> currentPage)
    {
        Button edit = NativeTheme.SecondaryButton(Text("Edit purchase"));
        edit.AutomationId = "career-vehicle-workshop-edit";
        edit.Clicked += async (_, _) => await RunAsync(() =>
        {
            _operationNotice = Coordinator.EditCareerVehicleWorkshopReview(snapshot, entry, currentPage).Notice;
            return Task.CompletedTask;
        });
        _body.Add(edit);

        Button confirm = NativeTheme.PrimaryButton(Text("Confirm and save purchase"));
        confirm.AutomationId = "career-vehicle-workshop-confirm";
        confirm.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (entry is null || !currentPage())
            {
                _operationNotice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired;
                return;
            }
            var quote = snapshot.Quote!;
            bool accepted = await DisplayAlertAsync(
                Text("Confirm purchase"),
                Format("Buy {0} with the selected upgrades for {1}?", quote.DisplayName, Nuyen(quote.TotalCost)),
                Text("Confirm"), Text("Keep reviewing"));
            if (!accepted)
                return;
            confirm.Text = Text("Checking purchase…");
            var result = await Coordinator.ConfirmCareerVehicleWorkshopAsync(snapshot, entry, currentPage);
            if (currentPage() && Coordinator.IsCareerGearSaleIdentityCurrent(entry))
                _operationNotice = result.Notice;
        });
        _body.Add(confirm);
    }

    private void AddReceipt(Sr5CareerVehicleWorkshopSnapshot snapshot,
        CareerSocialEntry? entry, Func<bool> currentPage)
    {
        CharacterVehicleWorkshopCommitReceipt receipt = snapshot.Checkpoint!.Receipt!;
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(Text("Saved purchase receipt")));
        AddVehicleName(card, snapshot);
        card.Add(NativeTheme.Metric(Text("Nuyen change"), Nuyen(receipt.NuyenDelta)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-vehicle-workshop-receipt";
        _body.Add(border);

        Button undo = NativeTheme.SecondaryButton(Text("Undo this purchase"));
        undo.AutomationId = "career-vehicle-workshop-undo";
        undo.IsEnabled = receipt.UndoReady && entry is not null;
        undo.Clicked += async (_, _) => await RunAsync(async () =>
        {
            var result = await Coordinator.UndoCareerVehicleWorkshopAsync(snapshot, entry, currentPage);
            if (entry is not null && currentPage() && Coordinator.IsCareerGearSaleIdentityCurrent(entry))
                _operationNotice = result.Notice;
        });
        _body.Add(undo);
        Button next = NativeTheme.PrimaryButton(Text("Start another vehicle or drone"));
        next.AutomationId = "career-vehicle-workshop-reopen";
        next.IsEnabled = entry is not null;
        next.Clicked += async (_, _) => await RunAsync(() =>
        {
            _operationNotice = Coordinator.ReopenCareerVehicleWorkshop(snapshot, entry, currentPage).Notice;
            return Task.CompletedTask;
        });
        _body.Add(next);
    }

    private void AddNotice(string? notice)
    {
        string? message = notice switch
        {
            Sr5CareerVehicleWorkshopNotices.PresenterRefreshRequired =>
                Text("This purchase is saved. Reload the saved runner to view its receipt."),
            Sr5CareerVehicleWorkshopNotices.PresenterRefreshFailed =>
                Text("The saved result could not be displayed. Reload the saved runner, or close and reopen it. Do not repeat the purchase."),
            Sr5CareerVehicleWorkshopNotices.ConfirmationExpired or Sr5CareerVehicleWorkshopNotices.ReviewStale =>
                Text("The runner or available options changed. Check your choices again."),
            Sr5CareerVehicleWorkshopNotices.CommitRecovered =>
                Text("This purchase was already saved."),
            Sr5CareerVehicleWorkshopNotices.CommitNotApplied =>
                Text("The purchase was not saved. Review the price before trying again."),
            Sr5CareerVehicleWorkshopNotices.UndoApplied =>
                Text("Purchase undone."),
            _ => null
        };
        if (message is null) return;
        Label label = NativeTheme.Body(message, NativeTheme.Muted);
        label.AutomationId = "career-vehicle-workshop-notice";
        _body.Add(label);
    }

    private void AddBlockers(IEnumerable<string> blockers)
    {
        foreach (string blocker in blockers.Distinct(StringComparer.Ordinal))
            _body.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
    }

    private static string Nuyen(decimal value)
        => string.Format(CultureInfo.CurrentCulture, "{0:#,##0.############################} ¥", value);

    private static string Legality(CharacterVehicleWorkshopLegality legality)
        => legality switch
        {
            CharacterVehicleWorkshopLegality.Restricted => Text("Restricted"),
            CharacterVehicleWorkshopLegality.Forbidden => Text("Forbidden"),
            _ => Text("Legal")
        };

    private static bool HasExactFourKinds(
        CharacterVehicleWorkshopPreparation preparation,
        CharacterVehicleWeaponMountSelection mount)
        => mount.Components.Count == 4
           && mount.Components
               .Select(component => preparation.WeaponMountComponents.SingleOrDefault(candidate =>
                   candidate.SourceId == component.SourceId)?.Kind)
               .Where(kind => kind is not null)
               .Distinct()
               .Count() == 4;
}

public abstract class Sr5CareerVehicleWorkshopSelectionPage : Sr5CareerVehicleWorkshopReadPage
{
    private long _selectionRenderGeneration;
    private bool _selectionExpired;
    private CareerSocialEntry? _selectionEntry;
    private CancellationTokenSource? _checking;
    private View _choices = null!;
    private readonly ActivityIndicator _progress = new()
    {
        AutomationId = "career-vehicle-check-selection",
        IsVisible = false
    };

    protected void SetSelectionContent(View choices)
    {
        _choices = choices;
        SemanticProperties.SetDescription(_progress, Text("Checking…"));
        Grid layout = new() { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        layout.Add(_progress);
        layout.Add(choices, 0, 1);
        Content = layout;
    }

    protected override void OnDisappearing()
    {
        _checking?.Cancel();
        base.OnDisappearing();
    }

    protected Sr5CareerVehicleWorkshopSelectionPage(RunnerSessionCoordinator coordinator) : base(coordinator) { }

    protected void ReadSelection(VerticalStackLayout body, Action<Sr5CareerVehicleWorkshopSnapshot> render)
    {
        _checking?.Cancel();
        ++_selectionRenderGeneration;
        _selectionEntry = null;
        ReadWorkshop(body, (snapshot, entry) =>
        {
            _selectionEntry = entry;
            render(snapshot);
        });
    }

    protected void AddSelectionStatus(VerticalStackLayout body, Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        if (_selectionExpired || snapshot.Notice is Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                or Sr5CareerVehicleWorkshopNotices.ReviewStale)
        {
            Label changed = NativeTheme.Body(
                Text("The runner or available options changed. Check your choices again."), NativeTheme.Danger);
            changed.AutomationId = "career-vehicle-workshop-selection-changed";
            body.Add(changed);
        }
        _selectionExpired = false;
        if (!snapshot.CanEditSelection)
        {
            string message = snapshot.Checkpoint?.Phase switch
            {
                Sr5CareerVehicleWorkshopPhase.Applying or Sr5CareerVehicleWorkshopPhase.RecoveryUnknown =>
                    Text("The purchase result is not verified. Selections are locked to prevent a second charge."),
                Sr5CareerVehicleWorkshopPhase.Reviewed => Text("Return to the workshop and edit the reviewed purchase to change these choices."),
                Sr5CareerVehicleWorkshopPhase.Applied => Text("This purchase was already saved."),
                _ => Text("The vehicle workshop draft is no longer available.")
            };
            Label locked = NativeTheme.Body(message, NativeTheme.Danger);
            locked.AutomationId = "career-vehicle-workshop-selection-locked";
            body.Add(locked);
            foreach (string blocker in snapshot.Blockers.Distinct(StringComparer.Ordinal))
                body.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        }
    }

    protected Func<Func<Func<CharacterVehicleWorkshopSelection, bool>, Task>, Task> CaptureSelectionAction(
        Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        long appearance = CaptureAppearanceGeneration(), render = _selectionRenderGeneration;
        CareerSocialEntry? entry = _selectionEntry;
        var admission = new Sr5CareerVehicleWorkshopSelectionAction(snapshot);
        bool Current() => entry is not null && snapshot.WorkspaceId == entry.Runner.WorkspaceId
            && IsCurrentAppearanceGeneration(appearance) && render == _selectionRenderGeneration
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.IsCareerSocialEntryCurrent(entry);

        bool UpdateSelection(CharacterVehicleWorkshopSelection selection)
        {
            var result = Coordinator.UpdateCareerVehicleWorkshopSelection(snapshot, selection, entry, Current);
            if (result.Notice != Sr5CareerVehicleWorkshopNotices.ConfirmationExpired)
                return true;
            _selectionExpired = true;
            return false;
        }

        return action => !Current() ? Task.CompletedTask : RunAsync(async () =>
        {
            if (entry is null || !Current()) return;
            using var checking = new CancellationTokenSource();
            _checking = checking;
            _progress.IsVisible = _progress.IsRunning = true;
            _choices.IsEnabled = false;
            try
            {
                var current = await Coordinator.CheckCareerVehicleSelectionAsync(entry, checking.Token);
                if (checking.IsCancellationRequested || !Current()) return;
                if (!admission.TryUse(current))
                {
                    _selectionExpired = true;
                    return;
                }
            }
            finally
            {
                _checking = null;
                _choices.IsEnabled = true;
                _progress.IsVisible = _progress.IsRunning = false;
            }
            // Only the dispatcher can admit navigation or submit the displayed
            // selection. The service revalidates the draft under its write lock.
            if (Current()) await action(UpdateSelection);
        });
    }
}

public sealed class Sr5CareerVehicleChassisPage : Sr5CareerVehicleWorkshopSelectionPage
{
    private const int ChassisBatchSize = 24;
    private long _catalogRenderGeneration;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 0),
        Spacing = 12
    };
    private readonly VerticalStackLayout _results = new()
    {
        Padding = new Thickness(20, 12, 20, 40),
        Spacing = 12
    };
    private readonly ScrollView _resultsScroll;

    public Sr5CareerVehicleChassisPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Choose chassis");
        AutomationId = "sr5-career-vehicle-chassis-page";
        _resultsScroll = new ScrollView { Content = _results };
        Grid layout = new() { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        layout.Add(_body);
        layout.Add(_resultsScroll, 0, 1);
        SetSelectionContent(layout);
    }

    protected override void Refresh()
    {
        ++_catalogRenderGeneration;
        _results.Clear();
        ReadSelection(_body, RenderSelection);
    }

    private void RenderSelection(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        long render = _catalogRenderGeneration;
        _body.Add(NativeTheme.Title(Text("Choose vehicle or drone chassis")));
        AddSelectionStatus(_body, snapshot);
        if (!snapshot.CanEditSelection || snapshot.Preparation is null)
            return;
        var runSelectionAction = CaptureSelectionAction(snapshot);
        var entry = Coordinator.CaptureCareerSocialEntry();
        long appearance = CaptureAppearanceGeneration();
        bool selectionPending = false;
        long queryGeneration = 0;
        // Sort source data once; keystrokes only filter this captured catalog.
        var catalog = snapshot.Preparation.Chassis
            .OrderBy(candidate => candidate.ProjectionStatus != CharacterVehicleWorkshopProjectionStatus.Exact)
            .ThenBy(candidate => candidate.Kind)
            .ThenBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        SearchBar search = NativeTheme.SearchField("career-vehicle-chassis-search", string.Empty,
            Text("Search chassis by name"));
        SemanticProperties.SetDescription(search, Text("Search chassis by name"));
        Button clear = NativeTheme.SecondaryButton(Text("Clear search"));
        clear.AutomationId = "career-vehicle-chassis-search-clear";
        Grid searchControls = new()
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 6
        };
        searchControls.Add(search);
        searchControls.Add(clear, 1);
        _body.Add(searchControls);
        Label status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        status.AutomationId = "career-vehicle-chassis-search-status";
        _body.Add(status);
        EventHandler? clearSearch = null;

        bool CurrentCatalog() => render == _catalogRenderGeneration
            && IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && entry is not null && snapshot.WorkspaceId == entry.Runner.WorkspaceId
            && Coordinator.IsCareerSocialEntryCurrent(entry);

        search.TextChanged += async (_, args) =>
        {
            if (selectionPending || !CurrentCatalog()
                || !string.Equals(args.NewTextValue ?? string.Empty, search.Text ?? string.Empty,
                    StringComparison.Ordinal))
                return;
            RenderResults();
            await _resultsScroll.ScrollToAsync(0, 0, false);
        };
        RenderResults();

        void RenderResults()
        {
            long query = ++queryGeneration;
            bool CurrentResults() => !selectionPending && CurrentCatalog() && query == queryGeneration;
            string text = search.Text?.Trim() ?? string.Empty;
            var matches = catalog.Where(candidate => candidate.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            _results.Clear();
            clear.IsEnabled = !string.IsNullOrEmpty(search.Text);
            // Rebind reset so a retained callback cannot clear a later query.
            if (clearSearch is not null)
                clear.Clicked -= clearSearch;
            clearSearch = (_, _) =>
            {
                if (!CurrentResults()) return;
                search.Text = string.Empty;
            };
            clear.Clicked += clearSearch;
            int shown = 0;
            AppendBatch();

            void AppendBatch()
            {
                int end = Math.Min(shown + ChassisBatchSize, matches.Length);
                for (; shown < end; ++shown)
                {
                    CharacterVehicleWorkshopChassisEntry chassis = matches[shown];
                    var previous = shown == 0 ? null : matches[shown - 1];
                    bool exact = chassis.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact;
                    bool sectionStart = previous is null
                        || exact != (previous.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact);
                    if (!exact && sectionStart)
                        _results.Add(NativeTheme.Title(Text("Unavailable chassis"), 20));
                    if (sectionStart || previous!.Kind != chassis.Kind)
                        _results.Add(NativeTheme.Title(chassis.Kind == CharacterVehicleChassisKind.Drone
                            ? Text("Drones") : Text("Vehicles"), 18));
                    string kind = chassis.Kind == CharacterVehicleChassisKind.Drone ? Text("Drone") : Text("Vehicle");
                    _results.Add(NativeTheme.NavigationRow(
                        chassis.Name,
                        exact
                            ? Format("{0} · {1} · slots {2} · {3} {4}", kind,
                                string.Format(CultureInfo.CurrentCulture, "{0:#,##0.############################} ¥", chassis.Cost),
                                chassis.ModificationSlots, chassis.SourceBook, chassis.Page)
                            : Format("{0} · {1} · {2} {3}", kind,
                                Text("This chassis is not available in the workshop."), chassis.SourceBook, chassis.Page),
                        async () =>
                        {
                            if (!exact || !CurrentResults()) return;
                            selectionPending = true;
                            await runSelectionAction(async updateSelection =>
                            {
                                if (!CurrentCatalog() || query != queryGeneration) return;
                                if (!updateSelection(snapshot.Selection with
                                {
                                    ChassisSourceId = chassis.SourceId,
                                    CustomName = snapshot.Selection.CustomName,
                                    GmAuthorityDigest = chassis.Posture == CharacterVehicleChassisPosture.GmApprovedCustom
                                        ? chassis.GmAuthorityDigest
                                        : string.Empty,
                                    Modifications = [],
                                    WeaponMounts = []
                                })) return;
                                await Navigation.PopAsync();
                            });
                        },
                        exact,
                        $"career-vehicle-chassis-{chassis.SourceId.Value:N}"));
                }
                status.Text = matches.Length == 0 ? Text("No matching chassis.")
                    : Format("Showing {0} of {1} chassis", shown, matches.Length);
                if (shown >= matches.Length) return;
                Button more = NativeTheme.SecondaryButton(Text("Show more chassis"));
                more.AutomationId = "career-vehicle-chassis-show-more";
                int expectedCount = shown;
                more.Clicked += (_, _) =>
                {
                    if (!CurrentResults() || shown != expectedCount || !ReferenceEquals(more.Parent, _results))
                        return;
                    _results.Remove(more);
                    AppendBatch();
                };
                _results.Add(more);
            }
        }
    }
}

public sealed class Sr5CareerVehicleModificationPage : Sr5CareerVehicleWorkshopSelectionPage
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerVehicleModificationPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Vehicle modifications");
        AutomationId = "sr5-career-vehicle-modifications-page";
        SetSelectionContent(new ScrollView { Content = _body });
    }

    protected override void Refresh() => ReadSelection(_body, RenderSelection);

    private void RenderSelection(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        _body.Add(NativeTheme.Title(Text("Choose compatible modifications")));
        AddSelectionStatus(_body, snapshot);
        if (!snapshot.CanEditSelection || snapshot.Preparation is null)
            return;
        var runSelectionAction = CaptureSelectionAction(snapshot);
        CharacterVehicleChassisSourceId chassisId = snapshot.Selection.ChassisSourceId;
        bool unavailableShown = false;
        foreach (CharacterVehicleWorkshopModificationEntry source in snapshot.Preparation.Modifications
                     .OrderBy(candidate => candidate.ProjectionStatus != CharacterVehicleWorkshopProjectionStatus.Exact
                         || (candidate.AllowedChassis.Count != 0 && !candidate.AllowedChassis.Contains(chassisId)))
                     .ThenBy(candidate => candidate.Category, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            bool exact = source.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact;
            bool compatible = exact
                && (source.AllowedChassis.Count == 0 || source.AllowedChassis.Contains(chassisId));
            if (!compatible && !unavailableShown)
            {
                _body.Add(NativeTheme.Title(Text("Unavailable modifications"), 20));
                unavailableShown = true;
            }
            CharacterVehicleWorkshopModificationSelection? selected = snapshot.Selection.Modifications
                .SingleOrDefault(candidate => candidate.SourceId == source.SourceId);
            VerticalStackLayout card = new() { Spacing = 6 };
            card.Add(NativeTheme.Title(source.Name, 18));
            card.Add(NativeTheme.Body(exact
                ? Format("{0} · rating {1}–{2} · {3} {4}", source.Category,
                    source.MinimumRating, source.MaximumRating, source.SourceBook, source.Page)
                : Format("{0} · {1} {2}", source.Category, source.SourceBook, source.Page),
                NativeTheme.Muted));
            if (!compatible)
                card.Add(NativeTheme.Body(exact
                    ? Text("Not compatible with the selected chassis")
                    : Text("This modification is not available in the workshop."), NativeTheme.Danger));
            if (selected is null)
            {
                Button add = NativeTheme.SecondaryButton(Text("Add modification"));
                add.AutomationId = $"career-vehicle-mod-add-{source.SourceId.Value:N}";
                add.IsEnabled = compatible;
                add.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
                {
                    if (!compatible) return Task.CompletedTask;
                    updateSelection(snapshot.Selection with
                    {
                        Modifications = snapshot.Selection.Modifications.Append(
                            new CharacterVehicleWorkshopModificationSelection(
                                source.SourceId,
                                new CharacterVehicleModificationInstanceId(Guid.NewGuid()),
                                source.MinimumRating)).ToArray()
                    });
                    return Task.CompletedTask;
                });
                card.Add(add);
            }
            else
            {
                card.Add(NativeTheme.Metric(Text("Selected rating"),
                    selected.Rating.ToString(CultureInfo.InvariantCulture)));
                HorizontalStackLayout actions = new() { Spacing = 8 };
                Button lower = NativeTheme.SecondaryButton(Text("Lower rating"));
                lower.IsEnabled = compatible && selected.Rating > source.MinimumRating;
                lower.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
                    compatible && selected.Rating > source.MinimumRating
                        ? ChangeRating(snapshot, selected, selected.Rating - 1, updateSelection) : Task.CompletedTask);
                Button raise = NativeTheme.SecondaryButton(Text("Raise rating"));
                raise.IsEnabled = compatible && selected.Rating < source.MaximumRating;
                raise.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
                    compatible && selected.Rating < source.MaximumRating
                        ? ChangeRating(snapshot, selected, selected.Rating + 1, updateSelection) : Task.CompletedTask);
                Button remove = NativeTheme.SecondaryButton(Text("Remove"));
                remove.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
                {
                    updateSelection(snapshot.Selection with
                    {
                        Modifications = snapshot.Selection.Modifications
                            .Where(candidate => candidate.InstanceId != selected.InstanceId).ToArray()
                    });
                    return Task.CompletedTask;
                });
                actions.Add(lower);
                actions.Add(raise);
                actions.Add(remove);
                card.Add(actions);
            }
            _body.Add(NativeTheme.Card(card));
        }
    }

    private Task ChangeRating(
        Sr5CareerVehicleWorkshopSnapshot snapshot,
        CharacterVehicleWorkshopModificationSelection selected,
        int rating, Func<CharacterVehicleWorkshopSelection, bool> updateSelection)
    {
        updateSelection(snapshot.Selection with
        {
            Modifications = snapshot.Selection.Modifications.Select(candidate =>
                candidate.InstanceId == selected.InstanceId
                    ? candidate with { Rating = rating }
                    : candidate).ToArray()
        });
        return Task.CompletedTask;
    }
}

public sealed class Sr5CareerVehicleWeaponMountsPage : Sr5CareerVehicleWorkshopSelectionPage
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerVehicleWeaponMountsPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Weapon mounts");
        AutomationId = "sr5-career-vehicle-weapon-mounts-page";
        SetSelectionContent(new ScrollView { Content = _body });
    }

    protected override void Refresh() => ReadSelection(_body, RenderSelection);

    private void RenderSelection(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        _body.Add(NativeTheme.Title(Text("Compose weapon mounts")));
        _body.Add(NativeTheme.Body(
            Text("Choose the size, visibility, flexibility and controls for each mount."),
            NativeTheme.Muted));
        AddSelectionStatus(_body, snapshot);
        if (!snapshot.CanEditSelection || snapshot.Preparation is null)
            return;
        var runSelectionAction = CaptureSelectionAction(snapshot);

        int ordinal = 0;
        foreach (CharacterVehicleWeaponMountSelection mount in snapshot.Selection.WeaponMounts)
        {
            ordinal++;
            string[] names = mount.Components.Select(component =>
                    snapshot.Preparation.WeaponMountComponents.SingleOrDefault(candidate =>
                        candidate.SourceId == component.SourceId)?.Name ?? Text("Unknown"))
                .ToArray();
            VerticalStackLayout card = new() { Spacing = 8 };
            card.Add(NativeTheme.NavigationRow(
                Format("Weapon mount {0}", ordinal),
                names.Length == 0 ? Text("Choose four components") : string.Join(" · ", names),
                () => runSelectionAction(_ => Navigation.PushAsync(new Sr5CareerVehicleWeaponMountPage(
                    Coordinator, mount.InstanceId))),
                true,
                $"career-vehicle-weapon-mount-{mount.InstanceId.Value:N}"));
            Button remove = NativeTheme.SecondaryButton(Text("Remove weapon mount"));
            remove.AutomationId = $"career-vehicle-weapon-mount-remove-{mount.InstanceId.Value:N}";
            remove.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
            {
                updateSelection(snapshot.Selection with
                {
                    WeaponMounts = snapshot.Selection.WeaponMounts
                        .Where(candidate => candidate.InstanceId != mount.InstanceId)
                        .ToArray()
                });
                return Task.CompletedTask;
            });
            card.Add(remove);
            _body.Add(NativeTheme.Card(card));
        }

        Button add = NativeTheme.PrimaryButton(Text("Add weapon mount"));
        add.AutomationId = "career-vehicle-weapon-mount-add";
        add.IsEnabled = snapshot.Preparation.WeaponMountComponents.Any(candidate =>
            candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact);
        add.Clicked += async (_, _) => await runSelectionAction(async updateSelection =>
        {
            if (!snapshot.Preparation.WeaponMountComponents.Any(candidate =>
                    candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact)) return;
            CharacterVehicleWeaponMountSelection mount = new(
                new CharacterVehicleWeaponMountInstanceId(Guid.NewGuid()), []);
            if (!updateSelection(snapshot.Selection with
            {
                WeaponMounts = snapshot.Selection.WeaponMounts.Append(mount).ToArray()
            })) return;
            await Navigation.PushAsync(new Sr5CareerVehicleWeaponMountPage(
                Coordinator, mount.InstanceId));
        });
        _body.Add(add);
    }
}

public sealed class Sr5CareerVehicleWeaponMountPage : Sr5CareerVehicleWorkshopSelectionPage
{
    private static readonly CharacterVehicleWeaponMountComponentKind[] Kinds =
    [
        CharacterVehicleWeaponMountComponentKind.Size,
        CharacterVehicleWeaponMountComponentKind.Visibility,
        CharacterVehicleWeaponMountComponentKind.Flexibility,
        CharacterVehicleWeaponMountComponentKind.Control
    ];

    private readonly CharacterVehicleWeaponMountInstanceId _mountId;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerVehicleWeaponMountPage(
        RunnerSessionCoordinator coordinator,
        CharacterVehicleWeaponMountInstanceId mountId) : base(coordinator)
    {
        _mountId = mountId;
        Title = Text("Configure weapon mount");
        AutomationId = "sr5-career-vehicle-weapon-mount-page";
        SetSelectionContent(new ScrollView { Content = _body });
    }

    protected override void Refresh() => ReadSelection(_body, RenderSelection);

    private void RenderSelection(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        _body.Add(NativeTheme.Title(Text("Choose mount components")));
        AddSelectionStatus(_body, snapshot);
        if (!snapshot.CanEditSelection || snapshot.Preparation is null)
            return;
        var runSelectionAction = CaptureSelectionAction(snapshot);
        CharacterVehicleWeaponMountSelection? mount = snapshot.Selection.WeaponMounts
            .FirstOrDefault(candidate => candidate.InstanceId == _mountId);
        if (mount is null)
        {
            _body.Add(NativeTheme.Body(
                Text("The weapon mount draft is no longer available."), NativeTheme.Danger));
            return;
        }

        foreach (CharacterVehicleWeaponMountComponentKind kind in Kinds)
        {
            CharacterVehicleWeaponMountComponentSelection? selected = mount.Components
                .SingleOrDefault(component => snapshot.Preparation.WeaponMountComponents
                    .SingleOrDefault(candidate => candidate.SourceId == component.SourceId)?.Kind == kind);
            CharacterVehicleWeaponMountComponentEntry? entry = selected is null ? null
                : snapshot.Preparation.WeaponMountComponents.SingleOrDefault(candidate =>
                    candidate.SourceId == selected.SourceId);
            VerticalStackLayout card = new() { Spacing = 7 };
            card.Add(NativeTheme.NavigationRow(
                Kind(kind),
                entry is null
                    ? Format("Choose {0} component", Kind(kind))
                    : Format("{0} · {1} · {2}", entry.Name, Nuyen(entry.Cost),
                        Legality(entry.Availability.Legality)),
                () => runSelectionAction(_ => Navigation.PushAsync(new Sr5CareerVehicleWeaponMountComponentPage(
                    Coordinator, _mountId, kind))),
                true,
                $"career-vehicle-weapon-mount-kind-{kind.ToString().ToLowerInvariant()}"));
            if (selected is not null)
            {
                Button clear = NativeTheme.SecondaryButton(Text("Clear component"));
                clear.AutomationId =
                    $"career-vehicle-weapon-mount-clear-{kind.ToString().ToLowerInvariant()}";
                clear.Clicked += async (_, _) => await runSelectionAction(updateSelection =>
                {
                    UpdateMount(snapshot, mount with
                    {
                        Components = mount.Components
                            .Where(component => component.InstanceId != selected.InstanceId)
                            .ToArray()
                    }, updateSelection);
                    return Task.CompletedTask;
                });
                card.Add(clear);
            }
            _body.Add(NativeTheme.Card(card));
        }

        CharacterVehicleWorkshopQuote quote = snapshot.Quote!;
        VerticalStackLayout validation = new() { Spacing = 5 };
        validation.Add(NativeTheme.Eyebrow(Text("Compatibility")));
        if (quote.Exact)
        {
            validation.Add(NativeTheme.Body(
                Text("This mount fits the selected vehicle."),
                NativeTheme.Muted));
        }
        else
        {
            foreach (string blocker in quote.Blockers)
                validation.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        }
        _body.Add(NativeTheme.Card(validation));
    }

    private void UpdateMount(
        Sr5CareerVehicleWorkshopSnapshot snapshot,
        CharacterVehicleWeaponMountSelection updated,
        Func<CharacterVehicleWorkshopSelection, bool> updateSelection)
    {
        updateSelection(snapshot.Selection with
        {
            WeaponMounts = snapshot.Selection.WeaponMounts.Select(candidate =>
                candidate.InstanceId == _mountId ? updated : candidate).ToArray()
        });
    }

    internal static string Kind(CharacterVehicleWeaponMountComponentKind kind)
        => kind switch
        {
            CharacterVehicleWeaponMountComponentKind.Size => Text("Size"),
            CharacterVehicleWeaponMountComponentKind.Visibility => Text("Visibility"),
            CharacterVehicleWeaponMountComponentKind.Flexibility => Text("Flexibility"),
            _ => Text("Control")
        };

    private static string Nuyen(decimal value)
        => string.Format(CultureInfo.CurrentCulture, "{0:#,##0.############################} ¥", value);

    private static string Legality(CharacterVehicleWorkshopLegality legality)
        => legality switch
        {
            CharacterVehicleWorkshopLegality.Restricted => Text("Restricted"),
            CharacterVehicleWorkshopLegality.Forbidden => Text("Forbidden"),
            _ => Text("Legal")
        };
}

public sealed class Sr5CareerVehicleWeaponMountComponentPage : Sr5CareerVehicleWorkshopSelectionPage
{
    private readonly CharacterVehicleWeaponMountInstanceId _mountId;
    private readonly CharacterVehicleWeaponMountComponentKind _kind;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerVehicleWeaponMountComponentPage(
        RunnerSessionCoordinator coordinator,
        CharacterVehicleWeaponMountInstanceId mountId,
        CharacterVehicleWeaponMountComponentKind kind) : base(coordinator)
    {
        _mountId = mountId;
        _kind = kind;
        Title = Format("Choose {0}", Sr5CareerVehicleWeaponMountPage.Kind(kind));
        AutomationId = "sr5-career-vehicle-weapon-mount-component-page";
        SetSelectionContent(new ScrollView { Content = _body });
    }

    protected override void Refresh() => ReadSelection(_body, RenderSelection);

    private void RenderSelection(Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        string localizedKind = Sr5CareerVehicleWeaponMountPage.Kind(_kind);
        _body.Add(NativeTheme.Title(Format("Choose {0} component", localizedKind)));
        AddSelectionStatus(_body, snapshot);
        if (!snapshot.CanEditSelection || snapshot.Preparation is null)
            return;
        var runSelectionAction = CaptureSelectionAction(snapshot);
        CharacterVehicleWeaponMountSelection? mount = snapshot.Selection.WeaponMounts
            .FirstOrDefault(candidate => candidate.InstanceId == _mountId);
        CharacterVehicleWorkshopChassisEntry? chassis = snapshot.Preparation.Chassis
            .SingleOrDefault(candidate => candidate.SourceId == snapshot.Selection.ChassisSourceId);
        if (mount is null || chassis is null)
        {
            _body.Add(NativeTheme.Body(Text("The weapon mount draft is no longer available."), NativeTheme.Danger));
            return;
        }

        CharacterVehicleWeaponMountComponentSelection? current = mount.Components
            .FirstOrDefault(component => snapshot.Preparation.WeaponMountComponents
                .SingleOrDefault(candidate => candidate.SourceId == component.SourceId)?.Kind == _kind);
        CharacterVehicleWeaponMountComponentSourceId[] otherIds = mount.Components
            .Where(component => current is null || component.InstanceId != current.InstanceId)
            .Select(component => component.SourceId)
            .ToArray();
        bool ChassisCompatible(CharacterVehicleWeaponMountComponentEntry entry)
            => entry.AllowedChassis.Count == 0 || entry.AllowedChassis.Contains(chassis.SourceId);
        bool DirectConflict(CharacterVehicleWeaponMountComponentEntry entry)
            => entry.ForbiddenComponents.Any(otherIds.Contains)
                || snapshot.Preparation.WeaponMountComponents
                    .Where(candidate => otherIds.Contains(candidate.SourceId))
                    .Any(candidate => candidate.ForbiddenComponents.Contains(entry.SourceId));
        bool unavailableShown = false;
        foreach (CharacterVehicleWeaponMountComponentEntry entry in snapshot.Preparation
                     .WeaponMountComponents
                     .Where(candidate => candidate.Kind == _kind)
                     .OrderBy(candidate => candidate.ProjectionStatus != CharacterVehicleWorkshopProjectionStatus.Exact
                         || !ChassisCompatible(candidate) || DirectConflict(candidate))
                     .ThenBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            bool exact = entry.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact;
            bool chassisCompatible = ChassisCompatible(entry);
            bool directConflict = DirectConflict(entry);
            string[] unmetRequired = entry.RequiredComponents
                .Where(required => !otherIds.Contains(required))
                .Select(required => snapshot.Preparation.WeaponMountComponents
                    .SingleOrDefault(candidate => candidate.SourceId == required)?.Name
                    ?? Text("Unknown"))
                .ToArray();
            bool enabled = exact && chassisCompatible && !directConflict;
            if (!enabled && !unavailableShown)
            {
                _body.Add(NativeTheme.Title(Text("Unavailable components"), 20));
                unavailableShown = true;
            }
            VerticalStackLayout card = new() { Spacing = 6 };
            card.Add(NativeTheme.Title(entry.Name, 18));
            card.Add(NativeTheme.Body(exact
                ? Format("{0} · slots {1} · capacity {2} · availability {3} · {4} · {5} {6}",
                    Nuyen(entry.Cost), entry.Slots, entry.Capacity, entry.Availability.Value,
                    Legality(entry.Availability.Legality), entry.SourceBook, entry.Page)
                : Format("{0} · {1} {2}", localizedKind, entry.SourceBook, entry.Page),
                NativeTheme.Muted));
            if (!exact)
                card.Add(NativeTheme.Body(Text("This component is not available in the workshop."), NativeTheme.Danger));
            else if (!chassisCompatible)
                card.Add(NativeTheme.Body(Text("Not compatible with the selected chassis"), NativeTheme.Danger));
            else if (directConflict)
                card.Add(NativeTheme.Body(Text("Conflicts with another selected mount component"), NativeTheme.Danger));
            if (exact && unmetRequired.Length != 0)
                card.Add(NativeTheme.Body(
                    Format("Requires: {0}", string.Join(", ", unmetRequired)), NativeTheme.Muted));
            Button choose = NativeTheme.SecondaryButton(
                current?.SourceId == entry.SourceId ? Text("Selected") : Text("Choose component"));
            choose.AutomationId = $"career-vehicle-weapon-mount-component-{entry.SourceId.Value:N}";
            choose.IsEnabled = enabled && current?.SourceId != entry.SourceId;
            choose.Clicked += async (_, _) => await runSelectionAction(async updateSelection =>
            {
                if (!enabled || current?.SourceId == entry.SourceId) return;
                CharacterVehicleWeaponMountComponentSelection selected = new(
                    entry.SourceId,
                    current?.InstanceId
                        ?? new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid()));
                CharacterVehicleWeaponMountSelection updated = mount with
                {
                    Components = mount.Components
                        .Where(component => current is null
                            || component.InstanceId != current.InstanceId)
                        .Append(selected)
                        .ToArray()
                };
                if (!updateSelection(snapshot.Selection with
                {
                    WeaponMounts = snapshot.Selection.WeaponMounts.Select(candidate =>
                        candidate.InstanceId == _mountId ? updated : candidate).ToArray()
                })) return;
                await Navigation.PopAsync();
            });
            card.Add(choose);
            _body.Add(NativeTheme.Card(card));
        }
    }

    private static string Nuyen(decimal value)
        => string.Format(CultureInfo.CurrentCulture, "{0:#,##0.############################} ¥", value);

    private static string Legality(CharacterVehicleWorkshopLegality legality)
        => legality switch
        {
            CharacterVehicleWorkshopLegality.Restricted => Text("Restricted"),
            CharacterVehicleWorkshopLegality.Forbidden => Text("Forbidden"),
            _ => Text("Legal")
        };
}
