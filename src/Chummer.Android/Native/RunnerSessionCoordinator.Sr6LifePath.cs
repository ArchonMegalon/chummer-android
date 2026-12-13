using System.Runtime.CompilerServices;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record Sr6LifePathPhoneSave(bool Saved, string MessageKey);

public sealed partial class RunnerSessionCoordinator
{
    private readonly ConditionalWeakTable<Sr6LifePathStoryProjection, CharacterOverviewState> _sr6Stories = new();
    private readonly ConditionalWeakTable<Sr6LifePathPlayerStoryPreview, LifePathChapterReview> _sr6ChapterReviews = new();
    private sealed record LifePathChapterReview(Sr6LifePathStoryProjection Story, CharacterOverviewState Display,
        Sr6LifePathPlayerStoryConfirmRequest Command)
    {
        internal bool Started;
    }

    internal bool IsSr6LifePathStoryCurrent(Sr6LifePathStoryProjection story)
        => _sr6Stories.TryGetValue(story, out var display) && CanOpenSr6LifePathStory(display)
           && story.WorkspaceId == display.WorkspaceId && story.Binding.WorkspaceId == display.WorkspaceId
           && story.Binding.ContentRevision == display.ContentRevision && story.Binding.SavedRevision == display.SavedRevision;

    internal bool IsSr6LifePathStoryOwnerVisible(Sr6LifePathStoryProjection story)
        => _sr6Stories.TryGetValue(story, out var display) && IsPrerequisiteOriginalOwnerVisible(display)
           && State.Profile is { Created: false, BuildMethod: Sr6CharacterCreationBuildMethods.LifePath }
           && State.Rules?.Settings == display.Rules?.Settings
           && string.Equals(State.Rules?.GameEdition, "SR6", StringComparison.OrdinalIgnoreCase);

    internal Task<CharacterCreationFoundationResult<Sr6LifePathStoryProjection>> LoadSr6LifePathChaptersAsync(
        CharacterOverviewState display, Func<bool> currentPage, CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(() => ReadSr6LifePathChaptersAsync(display, currentPage, ct), ct);

    private async Task<CharacterCreationFoundationResult<Sr6LifePathStoryProjection>> ReadSr6LifePathChaptersAsync(
        CharacterOverviewState display, Func<bool> currentPage, CancellationToken ct)
    {
        if (!currentPage() || !CanOpenSr6LifePathStory(display) || _sr6FoundationService is not { } service
            || display.WorkspaceId is not { } workspace || display.DisplayOwnerContext is not { IsValid: true } owner)
            return Sr6Stale<Sr6LifePathStoryProjection>();
        var loaded = await Task.Run(() => service.LoadLifePath(owner, workspace), ct);
        if (ct.IsCancellationRequested || !currentPage() || !CanOpenSr6LifePathStory(display))
            return Sr6Stale<Sr6LifePathStoryProjection>();
        if (loaded is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state })
            return new(loaded.Outcome, null, loaded.Blockers);
        if (!Sr6CreationFoundationIntegrity.ValidBinding(state.Binding)
            || state.Binding.WorkspaceId != workspace || state.Binding.ContentRevision != display.ContentRevision
            || state.Binding.SavedRevision != display.SavedRevision) return Sr6Stale<Sr6LifePathStoryProjection>();
        var result = await Task.Run(() => service.ProjectLifePathStory(owner, state.Binding), ct);
        if (ct.IsCancellationRequested || !currentPage() || !CanOpenSr6LifePathStory(display))
            return Sr6Stale<Sr6LifePathStoryProjection>();
        if (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } story })
        {
            if (story.WorkspaceId != workspace || story.Binding != state.Binding) return Sr6Stale<Sr6LifePathStoryProjection>();
            _sr6Stories.GetValue(story, _ => display);
        }
        return result;
    }

    internal Task<CharacterCreationFoundationResult<Sr6LifePathPlayerStoryPreview>> PreviewSr6LifePathChapterAsync(
        Sr6LifePathStoryProjection story, Sr6LifePathPlayerChapter chapter, Func<bool> currentPage, CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!currentPage() || !IsSr6LifePathStoryCurrent(story) || !_sr6Stories.TryGetValue(story, out var display)
                || display.DisplayOwnerContext is not { IsValid: true } owner || _sr6FoundationService is not { } service)
                return Sr6Stale<Sr6LifePathPlayerStoryPreview>();
            var result = await Task.Run(() => service.PreviewLifePathPlayerStory(owner, story.Binding, chapter), ct);
            if (ct.IsCancellationRequested || !currentPage() || !IsSr6LifePathStoryCurrent(story))
                return Sr6Stale<Sr6LifePathPlayerStoryPreview>();
            if (result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } preview })
            {
                if (preview.Binding != story.Binding || preview.Chapter != chapter
                    || preview.PreviewDigest != Sr6LifePathIntegrity.PlayerStoryPreviewDigest(preview))
                    return Sr6Stale<Sr6LifePathPlayerStoryPreview>();
                _sr6ChapterReviews.Add(preview, new(story, display,
                    new(story.Binding, preview.Chapter, preview.PreviewDigest, Guid.NewGuid(), true)));
            }
            return result;
        }, ct);

    internal void RetireSr6LifePathChapterReview(Sr6LifePathPlayerStoryPreview? preview)
    {
        if (preview is not null && _sr6ChapterReviews.TryGetValue(preview, out var issued)) issued.Started = true;
    }

    internal Task<Sr6LifePathPhoneSave> ConfirmSr6LifePathChapterAsync(Sr6LifePathPlayerStoryPreview preview,
        bool explicitlyConfirmed, Func<bool> currentPage, CancellationToken ct = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!explicitlyConfirmed || !currentPage() || !_sr6ChapterReviews.TryGetValue(preview, out var issued)
                || issued.Started || !IsSr6LifePathStoryCurrent(issued.Story)
                || issued.Display.DisplayOwnerContext is not { IsValid: true } owner || _sr6FoundationService is not { } service)
                return new Sr6LifePathPhoneSave(false, "LifePathStoryReopen");
            ct.ThrowIfCancellationRequested();
            issued.Started = true;
            CharacterCreationFoundationResult<Sr6LifePathPlayerStoryCommit> result;
            // A dispatched operation is never replayed by a held control, departure or refresh.
            try { result = await Task.Run(() => service.ConfirmLifePathPlayerStory(owner, issued.Command), CancellationToken.None); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return new Sr6LifePathPhoneSave(false, "LifePathChapterUnknown"); }
            if (result is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { Receipt: { } receipt } })
                return new Sr6LifePathPhoneSave(false, "LifePathChapterUnknown");
            if (receipt.Command != issued.Command || receipt.Preview != preview
                || receipt.CommittedContentRevision != preview.Binding.ContentRevision + 1
                || receipt.Schema != Sr6LifePathPlayerStoryReceipt.SchemaV1
                || receipt.ReceiptDigest != Sr6LifePathIntegrity.PlayerStoryReceiptDigest(receipt))
                return new Sr6LifePathPhoneSave(false, "LifePathChapterUnknown");
            try
            {
                // Refresh only the original owner/workspace after a verified durable receipt.
                if (ct.IsCancellationRequested || !currentPage() || !CanOpenSr6LifePathStory(issued.Display)
                    || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                    return new Sr6LifePathPhoneSave(true, "LifePathChapterSavedReopen");
                await refresh.LoadAsync(owner, issued.Command.Binding.WorkspaceId, ct);
                if (ct.IsCancellationRequested || !currentPage() || !IsPrerequisiteOriginalOwnerVisible(issued.Display))
                    return new Sr6LifePathPhoneSave(true, "LifePathChapterSavedReopen");
                await SyncShellAsync(ct);
                var reloaded = await ReadSr6LifePathChaptersAsync(State, currentPage, ct);
                if (reloaded.Value is not { } saved || saved.Binding.ContentRevision != receipt.CommittedContentRevision
                    || !saved.PlayerChapters.Any(c => c.Chapter == preview.Chapter && c.ReceiptDigest == receipt.ReceiptDigest))
                    return new Sr6LifePathPhoneSave(true, "LifePathChapterSavedReopen");
                return new Sr6LifePathPhoneSave(true, "LifePathChapterSaved");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return new Sr6LifePathPhoneSave(true, "LifePathChapterSavedReopen"); }
        }, ct);
}
