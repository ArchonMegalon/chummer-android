using Chummer.Android.Platform;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Contracts.LifeModules;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// A composition-owned edition setting, never a device-clock calculation or an
// inferred nationality/birth year. Other editions require explicit composition.
public sealed record OriginLifeModuleSuggestionSetting(string RulesetId, int Year);

public sealed partial class RunnerSessionCoordinator
{
    private readonly ILifeModulesCatalogService? _lifeModuleSuggestionCatalog;
    private readonly OriginLifeModuleSuggestionSetting? _lifeModuleSuggestionSetting;
    private LifeModuleOriginDossierDraftCheckpoint? _lifeSuggestionCheckpoint;
    private string? _lifeSuggestionFoundationDigest;

    internal ILifeModulesCatalogService? LifeModuleSuggestionCatalog => _lifeModuleSuggestionCatalog;

    internal NativeAccountAiPreferenceSession? CreateAiPreferenceSession(Func<bool> viewCurrent)
    {
        if (!_account.Snapshot.IsLinked || _account is not IAndroidAccountAiPreferenceTransport transport
            || _shellPresenter.State.OwnerContext is not { IsValid: true } owner) return null;
        bool Current() => !_disposed && viewCurrent() && _account.Snapshot.IsLinked
            && _shellPresenter.State.OwnerContext == owner && State.Session.OwnerContext == owner
            && IsNativePersistenceOwnerCurrent(owner);
        return new(transport, owner, Current);
    }

    // Give an already running signed roster load a chance to finish. Do not
    // hold the roster gate across the account read or the disclosure prompt.
    internal async Task WaitForStarterAccountAsync(CancellationToken cancellationToken)
    {
        if (_linkedDataRefreshGate.CurrentCount != 0) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        if (!await _linkedDataRefreshGate.WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token).ConfigureAwait(false))
            throw new TimeoutException();
        _linkedDataRefreshGate.Release();
    }

    internal OriginLifeModuleSuggestionSession? CreateLifeModuleSuggestionSession(OwnerContextStamp expectedOwner)
    {
        if (!expectedOwner.IsValid || _account is not IAndroidLifeModuleSuggestionTransport transport
            || _lifeModuleFinalizationService is not { } boundReader
            || State.WorkspaceId is not { } workspace
            || State.CreationFoundation is not { } initialFoundation
            || _lifeModuleSuggestionSetting is not { RulesetId: "sr5", Year: >= 2000 and <= 2200 } setting)
            return null;
        var catalog = boundReader.LoadSuggestionCatalog(expectedOwner, initialFoundation);
        if (catalog is null) return null;

        bool Current(LifeModuleOriginDossierDraftCheckpoint checkpoint)
        {
            var display = State;
            return ReferenceEquals(_lifeSuggestionCheckpoint, checkpoint)
                && CanOpenSr5LifeModuleOrigin() && IsNativeEditDisplayCurrent(display)
                && display.DisplayOwnerContext == expectedOwner
                && display.WorkspaceId == workspace && checkpoint.WorkspaceId == workspace.Value
                && display.ContentRevision == checkpoint.WorkspaceRevision
                && checkpoint.OwnerId == expectedOwner.Owner.Value
                && checkpoint.Projection.CurrentTurn.RulesetId == setting.RulesetId
                && display.CreationFoundation is { } foundation
                && foundation.SnapshotDigest == _lifeSuggestionFoundationDigest
                && foundation.Binding.WorkspaceId == workspace
                && foundation.Binding.ContentRevision == checkpoint.WorkspaceRevision
                && OriginDossierLifeModulePhoneRuntime.MatchesFoundationDigest(
                    foundation.Binding.RawCharacterXmlDigest, checkpoint.BoundContentDigest)
                && OriginDossierLifeModulePhoneRuntime.MatchesFoundationDigest(
                    foundation.Binding.SourceDigest, checkpoint.BoundSourceDigest)
                && boundReader.LoadSuggestionCatalog(expectedOwner, foundation, catalog.EnvironmentDigest) is { } current
                && current.FoundationSnapshotDigest == catalog.FoundationSnapshotDigest
                && current.CatalogSourceDigest == catalog.CatalogSourceDigest;
        }
        return _lifeSuggestionCheckpoint is { } checkpoint && Current(checkpoint)
            ? new(transport, expectedOwner, setting.Year, Current, catalog) : null;
    }
}
