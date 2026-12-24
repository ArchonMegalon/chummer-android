using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal bool IsDrugDoseCurrent(CareerSocialEntry entry, bool revision = true)
        => State.Profile?.Created == true && IsBeforeRunEntryCurrent(entry, revision);

    private T WithDrugDoseOwner<T>(CareerSocialEntry entry, bool revision, Func<IOwnerContextLease, T> action)
    {
        if (!IsDrugDoseCurrent(entry, revision) || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
            || !owners.TryAcquire(entry.Owner, out var lease))
            throw new InvalidOperationException("Reopen the original saved runner and account.");
        using (lease)
        {
            if (lease.Stamp != entry.Owner || !IsDrugDoseCurrent(entry, revision))
                throw new InvalidOperationException("The runner changed. Reopen and review again.");
            return action(lease);
        }
    }

    internal Task<Sr5DrugDoseFrame?> LoadDrugDoseAsync(CareerSocialEntry entry, Func<bool> isPageCurrent,
        CancellationToken token)
        => WithWorkspaceActivationGateAsync<Sr5DrugDoseFrame?>(async () =>
        {
            if (!isPageCurrent() || !IsDrugDoseCurrent(entry)) return null;
            if (SupportsDrugDoseMutation)
            {
                var pending = await Task.Run(() => _drugDoseJournal!.Inspect(entry.Owner, entry.Runner.WorkspaceId), token);
                token.ThrowIfCancellationRequested();
                if (!isPageCurrent() || !IsDrugDoseCurrent(entry)) return null;
                if (pending is not null) return new Sr5DrugDoseFrame(entry, null, null) { Pending = pending };
            }
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
            Chummer.Application.Workspaces.WorkspaceStoredDocument? savedForReview = null;
            WorkspaceDrugDoseTime? clock = null;
            string? clockBlocker = null;
            if (SupportsDrugDoseMutation)
            {
                try
                {
                    var saved = await ReadDrugDoseSavedAsync(entry, token);
                    clock = Chummer.Application.Workspaces.WorkspaceDrugDoseLifecycle.Read(saved, entry.Owner.Owner)?.Time;
                    savedForReview = saved;
                }
                catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
                { clockBlocker = "The saved dose clock could not be verified. Reload the runner."; }
            }
#endif
            IReadOnlyList<Sr5SavedDrugDoseStatus> savedUses = [];
            string? savedUsesBlocker = null;
            if (Sr5DrugDoseReviewContract.SavedStatusAvailable)
            {
                try
                {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING && CHUMMER_CORE_DRUG_DOSE_REVIEW
                    // Use the same retained-rule observation as the clock. A refused
                    // read must never fall back to a sheet from a different source.
                    if (SupportsDrugDoseMutation && _drugDoseWorkspaces is Chummer.Application.Workspaces.IWorkspaceCurrentRuleEnvironmentReadCapability)
                    {
                        if (savedForReview is null) throw new InvalidOperationException("Saved dose history unavailable.");
                        savedUses = await Task.Run(() => Chummer.Application.Workspaces.WorkspaceDrugDoseLifecycle
                            .Project(savedForReview, entry.Owner.Owner).Select(dose => Sr5DrugDoseReviewContract.SavedStatus(dose, null)).ToArray(), token);
                    }
                    else
#endif
                    {
                        var sheet = await LoadBeforeRunSavedDoseSheetAsync(entry, isPageCurrent, token);
                        if (sheet is null) throw new InvalidOperationException("Saved sheet unavailable.");
                        savedUses = Sr5DrugDoseReviewContract.SavedStatuses(sheet);
                    }
                    token.ThrowIfCancellationRequested();
                    if (!isPageCurrent() || !IsDrugDoseCurrent(entry)) return null;
                }
                catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
                {
                    savedUsesBlocker = "Saved dose status could not be loaded. Reload saved doses and try again.";
                }
            }
            var frame = await Task.Run<Sr5DrugDoseFrame>(() =>
            {
                try
                {
                    if (_careerCustomDrugPurchases is null)
                        return new(entry, null, "The saved dose inventory is unavailable. Reopen the runner with its retained rules.");
                    var read = WithCustomDrugPurchaseOwner(entry, true, service => service.QueryCatalog(entry.Owner.Owner,
                        new(entry.Runner.WorkspaceId, entry.Runner.SavedRevision)));
                    var catalog = read.Catalog;
                    if (read.Outcome != CharacterCareerCustomDrugPurchaseOutcome.Available
                        || catalog is null || catalog.Snapshot.OwnerId != entry.Owner.Owner.NormalizedValue
                        || catalog.Snapshot.WorkspaceId != entry.Runner.WorkspaceId
                        || catalog.Snapshot.WorkspaceRevision != entry.Runner.ContentRevision)
                        return new(entry, null, "The saved dose inventory could not be read. Restore its recipe and retained rules, then reopen the runner.");
                    return new(entry, catalog, Sr5DrugDoseReviewContract.Available && _runContactWorkspaces is not null
                        ? null : Sr5DrugDoseReviewContract.Unavailable);
                }
                catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
                {
                    // A missing stock recipe must not hide an independently read saved use.
                    return new(entry, null, "The saved dose inventory could not be read. Restore its recipe and retained rules, then reopen the runner.");
                }
            }, token);
            token.ThrowIfCancellationRequested();
            return isPageCurrent() && IsDrugDoseCurrent(entry)
                ? frame with { SavedUses = savedUses, SavedUsesBlocker = savedUsesBlocker
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
                    , Clock = clock, ClockBlocker = clockBlocker
#endif
                } : null;
        }, token);

    internal async Task<Sr5DrugDoseReview> ReviewDrugDoseAsync(Sr5DrugDoseFrame frame,
        CharacterCareerCustomDrugPurchaseCatalogRow stack, CancellationToken token
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        , WorkspaceDrugDoseTime? time = null, WorkspaceDrugDoseTableRuling? ruling = null
#endif
        )
    {
        if (frame.Blocker is not null || !IsDrugDoseCurrent(frame.Entry)
            || frame.Catalog?.Rows.Any(row => ReferenceEquals(row, stack)) != true || !Sr5DrugDoseReviewContract.CanChoose(stack))
            throw new InvalidOperationException("Reload the saved inventory and choose one stack.");
        var request = Sr5DrugDoseReviewContract.Request(frame.Entry.Runner.WorkspaceId, frame.Entry.Runner.ContentRevision, stack.TargetDrugId
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
            , time, ruling
#endif
            )
            ?? throw new InvalidOperationException(Sr5DrugDoseReviewContract.Unavailable);
        var result = await Task.Run(() => WithDrugDoseOwner(frame.Entry, true, lease =>
        {
            return _runContactWorkspaces!.PreviewWizardMutation(_damageJournalOwnerAccessor!, frame.Entry.Owner, lease, request, token);
        }), token);
        token.ThrowIfCancellationRequested();
        if (!IsDrugDoseCurrent(frame.Entry)) throw new InvalidOperationException("The runner changed. Reload and review again.");
        return new Sr5DrugDoseReview(frame, stack, request, result);
    }
}
