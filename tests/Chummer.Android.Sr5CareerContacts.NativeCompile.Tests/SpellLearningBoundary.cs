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
    internal List<CareerSocialEntry> SpellReads { get; } = [];
    internal List<CancellationToken> SpellReadTokens { get; } = [];
    internal Queue<Task<CareerSpellLearningScreen?>> SpellReadResponses { get; } = [];

    internal bool IsCareerSpellLearningIdentityCurrent(CareerSocialEntry entry)
        // Selection identity survives a revision change; an issued screen does not.
        => entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;

    internal TaskCompletionSource? HeldSpellReload { get; private set; }
    internal bool SaveSpellAndHoldReload { get; set; }
    internal int SpellReadFailures { get; set; }

    internal async Task<CareerSpellLearningScreen?> LoadCareerSpellLearningAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage() || !IsCareerSocialEntryCurrent(entry) || token.IsCancellationRequested) return null;
        SpellReads.Add(entry);
        SpellReadTokens.Add(token);
        // Deliberately allow an uncooperative read to finish after cancellation or departure.
        if (SpellReadResponses.TryDequeue(out var response)) return await response;
        await WaitForLearningResponseAsync(token);
        if (SpellReadFailures > 0)
        {
            SpellReadFailures--;
            throw new IOException("Unavailable source list");
        }
        return new(entry, null, SpellCatalog);
    }

    internal async Task<CareerSpellLearningPreviewState?> PreviewCareerSpellLearningAsync(
        CareerSpellLearningScreen screen, CharacterCareerSpellLearningCatalogEntry selection,
        DateTime expenseDateLocal, Func<bool> currentPage, CancellationToken token)
    {
        SpellPreviews.Add((screen, selection, expenseDateLocal));
        await WaitForLearningResponseAsync(token);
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
        return new(CharacterCareerSpellLearningOutcome.Available, LastSpellReview);
    }

    internal void CancelCareerSpellLearning(CareerSpellLearningReview review)
        => SpellCancellations.Add(review);

    internal async Task<CareerSpellLearningResolution?> ConfirmCareerSpellLearningAsync(
        CareerSpellLearningReview review, Func<bool> currentPage, CancellationToken token)
    {
        SpellConfirmations.Add(review);
        await WaitForLearningResponseAsync(token);
        if (SaveSpellAndHoldReload) return SavedSpellAndHoldReload(review);
        return new(CareerSpellLearningStatus.NotApplied, Current, null);
    }

    private CareerSpellLearningResolution SavedSpellAndHoldReload(CareerSpellLearningReview review)
    {
        Current = Current with { Revision = Current.Revision + 1 };
        HeldSpellReload = PauseLearningResponse();
        return new(CareerSpellLearningStatus.Saved, Current, null,
            new(review.Preview.Command with { ExplicitlyConfirmed = true }, review.Preview.Quote,
                "command", Guid.NewGuid(), Guid.NewGuid(), Current.Revision, "after", "previous", "receipt"));
    }

    internal Task<CareerSpellLearningResolution?> RecoverCareerSpellLearningAsync(
        CareerSpellLearningScreen screen, Func<bool> currentPage, CancellationToken token)
        => Task.FromResult<CareerSpellLearningResolution?>(null);
}
