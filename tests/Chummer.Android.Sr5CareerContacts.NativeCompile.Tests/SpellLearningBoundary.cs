using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Only the coordinator/journal boundary is synthetic; chooser and model are linked production code.
internal sealed record CareerSpellLearningPending;

public sealed partial class RunnerSessionCoordinator
{
    internal CharacterCareerSpellLearningCatalog SpellCatalog { get; set; } = null!;
    internal List<(CareerSpellLearningScreen Screen, CharacterCareerSpellLearningCatalogEntry Selection,
        DateTime Date)> SpellPreviews { get; } = [];
    internal List<CareerSpellLearningReview> SpellCancellations { get; } = [];
    internal List<CareerSpellLearningReview> SpellConfirmations { get; } = [];
    internal CareerSpellLearningReview? LastSpellReview { get; private set; }

    internal bool IsCareerSpellLearningIdentityCurrent(CareerSocialEntry entry)
        => IsCareerSocialEntryCurrent(entry);

    internal int SpellReadFailures { get; set; }

    internal Task<CareerSpellLearningScreen?> LoadCareerSpellLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token)
    {
        if (SpellReadFailures > 0)
        {
            SpellReadFailures--;
            throw new IOException("Unavailable source list");
        }
        return Task.FromResult<CareerSpellLearningScreen?>(new(entry, null, SpellCatalog));
    }

    internal Task<CareerSpellLearningPreviewState?> PreviewCareerSpellLearningAsync(
        CareerSpellLearningScreen screen, CharacterCareerSpellLearningCatalogEntry selection,
        DateTime expenseDateLocal, Func<bool> currentPage, CancellationToken token)
    {
        SpellPreviews.Add((screen, selection, expenseDateLocal));
        var request = new CharacterCareerSpellLearningRequest(screen.Entry.Runner.WorkspaceId,
            Guid.NewGuid(), selection.SourceId, selection.Kind!.Value, expenseDateLocal,
            CatalogBinding: screen.Catalog!.Binding);
        var binding = new CharacterCareerSpellLearningBinding("owner-a", request.WorkspaceId,
            screen.Entry.Revision, "source", "auxiliary", "rules", "runtime");
        var command = new CharacterCareerSpellLearningCommand(request, binding,
            ExpectedPreviewDigest: "preview");
        var quote = new CharacterCareerSpellLearningQuote(selection.SourceId, selection.Name,
            selection.Category, selection.Book, selection.Page, 5, [], 5, 20, 15, 6,
            Guid.Empty, "<spell />", "<tradition />");
        LastSpellReview = new(screen, new(command, quote, "preview"));
        return Task.FromResult<CareerSpellLearningPreviewState?>(
            new(CharacterCareerSpellLearningOutcome.Available, LastSpellReview));
    }

    internal void CancelCareerSpellLearning(CareerSpellLearningReview review)
        => SpellCancellations.Add(review);

    internal Task<CareerSpellLearningResolution?> ConfirmCareerSpellLearningAsync(
        CareerSpellLearningReview review, Func<bool> currentPage, CancellationToken token)
    {
        SpellConfirmations.Add(review);
        return Task.FromResult<CareerSpellLearningResolution?>(
            new(CareerSpellLearningStatus.NotApplied, Current, null));
    }

    internal Task<CareerSpellLearningResolution?> RecoverCareerSpellLearningAsync(
        CareerSpellLearningScreen screen, Func<bool> currentPage, CancellationToken token)
        => Task.FromResult<CareerSpellLearningResolution?>(null);
}
