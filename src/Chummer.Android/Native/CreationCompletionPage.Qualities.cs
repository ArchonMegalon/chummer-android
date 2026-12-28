using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    internal static string VehicleActionId(CompletionEquipmentVehicleOption option)
        => option.PurchaseSourceIds.Count switch
        {
            0 => "completion-equipment-no-purchase-" + option.Id,
            1 => "completion-equipment-vehicle-" + option.PurchaseSourceIds[0].ToString("D") + "-" + option.Id,
            _ => "completion-equipment-bundle-" + option.Id
        };

    private CompletionQualityChoiceDraft? _qualityDraft;
    private string _qualityFilter = string.Empty;
    private int _qualityPage;

    internal static void RenderQualityContacts(VerticalStackLayout body, CompletionQualityChoiceDraft draft)
    {
        var lines = draft.ContactReviewLines((key, fallback, args) => CreationFlowStrings.Format(key, fallback, args));
        foreach (string line in lines ?? [])
        {
            var label = NativeTheme.Body(line);
            label.AutomationId = "completion-quality-contact-suggestion";
            body.Add(label);
        }
        // Confirm remains disabled if any addition or price could not be rendered.
        if (lines is not null) draft.MarkContactReviewDisplayed(draft.Snapshot.Status.Quote!.ReviewDigest);
        else body.Add(NativeTheme.Body(Copy("Quality.ContactReviewUnavailable",
            "The contact details or price could not be reviewed. Check the original request before confirming."), NativeTheme.Danger));
    }

    // An authenticated, retained response fails the same validation on every read.
    // Keep its custody and confirmed choices; offer the existing manual return path.
    private bool HasInvalidConfirmedQualityResponse()
    {
        if (_busy || Suggestions.Pending is not null || Suggestions.Recovering || _proposal is not null
            || !_blockers.Contains("completion.ooda.response-invalid", StringComparer.Ordinal))
            return false;
        var snapshot = Coordinator.CreationCompletionQualitySnapshot();
        return snapshot is null ? Suggestions.Observed?.ConfirmedQuality == true
            : !snapshot.PendingCommand && snapshot.Status.State == "confirmed";
    }

    private void RenderConfirmedQualityRecovery(long appearance, long render)
    {
        if (_blockers.Contains(RunnerSessionCoordinator.QualityReviewExpired, StringComparer.Ordinal))
        {
            _body.Add(NativeTheme.Body(ConfirmedQualityExpiredText(), NativeTheme.Muted));
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "creation-completion-ai-status",
                () => RecoverAiAsync(cancel: false), appearance, render, !_busy);
            AddBlockers(_blockers.Where(x => x != RunnerSessionCoordinator.QualityReviewRequired
                && x != RunnerSessionCoordinator.QualityReviewExpired));
            return;
        }
        if (HasInvalidConfirmedQualityResponse())
        {
            _body.Add(NativeTheme.Body(Copy("Quality.InvalidResponse", "Your quality bundle confirmation is kept. The full character proposal could not be verified and was not applied. Continue editing this runner manually in Creation."), NativeTheme.Danger));
            AddBlockers(_blockers.Where(x => x != RunnerSessionCoordinator.QualityReviewRequired
                && x != "completion.ooda.response-invalid"));
            return;
        }
        // A confirmed bundle is retained even when the status read fails.
        // Keep the original status action until a fresh response is available.
        if (_blockers.Contains("completion.android.original-recovery-required", StringComparer.Ordinal))
        {
            _body.Add(NativeTheme.Body(Copy("Quality.StatusUnavailable",
                "Your quality choices are confirmed. We couldn’t check the original request. Check its status again before continuing."), NativeTheme.Muted));
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "creation-completion-ai-status",
                () => RecoverAiAsync(cancel: false), appearance, render, !_busy);
            AddBlockers(_blockers.Where(x => x != RunnerSessionCoordinator.QualityReviewRequired
                && x != "completion.android.original-recovery-required"));
            return;
        }
        _body.Add(NativeTheme.Body(Copy("Quality.Confirmed",
            "Your quality choices are confirmed. Continue to a fresh review of the full character.")));
        AddAction(_footer, Copy("Quality.Continue", "Continue character review"), "completion-quality-continue",
            () => RecoverAiAsync(false), appearance, render, !_busy);
        AddBlockers(_blockers.Where(x => x != RunnerSessionCoordinator.QualityReviewRequired));
    }

    private static string ConfirmedQualityExpiredText() => Copy("Quality.ConfirmedExpired",
        "This quality review has expired and cannot be applied. Your confirmed choices remain recorded.");

    private bool RenderQualityChoices(long appearance, long render)
    {
        var snapshot = Coordinator.CreationCompletionQualitySnapshot();
        if (snapshot is null)
        {
            if (Suggestions.Observed?.ConfirmedQuality != true) return false;
            _body.Add(NativeTheme.Title(Copy("Quality.Title", "Review qualities"), 22));
            RenderConfirmedQualityRecovery(appearance, render);
            return true;
        }
        if (_qualityDraft?.Snapshot.Identity != snapshot.Identity)
        {
            _qualityDraft = new(snapshot);
            _qualityPage = 0;
        }
        var draft = _qualityDraft;
        _body.Add(NativeTheme.Title(Copy("Quality.Title", "Review qualities"), 22));
        _body.Add(NativeTheme.Body(Copy("Quality.Explain",
            "Keep the suggested qualities, choose your own, or keep only your existing qualities. Review the costs before confirming. Nothing is saved yet."), NativeTheme.Muted));
        if (snapshot.PendingCommand)
        {
            _body.Add(NativeTheme.Body(Copy("Quality.Pending",
                "Your last choice is awaiting confirmation. Check its status before making another choice.")));
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "completion-quality-status",
                () => RecoverAiAsync(false), appearance, render, !_busy);
            return true;
        }
        if (snapshot.Status.State == "confirmed")
        {
            RenderConfirmedQualityRecovery(appearance, render);
            return true;
        }
        if (snapshot.Status.ExpiresUtc <= DateTimeOffset.UtcNow)
        {
            _body.Add(NativeTheme.Body(Copy("Quality.Expired",
                "This quality review has expired. Check the original request before making another choice. Your character has not changed."), NativeTheme.Danger));
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "completion-quality-status",
                () => RecoverAiAsync(false), appearance, render, !_busy);
            return true;
        }
        if (!InputsCurrent())
        {
            // Deferred preparation is not a failed read. A recovery read reports
            // its own blockers before these controls can acquire input authority.
            AddBlockers(_blockers.Count == 0 && !_preparationDeferredForRecovery
                ? [SuggestionInputsUnverified] : _blockers);
            AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "completion-quality-status",
                () => RecoverAiAsync(false), appearance, render, !_busy);
            return true;
        }
        var search = new Entry { Text = _qualityFilter, Placeholder = Copy("Quality.Search", "Find a quality"),
            AutomationId = "completion-quality-search", MinimumHeightRequest = 48 };
        _body.Add(search);
        var options = new VerticalStackLayout { Spacing = 8 };
        long optionsGeneration = 0;
        _body.Add(options);
        search.TextChanged += (_, args) =>
        {
            if (!CurrentEditor()) return;
            _qualityFilter = args.NewTextValue ?? string.Empty;
            _qualityPage = 0;
            RenderOptions();
        };
        RenderOptions();
        var quote = snapshot.Status.Quote!;
        if (quote.Equipment is { } equipment)
        {
            _body.Add(NativeTheme.Title(Copy("Equipment.Title", "Review equipment"), 22));
            foreach (var group in equipment.Ammunition.GroupBy(row => row.WeaponSourceId))
            {
                var first = group.First();
                _body.Add(NativeTheme.Body($"{first.WeaponName} · {first.AmmunitionName} · capacity {first.Capacity} · available {first.AvailableRounds}"));
                foreach (var option in group)
                {
                    bool selected = draft.Selection.Equipment?.AmmunitionOptionIds.Contains(option.Id) == true;
                    AddAction(_body, (selected ? "✓ " : "") + option.Consequence,
                        "completion-equipment-ammo-" + option.WeaponSourceId.ToString("D") + "-" + option.Rounds,
                        () => { if (CurrentEditor() && draft.ChooseEquipment(option.Id)) Refresh(); return Task.CompletedTask; },
                        appearance, render, draft.CanEdit);
                }
            }
            if (equipment.Vehicles.Count > 0)
                _body.Add(NativeTheme.Body(equipment.Vehicles.Any(option => option.PurchaseSourceIds.Count == 0)
                    ? Copy("Equipment.Transport", "Transport and drones — select a requirement; buying nothing is allowed.")
                    : Copy("Equipment.Purchase", "Choose a vehicle or drone offer to review. Nothing is purchased yet.")));
            foreach (var option in equipment.Vehicles)
            {
                bool selected = draft.Selection.Equipment?.VehicleOptionId == option.Id;
                AddAction(_body, (selected ? "✓ " : "") + option.Name + $" · {option.Cost} ¥ · seats {option.Seats} · pilot {option.Pilot} · slots {option.ModificationSlots}",
                    VehicleActionId(option),
                    () => { if (CurrentEditor() && draft.ChooseEquipment(option.Id)) Refresh(); return Task.CompletedTask; },
                    appearance, render, draft.CanEdit);
            }
            foreach (string consequence in equipment.Consequences) _body.Add(NativeTheme.Body(consequence, NativeTheme.Muted));
        }
        if (draft.MatchesQuote)
        {
            _body.Add(NativeTheme.Body(Copy("Quality.Costs", "Reviewed quality budgets") + ": "
                + Copy("Quality.Positive", "Positive") + $" {quote.PositiveBudget.Used}/{quote.PositiveBudget.Total}; "
                + Copy("Quality.Negative", "Negative") + $" {quote.NegativeBudget.Used}/{quote.NegativeBudget.Total}"));
            RenderQualityContacts(_body, draft);
            if (quote.Blockers.Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal))
            {
                _body.Add(NativeTheme.Body(Copy("Quality.AuthorityUnavailable",
                    "The current campaign authority could not be verified. Check the original request before confirming these qualities. Your character has not changed."), NativeTheme.Danger));
                AddAction(_footer, Copy("Ai.Status", "Check original AI request"), "completion-quality-status",
                    () => RecoverAiAsync(false), appearance, render, !_busy);
            }
            AddBlockers(quote.Blockers.Where(x => x != CharacterCreationCampaignExecutionContext.Blocker));
        }
        else _body.Add(NativeTheme.Body(Copy("Quality.Changed", "Your choices changed. Review their costs before confirming."), NativeTheme.Muted));
        AddAction(_footer, Copy("Quality.Skip", "Keep only existing qualities"), "completion-quality-skip", async () =>
        {
            if (CurrentEditor() && draft.Skip()) await SubmitQualityAsync(false);
        }, appearance, render, !_busy && draft.CanEdit);
        AddAction(_footer, Copy("Equipment.Review", "Review choices and costs"), "completion-quality-review",
            () => SubmitQualityAsync(false), appearance, render, !_busy && draft.CanEdit);
        AddAction(_footer, Copy("Equipment.Confirm", "Confirm these choices"), "completion-quality-confirm",
            () => SubmitQualityAsync(true), appearance, render, !_busy && draft.CanConfirm);
        AddBlockers(_blockers.Where(x => x != RunnerSessionCoordinator.QualityReviewRequired));
        return true;

        bool CurrentEditor()
        {
            if (_busy || !IsCurrentPage(appearance) || render != _render || !InputsCurrent()
                || !ReferenceEquals(_qualityDraft, draft)
                || !Coordinator.IsCreationCompletionQualityCurrent(snapshot.Identity)) return false;
            if (draft.CanEdit) return true;
            // A quote can expire while these controls are still on screen.
            // Show the recovery state when the player next interacts with it.
            Refresh();
            return false;
        }
        void RenderOptions()
        {
            long generation = ++optionsGeneration;
            bool CurrentOptions() => generation == optionsGeneration && CurrentEditor();
            options.Clear();
            var selected = draft.Selection.SelectedOptionIds.ToHashSet(StringComparer.Ordinal);
            var matches = snapshot.Options.Where(x => (x.Selectable || x.Original || selected.Contains(x.Id))
                    && (string.IsNullOrWhiteSpace(_qualityFilter)
                        || x.Name.Contains(_qualityFilter, StringComparison.CurrentCultureIgnoreCase)
                        || x.FollowUp?.Contains(_qualityFilter, StringComparison.CurrentCultureIgnoreCase) == true))
                .OrderByDescending(x => selected.Contains(x.Id)).ThenBy(x => x.Name, StringComparer.CurrentCulture).ToArray();
            foreach (var option in matches.Skip(_qualityPage * 32).Take(32))
            {
                var card = new VerticalStackLayout { Spacing = 4 };
                var check = new CheckBox { IsChecked = selected.Contains(option.Id), IsEnabled = draft.CanEdit,
                    MinimumHeightRequest = 48,
                    MinimumWidthRequest = 48, AutomationId = "completion-quality-choice-" + option.Id };
                string name = option.Name + (string.IsNullOrWhiteSpace(option.FollowUp) ? "" : " · " + option.FollowUp)
                    + (option.Rating > 0 ? " · " + Copy("Quality.Rating", "Rating") + " " + option.Rating : "");
                var line = new Grid { ColumnSpacing = 8, ColumnDefinitions =
                    { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
                line.Add(check, 0, 0); line.Add(NativeTheme.Body(name), 1, 0); card.Add(line);
                card.Add(NativeTheme.Body((option.Original ? Copy("Quality.Existing", "Existing quality — uncheck to remove")
                    : option.Type == "Negative" ? Copy("Quality.Negative", "Negative") : Copy("Quality.Positive", "Positive"))
                    + " · " + Copy("Quality.SourceCost", "Source karma") + " " + option.SourceKarma, NativeTheme.Muted));
                check.CheckedChanged += (_, args) =>
                {
                    if (CurrentOptions() && draft.Choose(option.Id, args.Value)) Refresh();
                };
                if (selected.Contains(option.Id) && !option.Original && option.Type == "Negative")
                {
                    var consent = new CheckBox { IsChecked = draft.Selection.AcceptedNegativeOptionIds.Contains(option.Id),
                        IsEnabled = draft.CanEdit,
                        MinimumHeightRequest = 48, MinimumWidthRequest = 48,
                        AutomationId = "completion-quality-consent-" + option.Id };
                    var consentRow = new Grid { ColumnSpacing = 8, ColumnDefinitions =
                        { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
                    consentRow.Add(consent, 0, 0); consentRow.Add(NativeTheme.Body(Copy("Quality.Consent", "I accept this disadvantage.")), 1, 0);
                    card.Add(consentRow);
                    consent.CheckedChanged += (_, args) =>
                    {
                        if (CurrentOptions() && draft.AcceptNegative(option.Id, args.Value)) Refresh();
                    };
                }
                options.Add(card);
            }
            if (_qualityPage > 0)
                AddAction(options, Copy("Quality.Previous", "Previous qualities"), "completion-quality-previous", () =>
                { if (CurrentOptions()) { _qualityPage--; RenderOptions(); } return Task.CompletedTask; }, appearance, render);
            if ((_qualityPage + 1) * 32 < matches.Length)
                AddAction(options, Copy("Quality.More", "More qualities"), "completion-quality-more", () =>
                { if (CurrentOptions()) { _qualityPage++; RenderOptions(); } return Task.CompletedTask; }, appearance, render);
            if (matches.Length == 0) options.Add(NativeTheme.Body(Copy("Quality.NoMatches", "No matching qualities.")));
        }
    }

    private async Task SubmitQualityAsync(bool confirm)
    {
        if (_busy || _qualityDraft is not { } draft) return;
        if (!draft.CanEdit || confirm && !draft.CanConfirm)
        {
            Refresh();
            return;
        }
        long appearance = CaptureAppearanceGeneration(), version = _inputVersion;
        bool Current() => CurrentInput(appearance, version);
        if (!Current() || !Coordinator.IsCreationCompletionQualityCurrent(draft.Snapshot.Identity))
        {
            Refresh();
            return;
        }
        var token = ReadToken;
        long selection = _completionSelectionGeneration;
        bool WorkerCurrent() => !token.IsCancellationRequested && Interlocked.Read(ref _inputVersion) == version
            && Coordinator.SaveFeedbackContext.Selection == selection;
        _busy = true;
        // Quality submission has no provider round; active round phases require one.
        var progress = BeginRoundAnalysis(new(CompletionRoundPhase.Waiting, 0, 0), Current, token);
        progress.IndeterminateStatus = Copy("Ai.ReviewingChoices", "Checking your choices against the rules…");
        try
        {
            Refresh();
            await Task.Yield();
            if (!Current()) return;
            var result = await Coordinator.SubmitCreationCompletionQualityAsync(draft.Snapshot.Identity,
                draft.Selection, confirm, WorkerCurrent, token);
            if (!Current()) return;
            _blockers = result.Blockers;
            if (result.Value is { } proposal) await AdoptQualityProposalAsync(proposal, Current, ReadToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (Current()) _blockers = ["completion.android.original-recovery-required"]; }
        finally
        {
            // Hydration can retire input authority during review without
            // retiring the original request's owner/selection custody.
            if (version == _inputVersion && _display is { } display)
                await RefreshAiRecoveryAsync(display, appearance, token);
            EndReadAnalysis(progress);
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }

    private async Task<bool> RefreshRecoveredInputsAsync(CharacterOverviewState original,
        Func<bool> current, CancellationToken ct)
    {
        if (!current()) return false;
        _inputs = null;
        _savedDraftInputs = null;
        var display = Coordinator.State;
        bool CurrentRead() => current() && !ct.IsCancellationRequested
            && CompletionRunnerCurrent(original) && !display.IsBusy && display.Error is null
            && display.ConflictState is null && Supports(display)
            && display.ContentRevision == original.ContentRevision && display.SavedRevision == original.SavedRevision
            && display.CreationWizard?.BuildMethod == original.CreationWizard?.BuildMethod
            && display.ActiveTabId == original.ActiveTabId && display.ActiveActionId == original.ActiveActionId
            && display.ActiveSectionId == original.ActiveSectionId
            && Coordinator.IsCreationFinalizationDisplayCurrent(display);
        if (!CurrentRead()) return false;
        try
        {
            // This read supplies current display authority only. Recovery retains
            // its original request semantics and separately proves the signed
            // quote/proposal; never replace those with a new request or old inputs.
            var loaded = await Coordinator.LoadCreationCompletionDisplayInputsAsync(ct);
            if (!CurrentRead()) return false;
            if (loaded is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } inputs, Blockers.Count: 0 }
                && Coordinator.IsCreationCompletionInputsCurrent(inputs))
            {
                _inputs = inputs;
                _missingPrerequisite = null;
                return true;
            }
            _blockers = [.. _blockers, .. loaded.Blockers, SuggestionInputsUnverified];
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentRead()) _blockers = [.. _blockers, SuggestionInputsUnverified];
        }
        return false;
    }

    private async Task AdoptQualityProposalAsync(CompletionAssistantProposal proposal, Func<bool> current, CancellationToken ct)
    {
        if (!current() || !InputsCurrent() || !Coordinator.IsCreationCompletionProposalCurrent(proposal)) return;
        _proposal = proposal; _qualityDraft = null; _review = null; _draftReview = null;
        // A reopened page defers inference while the original request is retained.
        // Restore its admitted style before rendering editable choices; selecting
        // the intended style must not discard this already reviewed proposal.
        _archetypeId = proposal.Intent.ArchetypeId;
        _proposalNeedingStatus = null;
        _roll = string.Empty; _cashSources = []; _cashDigest = null;
        _blockers = RequiredProposalBlockers(proposal, _blockers);
        try
        {
            var draft = await Coordinator.ReviewCreationCompletionDraftAsync(proposal, ct);
            if (!current() || !ProposalCurrent(proposal)) return;
            _draftReview = draft is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } review, Blockers.Count: 0 }
                && Coordinator.IsCreationCompletionDraftReviewCurrent(review) ? review : null;
            if (_draftReview is null)
            {
                _proposalNeedingStatus = proposal;
                _blockers = [.. _blockers, .. draft.Blockers];
                // A failed original-account authority decision ends this Continue.
                // Do not admit another expensive cash review after that failure.
                // Keep the proposal and confirmed choices for explicit recovery.
                if (draft.Blockers.Contains(CharacterCreationCampaignExecutionContext.Blocker, StringComparer.Ordinal)
                    || draft.Blockers.Contains("completion.android.campaign-expired", StringComparer.Ordinal)) return;
            }
            if (_draftReview is { } currentDraft && Coordinator.GetCreationCompletionDraftStartingCash(currentDraft) is { } computedCash)
            {
                _cashSources = [computedCash]; _cashDigest = computedCash.AuthorityDigest;
                return;
            }
            var cash = await Coordinator.LoadCreationCompletionStartingCashAsync(proposal, ct);
            if (!current() || !ProposalCurrent(proposal)) return;
            if (cash is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } source, Blockers.Count: 0 })
            {
                _cashSources = [source]; _cashDigest = source.AuthorityDigest;
            }
            else
            {
                _proposalNeedingStatus = proposal;
                _blockers = [.. _blockers, .. cash.Blockers];
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (current() && ProposalCurrent(proposal))
            {
                _proposalNeedingStatus = proposal;
                _blockers = [.. _blockers, SuggestionValidationFailed];
            }
        }
    }
}
