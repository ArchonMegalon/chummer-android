using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

internal interface ISpecializationNativeHost
{
    Sr5CareerRunnerBinding Binding { get; }
    Guid LocalOwnerId { get; }
    long RunnerSelectionGeneration { get; }
    OwnerContextStamp? DisplayOwner { get; }
    bool TryAcquire(OwnerContextStamp expected, CharacterWorkspaceId workspace, out IDisposable? lease);
    Task RefreshAsync(CharacterWorkspaceId workspace, OwnerContextStamp owner, long selection, CancellationToken token);
}

internal sealed record SpecializationNativeOutcome(SpecializationJournalEntry? Journal,
    CharacterCareerSpecializationResult? Authority, bool CanAcknowledge, string Message);

internal sealed class Sr5CareerSpecializationDurableCoordinator(ICharacterCareerSpecializationService service,
    ISpecializationNativeHost host, Sr5CareerSpecializationJournal journal,
    OwnerContextStamp displayedOwner, CharacterWorkspaceId workspace)
{
    // A selected runner can be left and reselected without changing the saved
    // revision. Expire this page but keep its journal usable on a fresh page.
    private readonly long _issuedSelection = host.RunnerSelectionGeneration;
    private int _dispatchActive;
    internal Sr5CareerSpecializationJournal Journal => journal;
    internal bool IsCurrent
    {
        get
        {
            if (!TryAcquire(out var lease)) return false;
            lease!.Dispose(); return true;
        }
    }

    private bool TryAcquire(out IDisposable? lease)
    {
        lease = null;
        if (host.RunnerSelectionGeneration != _issuedSelection || host.DisplayOwner != displayedOwner
            || host.LocalOwnerId == Guid.Empty) return false;
        var b = host.Binding;
        if (b.WorkspaceId != workspace || b.IsDirty || !string.IsNullOrEmpty(b.Error)
            || b.ContentRevision <= 0 || b.ContentRevision != b.SavedRevision
            || !Sr5CareerWizardCatalog.IsSr5CareerRunner(b.Created, b.GameEdition)) return false;

        bool current = host.TryAcquire(displayedOwner, workspace, out var acquired);
        try
        {
            if (!current || acquired is null || host.RunnerSelectionGeneration != _issuedSelection)
                return false;
            lease = acquired;
            return true;
        }
        finally
        {
            if (lease is null) acquired?.Dispose();
        }
    }

    private void RequireCurrent()
    {
        if (!TryAcquire(out var lease)) throw new InvalidOperationException("Reopen this runner before continuing.");
        lease!.Dispose();
    }
    private bool Owns(SpecializationJournalEntry entry)
        => entry.IsValid() && entry.LocalOwnerId == host.LocalOwnerId
            && entry.Command.Request.WorkspaceId == workspace
            && CharacterCareerSpecializationTransaction.MatchesOwner(displayedOwner.Owner, entry.Command.Binding);

    // Catalog and price reads are synchronous. Leaving the page must release the
    // action gate even if a read has already started. Never detach journal or purchase work.
    private static async Task<T> ReadForPageAsync<T>(Func<T> read, CancellationToken token)
    {
        var pending = Task.Run(read, token);
        try
        {
            var result = await pending.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = pending.ContinueWith(static failed => { _ = failed.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    internal async Task<CharacterCareerSpecializationCatalog?> ReadAsync(CancellationToken token = default)
    {
        RequireCurrent();
        var read = await ReadForPageAsync(() => service.Read(displayedOwner, workspace), token).ConfigureAwait(false);
        RequireCurrent();
        if (read.Outcome != CharacterCareerSpecializationOutcome.Available || read.Catalog is not { } catalog)
            return null;
        return IsCatalogCurrent(catalog) ? catalog : null;
    }

    internal bool IsCatalogCurrent(CharacterCareerSpecializationCatalog catalog)
        => IsCurrent && catalog.Binding.WorkspaceId == workspace
            && CharacterCareerSpecializationTransaction.MatchesOwner(displayedOwner.Owner, catalog.Binding)
            && catalog.Binding.OwnerAuthorityInstanceId == displayedOwner.AuthorityInstanceId
            && catalog.Binding.OwnerTransitionRevision == displayedOwner.TransitionRevision
            && catalog.Binding.ContentRevision == host.Binding.ContentRevision
            && catalog.Binding.SavedRevision == host.Binding.SavedRevision;

    internal async Task<CharacterCareerSpecializationCommand?> PreviewAsync(CharacterCareerSpecializationCatalog catalog,
        CharacterCareerSkillIdentity identity, CharacterCareerSkillSpecializationSelection selection,
        CancellationToken token = default)
    {
        RequireCurrent();
        DateTime now = DateTime.Now;
        var request = new CharacterCareerSpecializationRequest(workspace, Guid.NewGuid(), identity, selection,
            Guid.NewGuid(), Guid.NewGuid(), new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second,
                DateTimeKind.Unspecified));
        var result = await ReadForPageAsync(() => service.Preview(displayedOwner, catalog.Binding, request), token).ConfigureAwait(false);
        RequireCurrent();
        return result.Outcome == CharacterCareerSpecializationOutcome.Available && result.Command is { } preview
            && !preview.ExplicitlyConfirmed && CharacterCareerSpecializationTransaction.Same(preview.Request, request)
            && CharacterCareerSpecializationTransaction.Same(preview.Binding, catalog.Binding)
            ? preview : null;
    }

    private bool PreviewCurrent(CharacterCareerSpecializationCommand preview)
        => IsCurrent && preview.Binding.WorkspaceId == workspace
            && preview.Binding.ContentRevision == host.Binding.ContentRevision
            && preview.Binding.SavedRevision == host.Binding.SavedRevision
            && preview.Binding.OwnerAuthorityInstanceId == displayedOwner.AuthorityInstanceId
            && preview.Binding.OwnerTransitionRevision == displayedOwner.TransitionRevision
            && CharacterCareerSpecializationTransaction.MatchesOwner(displayedOwner.Owner, preview.Binding);

    private void RequirePreviewCurrent(CharacterCareerSpecializationCommand preview)
    {
        if (!PreviewCurrent(preview)) throw new InvalidOperationException("The reviewed runner changed. Check the original purchase result.");
    }

    internal async Task<SpecializationNativeOutcome> ConfirmAndCommitAsync(CharacterCareerSpecializationCommand preview,
        Func<bool> pageCurrent, CancellationToken token = default)
    {
        if (Interlocked.CompareExchange(ref _dispatchActive, 1, 0) != 0)
            return Unknown(null, "This purchase is already being checked.");
        try
        {
            token.ThrowIfCancellationRequested();
            if (!pageCurrent() || !PreviewCurrent(preview))
                return Unknown(null, "Reopen this runner before confirming.");
            // An admitted confirmation survives page departure. It is still bound
            // to the original owner, runner and reviewed revision after every wait.
            return await Task.Run(() => ConfirmAndCommitCoreAsync(preview)).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _dispatchActive, 0); }
    }

    private async Task<SpecializationNativeOutcome> ConfirmAndCommitCoreAsync(CharacterCareerSpecializationCommand preview)
    {
        CancellationToken token = CancellationToken.None;
        SpecializationJournalEntry? pending = null;
        try
        {
            if (!journal.TryRead(out var acknowledged, out string previousBlocker)) return Unknown(null, previousBlocker);
            if (acknowledged is not null)
            {
                if (acknowledged.Phase != SpecializationJournalPhase.Acknowledged
                    || acknowledged.LocalOwnerId != host.LocalOwnerId
                    || !CharacterCareerSpecializationTransaction.MatchesOwner(displayedOwner.Owner, acknowledged.Command.Binding))
                    return Unknown(acknowledged, "Check the previous purchase before confirming another.");
                var prior = acknowledged.Command;
                var proof = await Task.Run(() => service.Lookup(displayedOwner, prior.Binding.OwnerId,
                    prior.Binding.TrustedLocalOwner, prior.Request.WorkspaceId, prior.Request.OperationId,
                    acknowledged.CommandDigest, prior.Binding.IncarnationId, prior.Binding.SlotGeneration), token).ConfigureAwait(false);
                if (!AcknowledgedOriginalConfirmed(acknowledged, proof)) return Unknown(acknowledged, "The previous purchase could not be verified.");
            }
            if (!PreviewCurrent(preview) || !TryAcquire(out var nativeLease)) return Unknown(null, "Reopen this runner before confirming.");
            using (nativeLease)
            {
                var b = host.Binding;
                if (preview.Binding.ContentRevision != b.ContentRevision
                    || preview.Binding.SavedRevision != b.SavedRevision
                    || preview.Binding.WorkspaceId != workspace
                    || preview.Binding.OwnerAuthorityInstanceId != displayedOwner.AuthorityInstanceId
                    || preview.Binding.OwnerTransitionRevision != displayedOwner.TransitionRevision
                    || !CharacterCareerSpecializationTransaction.MatchesOwner(displayedOwner.Owner, preview.Binding))
                    return Unknown(null, "The runner changed. Review a new quote.");
                // Confirm is Core's exact issued-preview check. Persist all of its bytes before dispatch.
                var confirmed = service.Confirm(preview);
                if (!journal.TryBegin(confirmed, host.LocalOwnerId, out pending, out string blocker, acknowledged))
                    return Unknown(null, blocker);
            }
            using (await journal.AcquireApplyingAsync(pending!, token).ConfigureAwait(false))
            {
                RequirePreviewCurrent(preview);
                if (!Owns(pending!)) return Unknown(pending, "The original purchase owner changed. Check its saved result.");
                // Exactly one Commit invocation for this successfully created journal ticket.
                // Exceptions, cancellation and missing responses all continue through original Lookup.
                try
                {
                    await Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        RequirePreviewCurrent(preview);
                        if (!Owns(pending!)) throw new InvalidOperationException("The original purchase owner changed.");
                        return service.Commit(displayedOwner, pending!.Command, token);
                    }, token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { }
            }
            return await ResolveAsync(token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return Unknown(pending, pending is null
            ? "The purchase could not be started. Check any saved result before reviewing it again."
            : "The purchase could not be verified. Its saved record has been kept; use Check result."); }
    }

    internal Task<SpecializationNativeOutcome> ResolveAsync(CancellationToken token = default, Func<bool>? pageCurrent = null)
        => Task.Run(() => ResolveCoreAsync(token, pageCurrent), token);

    private async Task<SpecializationNativeOutcome> ResolveCoreAsync(CancellationToken token, Func<bool>? pageCurrent)
    {
        if (token.IsCancellationRequested || pageCurrent?.Invoke() == false)
            return Unknown(null, "The purchase record was kept for recovery.");
        if (!journal.TryRead(out var entry, out string blocker)) return Unknown(null, blocker);
        if (entry is null || entry.Phase == SpecializationJournalPhase.Acknowledged)
            return Unknown(entry, "There is no purchase awaiting acknowledgement.");
        if (!IsCurrent || !Owns(entry)) return Unknown(entry, "Open the original runner with the same account to check this purchase.");
        // Publication may have survived a crash before the shared owner reservation.
        // Restore only that exact command's custody; recovery still only looks it up.
        if (entry.Phase == SpecializationJournalPhase.Applying
            && !journal.TryEnsureApplyingOwner(entry, out blocker)) return Unknown(entry, blocker);
        var c = entry.Command;
        CharacterCareerSpecializationResult result;
        try
        {
            result = await Task.Run(() => service.Lookup(displayedOwner, c.Binding.OwnerId, c.Binding.TrustedLocalOwner,
                c.Request.WorkspaceId, c.Request.OperationId, entry.CommandDigest,
                c.Binding.IncarnationId, c.Binding.SlotGeneration), token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return Unknown(entry, "The original purchase could not be checked. Its record is still protected."); }
        if (token.IsCancellationRequested || pageCurrent?.Invoke() == false || !IsCurrent || !Owns(entry))
            return Unknown(entry, "The page, runner or account changed while checking the purchase.");
        if (!IsTerminal(entry, result)) return new(entry, result, false, result.Outcome switch
        {
            CharacterCareerSpecializationOutcome.NotFound => "No result has been found yet. This does not mean the purchase can be repeated.",
            CharacterCareerSpecializationOutcome.Pending => "The original purchase is still unresolved. Its record is protected.",
            _ => "The original purchase could not be verified for this runner. Its record is protected."
        });
        if (!TryAcquire(out var lease)) return Unknown(entry, "Reopen the original runner to finish checking its result.");
        using (lease)
            if (!journal.TryResolve(entry, result, out entry, out blocker)) return Unknown(entry, blocker);
        // A later unrelated save does not invalidate an original receipt. Refresh only after
        // Core authority, and never write character XML from a page/receipt callback.
        try { await host.RefreshAsync(workspace, displayedOwner, _issuedSelection, token).ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException)
        { return Unknown(entry, "The purchase result is saved. Reopen the runner to acknowledge it."); }
        return new(entry, result, IsCurrent, result.Outcome == CharacterCareerSpecializationOutcome.NeverApplied
            ? "The original purchase was safely canceled and was never charged. Acknowledge this result before reviewing another purchase."
            : result.Outcome == CharacterCareerSpecializationOutcome.Rejected
                ? "The purchase was rejected without changing the runner. Acknowledge this result before reviewing a new purchase."
                : "The specialization and Karma expense are saved. Acknowledge this result to continue.");
    }

    internal Task<SpecializationNativeOutcome> ExcludeUnadmittedAsync(Func<bool> pageCurrent,
        CancellationToken token = default)
        => Task.Run(() => ExcludeUnadmittedCoreAsync(pageCurrent, token), token);

    private async Task<SpecializationNativeOutcome> ExcludeUnadmittedCoreAsync(Func<bool> pageCurrent,
        CancellationToken token)
    {
        if (!pageCurrent() || !IsCurrent || !journal.TryRead(out var entry, out string blocker)
            || entry is null || !Owns(entry) || entry.Phase != SpecializationJournalPhase.Applying)
            return Unknown(null, "This purchase cannot be canceled here. Check its original result.");
        using (await journal.AcquireApplyingAsync(entry, token).ConfigureAwait(false))
        {
            if (!pageCurrent()) return Unknown(entry, "The purchase record was kept.");
            RequireCurrent();
            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!pageCurrent()) throw new OperationCanceledException();
                    RequireCurrent();
                    return service.CancelUnadmittedOriginal(displayedOwner, entry.Command, token);
                }, token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        return await ResolveAsync(token, pageCurrent).ConfigureAwait(false);
    }

    internal Task<bool> AcknowledgeAsync(Func<bool> pageCurrent, CancellationToken token = default)
        => Task.Run(() => AcknowledgeCoreAsync(pageCurrent, token), token);

    private async Task<bool> AcknowledgeCoreAsync(Func<bool> pageCurrent, CancellationToken token)
    {
        // Never acknowledge on cached or UI-authored receipt fields.
        if (!pageCurrent() || !IsCurrent) return false;
        var resolved = await ResolveAsync(token, pageCurrent).ConfigureAwait(false);
        if (!resolved.CanAcknowledge || resolved.Journal is null || !pageCurrent() || !TryAcquire(out var lease)) return false;
        using (lease) return journal.TryAcknowledge(resolved.Journal, out _);
    }
    internal Task<bool> AbandonLegacyReviewAsync(Sr5CareerSpecializationCheckpoint expected, Func<bool> pageCurrent)
        => Task.Run(() => pageCurrent() && AbandonLegacyReview(expected));

    internal bool AbandonLegacyReview(Sr5CareerSpecializationCheckpoint expected)
    {
        if (!TryAcquire(out var lease)) return false;
        using (lease) return journal.TryAbandonLegacyReview(expected, host.LocalOwnerId, host.Binding, out _);
    }
    internal static bool IsTerminal(SpecializationJournalEntry entry, CharacterCareerSpecializationResult result)
    {
        var c = entry.Command;
        if (!entry.IsValid() || result.OriginalLocation != CharacterCareerSpecializationOriginalLocation.LiveOriginal
            || !CharacterCareerSpecializationTransaction.MatchesOriginal(c, result.Original)) return false;
        if (result.Outcome == CharacterCareerSpecializationOutcome.NeverApplied)
            return result.Receipt is null && result.Original!.Outcome == CharacterCareerSpecializationOutcome.NeverApplied;
        if (result.Receipt is not { } receipt || !CharacterCareerSpecializationTransaction.IsCoherent(receipt)
            || receipt.CommandDigest != entry.CommandDigest
            || !CharacterCareerSpecializationTransaction.Same(receipt.Command, c)
            || !CharacterCareerSpecializationTransaction.Same(result.Original, CharacterCareerSpecializationTransaction.Original(receipt)))
            return false;
        if (result.Outcome == CharacterCareerSpecializationOutcome.Rejected)
            return receipt.Outcome == CharacterCareerSpecializationOutcome.Rejected
                && receipt.CommittedRevision is null && result.CurrentRevision >= receipt.RecordedRevision;
        return result.Outcome is CharacterCareerSpecializationOutcome.Applied or CharacterCareerSpecializationOutcome.Recorded
            && receipt.Outcome == CharacterCareerSpecializationOutcome.Applied
            && result.CurrentRevision >= receipt.CommittedRevision;
    }
    private static bool AcknowledgedOriginalConfirmed(SpecializationJournalEntry entry, CharacterCareerSpecializationResult result)
    {
        if (entry.Phase != SpecializationJournalPhase.Acknowledged) return false;
        if (result.OriginalLocation == CharacterCareerSpecializationOriginalLocation.LiveOriginal)
            return IsTerminal(entry, result);
        // Completed history can outlive deletion/reimport. It only permits a new,
        // explicitly reviewed operation, never a claim about today's runner or replay.
        return entry.IsValid() && result.Receipt is null
            && result.OriginalLocation is CharacterCareerSpecializationOriginalLocation.Missing
                or CharacterCareerSpecializationOriginalLocation.DifferentIncarnation
            && CharacterCareerSpecializationTransaction.MatchesOriginal(entry.Command, result.Original)
            && entry.Resolution == result.Original!.Outcome
            && (result.Outcome == CharacterCareerSpecializationOutcome.Recorded
                    && result.Original.Outcome == CharacterCareerSpecializationOutcome.Applied
                || result.Outcome == CharacterCareerSpecializationOutcome.Rejected
                    && result.Original.Outcome == CharacterCareerSpecializationOutcome.Rejected
                || result.Outcome == CharacterCareerSpecializationOutcome.NeverApplied
                    && result.Original.Outcome == CharacterCareerSpecializationOutcome.NeverApplied);
    }
    private static SpecializationNativeOutcome Unknown(SpecializationJournalEntry? entry, string message)
        => new(entry, null, false,
            new[] { "owner", "CAS", "domain", "lease", "checkpoint" }.Any(word => message.Contains(word, StringComparison.OrdinalIgnoreCase))
                ? "Another saved action is waiting to finish. Check its result before starting this purchase." : message);
}
