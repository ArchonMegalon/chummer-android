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
        => entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;

    internal List<CareerSocialEntry> ComplexFormReads { get; } = [];
    internal List<CareerSocialEntry> ComplexFormRecoveries { get; } = [];
    internal CareerComplexFormLearningPending? ComplexFormPending { get; set; }
    internal bool CommitComplexFormBeforeWaiting { get; set; }
    internal TaskCompletionSource? HeldComplexFormReload { get; private set; }
    internal bool ReturnPendingComplexForm { get; set; }
    internal bool SaveComplexFormAndHoldReload { get; set; }
    internal int ComplexFormReadFailures { get; set; }

    internal async Task<CareerComplexFormLearningScreen?> LoadCareerComplexFormLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        ComplexFormReads.Add(entry);
        await WaitForLearningResponseAsync(token);
        if (ComplexFormReadFailures > 0)
        {
            ComplexFormReadFailures--;
            throw new IOException("Unavailable source list");
        }
        return new(entry, ComplexFormPending, ComplexFormPending is null ? ComplexFormCatalog : null);
    }

    internal async Task<CareerComplexFormLearningPreviewState?> PreviewCareerComplexFormLearningAsync(
        CareerComplexFormLearningScreen screen, CharacterCareerComplexFormLearningCatalogEntry selection,
        DateTime expenseDateLocal, Func<bool> currentPage, CancellationToken token)
    {
        ComplexFormPreviews.Add((screen, selection, expenseDateLocal));
        await WaitForLearningResponseAsync(token);
        var request = new CharacterCareerComplexFormLearningRequest(screen.Entry.Runner.WorkspaceId,
            Guid.NewGuid(), selection.SourceId, expenseDateLocal, CatalogBinding: screen.Catalog!.Binding);
        var binding = new CharacterCareerComplexFormLearningBinding("owner-a", request.WorkspaceId,
            screen.Entry.Revision, "source", "auxiliary", "rules", "runtime");
        var command = new CharacterCareerComplexFormLearningCommand(request, binding,
            ExpectedPreviewDigest: "preview");
        var quote = new CharacterCareerComplexFormLearningQuote(selection.SourceId, selection.Name,
            selection.Book, selection.Page, 5, [], 5, 20, 15, 6, 1, 12m, false, "<complexform />");
        LastComplexFormReview = new(screen, new(command, quote, "preview"));
        return new(CharacterCareerComplexFormLearningOutcome.Available, LastComplexFormReview);
    }

    internal void CancelCareerComplexFormLearning(CareerComplexFormLearningReview review)
        => ComplexFormCancellations.Add(review);

    internal async Task<CareerComplexFormLearningResolution?> ConfirmCareerComplexFormLearningAsync(
        CareerComplexFormLearningReview review, Func<bool> currentPage, CancellationToken token)
    {
        ComplexFormConfirmations.Add(review);
        if (CommitComplexFormBeforeWaiting)
        {
            ComplexFormPending = new();
            Current = Current with { Revision = Current.Revision + 1 };
        }
        await WaitForLearningResponseAsync(token);
        if (ReturnPendingComplexForm)
            return new(CareerComplexFormLearningStatus.Pending, Current, ComplexFormPending = new());
        if (SaveComplexFormAndHoldReload) return SavedComplexFormAndHoldReload(review);
        return new(CareerComplexFormLearningStatus.NotApplied, Current, null);
    }

    private CareerComplexFormLearningResolution SavedComplexFormAndHoldReload(CareerComplexFormLearningReview review)
    {
        Current = Current with { Revision = Current.Revision + 1 };
        HeldComplexFormReload = PauseLearningResponse();
        return new(CareerComplexFormLearningStatus.Saved, Current, null,
            new(review.Preview.Command with { ExplicitlyConfirmed = true }, review.Preview.Quote,
                "command", Guid.NewGuid(), Guid.NewGuid(), Current.Revision, "after", "previous", "receipt"));
    }

    internal Task<CareerComplexFormLearningResolution?> RecoverCareerComplexFormLearningAsync(
        CareerComplexFormLearningScreen screen, Func<bool> currentPage, CancellationToken token)
    {
        if (currentPage() && IsCareerSocialEntryCurrent(screen.Entry) && !token.IsCancellationRequested)
        {
            ComplexFormRecoveries.Add(screen.Entry);
            if (SaveComplexFormAndHoldReload && ComplexFormPending is not null)
            {
                ComplexFormPending = null;
                return Task.FromResult<CareerComplexFormLearningResolution?>(SavedComplexFormAndHoldReload(LastComplexFormReview!));
            }
        }
        return Task.FromResult<CareerComplexFormLearningResolution?>(null);
    }
}
