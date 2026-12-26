using Chummer.Presentation.Overview;
using Chummer.Presentation;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    private CharacterOverviewState? _sourceRecoveryDisplay;

    private bool IsSourceRecoveryRunner(CharacterOverviewState display)
        => _sourceRecoveryDisplay is { } original && original.DisplayOwnerContext is { IsValid: true } owner
            && !owner.Owner.IsLocalSingleUser
            && display.DisplayOwnerContext == original.DisplayOwnerContext
            && display.Session.OwnerContext == original.DisplayOwnerContext
            && original.WorkspaceId is not null && display.WorkspaceId == original.WorkspaceId
            && display.CreationWizard?.BuildMethod == original.CreationWizard?.BuildMethod
            && Supports(display);

    private void RenderSourceRecovery(long appearance, long render)
    {
        if (!_blockers.Any(code => code is "completion.android.source-sync-required"
                or "completion.android.selection-unavailable")) return;
        // Render before the quality/pending branches: those can return without AddBlockers.
        string message = _blockers.Contains("completion.android.source-sync-required")
            ? Copy("Ai.SourceSyncRequired", "Finish could not verify the same saved runner and rules on this device and chummer.run. Synchronize this runner together with its enabled rules, settings and amends, then return for a fresh review. Your character has not been changed.")
            : Copy("Ai.SelectionUnavailable", "The current online runner could not be verified. Check your connection and refresh online runners. If its online copy is missing or older, save and synchronize this runner. Nothing has been changed.");
        var explanation = NativeTheme.Body(message, NativeTheme.Danger);
        explanation.AutomationId = "completion-source-mismatch";
        _body.Add(explanation);
        AddAction(_footer, Copy("Ai.OpenSourceSync", "Synchronize this runner and rules"),
            "creation-completion-source-sync", async () =>
            {
                if (!SourceRecoveryCurrent(appearance) || _display is not { } display) return;
                _sourceRecoveryDisplay = display;
                await Navigation.PushAsync(new CreationCompletionSourceRecoveryPage(Coordinator, display));
            }, appearance, render, SourceRecoveryCurrent(appearance));
    }

    private bool SourceRecoveryCurrent(long appearance)
        => !_busy && !_confirming && !_applyStarted && Suggestions.Pending is null && !Suggestions.Recovering
            && IsCurrentPage(appearance) && _display is { } display
            && display.DisplayOwnerContext is { IsValid: true } owner && !owner.Owner.IsLocalSingleUser
            && Coordinator.Account is { IsLinked: true, IsLoading: false, IsPending: false }
            && Coordinator.IsCreationFinalizationDisplayCurrent(display);
}

public sealed partial class RunnerSessionCoordinator
{
    private async Task<WorkspaceContinuationExport?> ReadSynchronizedCompletionAsync(
        OwnerContextStamp owner, CharacterWorkspaceId workspace, AndroidWorkspaceContinuationItem selected, CancellationToken ct)
    {
        if (_ruleEnvironments is null || selected.RuleEnvironment is null) return null;
        try
        {
            using var local = await _ruleEnvironments.ExportAsync(owner, workspace, ct).ConfigureAwait(false);
            return CompletionSourceMatches(owner, selected, local) ? local.Continuation : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException) { return null; }
    }

    // Transport identity only. The caller separately admits the signed roster,
    // original owner/session, saved revisions and freshly captured Core inputs.
    internal static bool CompletionSourceMatches(OwnerContextStamp owner, AndroidWorkspaceContinuationItem selected,
        WorkspaceRuleEnvironmentExport local)
        => owner.IsValid && !owner.Owner.IsLocalSingleUser
            && selected.RemoteRevision is > 0 && !string.IsNullOrEmpty(selected.ServerToken)
            && selected.RuleEnvironment is { } transfer && transfer == local.Transfer
            && transfer.IsValid(owner.Owner.NormalizedValue, selected.Character.WorkspaceId, local.Continuation.SnapshotDigest)
            && transfer.MatchesBytes(local.Bytes)
            && transfer.Binding.WorkspaceId == local.Continuation.Snapshot.Workspace.Id
            && transfer.Binding.ContentRevision == local.Continuation.Snapshot.Workspace.ContentRevision
            && transfer.Binding.SavedRevision == local.Continuation.Snapshot.Workspace.SavedRevision;

    // Recovery may inspect a failed Save. A transient error is not an owner change.
    internal bool IsCreationCompletionRecoveryOwnerCurrent(CharacterOverviewState original)
        => !_disposed && original.WorkspaceId is not null && State.WorkspaceId == original.WorkspaceId
            && original.DisplayOwnerContext is { IsValid: true } owner && !owner.Owner.IsLocalSingleUser
            && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
            && IsNativePersistenceOwnerCurrent(owner);
}
