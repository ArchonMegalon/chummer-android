using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only. Core owns bounds, pricing, recipe decoding and saved state.
internal sealed class CareerCustomDrugPurchaseScreen(CareerSocialEntry entry,
    CareerCustomDrugPurchasePending? pending, CharacterCareerCustomDrugPurchaseCatalogResult? catalog)
{
    internal CareerSocialEntry Entry { get; } = entry;
    internal CareerCustomDrugPurchasePending? Pending { get; } = pending;
    internal CharacterCareerCustomDrugPurchaseCatalogResult? CatalogResult { get; } = catalog;
    // Number namesakes across the entire snapshot so filtering or paging cannot renumber them.
    private readonly Dictionary<Guid, string> _namesakes = Namesakes(catalog?.Catalog);

    internal string DisplayName(Guid target, string name)
        => _namesakes.TryGetValue(target, out var suffix) ? $"{name} · {suffix}" : name;

    private static Dictionary<Guid, string> Namesakes(CharacterCareerCustomDrugPurchaseCatalog? catalog)
    {
        var result = new Dictionary<Guid, string>();
        if (catalog is null) return result;
        foreach (var group in catalog.Rows.GroupBy(row => row.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() < 2) continue;
            var targets = group.Select(row => row.TargetDrugId).Distinct().Order().ToArray();
            for (int i = 0; i < targets.Length; ++i)
                result[targets[i]] = $"{i + 1}/{targets.Length}";
        }
        return result;
    }

    internal CareerCustomDrugPurchaseInput? Input { get; private set; }
    internal long SelectionVersion { get; private set; }
    internal bool Invalidated { get; private set; }
    internal void Change(CareerCustomDrugPurchaseInput? input) { Input = input; ++SelectionVersion; }
    internal void Invalidate() { Invalidated = true; Change(null); }
    internal static bool CanSelect(CharacterCareerCustomDrugPurchaseCatalogRow row)
        => row.Supported && row.Blockers.Count == 0 && row.TargetDrugId != Guid.Empty
            && row.Selection?.TargetDrugId == row.TargetDrugId
            && row.Quantity is { Unit: CharacterCareerCustomDrugPurchaseQuantityUnit.Dose };
}

internal sealed record CareerCustomDrugPurchaseInput(CharacterCareerCustomDrugPurchaseCatalogRow Row, string Quantity)
{
    internal static CareerCustomDrugPurchaseInput From(CharacterCareerCustomDrugPurchaseCatalogRow row)
        => new(row, row.Quantity!.DefaultValue.ToString(CultureInfo.CurrentCulture));
    internal bool TryQuantity(out decimal quantity)
    {
        quantity = 0m;
        if (!CareerCustomDrugPurchaseScreen.CanSelect(Row) || Quantity is null || Quantity.Contains('\0'))
            return false;

        CultureInfo culture = CultureInfo.CurrentCulture;
        // Reject grouping separators, which can turn a mistyped decimal separator into another amount.
        if (!decimal.TryParse(Quantity, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite
                | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                culture, out decimal parsed))
            return false;

        string separator = culture.NumberFormat.NumberDecimalSeparator;
        int decimalIndex = Quantity.IndexOf(separator, StringComparison.Ordinal);
        int fractionalPlaces = decimalIndex < 0 ? 0
            : Quantity.AsSpan(decimalIndex + separator.Length).TrimEnd().TrimEnd('0').Length;
        // Parsing can round fractional digits to fit decimal's coefficient. Every nonzero
        // fractional digit must fit both this row's precision and the parsed value's scale.
        if (fractionalPlaces > Row.Quantity!.DecimalPlaces || fractionalPlaces > parsed.Scale)
            return false;

        // Core still validates bounds and increments against this exact amount.
        quantity = parsed;
        return true;
    }
}

internal sealed record CareerCustomDrugPurchaseReview(CareerCustomDrugPurchaseScreen Screen,
    long SelectionVersion, CharacterCareerCustomDrugPurchasePreview Preview)
{
    internal bool Canceled { get; set; }
}
internal sealed record CareerCustomDrugPurchaseQuoteResult(CareerCustomDrugPurchaseReview? Review, string? Blocker);
internal enum CareerCustomDrugPurchaseStatus { Pending, Saved, NotApplied }
internal sealed record CareerCustomDrugPurchaseResolution(CareerCustomDrugPurchaseStatus Status,
    CareerSocialEntry Entry, CareerCustomDrugPurchasePending? Pending,
    CharacterCareerCustomDrugPurchaseReceipt? Receipt = null);

internal static class CareerCustomDrugPurchaseCopy
{
    internal static string Blocker(string? code) => Sr5CareerFlowStrings.Text(code switch
    {
        CharacterCustomDrugBlockers.InsufficientFunds => "There is not enough Nuyen for these additional doses. Reduce the quantity.",
        CharacterCustomDrugBlockers.InvalidQuantity => "Enter additional doses using the displayed limits and increment.",
        CharacterCustomDrugBlockers.ComponentUnavailable => "A saved component or level is unavailable in the current sources.",
        CharacterCustomDrugBlockers.AuthorityUnavailable => "The current recipe sources cannot authorize a dose purchase.",
        CharacterCustomDrugBlockers.InvalidIdentity => "The saved recipe or component identities are invalid or duplicated.",
        CharacterCustomDrugBlockers.InvalidName => "The saved recipe name is empty or exceeds the supported length.",
        CharacterCustomDrugBlockers.MissingFoundation => "The saved recipe has no Foundation component.",
        CharacterCustomDrugBlockers.DuplicateFoundation => "The saved recipe contains more than one Foundation component.",
        CharacterCustomDrugBlockers.ComponentLimit => "A saved component exceeds its allowed recipe limit.",
        CharacterCustomDrugBlockers.FoundationConflict => "A saved Block conflicts with the recipe's Foundation.",
        CharacterCustomDrugBlockers.ArithmeticOverflow => "This recipe's calculation exceeds the supported numeric range.",
        CharacterCustomDrugBlockers.StaleRevision or CharacterCustomDrugBlockers.StaleCharacter
            or CharacterCustomDrugBlockers.StaleCatalog or CharacterCustomDrugBlockers.StaleRules
            or CharacterCustomDrugBlockers.StaleQuote => "The runner or recipe sources changed. Reopen dose purchases for a fresh quote.",
        "custom_drug_atomic_commit_unavailable" => "Dose purchases are disabled in this build.",
        "custom_drug_input_invalid" or "custom_drug_request_invalid" => "Enter additional doses using the displayed limits and increment.",
        "custom_drug_resulting_quantity_out_of_bounds" or "custom_drug_stack_quantity_out_of_bounds" => "This purchase would exceed the supported dose limit for the saved recipe.",
        "custom_drug_quantity_policy_changed" => "The current dose quantity policy is unsupported.",
        "custom_drug_target_identity_invalid" => "This saved recipe has a missing or duplicate identity and cannot be purchased.",
        "custom_drug_target_not_found" => "The selected saved recipe no longer exists. Reload the list.",
        "custom_drug_grade_unavailable_or_ambiguous" => "The saved grade is unavailable or matches more than one grade.",
        "custom_drug_component_source_mismatch" or "custom_drug_components_invalid" => "The saved components do not match the current component sources.",
        "custom_drug_saved_price_mismatch" => "The saved recipe price does not match the current component sources.",
        "custom_drug_recipe_shape_unsupported" => "This saved recipe contains options or fields that dose purchases do not support.",
        "custom_drug_recipe_size_limit" => "This saved recipe is too large for dose purchases.",
        "custom_drug_history_invalid" => "The saved dose purchase history could not be verified. New purchases are locked.",
        "custom_drug_receipt_capacity_exhausted" => "The dose purchase history is full. Another purchase cannot be saved.",
        "custom_drug_expenses_invalid" or "custom_drug_expense_identity_conflict" => "The saved expense history cannot accept this purchase.",
        "custom_drug_source_unavailable" or "custom_drug_catalog_unresolved" => "The sources for this saved recipe are unavailable.",
        "custom_drug_catalog_revision_conflict" or "custom_drug_catalog_selection_stale"
            or "custom_drug_catalog_selection_invalid" or "custom_drug_catalog_snapshot_changed"
            or "custom_drug_source_changed" => "The saved runner or recipe sources changed. Reopen dose purchases for a fresh quote.",
        "custom_drug_workspace_invalid" or "custom_drug_workspace_unavailable" => "Save a supported SR5 Career runner before buying doses.",
        "custom_drug_operation_already_used" or "custom_drug_operation_conflict" => "This purchase already has a recorded operation. Check its result before continuing.",
        _ => "This dose purchase could not be quoted. Reload the saved recipes and check the quantity."
    });
}
