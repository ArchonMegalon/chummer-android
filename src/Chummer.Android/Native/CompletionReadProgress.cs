using System.Globalization;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

internal enum CompletionRoundPhase { Observe, Propose, CoreEvaluate, Compare, Queued, Waiting, Reconciling }

// Native display events, not transport contracts. Assign Sequence at the source,
// before UI dispatch; preserve it for duplicate delivery within this analysis.
// Round is the current round, never a count of polling attempts or time spent waiting.
// Set ServerQueueAdmitted only after a real admitted server status has been verified.
internal readonly record struct CompletionRoundProgress(
    CompletionRoundPhase Phase, int Round, long Sequence, bool ServerQueueAdmitted = false);

/// <summary>UI-thread projection for deterministic stages or repeated, unbounded rounds.</summary>
internal sealed class CompletionReadProgress
{
    public CompletionAnalysisProgress? Deterministic { get; private set; }
    public CompletionRoundProgress? RoundProgress { get; private set; }
    public int? TotalRounds => null;
    public TimeSpan? EstimatedRemaining => null;
    public double? Fraction => RoundProgress is null && Deterministic is { TotalStages: > 0 } status
        ? (double)status.CompletedStages / status.TotalStages : null;
    public bool IsAnalyzing => RoundProgress is not { Phase: CompletionRoundPhase.Queued
        or CompletionRoundPhase.Waiting or CompletionRoundPhase.Reconciling };

    public CompletionReadProgress(CompletionAnalysisProgress initial) => Deterministic = initial;

    public CompletionReadProgress(CompletionRoundProgress initial)
    {
        if (!TryReport(initial)) throw new ArgumentException("Invalid progress state.", nameof(initial));
    }

    // Only the owner of the verified proposal can make this handoff. Reports
    // already queued by transport cannot switch the display back to waiting.
    private bool _reviewingProposal;

    public void BeginProposalReview()
    {
        if (RoundProgress is null) throw new InvalidOperationException("No hosted round is active.");
        RoundProgress = null;
        _reviewingProposal = true;
        Deterministic = new(CompletionAnalysisStage.PreparingReview, 0, 2);
    }

    public bool TryReport(CompletionAnalysisProgress status)
    {
        if (RoundProgress is not null || Deterministic is not { } previous
            || status.TotalStages <= 0 || status.TotalStages != previous.TotalStages
            || status.CompletedStages < previous.CompletedStages
            || status.CompletedStages == previous.CompletedStages && (int)status.Stage < (int)previous.Stage
            || status.CompletedStages < 0 || status.CompletedStages > status.TotalStages
            || !Enum.IsDefined(status.Stage)) return false;
        Deterministic = status;
        return true;
    }

    public bool TryReport(CompletionRoundProgress status)
    {
        if (_reviewingProposal || !Enum.IsDefined(status.Phase) || status.Round < 0 || status.Sequence < 0
            || status.Phase is (CompletionRoundPhase.Observe or CompletionRoundPhase.Propose
                or CompletionRoundPhase.CoreEvaluate or CompletionRoundPhase.Compare) && status.Round == 0
            || status.Phase == CompletionRoundPhase.Queued && !status.ServerQueueAdmitted
            || status.Phase is (CompletionRoundPhase.Queued or CompletionRoundPhase.Waiting
                or CompletionRoundPhase.Reconciling) && status.Round != (RoundProgress?.Round ?? 0)
            || RoundProgress is { } previous && (status.Sequence <= previous.Sequence
                || status.Round < previous.Round)) return false;
        // Phase order is intentionally unrestricted: Core evaluation and comparison
        // can repeat within a round. Sequence rejects delayed or duplicate callbacks.
        RoundProgress = status;
        Deterministic = null;
        return true;
    }

    public string CountText => RoundProgress is { } round
        ? round.Round == 0 ? Copy("Unknown", "Total rounds and remaining time unknown.")
            : string.Format(CultureInfo.CurrentUICulture,
                Copy("Round", "Current round: {0}. Total rounds and remaining time unknown."), round.Round)
        : Deterministic is { } status ? string.Format(CultureInfo.CurrentUICulture,
            CreationAllocationStrings.Get("Completion.Progress.Count",
                "Analysis stages completed: {0} of {1}. Stage count, not a time estimate."),
            status.CompletedStages, status.TotalStages) : string.Empty;

    public static string PhaseText(CompletionRoundPhase phase) => Copy(phase.ToString(), phase switch
    {
        CompletionRoundPhase.Observe => "Reviewing the current choices…",
        CompletionRoundPhase.Propose => "Preparing a suggestion…",
        CompletionRoundPhase.CoreEvaluate => "Checking the suggestion with Core…",
        CompletionRoundPhase.Compare => "Comparing checked suggestions…",
        CompletionRoundPhase.Queued => "Queued by the service. Waiting to start…",
        CompletionRoundPhase.Waiting => "Waiting for the review result. You can leave and reopen this page to check it. Remaining time is unknown.",
        CompletionRoundPhase.Reconciling => "Checking the request status…",
        _ => "Checking progress…"
    });

    private static string Copy(string key, string fallback)
        => CreationAllocationStrings.Get("Completion.Progress.Round." + key, fallback);
}
