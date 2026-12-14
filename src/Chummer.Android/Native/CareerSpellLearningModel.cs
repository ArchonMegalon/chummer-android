using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only. Core supplies all prices, eligibility, source identity and receipts.
internal sealed record CareerSpellLearningScreen(CareerSocialEntry Entry, CareerSpellLearningPending? Pending,
    CharacterCareerSpellLearningCatalog? Catalog = null, string? Blocker = null);
internal sealed record CareerSpellLearningReview(CareerSpellLearningScreen Screen,
    CharacterCareerSpellLearningPreview Preview);
internal sealed record CareerSpellLearningPreviewState(CharacterCareerSpellLearningOutcome Outcome,
    CareerSpellLearningReview? Review = null, string? Blocker = null);
internal enum CareerSpellLearningStatus { Pending, Saved, NotApplied }
internal sealed record CareerSpellLearningResolution(CareerSpellLearningStatus Status,
    CareerSocialEntry Entry, CareerSpellLearningPending? Pending,
    CharacterCareerSpellLearningReceipt? Receipt = null);

internal static class CareerSpellLearningModel
{
    internal static string CatalogIdentity(CharacterCareerSpellLearningCatalog? catalog)
        => CharacterCareerSpellLearningTransaction.Hash(JsonSerializer.Serialize(catalog));

    internal static bool Matches(CharacterCareerSpellLearningCatalog catalog, CareerSocialEntry entry)
        => catalog.Binding.OwnerId == entry.Owner.Owner.NormalizedValue
            && catalog.Binding.WorkspaceId == entry.Runner.WorkspaceId
            && catalog.Binding.WorkspaceRevision == entry.Runner.SavedRevision
            && !string.IsNullOrWhiteSpace(catalog.Binding.SettingsProfileId)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.SourceDigest)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.AuxiliaryStateDigest)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.RuntimeDigest)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.ProfileDigest)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.CatalogSourceDigest)
            && CharacterCareerSpellLearningTransaction.IsDigest(catalog.Binding.ContextDigest);

    // Keep the issued objects intact so filtered rows still pass Core's catalog binding.
    internal static IReadOnlyList<CharacterCareerSpellLearningCatalogEntry> Filter(
        IReadOnlyList<CharacterCareerSpellLearningCatalogEntry> entries, string search, bool availableOnly)
    {
        string term = search.Trim();
        if (term.Length == 0 && !availableOnly) return entries;
        bool Match(string value) => value.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        return entries.Where(e => (!availableOnly || CanReview(e)) &&
            (term.Length == 0 || Match(e.Name) || Match(e.Category) || Match(e.Book) || Match(e.Page))).ToArray();
    }

    internal static bool CanReview(CharacterCareerSpellLearningCatalogEntry selection)
        => selection.SourceId != Guid.Empty && selection.IsAvailable && selection.KarmaCost is not null
            && selection.Kind is CharacterCareerSpellLearningKind.Spell or CharacterCareerSpellLearningKind.Ritual
            && selection.Options.Any(x => x.Kind == CharacterCareerSpellLearningOptionKind.Ordinary && x.IsAvailable);

    internal static string PreviewIdentity(CharacterCareerSpellLearningPreview preview)
        => CharacterCareerSpellLearningTransaction.Hash(JsonSerializer.Serialize(preview));

    internal static bool Matches(CharacterCareerSpellLearningPreview preview,
        CharacterCareerSpellLearningRequest request, CareerSpellLearningScreen screen,
        CharacterCareerSpellLearningCatalogEntry selection)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
            // Core's bound-command helper is private. Validate a copy with its public validator.
            && CharacterCareerSpellLearningTransaction.IsConfirmedCommand(
                preview.Command with { ExplicitlyConfirmed = true })
            && preview.Command.ExpectedPreviewDigest == preview.PreviewDigest
            && screen.Catalog is { } catalog
            && request.CatalogBinding == catalog.Binding
            && preview.Command.Binding.OwnerId == screen.Entry.Owner.Owner.NormalizedValue
            && preview.Command.Binding.WorkspaceId == screen.Entry.Runner.WorkspaceId
            && preview.Command.Binding.WorkspaceRevision == screen.Entry.Runner.SavedRevision
            && preview.Command.Binding.SourceDigest == catalog.Binding.SourceDigest
            && preview.Command.Binding.AuxiliaryStateDigest == catalog.Binding.AuxiliaryStateDigest
            && preview.Command.Binding.RuntimeDigest == catalog.Binding.RuntimeDigest
            && preview.Quote.SourceId == selection.SourceId && preview.Quote.Name == selection.Name
            && preview.Quote.Category == selection.Category && preview.Quote.Book == selection.Book
            && preview.Quote.Page == selection.Page && preview.Quote.KarmaCost == selection.KarmaCost;

    internal static string BlockerText(string? blocker) => Sr5CareerFlowStrings.Text(blocker switch
    {
        "spell_learning_catalog_changed" => "The available sources or rules changed. Refresh the list and review again.",
        "spell_learning_category_mismatch" => "This source is unavailable as an ordinary spell or ritual.",
        "spell_learning_variant_unsupported" => "Limited, extended, alchemical, and free learning are unavailable here.",
        "spell_learning_requires_magician_magic" => "This runner needs eligible magician abilities and Magic to learn this spell.",
        "spell_learning_tradition_unavailable" => "The saved tradition cannot be verified for spell learning.",
        "spell_learning_insufficient_karma" => "This runner does not have enough Karma for this learning cost.",
        "spell_learning_source_requirements_or_effects_unsupported" or "spell_learning_alternate_skill_unsupported"
            => "This source has prerequisites or effects that learning cannot verify yet.",
        "spell_learning_conditional_or_unique_effect_unsupported" or "spell_learning_custom_effect_unsupported"
            or "spell_learning_cost_or_constraint_effect_unsupported" or "spell_learning_effect_semantics_unsupported"
            or "spell_learning_effect_shape_unsupported" or "spell_learning_talent_effect_unsupported"
            => "A saved bonus or restriction cannot be verified for this learning operation.",
        "spell_learning_tradition_semantics_unsupported" or "spell_learning_tradition_binding_invalid"
            => "The saved tradition cannot be verified for spell learning.",
        "spell_learning_source_unavailable" or "spell_learning_source_capability_unavailable"
            or "spell_learning_catalog_source_unavailable" or "spell_learning_catalog_capability_unavailable"
            => "This source is unavailable in the saved runner's enabled rules.",
        "spell_learning_requires_local_saved_sr5_career" or "spell_learning_requires_rules_career"
            => "Open a clean, saved SR5 Career runner to learn spells.",
        "spell_learning_profile_unavailable" or "spell_learning_profile_binding_invalid"
            => "The selected rules profile cannot be verified. No cost is available.",
        _ => "This selection is unavailable under the saved runner's rules. No learning was submitted."
    });
}
