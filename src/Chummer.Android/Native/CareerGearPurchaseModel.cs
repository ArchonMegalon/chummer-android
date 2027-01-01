using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only: no source parsing, price arithmetic or saved character projection.
internal sealed class CareerGearPurchaseScreen(CareerSocialEntry entry,
    CareerGearPurchasePending? pending, CharacterCareerGearPurchaseCatalogResult? catalog)
{
    internal CareerSocialEntry Entry { get; } = entry;
    internal CareerGearPurchasePending? Pending { get; } = pending;
    internal CharacterCareerGearPurchaseCatalogResult? CatalogResult { get; } = catalog;
    internal CareerGearPurchaseInput? Input { get; private set; }
    internal CareerGearPurchaseInput? PausedDraft { get; private set; }
    internal long SelectionVersion { get; private set; }

    internal void Change(CareerGearPurchaseInput? input)
    {
        PausedDraft = null;
        Input = input;
        ++SelectionVersion; // Returning to the same values must not revive an old quote.
    }

    internal void PauseDraftForSearch()
    {
        if (Input is not { } draft || Pending is not null) return;
        Change(null);
        PausedDraft = draft;
    }

    internal static bool CanSelect(CharacterCareerGearPurchaseCatalogRow row)
        => row.Supported && row.Blockers.Count == 0 && row.Selection is not null
            && row.Selection.SourceId == row.SourceId && row.Quantity is not null
            && row.Ratings?.Values.Any(value => value.Blockers.Count == 0) == true;
}

internal sealed record CareerGearPurchaseInput(CharacterCareerGearPurchaseCatalogRow Row,
    int Rating, string Quantity, string MarkupPercent, bool BlackMarketDiscount,
    CharacterCareerGearPurchaseAmmunitionSelection? Ammunition = null,
    CharacterCareerGearPurchaseAutosoftSelection? Autosoft = null,
    CharacterCareerGearPurchaseAutosoftHost? AutosoftHost = null)
{
    internal static CareerGearPurchaseInput From(CharacterCareerGearPurchaseCatalogRow row)
        => new(row, row.Ratings!.Values.First(value => value.Blockers.Count == 0).Value,
            row.Quantity!.DefaultValue.ToString(CultureInfo.CurrentCulture),
            row.Options.MarkupPercent.DefaultValue.ToString(CultureInfo.CurrentCulture), false);

    internal bool TryValues(out decimal quantity, out decimal markup)
    {
        quantity = markup = 0m;
        return CareerGearPurchaseScreen.CanSelect(Row)
            && Row.Ratings!.Values.Any(value => value.Value == Rating && value.Blockers.Count == 0)
            && (!BlackMarketDiscount || Row.Options.BlackMarketDiscount.Supported)
            && (Row.AmmunitionChoices is null ? Ammunition is null : Ammunition is not null && Row.AmmunitionChoices.Contains(Ammunition))
            && (Row.AutosoftChoices is null && Row.AutosoftHosts is null
                ? Autosoft is null && AutosoftHost is null
                : Autosoft is not null && Row.AutosoftChoices?.Contains(Autosoft) == true
                    && AutosoftHost is not null && Row.AutosoftHosts?.Contains(AutosoftHost) == true)
            && TryAmount(Quantity, out quantity)
            && TryAmount(MarkupPercent, out markup);
    }

    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text) || text.Contains('\0')) return false;
        // A misplaced group separator must never turn 2.5 into 25. Allow a signed
        // markup, and leave all price, range and increment rules to Core.
        const NumberStyles style = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite
            | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        var culture = CultureInfo.CurrentCulture;
        if (!decimal.TryParse(text, style, culture, out decimal parsed)) return false;
        string separator = culture.NumberFormat.NumberDecimalSeparator;
        int point = text.IndexOf(separator, StringComparison.Ordinal);
        // Decimal.TryParse can silently round a long fraction to fit the coefficient.
        if (point >= 0 && text.AsSpan(point + separator.Length).TrimEnd().TrimEnd('0').Length > parsed.Scale)
            return false;
        amount = parsed;
        return true;
    }

    // Restore UI intent against a newly read catalog, never an old authority or quote.
    // Missing choices stay unselected. Equal labels cannot select another entry/copy.
    internal CareerGearPurchaseInput Rebind(CharacterCareerGearPurchaseCatalogRow row) => this with
    {
        Row = row,
        Ammunition = row.AmmunitionChoices?.SingleOrDefault(choice => choice.WeaponCategory == Ammunition?.WeaponCategory),
        Autosoft = row.AutosoftChoices?.SingleOrDefault(choice => Autosoft is not null
            && choice.Kind == Autosoft.Kind && choice.SourceId == Autosoft.SourceId),
        AutosoftHost = row.AutosoftHosts?.SingleOrDefault(host => host.GearId == AutosoftHost?.GearId)
    };
}

internal sealed record CareerGearPurchaseReview(CareerGearPurchaseScreen Screen,
    long SelectionVersion, CharacterCareerGearPurchasePreview Preview)
{
    internal bool Canceled { get; set; }
}

internal sealed record CareerGearPurchaseQuoteResult(CareerGearPurchaseReview? Review, string? Blocker);
internal enum CareerGearPurchaseStatus { Pending, Saved, NotApplied }
internal sealed record CareerGearPurchaseResolution(CareerGearPurchaseStatus Status,
    CareerSocialEntry Entry, CareerGearPurchasePending? Pending,
    CharacterCareerGearPurchaseReceipt? Receipt = null);

// Deliberately map known refusals; never show raw Core errors, source XML or authority digests.
internal static class CareerGearPurchaseCopy
{
    internal static string AutosoftChoice(CharacterCareerGearPurchaseAutosoftSelection choice)
        => Sr5CareerFlowStrings.Format("{0} · entry {1}", choice.Name, choice.SourceId.ToString("D"));

    internal static string AutosoftHost(CharacterCareerGearPurchaseAutosoftHost host)
        => Sr5CareerFlowStrings.Format("{0} · copy {1}", host.Name, host.GearId.ToString("D"));

    internal static string Blocker(string? code, bool loadingCatalog = false) => Sr5CareerFlowStrings.Text(code switch
    {
        "gear_atomic_commit_unavailable" => "Gear purchases are disabled in this build. No purchase can be confirmed.",
        "gear_insufficient_funds" => "There is not enough Nuyen for this purchase. Reduce the quantity or choose another item.",
        "gear_parent_capacity_unsupported" => "Buying gear directly into another item is unavailable.",
        "gear_stack_purchase_unsupported" => "Adding a purchase to an existing stack is unavailable. Purchases create a separate item.",
        "gear_black_market_eligibility_unsupported" => "A black market discount is unavailable for this item.",
        "gear_ammunition_weapon_category_selection_unsupported" => "The weapon categories for this ammunition are unavailable from the current sources.",
        "gear_ammunition_category_required_or_stale" or "gear_ammunition_category_source_mismatch" => "Choose a weapon category from the current ammunition options. Reopen the catalog if they changed.",
        "gear_autosoft_choices_unavailable" => "No supported target choices or owned RCC are available for this autosoft in the current runner's sources.",
        "gear_autosoft_selection_required_or_stale" => "Choose a target weapon or model and an owned RCC from the current options. Reopen the catalog if either changed.",
        "gear_autosoft_paid_copy_required" => "This autosoft requires a paid copy. Review a new quote from the current catalog.",
        "gear_custom_name_selection_unsupported" => "This item needs a custom name that this purchase flow cannot select.",
        "gear_cost_expression_unsupported" or "gear_price_policy_unresolved" => "The price of this item cannot be confirmed with the current character settings.",
        "gear_availability_expression_unsupported" => "The availability of this item cannot be confirmed with the current character settings.",
        "gear_quantity_invalid" => "Enter a quantity using the displayed limits and increment.",
        "gear_rating_out_of_range" or "gear_rating_unsupported" or "gear_catalog_rating_range_limit" => "This rating is unavailable. Choose one of the supported ratings.",
        "gear_catalog_revision_conflict" or "gear_catalog_selection_stale" or "gear_catalog_snapshot_changed" => "The saved runner or catalog changed. Reopen gear purchases to get a fresh quote.",
        "gear_history_invalid" => "The saved purchase history could not be verified. No new purchase can be started.",
        "gear_receipt_capacity_exhausted" => "This runner's purchase history is full. Another gear purchase cannot be saved.",
        "gear_catalog_row_limit" or "gear_catalog_source_size_limit" => "The gear catalog is too large for this purchase flow.",
        "gear_catalog_source_unavailable" or "gear_source_unavailable" => "The gear sources for this runner are unavailable. Reopen purchases when they are available.",
        "gear_source_shape_unsupported" or "gear_saved_shape_unsupported" => "This item's required options or effects are not supported by gear purchases yet.",
        "gear_input_invalid" => "Choose a supported rating and enter numbers for quantity and markup.",
        "gear_owner_changed" => "The active runner or account changed. Return to Career and open Buy gear again.",
        "gear_revision_conflict" => "This runner changed since you opened the shop. Return to Career and reopen Buy gear.",
        "gear_requires_saved_sr5_career" => "Gear purchases require a saved SR5 Career runner.",
        _ when loadingCatalog => "The gear catalog could not be loaded. Use Reload catalog to try again.",
        _ => "This purchase could not be quoted. Reopen the catalog or choose another item."
    });
}
