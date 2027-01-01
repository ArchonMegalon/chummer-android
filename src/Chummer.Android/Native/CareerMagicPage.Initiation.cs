using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerMagicPage
{
    private void RenderInitiation(CareerMagicScreen screen, Func<bool> selectionCurrent)
    {
        _body.Add(NativeTheme.Title(S(FamilyText("Initiation", "Submersion")), 20));
        if (_initiation is not { } quote)
        {
            if (_retryInitiationQuote)
            {
                // Retry a read on this screen only. A changed cost needs fresh agreement.
                var selection = _initiationSelection with { AcceptObligations = false };
                AddButton("Retry", "career-magic-retry-quote", () => RequoteAsync(screen, selection), selectionCurrent);
                AddBack();
                return;
            }
            _body.Add(NativeTheme.Body(S(FamilyText("Initiation is unavailable for this runner and the current sources.",
                "Submersion is unavailable for this runner and the current sources."))));
            AddReload(); return;
        }
        InitiationQuote(quote);
        bool resonance = quote.Family == CharacterCareerInitiationFamily.Resonance;
        bool gradeOnly = resonance && quote.Selection.Mode == CharacterCareerInitiationMode.GradeOnly;
        if (resonance) RenderSubmersionSelection(screen, quote, selectionCurrent);
        else if (quote.Arts is { Count: > 0 }) RenderArtSelection(screen, quote, selectionCurrent);
        var benefits = quote.Benefits.Where(x => resonance
            ? x.Kind == CharacterCareerInitiationBenefitKind.Echo : x.Blockers.Count == 0).ToArray();
        if (resonance) benefits = benefits.OrderBy(x => x.Blockers.Count > 0).ToArray();
        bool echoContextAvailable = !resonance || quote.Selection.Mode != CharacterCareerInitiationMode.DeferredBenefit
            || quote.SubmersionGrades is { Count: > 0 };
        bool offerBenefit = !gradeOnly && echoContextAvailable && benefits.Length > 0;
        if (offerBenefit)
        {
            var picker = new Picker { Title = S(resonance ? "Choose an Echo" : "Choose an initiation benefit"),
                AutomationId = "career-magic-benefit", MinimumHeightRequest = 48 };
            SemanticProperties.SetDescription(picker, picker.Title);
            foreach (var benefit in benefits)
                picker.Items.Add(resonance ? EchoLabel(benefit) + (benefit.Blockers.Count > 0 ? S(" · Unavailable here") : "")
                    : benefit.Kind == CharacterCareerInitiationBenefitKind.PowerPoint
                    ? F("{0} · {1} PP", BenefitLabel(benefit), benefit.PowerPoints) : BenefitLabel(benefit));
            picker.SelectedIndex = Array.FindIndex(benefits, x => x.SourceId == quote.Selection.BenefitSourceId);
            picker.SelectedIndexChanged += async (_, _) =>
            {
                if (_busy || !selectionCurrent() || picker.SelectedIndex < 0 || picker.SelectedIndex >= benefits.Length) return;
                await RequoteAsync(screen, _initiationSelection with { BenefitSourceId = benefits[picker.SelectedIndex].SourceId, AcceptObligations = false });
            };
            _body.Add(picker);
        }
        else if (!gradeOnly && echoContextAvailable)
            _body.Add(NativeTheme.Body(S(FamilyText("No initiation benefits are available with the current sources.",
                "No Echo choices are available with the current sources."))));
        if (resonance && offerBenefit)
        {
            if (quote.Selection.Mode == CharacterCareerInitiationMode.GradeAndBenefit)
                _body.Add(NativeTheme.Body(S("Review the next Submersion grade and one supported ordinary Echo together.")));
            _body.Add(NativeTheme.Body(S("Some Echo choices, prerequisites or effects are not supported here yet."), NativeTheme.Muted));
        }
        foreach (var adjustment in quote.Adjustments.Where(_ => !resonance
            || quote.Selection.Mode != CharacterCareerInitiationMode.DeferredBenefit))
        {
            string label = AdjustmentLabel(adjustment, resonance);
            // A fresh Core quote can retain a checked choice after eligibility
            // changes. Let the runner clear it; Core still owns admission.
            bool canClear = adjustment.Selected;
            var check = new CheckBox { IsChecked = adjustment.Selected, IsEnabled = adjustment.Blockers.Count == 0 || canClear,
                AutomationId = "career-magic-adjustment-" + adjustment.Id, MinimumHeightRequest = 48, MinimumWidthRequest = 48 };
            string description = resonance ? F("{0}: {1:P} discount", S(label), adjustment.Discount)
                : F("{0}: {1:P0} discount · {2} ¥", S(label), adjustment.Discount, adjustment.Nuyen);
            SemanticProperties.SetDescription(check, description);
            AddCheckRow(check, description);
            if (adjustment.Blockers.Count > 0)
            {
                if (resonance) ResonanceBlockers(adjustment.Blockers);
                else _body.Add(NativeTheme.Body(S("This adjustment is not admitted by the current profile and obligations."), NativeTheme.Muted));
            }
            else if (!string.IsNullOrWhiteSpace(adjustment.Obligation)) _body.Add(NativeTheme.Body(adjustment.Obligation));
            check.CheckedChanged += async (_, args) =>
            {
                if (_busy || !selectionCurrent()) return;
                if (adjustment.Blockers.Count > 0 && !(canClear && !args.Value))
                {
                    // A queued change can arrive after this choice becomes unavailable.
                    if (check.IsChecked != adjustment.Selected) check.IsChecked = adjustment.Selected;
                    return;
                }
                var selected = adjustment.Id switch
                {
                    "group" => _initiationSelection with { Group = args.Value, AcceptObligations = false },
                    "ordeal" => _initiationSelection with { Ordeal = args.Value, AcceptObligations = false },
                    "schooling" => _initiationSelection with { Schooling = args.Value, AcceptObligations = false },
                    _ => null
                };
                if (selected is not null) await RequoteAsync(screen, selected);
            };
        }
        foreach (var obligation in quote.Obligations) _body.Add(NativeTheme.Body(obligation));
        if (quote.Obligations.Count > 0)
        {
            var accept = new CheckBox { IsChecked = quote.Selection.AcceptObligations,
                AutomationId = "career-magic-obligations", MinimumHeightRequest = 48, MinimumWidthRequest = 48 };
            string acceptance = S(resonance ? "I accept the listed obligations."
                : "I accept these obligations. This does not mark training as completed.");
            SemanticProperties.SetDescription(accept, acceptance);
            AddCheckRow(accept, acceptance);
            accept.CheckedChanged += async (_, args) =>
            {
                if (_busy || !selectionCurrent()) return;
                await RequoteAsync(screen, _initiationSelection with { AcceptObligations = args.Value });
            };
        }
        if (offerBenefit && quote.Selection.BenefitSourceId == Guid.Empty)
            _body.Add(NativeTheme.Body(S(resonance ? "Choose an Echo explicitly before reviewing Submersion."
                : "Choose a benefit explicitly before reviewing initiation.")));
        if (resonance) ResonanceBlockers(quote.Blockers.Concat(benefits
            .Where(x => x.SourceId == quote.Selection.BenefitSourceId).SelectMany(x => x.Blockers))
            .Concat(quote.SubmersionGrades?.Where(x => x.GradeId == quote.Selection.TargetGradeId)
                .SelectMany(x => x.Blockers) ?? []).Where(blocker => blocker switch
                {
                    // The empty-state explanation replaces prompts for choices that cannot be made.
                    "submersion_target_grade_required" => echoContextAvailable,
                    "initiation_benefit_required" or "initiation_benefit_choice_required" => gradeOnly || offerBenefit,
                    _ => true
                }).Distinct().ToArray());
        else if (quote.Selection.BenefitSourceId != Guid.Empty && !quote.CanApply)
            _body.Add(NativeTheme.Body(BlockerText(quote.Blockers), NativeTheme.Danger));
        bool supported = gradeOnly || echoContextAvailable && benefits.Any(x => x.SourceId == quote.Selection.BenefitSourceId && x.Blockers.Count == 0);
        if (quote.CanApply && supported)
            AddButton(resonance ? "Review Submersion" : "Review initiation", "career-magic-review-initiation", () => ActAsync(async (current, token) =>
            {
                if (!selectionCurrent()) return;
                var review = await Coordinator.ReviewCareerInitiationAsync(screen, quote, current, token);
                if (!current()) return;
                _review = review;
                if (review is null) _message = S("This choice changed. Reload and review the current cost.");
            }, read: true), selectionCurrent);
        AddBack();

        void AddBack() => AddButton(FamilyText("Back to Magic", "Back to Resonance"), "career-magic-back", () =>
        {
            _initiationOpen = false;
            _retryInitiationQuote = false;
            _initiation = null;
            _initiationSelection = new(Guid.Empty);
            _message = null;
            Refresh();
            return Task.CompletedTask;
        }, selectionCurrent);
    }

    private void RenderArtSelection(CareerMagicScreen screen, CharacterCareerInitiationQuote quote, Func<bool> selectionCurrent)
    {
        var arts = quote.Arts!.ToArray();
        var picker = new Picker { Title = S("Choose an Art for initiation"), AutomationId = "career-magic-art", MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(picker, picker.Title);
        picker.Items.Add(S("No new Art · use existing prerequisites"));
        foreach (var art in arts)
            picker.Items.Add(F("{0} · {1}, page {2}", art.Name, art.Book, art.Page)
                + S(art.Blockers.Count > 0 ? " · Unavailable with current sources"
                    : art.ExistingInstanceXml is null ? " · New Art" : " · Already learned"));
        picker.SelectedIndex = quote.Selection.ArtSourceId is null ? 0
            : Array.FindIndex(arts, x => x.SourceId == quote.Selection.ArtSourceId) + 1;
        picker.SelectedIndexChanged += async (_, _) =>
        {
            if (_busy || !selectionCurrent() || picker.SelectedIndex < 0 || picker.SelectedIndex > arts.Length) return;
            await RequoteAsync(screen, quote.Selection with { ArtSourceId = picker.SelectedIndex == 0 ? null : arts[picker.SelectedIndex - 1].SourceId,
                BenefitSourceId = Guid.Empty, AcceptObligations = false });
        };
        _body.Add(picker);
        if (arts.SingleOrDefault(x => x.SourceId == quote.Selection.ArtSourceId) is { } selected && selected.Blockers.Count > 0)
            _body.Add(NativeTheme.Body(selected.Blockers.Contains("initiation_art_source_disabled")
                ? F("The selected Art requires {0} in the character's enabled sources.", selected.Book)
                : S("This Art's source rules are not supported here."), NativeTheme.Danger));
        _body.Add(NativeTheme.Body(S("Choose an Art, then an eligible technique. A new Art is included in this initiation; there is no separate Art charge.")));
    }

    private void RenderSubmersionSelection(CareerMagicScreen screen, CharacterCareerInitiationQuote quote, Func<bool> selectionCurrent)
    {
        CharacterCareerInitiationMode[] modes = [CharacterCareerInitiationMode.GradeAndBenefit,
            CharacterCareerInitiationMode.GradeOnly, CharacterCareerInitiationMode.DeferredBenefit];
        var mode = new Picker { Title = S("Choose a Submersion action"), AutomationId = "career-submersion-mode", MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(mode, mode.Title);
        foreach (var value in modes) mode.Items.Add(S(SubmersionModeLabel(value)));
        mode.SelectedIndex = Array.IndexOf(modes, quote.Selection.Mode);
        mode.SelectedIndexChanged += async (_, _) =>
        {
            if (_busy || !selectionCurrent() || mode.SelectedIndex < 0 || mode.SelectedIndex >= modes.Length) return;
            // A changed action starts with no Echo or saved-grade target. Core supplies the new catalog and blockers.
            await RequoteAsync(screen, new CharacterCareerInitiationSelection(Guid.Empty) { Mode = modes[mode.SelectedIndex] });
        };
        _body.Add(mode);
        if (quote.Selection.Mode != CharacterCareerInitiationMode.DeferredBenefit) return;
        if (quote.SubmersionGrades is not { } savedGrades)
        {
            _body.Add(NativeTheme.Body(S("Saved Submersion grades could not be verified."), NativeTheme.Danger));
            return;
        }
        var grades = savedGrades.ToArray();
        if (grades.Length == 0)
        {
            _body.Add(NativeTheme.Body(S("No saved Submersion grades are available.")));
            return;
        }
        var target = new Picker { Title = S("Choose a saved Submersion grade"), AutomationId = "career-submersion-grade", MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(target, target.Title);
        foreach (var grade in grades)
            target.Items.Add(F("Grade {0}", grade.Grade) + (grade.Blockers.Count > 0 ? S(" · Unavailable here") : ""));
        target.SelectedIndex = Array.FindIndex(grades, x => x.GradeId == quote.Selection.TargetGradeId);
        target.SelectedIndexChanged += async (_, _) =>
        {
            if (_busy || !selectionCurrent() || target.SelectedIndex < 0 || target.SelectedIndex >= grades.Length) return;
            // Capture the actual GUID from this issued quote, never a grade number or an index in a later list.
            await RequoteAsync(screen, quote.Selection with { TargetGradeId = grades[target.SelectedIndex].GradeId,
                BenefitSourceId = Guid.Empty, AcceptObligations = false });
        };
        _body.Add(target);
        if (quote.Selection.TargetGradeId is null)
            _body.Add(NativeTheme.Body(S("Choose a saved grade explicitly before reviewing its first Echo.")));
    }

    private static string SubmersionModeLabel(CharacterCareerInitiationMode mode) => mode switch
    {
        CharacterCareerInitiationMode.GradeOnly => "New grade without an Echo",
        CharacterCareerInitiationMode.DeferredBenefit => "First Echo for a saved grade",
        _ => "New grade and Echo"
    };

    private static string AdjustmentLabel(CharacterCareerInitiationAdjustment adjustment, bool resonance = false) => adjustment.Id switch
    { "group" => resonance ? "Network" : "Group", "ordeal" => resonance ? "Submersion task" : "Ordeal",
        "schooling" => "Schooling", _ => "Unavailable adjustment" };

    private static string BenefitLabel(CharacterCareerInitiationBenefit benefit) => benefit.Kind == CharacterCareerInitiationBenefitKind.PowerPoint
        ? S("Power points") : benefit.Kind == CharacterCareerInitiationBenefitKind.Echo ? benefit.DisplayName ?? benefit.Name
        : MagicCatalogStrings.OptionName("metamagic", benefit.SourceId.ToString("D"), benefit.Name);

    private static string EchoLabel(CharacterCareerInitiationBenefit benefit)
        => F("{0} · {1}, page {2}", BenefitLabel(benefit), benefit.Book, benefit.Page);

    private void AddCheckRow(CheckBox check, string text)
    {
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 8 };
        row.Add(check, 0, 0);
        row.Add(NativeTheme.Body(text), 1, 0);
        _body.Add(row);
    }

    private Task RequoteAsync(CareerMagicScreen screen, CharacterCareerInitiationSelection selection) => ActAsync(async (current, token) =>
    {
        // Cancellation or a failed read must not restore a quote for the previous action/grade/Echo.
        _review = null; _initiation = null; _initiationSelection = selection;
        _retryInitiationQuote = true;
        var quote = await Coordinator.QuoteCareerInitiationAsync(screen, selection, current, token);
        token.ThrowIfCancellationRequested();
        if (!current()) return;
        // A completed refusal (including a changed binding) requires a full reload.
        _retryInitiationQuote = false;
        _initiation = quote;
        if (quote is null) _message = S("This choice changed. Reload and review the current cost.");
    }, read: true);

    private void ReviewedInitiation(CharacterCareerInitiationQuote quote, bool includeOwnedEffects = true)
    {
        InitiationQuote(quote, includeOwnedEffects);
        if (quote.Family != CharacterCareerInitiationFamily.Resonance)
            foreach (var adjustment in quote.Adjustments.Where(x => x.Selected))
                _body.Add(NativeTheme.Body(F("{0}: {1:P0} discount · {2} ¥", S(AdjustmentLabel(adjustment)), adjustment.Discount, adjustment.Nuyen)));
        foreach (var obligation in quote.Obligations) _body.Add(NativeTheme.Body(obligation));
    }

    private void InitiationQuote(CharacterCareerInitiationQuote quote, bool includeOwnedEffects = true)
    {
        if (quote.Arts?.SingleOrDefault(x => x.SourceId == quote.Selection.ArtSourceId) is { } art)
            _body.Add(NativeTheme.Body(art.ExistingInstanceXml is null
                ? F("Learn Art: {0} · {1}, page {2}. Included in initiation.", art.Name, art.Book, art.Page)
                : F("Use learned Art: {0}. No duplicate Art or separate charge.", art.Name)));
        bool resonance = quote.Family == CharacterCareerInitiationFamily.Resonance;
        bool deferred = resonance && quote.Selection.Mode == CharacterCareerInitiationMode.DeferredBenefit;
        if (resonance) _body.Add(NativeTheme.Body(S(SubmersionModeLabel(quote.Selection.Mode))));
        _body.Add(NativeTheme.Body(deferred ? F("Submersion grade stays {0}.", quote.CurrentGrade)
            : F(resonance ? "Submersion grade {0} → {1}" : "Initiation grade {0} → {1}", quote.CurrentGrade, quote.NextGrade)));
        if (deferred && quote.SubmersionGrades?.SingleOrDefault(x => x.GradeId == quote.Selection.TargetGradeId) is { } target)
            _body.Add(NativeTheme.Body(F("First Echo for saved grade {0}. No new grade or expense is added.", target.Grade)));
        if (resonance && quote.Selection.Mode == CharacterCareerInitiationMode.GradeOnly)
            _body.Add(NativeTheme.Body(S("Add a Submersion grade without an Echo. Choose its first Echo later.")));
        if (resonance && !deferred)
            foreach (var adjustment in quote.Adjustments.Where(x => x.Selected))
                _body.Add(NativeTheme.Body(F("{0}: {1:P} discount", S(AdjustmentLabel(adjustment, true)), adjustment.Discount)));
        _body.Add(NativeTheme.Body(F("Spend {0} Karma · Karma {1} → {2}", quote.KarmaCost, quote.KarmaBefore, quote.KarmaBefore - quote.KarmaCost)));
        if (quote.NuyenCost != 0) _body.Add(NativeTheme.Body(F("Spend {0} ¥ · funds {1} → {2}", quote.NuyenCost, quote.NuyenBefore, quote.NuyenBefore - quote.NuyenCost)));
        if (resonance)
            _body.Add(NativeTheme.Body(quote.EffectiveResonance is { } resonanceCap
                ? F("Effective Resonance: {0}. Submersion grade cap: {0}. Resonance stays unchanged.", resonanceCap)
                : S("Effective Resonance and the Submersion grade cap cannot be verified.")));
        else
        {
            _body.Add(NativeTheme.Body(F("Magic stays {0}. Grade, Magic and PP are separate.", quote.EffectiveMagic)));
            if (quote.EffectiveAdeptMagic is { } adeptMagic) _body.Add(NativeTheme.Body(F("Adept Magic stays {0}.", adeptMagic)));
        }
        var benefit = quote.Benefits.SingleOrDefault(x => x.SourceId == quote.Selection.BenefitSourceId);
        if (benefit is not null)
        {
            _body.Add(NativeTheme.Body(F(resonance ? "Echo: {0}" : "Benefit: {0}", BenefitLabel(benefit))));
            if (resonance) _body.Add(NativeTheme.Body(F("Source: {0}, page {1}", benefit.Book, benefit.Page)));
            if (resonance && benefit.LivingPersonaFirewallBonus > 0 && benefit.Blockers.Count == 0)
                _body.Add(NativeTheme.Body(quote.LivingPersonaFirewallBefore is { } firewall
                    ? F("Living persona Firewall: {0} → {1}. Permanent Echo bonus; Resonance stays unchanged.",
                        firewall, firewall + benefit.LivingPersonaFirewallBonus)
                    : F("Living persona Firewall: +{0} permanent Echo bonus. Resonance stays unchanged.",
                        benefit.LivingPersonaFirewallBonus)));
            if (resonance && benefit.MatrixInitiativeDiceBonus > 0 && benefit.Blockers.Count == 0)
                _body.Add(NativeTheme.Body(F("Matrix initiative: +{0} die in supported VR modes, up to the selected profile's cap. Physical and AR initiative stay unchanged.",
                    benefit.MatrixInitiativeDiceBonus)));
            if (benefit.Kind == CharacterCareerInitiationBenefitKind.PowerPoint)
                _body.Add(NativeTheme.Body(F("Add {0} PP. Paid power levels stay unchanged.", benefit.PowerPoints)));
        }
        if (includeOwnedEffects) RecompiledMetamagics(quote);
    }

    private void ResonanceBlockers(IReadOnlyList<string> blockers)
    {
        foreach (string message in blockers.Select(ResonanceBlockerText).Distinct())
            _body.Add(NativeTheme.Body(S(message), NativeTheme.Danger));
    }

    private static string ResonanceBlockerText(string blocker) => blocker switch
    {
        "submersion_mode_unsupported" => "This Submersion action is not supported.",
        "submersion_target_grade_unexpected" => "This action cannot target an existing grade. Choose the action again.",
        "submersion_target_grade_required" => "Choose a saved grade explicitly before reviewing its first Echo.",
        "submersion_target_grade_unavailable" => "The selected saved grade is unavailable. Reload the current grades.",
        "submersion_grade_only_benefit_unexpected" => "A grade-only action cannot include an Echo. Choose the action again.",
        "submersion_grade_occupied_extra_echo_unsupported" => "This grade already has a benefit. Adding an extra Echo is not supported here.",
        "submersion_receipt_history_inconsistent" => "The saved Submersion history does not match its receipts. This action is unavailable.",
        "submersion_grade_snapshot_too_large" => "This saved grade cannot be supported here because its snapshot is too large.",
        "submersion_resonance_cap" => "The next Submersion grade exceeds effective Resonance.",
        "submersion_echo_source_disabled" or "submersion_echo_hidden" => "This Echo is unavailable with the selected sources.",
        "submersion_echo_limit_reached" => "This runner has reached the source limit for this Echo.",
        "submersion_echo_limit_expression_unsupported" or "submersion_echo_source_shape_unsupported"
            or "submersion_echo_effects_or_choices_unsupported" => "This Echo's choices, prerequisites, limits or effects are not supported here yet.",
        "submersion_network_membership_required" => "Network discount requires saved network membership.",
        "submersion_schooling_disabled" => "Schooling discount is disabled by the selected profile.",
        "submersion_discount_requires_new_grade" => "Discounts apply when buying a new grade. This saved grade is already paid.",
        "submersion_group_rate_invalid" or "submersion_ordeal_rate_invalid" or "submersion_schooling_rate_invalid"
            or "submersion_discount_total_invalid" => "The selected profile's discount rates cannot be combined for this purchase.",
        "submersion_ignore_rules_unsupported" => "Submersion with Ignore Rules enabled is not supported here.",
        "initiation_disabled" or "initiation_profile_disabled" => "Submersion is disabled for this runner or saved profile.",
        "initiation_profile_grade_cap" => "The next Submersion grade exceeds the saved profile's limit.",
        "initiation_balance_invalid" => "The saved Karma or funds cannot be verified for this Submersion.",
        "initiation_karma_insufficient" or "initiation_insufficient_karma" => "There is not enough Karma for this Submersion.",
        "initiation_benefit_required" or "initiation_benefit_choice_required" => "Choose a supported ordinary Echo for this Submersion grade.",
        // Unknown authority reasons remain exact rather than being guessed from a substring.
        _ => F("Submersion is unavailable: {0}", blocker)
    };

    private static string BlockerText(IReadOnlyList<string> blockers)
    {
        if (blockers.Any(x => x.Contains("karma", StringComparison.OrdinalIgnoreCase))) return S("There is not enough Karma for this initiation.");
        if (blockers.Any(x => x.Contains("nuyen", StringComparison.OrdinalIgnoreCase))) return S("There are not enough funds for the selected obligations.");
        if (blockers.Any(x => x.Contains("obligation", StringComparison.OrdinalIgnoreCase))) return S("Review and accept the listed obligations first.");
        return S("The selected benefit, grade or obligations are not currently allowed. Nothing was changed.");
    }
}
