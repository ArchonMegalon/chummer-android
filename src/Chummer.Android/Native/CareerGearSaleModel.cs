using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// Presentation state only: Core supplies eligibility, quantity, cost, expense and settlement.
internal sealed record CareerGearSaleScreen(CareerSocialEntry Entry, OwnerContextStamp AdmittedOwner,
    CareerGearSalePending? Pending, CharacterCareerGearSaleCatalog? Catalog = null,
    string? Blocker = null, CareerGearSaleDraft? Draft = null,
    CharacterCareerGearOperationKind OperationKind = CharacterCareerGearOperationKind.Sale);
internal sealed record CareerGearSaleReview(CareerGearSaleScreen Screen, CharacterCareerGearSaleCommand Preview);
internal sealed record CareerGearSalePreviewState(CharacterCareerGearSaleOutcome Outcome,
    CareerGearSaleReview? Review = null, string? Blocker = null);
internal enum CareerGearSaleStatus { Pending, Saved, NotApplied, HistoricalSaved }
internal sealed record CareerGearSaleResolution(CareerGearSaleStatus Status, CareerSocialEntry Entry,
    CareerGearSalePending? Pending, CharacterCareerGearSaleReceipt? Receipt = null,
    CharacterCareerGearOperationKind OperationKind = CharacterCareerGearOperationKind.Sale);
internal sealed record CareerGearSaleItemDisplay(CharacterCareerGearSaleNode Item, string Label, decimal? Quantity);

public sealed record CareerGearSaleDraft(string OwnerId, bool TrustedLocalOwner, CharacterWorkspaceId WorkspaceId,
    string IncarnationId, string SlotGeneration, Guid? InstanceId, string PercentText)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CharacterCareerGearOperationKind OperationKind { get; init; }

    internal bool IsValid => PercentText is { Length: <= 64 } && (OperationKind switch
    {
        CharacterCareerGearOperationKind.Sale => true,
        CharacterCareerGearOperationKind.Remove => PercentText.Length == 0,
        _ => false
    });
    internal bool Matches(CharacterCareerGearSaleBinding b) => OwnerId == b.OwnerId
        && TrustedLocalOwner == b.TrustedLocalOwner && WorkspaceId == b.WorkspaceId
        && IncarnationId == b.IncarnationId && SlotGeneration == b.SlotGeneration;
}

internal static class CareerGearSaleModel
{
    // Display evidence only. Neither labels nor XML descriptors select an item or grant eligibility.
    internal static IReadOnlyList<CareerGearSaleItemDisplay> DisplayItems(IReadOnlyList<CharacterCareerGearSaleNode> nodes)
    {
        var saved = nodes.Select(node => DisplayGear(node.InstalledXml)).ToArray();
        var names = nodes.Select(node => node.Name).ToArray();
        foreach (var group in nodes.Select((node, index) => (node, index))
            .GroupBy(item => item.node.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            // Catalog order can change. Ordinals belong to saved identities in this captured catalog,
            // which is also used by its review, never to the current visual row position.
            var identities = group.Where(item => item.node.InstanceId is { } id && id != Guid.Empty)
                .Select(item => item.node.InstanceId!.Value).Distinct().OrderBy(id => id).ToArray();
            foreach (var item in group)
                if (item.node.InstanceId is { } id && id != Guid.Empty)
                    names[item.index] += " · " + Sr5CareerFlowStrings.Format("Copy {0}", Array.IndexOf(identities, id) + 1);
        }

        var parents = new Dictionary<Guid, List<int>>();
        for (int i = 0; i < saved.Length; ++i)
        {
            if (saved[i]?.Elements("children").ToArray() is not [var children] || children.HasAttributes) continue;
            foreach (var child in children.Elements("gear"))
                if (Guid.TryParse(Scalar(child, "guid"), out var id) && id != Guid.Empty)
                {
                    if (!parents.TryGetValue(id, out var matches)) parents[id] = matches = [];
                    matches.Add(i);
                }
        }

        var result = new List<CareerGearSaleItemDisplay>();
        for (int i = 0; i < nodes.Count; ++i)
        {
            var node = nodes[i];
            var parts = new List<string> { names[i] };
            string? location = Scalar(saved[i], "location");
            if (!string.IsNullOrWhiteSpace(location) && !Guid.TryParse(location, out _))
                parts.Add(Sr5CareerFlowStrings.Format("Location: {0}", location));
            else if (node.InstanceId is { } id && parents.TryGetValue(id, out var matches)
                && matches.Count == 1 && matches[0] != i)
                parts.Add(Sr5CareerFlowStrings.Format("Stored in: {0}", names[matches[0]]));

            int? rating = node.Cost?.Rating;
            if (rating is null && int.TryParse(Scalar(saved[i], "rating"), NumberStyles.None,
                CultureInfo.InvariantCulture, out int savedRating)) rating = savedRating;
            if (rating is > 0) parts.Add(Sr5CareerFlowStrings.Format("Rating: {0}", rating));
            decimal? quantity = node.Cost?.Quantity;
            if (quantity is null && decimal.TryParse(Scalar(saved[i], "qty"), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal savedQuantity) && savedQuantity > 0m) quantity = savedQuantity;
            result.Add(new(node, string.Join(" · ", parts), quantity));
        }
        return result;
    }

    private static XElement? DisplayGear(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > 1_048_576) return null;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
            var gear = XElement.Load(reader);
            return gear.Name == "gear" ? gear : null;
        }
        catch (XmlException) { return null; }
    }

    private static string? Scalar(XElement? gear, string name)
    {
        var fields = gear?.Elements(name).ToArray();
        return fields is [var field] && !field.HasAttributes && !field.HasElements ? field.Value : null;
    }

    internal static bool IsSupported(CharacterCareerGearOperationKind kind)
        => kind is CharacterCareerGearOperationKind.Sale or CharacterCareerGearOperationKind.Remove;
    internal static string ScreenIdentity(CareerGearSaleScreen screen)
        => CharacterCareerGearSaleTransaction.Hash(screen.OperationKind + "\0" + CatalogIdentity(screen.Catalog));
    internal static bool CanReview(CharacterCareerGearSaleNode row, CharacterCareerGearOperationKind kind)
        => kind switch
        {
            CharacterCareerGearOperationKind.Sale => CanReview(row),
            CharacterCareerGearOperationKind.Remove => row.InstanceId is { } id && id != Guid.Empty
                && row.RemovalBlockers is { Count: 0 },
            _ => false
        };
    internal static IReadOnlyList<string> Blockers(CharacterCareerGearSaleNode row, CharacterCareerGearOperationKind kind)
        => kind == CharacterCareerGearOperationKind.Remove
            ? row.RemovalBlockers ?? new[] { "gear_remove_witness_unavailable" } : row.Blockers;
    internal static string RemovalUnavailable(string reason) => Sr5CareerFlowStrings.Text(reason.Split(':')[0] switch
    {
        "gear_remove_witness_unavailable" => "Removal information is unavailable. Refresh the saved gear.",
        "gear_remove_parented_unsupported" => "This item belongs to another item. Select its supported top-level stack instead.",
        "gear_remove_tree_limit" => "This group of gear is too large or deeply nested to remove here.",
        "gear_remove_tree_shape_unsupported" => "An item in this group has an unsupported saved shape or whole-stack quantity.",
        "gear_remove_identity_unavailable" => "This item has no usable saved identity.",
        "gear_remove_source_unavailable" => "A source for this gear or one of its contents is unavailable in the current rules profile.",
        "gear_remove_shape" => "This gear or one of its contents has saved options that are not supported for removal.",
        "gear_remove_dependency" => "This gear or one of its contents has a link, active effect, or dependent item that prevents removal here.",
        _ => "This saved gear cannot be removed safely here. Review its dependencies and saved state."
    });

    internal static string CatalogIdentity(CharacterCareerGearSaleCatalog? catalog)
        => CharacterCareerGearSaleTransaction.Hash(JsonSerializer.Serialize(catalog));
    internal static string PreviewIdentity(CharacterCareerGearSaleCommand preview)
        => CharacterCareerGearSaleTransaction.CommandDigest(preview);
    internal static bool StampMatches(OwnerContextStamp owner, CharacterCareerGearSaleBinding b)
        => owner.IsValid && CharacterCareerGearSaleTransaction.MatchesOwner(owner.Owner, b)
            && owner.AuthorityInstanceId == b.OwnerAuthorityInstanceId
            && owner.TransitionRevision == b.OwnerTransitionRevision;
    internal static bool Matches(CharacterCareerGearSaleCatalog catalog, CareerSocialEntry entry, OwnerContextStamp owner)
        => StampMatches(owner, catalog.Binding) && owner == entry.Owner
            && catalog.Binding.WorkspaceId == entry.Runner.WorkspaceId
            && catalog.Binding.ContentRevision == entry.Runner.ContentRevision
            && catalog.Binding.SavedRevision == entry.Runner.SavedRevision;
    internal static bool CanReview(CharacterCareerGearSaleNode row)
        => row.InstanceId is { } id && id != Guid.Empty && row.Blockers.Count == 0 && row.Cost is not null;
    internal static bool Matches(CharacterCareerGearSaleCommand preview, CharacterCareerGearSaleRequest request,
        CareerGearSaleScreen screen) => screen.Catalog is { } catalog && request.OperationKind == screen.OperationKind
            && preview.Request == request
            && preview.Binding == catalog.Binding && !preview.ExplicitlyConfirmed
            && CharacterCareerGearSaleTransaction.IsConfirmedCommand(preview with { ExplicitlyConfirmed = true })
            && StampMatches(screen.AdmittedOwner, preview.Binding)
            && catalog.Nodes.Count(n => n.InstanceId == request.InstanceId) == 1
            && CharacterCareerGearSaleTransaction.Same(preview.Quote.Item,
                catalog.Nodes.Single(n => n.InstanceId == request.InstanceId));

    // No default, grouping separators, exponent notation or silent percentage/fraction conversion.
    internal static bool TryPercent(string? text, out decimal percent) => decimal.TryParse(text,
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowDecimalPoint,
        CultureInfo.CurrentCulture, out percent)
        && percent >= CharacterCareerGearSaleAuthority.MinimumResalePercent
        && percent <= CharacterCareerGearSaleAuthority.MaximumResalePercent
        && percent % 0.01m == 0m;

    // Machine reasons stay in the existing optional disclosure. Unknown reasons fail closed.
    internal static string Unavailable(string reason) => Sr5CareerFlowStrings.Text(reason.Split(':')[0] switch
    {
        "gear_sale_identity_unavailable" => "This item has no usable saved identity.",
        "gear_sale_duplicate_identity" => "More than one saved item has this identity.",
        "gear_sale_parented_unsupported" => "This item belongs to another item. Selling it is not supported yet.",
        "gear_sale_children_unsupported" => "This item contains other gear. Selling the group is not supported yet.",
        "gear_sale_focus_unsupported" => "Selling foci and stacked foci is not supported yet.",
        "gear_sale_source_unavailable" => "This item's source is unavailable in the current rules profile.",
        "gear_sale_category_unsupported" => "This gear category is not supported for sale yet.",
        "gear_sale_quantity_unsupported" => "This saved stack has a quantity that cannot be sold here.",
        "gear_sale_saved_boolean_invalid" => "This item's saved on/off state cannot be read safely.",
        "gear_sale_saved_source_shape_unsupported" => "This item's saved options do not match a supported source shape.",
        "gear_sale_cost_unavailable" => "The exact cost of this saved stack cannot be calculated with the current rules.",
        "gear_sale_external_reference" => "Another saved item or effect refers to this gear. Its removal is not supported yet.",
        "gear_sale_deletion_dependency" => Dependency(reason),
        _ => "This saved item or its cost has an unsupported shape. It cannot be sold here yet."
    });
    private static string Dependency(string reason) => reason.Split(':').Last() switch
    {
        "active" or "homenode" => "Active commlink or home-node state is not supported for sale.",
        "bonded" => "Bonded gear cannot be sold here yet.",
        "wirelesson" => "Wireless effects must be supported before this item can be sold.",
        "parentid" => "This item is linked to a parent. Selling it is not supported yet.",
        "weaponid" or "weaponguid" => "This gear creates or links to a weapon. Selling it is not supported yet.",
        _ => "This item has dependent effects that are not supported for sale yet."
    };
}
