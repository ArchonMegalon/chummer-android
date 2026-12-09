using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Contracts.Workspaces;
#endif

namespace Chummer.Android.Native;

internal sealed record CharacterPdfShareRequest(
    RunnerSessionCoordinator Issuer, CharacterOverviewState Display, long Epoch);

public sealed partial class RunnerSessionCoordinator
{
    private readonly IAndroidPdfShareService? _pdfShare;
    private long _pdfShareEpoch;

    internal CharacterPdfShareRequest CaptureCharacterPdfShare(CharacterOverviewState display)
    {
        var request = new CharacterPdfShareRequest(this, display, Volatile.Read(ref _pdfShareEpoch));
        if (!ReferenceEquals(display, State) || !IsCharacterPdfShareCurrent(request))
            throw new OperationCanceledException("The displayed character changed.");
        return request;
    }

    internal bool IsCharacterPdfShareCurrent(CharacterPdfShareRequest request)
        => ReferenceEquals(request.Issuer, this) && !_disposed
           && request.Epoch == Volatile.Read(ref _pdfShareEpoch)
           && request.Display.WorkspaceId is not null && request.Display.Profile is not null
           && request.Display.DisplayOwnerContext is { IsValid: true } owner
           && request.Display.Session.OwnerContext == owner
           && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
           && State.WorkspaceId == request.Display.WorkspaceId
           && State.ContentRevision == request.Display.ContentRevision
           && IsNativePersistenceOwnerCurrent(owner);

    internal async Task<bool> ShareCharacterPdfAsync(CharacterPdfShareRequest request,
        Func<bool> isPageCurrent, CancellationToken cancellationToken)
    {
        bool Current() => !cancellationToken.IsCancellationRequested
            && isPageCurrent() && IsCharacterPdfShareCurrent(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current()) throw new OperationCanceledException();
        if (_pdfShare is null || _client is not IOwnerBoundWorkspaceOutputClient output)
            throw new CharacterPdfShareException(CharacterPdfShareFailure.Unavailable,
                "Character PDF sharing is unavailable on this device.");
        try
        {
            // No presenter command: that path owns the print dialog and pending-output state.
            var result = await output.PrintAsync(request.Display.DisplayOwnerContext!.Value,
                request.Display.WorkspaceId!.Value, request.Display.ContentRevision, cancellationToken);
            if (!Current()) throw new OperationCanceledException();
            if (!result.Success || result.Value is not { } receipt)
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                throw new CharacterPdfShareException(CharacterPdfShareFailure.PreparationFailed,
                    "The current character sheet could not be prepared. Try again.")
                { PreparationRefusalProofMarker = CharacterPdfPreparationRefusalProofMarker(result) };
#else
                throw new CharacterPdfShareException(CharacterPdfShareFailure.PreparationFailed,
                    "The current character sheet could not be prepared. Try again.");
#endif
            if (receipt.Id != request.Display.WorkspaceId)
                throw new InvalidDataException("The character sheet belongs to another workspace.");
            string html = await Task.Run(() => CharacterPdfSharePolicy.DecodeHtml(receipt), cancellationToken);
            if (!Current()) throw new OperationCanceledException();
            // Acquire/use/dispose on the native handoff thread only, never across await.
            // This closes the concurrent owner-transition window around StartActivity.
            IDisposable? AcquireOwner()
            {
                if (!Current() || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
                    || !owners.TryAcquire(request.Display.DisplayOwnerContext.Value, out var lease)) return null;
                if (Current()) return lease;
                lease.Dispose();
                return null;
            }
            return await _pdfShare.ShareHtmlAsPdfAsync(html, Current, AcquireOwner, cancellationToken);
        }
        catch (InvalidOperationException error) when (!Current())
        {
            // The serialized output queue can observe an owner transition after
            // admission. Keep it a canceled export; never reacquire the new owner.
            throw new OperationCanceledException("The displayed character changed.", error, cancellationToken);
        }
    }

#if CHUMMER_API36_PROOF_INSTRUMENTATION
    // Reuses the existing PDF status surface only in the dedicated proof build.
    // Exact messages identify the two guards in ReadOriginalOutputAsync; all other
    // returned refusals come from its Core read. Never expose arbitrary error text.
    internal static string CharacterPdfPreparationRefusalProofMarker(CommandResult<WorkspacePrintReceipt> result)
    {
        string stage = "core-print";
        if (!result.Success && result.Value is null && result.Outcome == WorkspaceOperationOutcome.Conflict)
        {
            stage = result.Error switch
            {
                "The output revision changed. Reload before exporting." => "before-workspace-revision",
                "The output source changed while preparing it." => "after-workspace-document",
                _ => "core-print"
            };
        }
        string outcome = Enum.IsDefined(result.Outcome) ? result.Outcome.ToString() : "Unknown";
        return $"CHUMMER_PDF_PREPARE_REFUSED stage={stage} outcome={outcome} "
            + $"success={(result.Success ? "true" : "false")} value={(result.Value is not null ? "true" : "false")}";
    }
#endif
}
