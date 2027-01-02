using System.Globalization;
using static Chummer.Android.Native.PhoneStrings;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class Sr5BeforeRunSustainedSpellsPage : NativePageBase
{
    private sealed record Option(CharacterSustainedSpellOption Spell)
    { public string Label => Spell.DisplayName; }
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 24 };
    private Sr5BeforeRunSustainedSpellFrame _frame;
    private CharacterSustainedSpellCommand? _review;
    private LegacyQualityFileReview10790? _qualityRecovery;
    private string? _mechanicsBoundary;
    private Guid? _selectedSpell;
    private string _force = "", _netHits = "";
    private string _quickeningKarma = "";
    private string? _message;
    private bool _resolved;
    private const string DetailsUnavailable = "Saved spell details unavailable.";
    private bool _working;
    private long _version;
    private CancellationTokenSource? _pageLifetime, _workLifetime;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    internal Sr5BeforeRunSustainedSpellsPage(RunnerSessionCoordinator coordinator,
        Sr5BeforeRunSustainedSpellFrame frame) : base(coordinator)
    {
        _frame = frame;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Get("Sr5SustainedTitle", "Before run · sustained spells");
        AutomationId = "sr5-before-run-sustained-spells5111";
        Content = new ScrollView { Content = _body };
    }
    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _pageLifetime?.Cancel(); _pageLifetime?.Dispose();
        _pageLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Interlocked.Increment(ref _version);
        _review = null;
        _qualityRecovery = null;
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // PushAsync may raise appearance before stack publication. Join the same read,
    // including a pending or cancelled read; completion must not submit a reload.
    internal async Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && Current()
            && Coordinator.IsBeforeRunSustainedSpellCurrent(_frame))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !Current()
            || !Coordinator.IsBeforeRunSustainedSpellCurrent(_frame)) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync();
    }

    private async Task ReadAppearanceAsync()
    {
        long version = _version;
        _review = null;
        _working = true;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
        _workLifetime = work;
        Refresh();
        try { await ReloadAsync(work.Token).WaitAsync(work.Token); }
        catch (OperationCanceledException)
        {
            if (CanDisplayOutcome(version))
            {
                if (!_resolved) _message = Get("Sr5SustainedLoadCancelled", "Loading cancelled. Reload before reviewing a spell.");
                FailRead();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { if (CanDisplayOutcome(version)) FailRead(); }
        finally
        {
            if (ReferenceEquals(_workLifetime, work)) _workLifetime = null;
            if (version == _version)
            { _working = false; Interlocked.Increment(ref _version); if (Current()) Refresh(); }
        }
    }
    protected override void OnDisappearing()
    {
        Interlocked.Increment(ref _version);
        _workLifetime?.Cancel();
        _pageLifetime?.Cancel(); _pageLifetime?.Dispose(); _pageLifetime = null;
        _review = null;
        _qualityRecovery = null;
        base.OnDisappearing();
    }
    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(canceled: true);
    private bool Current() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private bool CanDisplay(long version) => version == Volatile.Read(ref _version) && Current()
        && Coordinator.IsBeforeRunSustainedSpellCurrent(_frame);
    // Saving may advance this runner's revision. Outcomes still belong to that
    // runner, but never to another owner, workspace or activation of the page.
    private bool CanDisplayOutcome(long version) => version == Volatile.Read(ref _version) && Current()
        && Coordinator.IsBeforeRunSustainedSpellCurrent(_frame, requireRevision: false);

    protected override void Refresh()
    {
        _body.Clear();
        var title = NativeTheme.Title(Get("Sr5SustainedHeading", "Record a spell you are already sustaining"));
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        _body.Add(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                title,
                NativeTheme.Body(Get("Sr5SustainedIntro", "Choose a learned spell and enter its existing Force and net hits. Review the details, then confirm to save. Editing and reviewing do not save.")),
                NativeTheme.Body(Get("Sr5SustainedBoundary", "This records a sustained spell; it does not cast it, resolve Drain or apply its benefits."))
            }
        });
        if (_message is not null && Coordinator.IsBeforeRunSustainedSpellCurrent(_frame, requireRevision: false))
        {
            var message = NativeTheme.Body(_message);
            if (_resolved) message.AutomationId = "sustained5111-outcome";
            _body.Add(new VerticalStackLayout
            {
                Spacing = 8,
                Children = { NativeTheme.FieldLabel(Get("Sr5SustainedStatus", "Spell status")), message }
            });
        }
        if (!Coordinator.IsBeforeRunSustainedSpellCurrent(_frame))
        {
            _review = null;
            _body.Add(NativeTheme.Body(Get("Sr5SustainedStale", "The runner or account changed. Return to Before run and reopen sustained spells.")));
            return;
        }
        if (_working)
        {
            var progress = new VerticalStackLayout { Spacing = 8 };
            progress.Add(SectionHeading(Get("Sr5SustainedWorkingHeading", "Checking spell details")));
            var activity = _resolved ? Get("Sr5SustainedWorkingHeading", "Checking spell details")
                : Get("Sr5SustainedWorking", "Checking or saving the spell. Please wait.");
            progress.Add(NativeTheme.LoadingIndicator("sustained5111-progress", activity));
            if (!_resolved)
            {
                progress.Add(NativeTheme.Body(activity));
                progress.Add(NativeTheme.Body(Get("Sr5SustainedWaitBoundary", "If saving has begun, check the original result before trying again. Cancelling the wait never repeats the action.")));
            }
            var cancel = NativeTheme.SecondaryButton(Get("Sr5SustainedCancelWait", "Cancel waiting"));
            cancel.AutomationId = "sustained5111-cancel-work";
            SemanticProperties.SetDescription(cancel, Get("Sr5SustainedCancelWait", "Cancel waiting"));
            if (!_resolved) SemanticProperties.SetHint(cancel, Get("Sr5SustainedCancelWaitHint", "Stop waiting. If saving has begun, its original result still needs checking."));
            long version = _version;
            var work = _workLifetime;
            cancel.Clicked += (_, _) =>
            { if (_working && version == _version && Current() && ReferenceEquals(_workLifetime, work)) work?.Cancel(); };
            progress.Add(cancel);
            _body.Add(progress);
            return;
        }
        if (_frame.Retained is { } retained)
        {
            _body.Add(SectionHeading(Get("Sr5SustainedOriginalHeading", "Check the original spell action")));
            var original = NativeTheme.Body(Format("Sr5SustainedOriginalSpell", "Original spell: {0}\nForce: {1:N0} · Net hits: {2:N0}", retained.Command.Review.DisplayName, retained.Command.Review.Request.Force, retained.Command.Review.Request.NetHits));
            original.LineBreakMode = LineBreakMode.CharacterWrap;
            _body.Add(NativeTheme.Card(original));
            if (retained.Command.Review.Request.QuickeningKarma > 0)
                _body.Add(NativeTheme.Body(Format("Sr5SustainedOriginalQuickening", "Original Quickening: {0:N0} Karma. Reviewed balance: {1:N0} → {2:N0}. Check its result before spending Karma again.", retained.Command.Review.Request.QuickeningKarma, retained.Command.Review.KarmaBefore, retained.Command.Review.KarmaAfter)));
            var checkActions = new VerticalStackLayout { Spacing = 8 };
            checkActions.Add(NativeTheme.Body(Get("Sr5SustainedOriginalHelp", "Check whether the original action was saved. This only reads its result and never repeats it. You may close this page and return later.")));
            AddButton(Get("Sr5SustainedCheckOriginal", "Check original result"), "sustained5111-check-original", async token =>
            {
                long version = _version;
                var result = await Coordinator.ResolveBeforeRunSustainedSpellAsync(_frame, token,
                    () => version == Volatile.Read(ref _version) && Current());
                await ShowResolutionAsync(result, version, token);
            }, container: checkActions);
            _body.Add(checkActions);
            // A recovered terminal needs only an exact lookup and saved-runner
            // reload. It cannot authorize another cancellation or confirmation.
            if (retained.IsResolved) return;
            var cancelActions = new VerticalStackLayout { Spacing = 8 };
            cancelActions.Add(NativeTheme.Body(Get("Sr5SustainedAbandonHelp", "Abandon the original action only if you no longer want it. A saved result is kept; an unsaved action is permanently prevented from applying. Cancelling the wait alone does not abandon it.")));
            AddButton(Get("Sr5SustainedAbandon", "Abandon original action"), "sustained5111-cancel-original", async token =>
            {
                long version = _version;
                var result = await Coordinator.CancelBeforeRunSustainedSpellAsync(_frame, token,
                    () => version == Volatile.Read(ref _version) && Current());
                await ShowResolutionAsync(result, version, token);
            }, container: cancelActions);
            _body.Add(cancelActions);
            return;
        }
        if (_frame.Blocker is { } blocker)
        {
            var recovery = new VerticalStackLayout { Spacing = 8 };
            recovery.Add(SectionHeading(Get("Sr5SustainedUnavailableHeading", "Spell registration unavailable")));
            recovery.Add(NativeTheme.Body(PlayerFeedback(blocker)));
            if (_mechanicsBoundary is not null) recovery.Add(NativeTheme.Body(Format("Sr5SustainedImportedBoundary", "Imported rules need review before this spell can be recorded. Keep the original file. Review the differences below; this does not change the original. Rule details: {0}", _mechanicsBoundary)));
            if (Coordinator.CanReviewLegacyQuality10790(_frame))
            {
                if (_qualityRecovery is { } local)
                {
                    var recoveryReview = local.Quality;
                recovery.Add(SectionHeading(Format("Sr5SustainedRecoveryHeading", "Review {0:N0} rule changes", recoveryReview.Changes.Count)));
                recovery.Add(NativeTheme.Body(Get("Sr5SustainedRecoveryIntro", "Review all supported differences from installed rules together. Approve the installed definitions and generated gear values only if these are the rules you intend to use. This creates one separate local character file; it does not change campaign rules or your original file. Cancel if any change needs a different choice.")));
                foreach (var quality in recoveryReview.Changes)
                {
                    recovery.Add(NativeTheme.FieldLabel(Format("Sr5SustainedRecoveryItem", "{0}: {1} · {2} {3}", quality.Kind, quality.Name, quality.Book, quality.Page)));
                    recovery.Add(NativeTheme.FieldLabel(Get("Sr5SustainedRecoveryBefore", "Before: saved values and effects")));
                    recovery.Add(NativeTheme.Body(quality.SavedEffects));
                    recovery.Add(NativeTheme.FieldLabel(Get("Sr5SustainedRecoveryAfter", "After: selected installed values and effects")));
                    recovery.Add(NativeTheme.Body(quality.CanonicalEffects));
                }
                foreach (var pending in recoveryReview.PendingChoices)
                {
                    recovery.Add(NativeTheme.FieldLabel(Format("Sr5SustainedPendingChoice", "Needs a separate choice review: {0} · {1} {2}", pending.Name, pending.Book, pending.Page)));
                    recovery.Add(NativeTheme.Body(Get("Sr5SustainedPendingHelp", "The selection rules differ. This copy keeps the existing selection and effects; approving here does not resolve that choice.")));
                    recovery.Add(NativeTheme.FieldLabel(Get("Sr5SustainedRetainedEffects", "Retained effects")));
                    recovery.Add(NativeTheme.Body(pending.SavedEffects));
                    recovery.Add(NativeTheme.FieldLabel(Get("Sr5SustainedUnappliedRules", "Installed selection rules — not applied")));
                    recovery.Add(NativeTheme.Body(pending.CanonicalEffects));
                }
                foreach (var drug in recoveryReview.DrugInventory)
                {
                    recovery.Add(NativeTheme.FieldLabel(Format("Sr5SustainedDrugItem", "{0} · {1} {2}", drug.Name, drug.Book, drug.Page)));
                    recovery.Add(NativeTheme.Body(drug.SavedEffects));
                    recovery.Add(NativeTheme.Body(drug.CanonicalEffects));
                }
                if (recoveryReview.DrugInventory.Count > 0 && !local.NoDrugEffectsForPlay)
                    AddButton(Get("Sr5SustainedNoDrugEffects", "For this copy, no drug effects or after-effects apply"), "sustained10797-no-drug-effects", _ =>
                    {
                        local.NoDrugEffectsForPlay = true;
                        return Task.CompletedTask;
                    }, container: recovery);
                if (local.NoDrugEffectsForPlay)
                    recovery.Add(NativeTheme.Body(Get("Sr5SustainedNoDrugEffectsHelp", "Selected: no active, pending, crash or other drug after-effects. This is recorded in the new copy's character notes. No dose is used and quantities stay the same. Keep the original if effects apply or timing is uncertain.")));
                if (recoveryReview.DrugInventory.Count > 0)
                    AddButton(Get("Sr5SustainedKeepDrugOriginal", "Effects apply or timing is uncertain — keep original"), "sustained10797-effects-unresolved", _ =>
                    {
                        _qualityRecovery = null;
                        _message = Get("Sr5SustainedDrugUnresolved", "Drug effects and timing need supported rules and saved state before this play choice is available. No copy was exported; the original is unchanged.");
                        return Task.CompletedTask;
                    }, container: recovery);
                recovery.Add(NativeTheme.Body(Get("Sr5SustainedRecoveryScope", "Only the listed changes apply, including capacity and linked effects where explicitly listed. Item identities, selections, Karma and unrelated data are preserved. Changes are checked again when you confirm. Other rules may still need review after opening the copy.")));
                if (Volatile.Read(ref local.ExportAttempted) == 0
                    && (recoveryReview.DrugInventory.Count == 0 || local.NoDrugEffectsForPlay))
                        AddButton(Get("Sr5SustainedApproveCopy", "Approve listed changes in one new local file"), "sustained10790-export-quality-copy", async token =>
                        {
                            long version = _version;
                            var message = await Coordinator.ExportLegacyQuality10790Async(_frame, local, token,
                                () => version == Volatile.Read(ref _version) && Current());
                            if (!CanDisplayOutcome(version)) return;
                            _message = message;
                        }, primary: true, container: recovery);
                    AddButton(Get("Sr5SustainedKeepRules", "Keep original rules"), "sustained10790-keep-original", token =>
                    {
                        _qualityRecovery = null;
                        return Task.CompletedTask;
                    }, container: recovery);
                }
                else
                    AddButton(Get("Sr5SustainedReviewImported", "Review imported items against installed rules"), "sustained10790-review-quality", async token =>
                    {
                        long version = _version;
                        var qualityRecovery = await Coordinator.ReviewLegacyQuality10790Async(_frame, token);
                        if (!CanDisplay(version)) return;
                        _qualityRecovery = qualityRecovery;
                        if (_qualityRecovery is null)
                            _message = Get("Sr5SustainedRecoveryUnavailable", "No unambiguous local recovery is available. Keep the original source files and resolve the remaining rules with their author.");
                    }, container: recovery);
            }
            AddButton(Get("Sr5SustainedReload", "Reload saved spell state"), "sustained5111-reload", async token =>
            {
                if (!_resolved) _message = null;
                Refresh();
                await ReloadAsync(token);
            }, container: recovery, reloadOnly: true);
            _body.Add(recovery);
            return;
        }
        if (_review is { } review && _frame.Catalog is { } reviewed)
        {
            bool quickening = review.Review.Request.QuickeningKarma > 0;
            _body.Add(SectionHeading(quickening ? Get("Sr5SustainedQuickeningReview", "Review Quickening · spends Karma") : Get("Sr5SustainedSustainingReview", "Review sustained spell · no Karma cost")));
            _body.Add(NativeTheme.Body(quickening
                ? Format("Sr5SustainedQuickeningPreview", "Quicken {0} for {1:N0} Karma. Karma: {2:N0} → {3:N0}. The spell no longer needs sustaining. Ending it does not refund Karma. SR5 p. 326.", review.Review.DisplayName, review.Review.Request.QuickeningKarma, review.Review.KarmaBefore, review.Review.KarmaAfter)
                : Get("Sr5SustainedSustainingPreview", "Preview only: check that this matches a spell you are already sustaining. Recording it costs no Karma. Confirm below to save.")));
            ShowState(Get("Sr5SustainedBefore", "Before saving"), reviewed.Preparation.Objects, review.Review.DicePoolPenaltyBefore);
            if (quickening)
                ShowState(Get("Sr5SustainedAfter", "After saving · preview"), reviewed.Preparation.Objects.Select(o => o.Identity == review.Review.AddedIdentity
                    ? o with { SelfSustained = false, SelfSustainedEditable = false, QuickeningKarma = review.Review.Request.QuickeningKarma } : o).ToArray(),
                    review.Review.DicePoolPenaltyAfter);
            else ShowState(Get("Sr5SustainedAfter", "After saving · preview"), reviewed.Preparation.Objects, review.Review.DicePoolPenaltyAfter,
                Format("Sr5SustainedAddedSpell", "{0} · Force {1:N0} · Net hits {2:N0} · Self-sustained · Entry {3:N0}", review.Review.DisplayName, review.Review.Request.Force, review.Review.Request.NetHits, review.Review.AddedIdentity.Occurrence + 1));
            var actions = new VerticalStackLayout { Spacing = 8 };
            actions.Add(NativeTheme.Body(quickening
                ? Get("Sr5SustainedQuickeningSaveHelp", "Confirm to spend the reviewed Karma and save Quickening. Cancel review to spend nothing and return to editing.")
                : Get("Sr5SustainedSustainingSaveHelp", "Confirm to save this sustained spell. Cancel review to return to editing without saving.")));
            AddButton(quickening ? Get("Sr5SustainedSaveQuickening", "Spend Karma, quicken and save") : Get("Sr5SustainedSaveSustaining", "Confirm sustained spell and save"), "sustained5111-confirm", async token =>
            {
                // Capture the exact original reviewed intent before the first await; remove its UI permit immediately.
                _review = null;
                long version = _version;
                var result = await Coordinator.CommitBeforeRunSustainedSpellAsync(_frame, review, token,
                    () => version == Volatile.Read(ref _version) && Current());
                await ShowResolutionAsync(result, version, token);
            }, primary: true, container: actions);
            AddButton(Get("Sr5SustainedCancelReview", "Cancel review · back to editing"), "sustained5111-cancel-review", _ => { _review = null; return Task.CompletedTask; }, container: actions);
            _body.Add(actions);
            return;
        }
        if (_frame.Catalog is not { } catalog) return;
        ShowState(Get("Sr5SustainedCurrentState", "Saved sustained spells"), catalog.Preparation.Objects, catalog.Preparation.DicePoolPenalty);
        if (catalog.Preparation.CanQuicken)
        {
            var eligible = catalog.Preparation.Objects.Where(o => o.SelfSustained && o.QuickeningKarma == 0
                && o.Force >= 1 && o.Force <= catalog.Preparation.QuickeningMaximumForce && o.NetHits > 0
                && catalog.Preparation.Options.Any(s => s.SpellId == o.Identity.LinkedObjectId)).ToArray();
            _body.Add(SectionHeading(Get("Sr5SustainedQuickeningHeading", "Quicken a saved sustained spell")));
            _body.Add(NativeTheme.Body(Get("Sr5SustainedQuickeningIntro", "Quickening is learned in Career through initiation. Applying it spends Karma separately: invest at least 1 Karma and no more than that spell's Force. The saved Force and net hits stay the same. Review the price before saving. SR5 p. 326.")));
            if (eligible.Length == 0)
                _body.Add(NativeTheme.Body(Get("Sr5SustainedNoQuickeningSpell", "No eligible self-sustained spell is saved. Record a spell you are already sustaining below.")));
            else
            {
                AddNumber(Get("Sr5SustainedQuickeningKarma", "Karma to invest in Quickening"), "quickening11134-karma", _quickeningKarma,
                    value => _quickeningKarma = value, 1, eligible.Max(o => o.Force), _version);
                foreach (var spell in eligible)
                    AddButton(Format("Sr5SustainedReviewQuickeningSpell", "Review Quickening: {0} · Entry {1:N0} · Force {2:N0}", spell.DisplayName, spell.Identity.Occurrence + 1, spell.Force),
                        $"quickening11134-review-{spell.Identity.LinkedObjectId:D}-{spell.Identity.Occurrence}", async token =>
                    {
                        if (!TryNumber(_quickeningKarma, out int karma) || karma < 1 || karma > spell.Force)
                        { _message = Format("Sr5SustainedKarmaRange", "Enter a whole number from 1 to {0:N0} Karma for this spell.", spell.Force); return; }
                        long version = _version;
                        var request = new CharacterSustainedSpellPreparationRequest(spell.Identity.LinkedObjectId, spell.Force, spell.NetHits)
                        {
                            QuickeningKarma = karma, ExistingOccurrence = spell.Identity.Occurrence,
                            QuickeningExpenseDateLocal = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)
                        };
                        var command = await Coordinator.ReviewBeforeRunSustainedSpellAsync(_frame, request, token);
                        if (!CanDisplay(version)) return;
                        _review = command;
                        _message = command is null ? Get("Sr5SustainedQuickeningRefused", "This Quickening purchase could not be approved. Check the Karma amount, reload the saved runner and review again.") : null;
                    });
            }
        }
        var options = catalog.Preparation.Options.Select(o => new Option(o)).ToArray();
        if (options.Length == 0)
        {
            _body.Add(NativeTheme.Body(Get("Sr5SustainedNoLearnedSpell", "No supported learned sustained spell is available for this runner. You cannot record one here.")));
            return;
        }
        int index = Array.FindIndex(options, o => o.Spell.SpellId == _selectedSpell);
        var selection = new VerticalStackLayout { Spacing = 8 };
        selection.Add(SectionHeading(Get("Sr5SustainedEditHeading", "Edit sustained spell details · not saved yet")));
        selection.Add(NativeTheme.FieldLabel(Get("Sr5SustainedLearnedSpell", "Learned sustained spell")));
        var picker = new Picker { Title = Get("Sr5SustainedLearnedSpell", "Learned sustained spell"), ItemsSource = options,
            ItemDisplayBinding = new Binding(nameof(Option.Label)), SelectedIndex = index,
            AutomationId = "sustained5111-spell",
            FontSize = 16, FontAutoScalingEnabled = true, MinimumHeightRequest = 52 };
        picker.SetAppThemeColor(Picker.BackgroundColorProperty, NativeTheme.Surface, NativeTheme.DarkSurface);
        picker.SetAppThemeColor(Picker.TextColorProperty, NativeTheme.Text, NativeTheme.DarkText);
        picker.SetAppThemeColor(Picker.TitleColorProperty, NativeTheme.Muted, NativeTheme.DarkMuted);
        SemanticProperties.SetDescription(picker, Get("Sr5SustainedLearnedSpell", "Learned sustained spell"));
        SemanticProperties.SetHint(picker, Get("Sr5SustainedSpellHint", "Choose a learned spell you are already sustaining. Selecting it does not cast or save it."));
        long controlVersion = _version;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_working || !CanDisplay(controlVersion) || picker.SelectedIndex < 0 || picker.SelectedIndex >= options.Length) return;
            _selectedSpell = options[picker.SelectedIndex].Spell.SpellId;
            _review = null;
        };
        selection.Add(picker);
        _body.Add(selection);
        AddNumber(Get("Sr5SustainedForce", "Force"), "sustained5111-force", _force, value => _force = value,
            CharacterSustainedObjectRules.MinimumForce, CharacterSustainedObjectRules.MaximumForce, controlVersion);
        AddNumber(Get("Sr5SustainedNetHits", "Net hits"), "sustained5111-net-hits", _netHits, value => _netHits = value,
            CharacterSustainedObjectRules.MinimumNetHits, CharacterSustainedObjectRules.MaximumNetHits, controlVersion);
        AddButton(Get("Sr5SustainedReview", "Review sustained spell · no save yet"), "sustained5111-preview", async token =>
        {
            if (_selectedSpell is not { } spell || !TryNumber(_force, out int force) || !TryNumber(_netHits, out int hits))
            { _message = Get("Sr5SustainedInputRequired", "Choose a learned spell and enter whole numbers for Force and net hits within the shown ranges."); return; }
            var request = new CharacterSustainedSpellPreparationRequest(spell, force, hits);
            long version = _version;
            var command = await Coordinator.ReviewBeforeRunSustainedSpellAsync(_frame, request, token);
            if (!CanDisplay(version)) return;
            _review = command;
            _message = command is null ? Get("Sr5SustainedPreviewRefused", "This spell could not be reviewed. Check the recorded values, reload the saved runner and try reviewing again.") : null;
        });
    }

    // Display-only translation: retain unknown rule details and never derive an action from copy.
    private static string PlayerFeedback(string message)
        => message switch
        {
            DetailsUnavailable => Get("Sr5SustainedReadFailed", "Saved spell details could not be loaded. Reopen or reload before reviewing or saving."),
            "Core cannot load sustained spell registration for this saved runner." => Get("Sr5SustainedLoadUnavailable", "This runner's saved spells could not be loaded. Reload before reviewing or saving."),
            "The runner changed. Reopen and review before confirming." => Get("Sr5SustainedRunnerChanged", "The runner changed. Reopen this page and review before confirming."),
            "The saved runner or rules changed. Reopen and prepare a fresh preview." => Get("Sr5SustainedRulesChanged", "The saved runner or rules changed. Reopen this page and review again before saving."),
            "Registration custody could not be retained. Reopen and check the original result." => Get("Sr5SustainedCustodyFailed", "The save could not be safely tracked. Reopen and check the original result before trying again."),
            "The original registration is retained. Reopen the original runner and check its result." or "The original registration is retained. Check its result for the original runner." or "The original registration is retained. Reopen it and check the result." or "Open the original runner and account to cancel this registration." or "Open the original saved runner and account to check the registration." or "The active view changed. Reopen the original runner to check its result." or "Open the original runner and account to check the previous registration." => Get("Sr5SustainedOriginalRetained", "The original action is still pending. Open the original runner and account and check its result; do not repeat it."),
            "The original outcome is unavailable. Keep the retained operation and check again." or "The original registration is unresolved. Check again; do not submit it again." => Get("Sr5SustainedOutcomeUnknown", "The original result is not available yet. Keep the pending action and check again; do not repeat it."),
            "Original registration cancelled: Core confirms it was not applied. You can leave or prepare another registration." => Get("Sr5SustainedOriginalCancelled", "The original action was cancelled and was not applied. You can leave or review another spell."),
            "Registration saved. Reopen the original runner to refresh; do not reapply." or "Registration saved. Reopen the original runner to refresh its saved revision." or "Registration saved. Reopen the original runner to refresh." => Get("Sr5SustainedSavedReopen", "Saved. Reopen the original runner to see the saved result; do not apply it again."),
            "Sustained spell registration saved and reloaded from Core." or "Sustained spell registration saved." => Get("Sr5SustainedSaved", "Spell saved."),
            "The sustained spell journal is unreadable. Preserve it for recovery." => Get("Sr5SustainedJournalUnreadable", "The record of pending spell actions cannot be read. Keep the saved files for recovery; do not start another save."),
            "Another Career operation retains mutation custody." => Get("Sr5SustainedOtherOperation", "Another Career action is still pending. Resolve its original result before saving this spell."),
            "The original registration journal changed." or "Registration custody changed; preserve the original operation." => Get("Sr5SustainedJournalChanged", "The pending action record changed. Reopen the original runner and check its result before continuing."),
            "Resolve the earlier registration before starting another operation." or "Restore the original registration custody; lookup only." or "This retained operation permits lookup only." => Get("Sr5SustainedResolveEarlier", "Check the earlier spell action and resolve its result before starting another."),
            "Registration journal capacity is full. No operation was dispatched." => Get("Sr5SustainedJournalFull", "The pending-action record is full. This action was not sent. Resolve earlier actions before trying again."),
            "Original registration custody may have been written. Reopen and check; do not resubmit." => Get("Sr5SustainedMayBeWritten", "The original action may already be recorded. Reopen and check its result; do not submit it again."),
            "Core has no terminal receipt for the original registration. Check again or explicitly cancel this original; checking never resubmits it." => Get("Sr5SustainedNoReceipt", "The original action has no final result yet. Check again or explicitly abandon that original action. Checking never repeats it."),
            "Review an eligible sustained spell before confirming." => Get("Sr5SustainedInputRequired", "Choose a learned spell and enter whole numbers for Force and net hits within the shown ranges."),
            _ => Format("Sr5SustainedFeedbackFallback", "Result details: {0}\nIf a save result is unclear, reload and check the original action before trying again. Keep the original file when reviewing imported rules.", message)
        };

    private static bool TryNumber(string value, out int number)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    private void AddNumber(string label, string id, string value, Action<string> set, int minimum, int maximum, long version)
    {
        var field = new VerticalStackLayout { Spacing = 4 };
        field.Add(NativeTheme.FieldLabel(label));
        field.Add(NativeTheme.Body(Format("Sr5SustainedRange", "Allowed range: {0:N0}–{1:N0}", minimum, maximum)));
        var entry = NativeTheme.TextField(id, value);
        entry.Keyboard = Keyboard.Numeric;
        entry.Placeholder = Format("Sr5SustainedRange", "Allowed range: {0:N0}–{1:N0}", minimum, maximum);
        entry.ClearButtonVisibility = ClearButtonVisibility.Never;
        entry.FontAutoScalingEnabled = true;
        SemanticProperties.SetDescription(entry, label);
        SemanticProperties.SetHint(entry, Format("Sr5SustainedNumberHint", "{0}. Enter a whole number from {1:N0} to {2:N0}.", label, minimum, maximum));
        entry.TextChanged += (_, args) => { if (!_working && CanDisplay(version)) { set(args.NewTextValue ?? ""); _review = null; } };
        field.Add(entry);
        _body.Add(field);
    }
    private void ShowState(string heading, IReadOnlyList<CharacterSustainedObjectState> objects, int penalty, string? added = null)
    {
        var state = new VerticalStackLayout { Spacing = 8 };
        state.Add(SectionHeading(heading));
        state.Add(NativeTheme.Body(Format("Sr5SustainedPenalty", "Sustaining dice pool modifier: {0:N0}", penalty)));
        if (objects.Count == 0 && added is null) state.Add(NativeTheme.Body(Get("Sr5SustainedEmptyState", "No sustained objects are saved.")));
        foreach (var row in objects)
        {
            if (row.QuickeningKarma > 0)
                state.Add(NativeTheme.FieldLabel(Format("Sr5SustainedQuickenedState", "Quickened · {0:N0} Karma invested · SR5 p. 326", row.QuickeningKarma)));
            var detail = NativeTheme.Body(Format("Sr5SustainedState", "{0} \u00b7 Entry {1:N0}\nForce {2:N0} \u00b7 Net hits {3:N0} \u00b7 Self-sustained: {4}",
                row.DisplayName, row.Identity.Occurrence + 1, row.Force, row.NetHits,
                row.SelfSustained ? Get("Sr5SustainedYes", "Yes") : Get("Sr5SustainedNo", "No")));
            detail.LineBreakMode = LineBreakMode.CharacterWrap;
            state.Add(detail);
        }
        if (added is not null)
        {
            var registration = NativeTheme.Body(Get("Sr5SustainedAddPrefix", "Add: ") + added);
            registration.LineBreakMode = LineBreakMode.CharacterWrap;
            state.Add(registration);
        }
        _body.Add(NativeTheme.Card(state));
    }
    private static Label SectionHeading(string text)
    {
        var heading = NativeTheme.Title(text, 20);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        return heading;
    }
    private async Task ShowResolutionAsync(Sr5BeforeRunSustainedSpellResolution result, long version, CancellationToken token)
    {
        if (!CanDisplayOutcome(version)) return;
        _message = PlayerFeedback(result.Message);
        _resolved = result.Resolved;
        if (_resolved)
        {
            // A terminal receipt settles the command, even when the subsequent catalog read fails.
            // Retire the old controls and rebind only to this activation's saved selection.
            if (Coordinator.CaptureBeforeRunEntry() is { } entry && entry.Owner == _frame.Owner
                && entry.Runner.SameSelection(_frame.Selection))
                _frame = new(entry.Owner, entry.Runner);
            else
                _frame = _frame with { Retained = null };
            FailRead();
            Refresh();
        }
        await ReloadAsync(token);
    }

    private async Task ReloadAsync(CancellationToken token)
    {
        long version = _version;
        var original = _frame;
        if (!Current() || !Coordinator.IsBeforeRunSustainedSpellCurrent(original, false)
            || Coordinator.CaptureBeforeRunEntry() is not { } entry || entry.Owner != original.Owner
            || !entry.Runner.SameSelection(original.Selection)) return;
        var next = await Coordinator.PrepareBeforeRunSustainedSpellsAsync(entry, token);
        string? boundary = next.Blocker is null ? null : await Coordinator.DescribeLegacyImportBoundary10791Async(next, token);
        token.ThrowIfCancellationRequested();
        if (version != _version || !Current() || next.Owner != original.Owner
            || !next.Selection.SameSelection(original.Selection) || !Coordinator.IsBeforeRunSustainedSpellCurrent(next)) return;
        _frame = next;
        _mechanicsBoundary = boundary;
        _review = null;
        _qualityRecovery = null;
    }
    private void FailRead()
    {
        _review = null;
        _qualityRecovery = null;
        _mechanicsBoundary = null;
        _frame = _frame with { Catalog = null, Blocker = DetailsUnavailable };
    }
    private void AddButton(string title, string id, Func<CancellationToken, Task> action,
        bool primary = false, VerticalStackLayout? container = null, bool reloadOnly = false)
    {
        var button = primary ? NativeTheme.PrimaryButton(title) : NativeTheme.SecondaryButton(title);
        button.AutomationId = id;
        SemanticProperties.SetDescription(button, title);
        long version = _version;
        button.Clicked += async (_, _) =>
        {
            if (_working || !CanDisplay(version)) return;
            if (_resolved && !reloadOnly)
            {
                _resolved = false;
                _message = null;
            }
            _working = true;
            using var work = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
            _workLifetime = work;
            Refresh();
            // Core may still be finishing a synchronous read or an already retained
            // confirmation. Stop this page's wait promptly; version/owner guards and
            // the durable original-operation journal continue to fence late results.
            try { await action(work.Token).WaitAsync(work.Token); }
            catch (OperationCanceledException)
            {
                if (CanDisplayOutcome(version))
                {
                    _review = null;
                    if (!_resolved) _message = Get("Sr5SustainedWaitCancelled", "Waiting cancelled. Check any retained original action before starting another.");
                    // Do not immediately queue another Core read behind cancelled
                    // work. Reload explicitly inspects retained custody before it
                    // can expose another preview, including after a late commit.
                    FailRead();
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (CanDisplayOutcome(version))
                {
                    if (!_resolved) _message = Get("Sr5SustainedActionFailed", "The spell could not be reviewed, saved or checked. Reload and check any original action before reviewing again.");
                    // An explicit reload gets its own cancellable wait and checks the journal first.
                    FailRead();
                }
            }
            finally
            {
                if (ReferenceEquals(_workLifetime, work)) _workLifetime = null;
                if (version == _version)
                {
                    _working = false;
                    Interlocked.Increment(ref _version);
                    if (Current()) Refresh();
                }
            }
        };
        (container ?? _body).Add(button);
    }
}
