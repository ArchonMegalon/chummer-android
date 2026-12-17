using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Only the coordinator/journal boundary is synthetic; chooser and model are linked production code.
internal sealed record CareerComplexFormLearningPending;

public sealed partial class RunnerSessionCoordinator
{
    internal CharacterCareerComplexFormLearningCatalog ComplexFormCatalog { get; set; } = null!;
    internal List<(CareerComplexFormLearningScreen Screen, CharacterCareerComplexFormLearningCatalogEntry Selection,
        DateTime Date)> ComplexFormPreviews { get; } = [];
    internal List<CareerComplexFormLearningReview> ComplexFormCancellations { get; } = [];
    internal List<CareerComplexFormLearningReview> ComplexFormConfirmations { get; } = [];
    internal CareerComplexFormLearningReview? LastComplexFormReview { get; private set; }

    internal bool IsCareerComplexFormLearningIdentityCurrent(CareerSocialEntry entry)
        => IsCareerSocialEntryCurrent(entry);

    internal int ComplexFormReadFailures { get; set; }

    internal Task<CareerComplexFormLearningScreen?> LoadCareerComplexFormLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token)
    {
        if (ComplexFormReadFailures > 0)
        {
            ComplexFormReadFailures--;
            throw new IOException("Unavailable source list");
        }
        return Task.FromResult<CareerComplexFormLearningScreen?>(new(entry, null, ComplexFormCatalog));
    }

    internal Task<CareerComplexFormLearningPreviewState?> PreviewCareerComplexFormLearningAsync(
        CareerComplexFormLearningScreen screen, CharacterCareerComplexFormLearningCatalogEntry selection,
        DateTime expenseDateLocal, Func<bool> currentPage, CancellationToken token)
    {
        ComplexFormPreviews.Add((screen, selection, expenseDateLocal));
        var request = new CharacterCareerComplexFormLearningRequest(screen.Entry.Runner.WorkspaceId,
            Guid.NewGuid(), selection.SourceId, expenseDateLocal, CatalogBinding: screen.Catalog!.Binding);
        var binding = new CharacterCareerComplexFormLearningBinding("owner-a", request.WorkspaceId,
            screen.Entry.Revision, "source", "auxiliary", "rules", "runtime");
        var command = new CharacterCareerComplexFormLearningCommand(request, binding,
            ExpectedPreviewDigest: "preview");
        var quote = new CharacterCareerComplexFormLearningQuote(selection.SourceId, selection.Name,
            selection.Book, selection.Page, 5, [], 5, 20, 15, 6, 1, 12m, false, "<complexform />");
        LastComplexFormReview = new(screen, new(command, quote, "preview"));
        return Task.FromResult<CareerComplexFormLearningPreviewState?>(
            new(CharacterCareerComplexFormLearningOutcome.Available, LastComplexFormReview));
    }

    internal void CancelCareerComplexFormLearning(CareerComplexFormLearningReview review)
        => ComplexFormCancellations.Add(review);

    internal Task<CareerComplexFormLearningResolution?> ConfirmCareerComplexFormLearningAsync(
        CareerComplexFormLearningReview review, Func<bool> currentPage, CancellationToken token)
    {
        ComplexFormConfirmations.Add(review);
        return Task.FromResult<CareerComplexFormLearningResolution?>(
            new(CareerComplexFormLearningStatus.NotApplied, Current, null));
    }

    internal Task<CareerComplexFormLearningResolution?> RecoverCareerComplexFormLearningAsync(
        CareerComplexFormLearningScreen screen, Func<bool> currentPage, CancellationToken token)
        => Task.FromResult<CareerComplexFormLearningResolution?>(null);
}
