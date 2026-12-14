using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only. Core supplies all prices, eligibility, source identity and receipts.
internal sealed record CareerComplexFormLearningScreen(CareerSocialEntry Entry, CareerComplexFormLearningPending? Pending,
    CharacterCareerComplexFormLearningCatalog? Catalog = null, string? Blocker = null);
internal sealed record CareerComplexFormLearningReview(CareerComplexFormLearningScreen Screen,
    CharacterCareerComplexFormLearningPreview Preview);
internal sealed record CareerComplexFormLearningPreviewState(CharacterCareerComplexFormLearningOutcome Outcome,
    CareerComplexFormLearningReview? Review = null, string? Blocker = null);
internal enum CareerComplexFormLearningStatus { Pending, Saved, NotApplied }
internal sealed record CareerComplexFormLearningResolution(CareerComplexFormLearningStatus Status,
    CareerSocialEntry Entry, CareerComplexFormLearningPending? Pending,
    CharacterCareerComplexFormLearningReceipt? Receipt = null);

internal static class CareerComplexFormLearningModel
{
    internal static string CatalogIdentity(CharacterCareerComplexFormLearningCatalog? catalog)
        => CharacterCareerComplexFormLearningTransaction.Hash(JsonSerializer.Serialize(catalog));

    internal static bool Matches(CharacterCareerComplexFormLearningCatalog catalog, CareerSocialEntry entry)
        => catalog.Binding.OwnerId == entry.Owner.Owner.NormalizedValue
            && catalog.Binding.WorkspaceId == entry.Runner.WorkspaceId
            && catalog.Binding.WorkspaceRevision == entry.Runner.SavedRevision
            && !string.IsNullOrWhiteSpace(catalog.Binding.SettingsProfileId)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.SourceDigest)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.AuxiliaryStateDigest)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.RuntimeDigest)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.ProfileDigest)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.CatalogSourceDigest)
            && CharacterCareerComplexFormLearningTransaction.IsDigest(catalog.Binding.ContextDigest);

    // Keep the issued objects intact so filtered rows still pass Core's catalog binding.
    internal static IReadOnlyList<CharacterCareerComplexFormLearningCatalogEntry> Filter(
        IReadOnlyList<CharacterCareerComplexFormLearningCatalogEntry> entries, string search, bool availableOnly)
    {
        string term = search.Trim();
        if (term.Length == 0 && !availableOnly) return entries;
        bool Match(string value) => value.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        return entries.Where(e => (!availableOnly || CanReview(e)) &&
            (term.Length == 0 || Match(e.Name) || Match(e.Book) || Match(e.Page))).ToArray();
    }

    internal static bool CanReview(CharacterCareerComplexFormLearningCatalogEntry selection)
        => selection.SourceId != Guid.Empty && selection.IsAvailable && selection.KarmaCost is not null;

    internal static string PreviewIdentity(CharacterCareerComplexFormLearningPreview preview)
        => CharacterCareerComplexFormLearningTransaction.Hash(JsonSerializer.Serialize(preview));

    internal static bool Matches(CharacterCareerComplexFormLearningPreview preview,
        CharacterCareerComplexFormLearningRequest request, CareerComplexFormLearningScreen screen,
        CharacterCareerComplexFormLearningCatalogEntry selection)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
            // Core's bound-command helper is private. Validate a copy with its public validator.
            && CharacterCareerComplexFormLearningTransaction.IsConfirmedCommand(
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
            && preview.Quote.Book == selection.Book
            && preview.Quote.Page == selection.Page && preview.Quote.KarmaCost == selection.KarmaCost;

    internal static string BlockerText(string? blocker) => Sr5CareerFlowStrings.Text(blocker switch
    {
        "complex_form_learning_catalog_changed" or "complex_form_learning_catalog_revision_changed"
            => "The available sources or rules changed. Refresh the list and review again.",
        "complex_form_learning_requires_technomancer" or "resonance_requires_technomancer_career" or "resonance_source_technomancer_required" or "resonance_talent_incomplete"
            => "This runner needs verified technomancer abilities and Resonance to learn complex forms.",
        "complex_form_learning_insufficient_karma"
            => "This runner does not have enough Karma for this learning cost.",
        "complex_form_learning_count_limit"
            => "This runner has reached the complex form limit under the saved rules.",
        "complex_form_learning_repeat_unsupported_by_slice"
            => "Learning another copy of an owned complex form is not supported here yet.",
        "complex_form_learning_source_unavailable" or "complex_form_learning_source_capability_unavailable"
            or "complex_form_learning_catalog_source_unavailable" or "complex_form_learning_catalog_capability_unavailable"
            => "This source is unavailable in the saved runner's enabled rules.",
        "complex_form_learning_source_choices_requirements_or_limits_unsupported" or "complex_form_learning_alternate_skill_unsupported"
            => "This complex form has choices, prerequisites or effects that learning cannot verify yet.",
        "complex_form_learning_requires_local_saved_sr5_career" or "complex_form_learning_requires_rules_career"
            => "Open a clean, saved SR5 Career runner to learn complex forms.",
        "complex_form_learning_profile_unavailable" or "complex_form_learning_profile_binding_invalid"
            => "The selected rules profile cannot be verified. No cost is available.",
        "resonance_implanted_submerged_or_alternate_context_unsupported"
            => "Learning with this runner's implants, submersion or alternate Resonance rules is not supported here yet.",
        "complex_form_learning_ledger_guards_not_installed" or "complex_form_learning_atomic_commit_unavailable"
            => "Complex form learning is unavailable in this installation.",
        _ when blocker?.StartsWith("resonance_", StringComparison.Ordinal) == true
            => "A saved Resonance ability or effect cannot be verified for this learning operation.",
        _ => "This selection is unavailable under the saved runner's rules. No learning was submitted."
    });
}
