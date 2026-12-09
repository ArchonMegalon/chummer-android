using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Run.Contracts.Completion;

internal static partial class AfterRunAuthorityHarness
{
    private static void AssertQualityChoice8537(CharacterCreationCompletionReviewInputs inputs,
        CompletionQualityBundleSelection selection, CompletionQualityBundleQuote quote,
        CompletionRoundRequest open, CompletionRoundRequest paid, CompletionRoundRequest confirmation,
        CompletionRoundResponse response)
    {
        var originals = inputs.Lifestyles.Qualities.SelectedOptionIds.ToHashSet(StringComparer.Ordinal);
        var options = inputs.Lifestyles.Qualities.Authority.Options.Select(q => new CompletionQualityChoiceOption(
            q.OptionId, q.Name, q.Type.ToString(), q.Rating, q.KarmaCost, q.FollowUpChoiceLabel,
            originals.Contains(q.OptionId), q.IsSelectable && q.EligibilityIsExact)).ToArray();
        var status = new CompletionQualityBundleStatus(0, "awaiting-confirmation", DateTimeOffset.UtcNow.AddHours(1), selection, quote);
        var snapshot = new NativeCompletionQualitySnapshot("test-display", status, options, false);
        var draft = new CompletionQualityChoiceDraft(snapshot);
        Require(draft.CanConfirm && draft.MatchesQuote, "An unchanged real Core quote should remain reviewable.");
        var negative = options.First(q => q.Type == "Negative" && q.Selectable && !q.Original
            && !selection.SelectedOptionIds.Contains(q.Id));
        Require(draft.Choose(negative.Id, true) && !draft.CanConfirm
            && !draft.Selection.AcceptedNegativeOptionIds.Contains(negative.Id),
            "Choosing a negative Quality must invalidate the prior quote without granting consent.");
        Require(draft.AcceptNegative(negative.Id, true)
            && draft.Selection.AcceptedNegativeOptionIds.SequenceEqual(new[] { negative.Id })
            && !draft.CanConfirm, "Player consent still requires a new Core quote.");
        Require(draft.Choose(negative.Id, false) && draft.Choose(negative.Id, true)
            && draft.Selection.AcceptedNegativeOptionIds.Count == 0,
            "Removing and reselecting a negative must not reuse the old consent.");
        Require(draft.Skip() && draft.Selection.Mode == "skip"
            && draft.Selection.SelectedOptionIds.ToHashSet(StringComparer.Ordinal).SetEquals(originals)
            && draft.Selection.RemovedOriginalOptionIds.Count == 0 && draft.Selection.AcceptedNegativeOptionIds.Count == 0,
            "Skip must retain exactly the existing qualities and clear new disadvantages.");
        Require(!draft.Choose("unobserved-quality", true), "The native editor admitted an unknown option.");
        foreach (var unavailable in new[] { snapshot with { PendingCommand = true },
            snapshot with { Status = status with { State = "confirmed" } },
            snapshot with { Status = status with { ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1) } } })
        {
            var blocked = new CompletionQualityChoiceDraft(unavailable);
            Require(!blocked.CanConfirm && !blocked.Choose(negative.Id, true) && !blocked.Skip()
                && !blocked.AcceptNegative(negative.Id, true), "Pending/confirmed/expired decisions remain editable.");
        }
        var positive = options.First(q => q.Type == "Positive" && q.Selectable && !q.Original);
        var retainedSelection = selection with { Mode = "custom", SelectedOptionIds = [positive.Id],
            RemovedOriginalOptionIds = [], AcceptedNegativeOptionIds = [] };
        var retained = new CompletionQualityChoiceDraft(snapshot with
        {
            Status = status with { Selection = retainedSelection },
            Options = options.Select(q => q with { Original = q.Id == positive.Id }).ToArray()
        });
        Require(retained.Choose(positive.Id, false)
            && retained.Selection.RemovedOriginalOptionIds.SequenceEqual(new[] { positive.Id })
            && retainedSelection.SelectedOptionIds.SequenceEqual(new[] { positive.Id }),
            "Explicit removal must be recorded without mutating the received selection.");
        Console.WriteLine("PASS native quality draft: explicit negative consent, exact skip/removal, changed-quote and pending/expiry refusal");

        // This is acknowledged comparison metadata, not a forged native campaign
        // or transport result. The production helper must match the exact digest.
        var custody = new CompletionRoundCustody("quality-owner", "quality-authority", 0, open.Open!.Selection.WorkspaceId,
            1, 1, inputs.SnapshotDigest, "test-scope", open, paid)
        {
            Quality = new(response.QualityBundle!.Revision, response.DeadlineUtc!.Value,
                response.QualityBundle.ExpiresUtc, response.QualityBundle.Selection!, quote.ReviewDigest, true, true,
                response.QualityBundle.LastOperation, [confirmation.Quality!.OperationId], null)
        };
        var reconstructed = CreationCompletionCustodyJournal.ConfirmedQualityCommand(custody);
        Require(reconstructed is not null && CharacterCreationFinalizationDigest.Compute(reconstructed)
            == CharacterCreationFinalizationDigest.Compute(confirmation),
            "Cold comparison did not reconstruct the exact acknowledged confirmation.");
        Require(CreationCompletionCustodyJournal.ConfirmedQualityCommand(custody with
            { Quality = custody.Quality with { LastOperation = custody.Quality.LastOperation! with { CommandDigest = new string('0', 64) } } }) is null,
            "Cold comparison accepted a foreign acknowledgement digest.");
        Console.WriteLine("PASS native confirmation comparison: exact retained command reconstructs; altered acknowledgement refused");
    }
}
