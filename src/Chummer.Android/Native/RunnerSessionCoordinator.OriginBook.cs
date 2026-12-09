using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Chummer.Application.LifeModules;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Presentation.OriginBooks;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Native;

internal sealed record OriginBookReaderLoad(
    CharacterOverviewState Display, RetainedOriginBook? Book, bool OpeningNotStarted = false);

// A fresh story-gate projection, not a reader/export/authoring capability.
// Wizard navigation must not decompress the illustration archive to decide
// whether the current prose has been presented and acknowledged.
internal sealed record OriginStoryReadiness(
    CharacterOverviewState Display, string? SeedDigest, bool OpeningNotStarted,
    bool OpeningSetupComplete, bool HasReadCurrentStory, bool HasUnacknowledgedChapter)
{
    internal RetainedOriginBook? ReadingEdition { get; init; }
}

internal sealed class RetainedOriginBook(OriginStoryArcSeed projection, OriginBookReadingState? readings = null,
    OriginBookScenes? scenes = null, bool scenesUnavailable = false,
    OriginChapterNarrativeContext? opportunities = null)
{
    internal OriginStoryArcSeed Projection { get; } = projection;
    internal OriginBookReadingState? Readings { get; } = readings;
    internal OriginBookScenes? Scenes { get; } = scenes;
    internal bool ScenesUnavailable { get; } = scenesUnavailable;
    internal OriginChapterNarrativeContext? Opportunities { get; } = opportunities;
    internal OriginChapterSource AuthoringSource(OriginNarrativeChapterProjection chapter)
    {
        var source = OriginBookAuthoringSource.Create(Projection, chapter);
        source = Readings?.StoryProfile?.Apply(source) ?? source;
        if (Readings?.PendingRefinement is { } pending
            && Array.IndexOf(Projection.CanonicalLayer.AcceptedDecisionIds.ToArray(),
                chapter.ThroughAcceptedDecisionId) >= pending.PreviousDecisionCount)
            throw new InvalidOperationException("Confirm the saved chapter details before starting its story.");
        if (Readings?.ChapterRefinements?.SingleOrDefault(r => r.ChapterId == chapter.ChapterId) is { } refinement)
        {
            if (refinement.AcceptedDecisionId != chapter.ThroughAcceptedDecisionId)
                throw new InvalidOperationException("The chapter refinement changed identity.");
            source = refinement.Brief.Apply(source);
        }
        if (Reading(chapter)?.AuthoringSource is not { } retained)
        {
            // Only the new, latest passage may foreshadow this exact turn.
            // Historical/legacy drafts never acquire today's future choices.
            return Opportunities is not null && !HasRetainedAuthoring(chapter)
                && chapter.ThroughAcceptedDecisionId == Projection.CanonicalLayer.AcceptedDecisionIds.LastOrDefault()
                ? OriginChapterSourceIdentity.Capture(source with { NarrativeContext = Opportunities }) : source;
        }
        if (OriginChapterSourceIdentity.RequestId(retained) != OriginChapterSourceIdentity.RequestId(source))
            throw new InvalidOperationException("The retained authoring source no longer matches this chapter.");
        return OriginChapterSourceIdentity.Capture(retained);
    }
    internal OriginBookScene? Scene(OriginNarrativeChapterProjection chapter)
        => Scenes?.Scenes.SingleOrDefault(s => s.Matches(this, chapter));
    internal IReadOnlyList<OriginBookEpub.Illustration> SceneExports()
        => Chapters.Where(IsExportableChapter).Select(Scene).Where(s => s is not null).Select(s => s!.Export()).ToArray();
    public string RunnerName { get; } = projection.CurrentTurn.RunnerDisplayName;
    public string Locale { get; } = readings?.StoryProfile?.StoryLanguage ?? projection.CurrentTurn.Locale;
    public string Digest { get; } = projection.SeedDigest;
    public IReadOnlyList<OriginNarrativeChapterProjection> Chapters { get; } =
        Array.AsReadOnly(projection.VisibleChapters.ToArray());
    private readonly IReadOnlyDictionary<string, string> _chapterText = projection.VisibleChapters.ToDictionary(
        chapter => chapter.ChapterId, chapter => OriginBookChapterText.Render(projection, chapter), StringComparer.Ordinal);

    public string ChapterText(OriginNarrativeChapterProjection chapter)
        => Reading(chapter)?.Selected is { } selected && selected.Matches(chapter, Locale)
            ? selected.Text : _chapterText[chapter.ChapterId];

    // Decision prose is useful to the rules review, but is never a substitute
    // for a generated chapter in the book reader. A complete returned chapter
    // can be read before the reader acknowledges it; that does not select it,
    // advance the story, acknowledge it to Hub or authorize another paid job.
    internal OriginBookProseDraft? ReadableChapter(OriginNarrativeChapterProjection chapter)
    {
        if (!Chapters.Contains(chapter)) return null;
        return new[] { Reading(chapter)?.Selected, Pending(chapter) }.FirstOrDefault(prose =>
            prose is not null && prose.IsValid() && prose.Matches(chapter, Locale));
    }

    internal bool HasExportableChapters => Chapters.Any(IsExportableChapter);
    internal IReadOnlyList<string> MechanicsAfterReading(OriginNarrativeChapterProjection chapter)
    {
        if (!IsExportableChapter(chapter)) return [];
        var decisions = new HashSet<string>(StringComparer.Ordinal) { chapter.ThroughAcceptedDecisionId };
        // The first real chapter includes birth/metatype plus childhood.
        if (UsesSr5Opening && Projection.CanonicalLayer.AcceptedDecisionIds.Count > 1
            && chapter.ThroughAcceptedDecisionId == Projection.CanonicalLayer.AcceptedDecisionIds[1])
            decisions.Add(Projection.CanonicalLayer.AcceptedDecisionIds[0]);
        return Projection.CanonicalLayer.Facts.Where(f => decisions.Contains(f.AcceptedDecisionId)
                && f.FactKind == "accepted-life-module-contributions" && Projection.AllowedCanonicalFactIds.Contains(f.FactId))
            .Select(f => f.LocalizedSummary).ToArray();
    }
    internal bool IsExportableChapter(OriginNarrativeChapterProjection chapter)
        => ReadableChapter(chapter) is { } prose && Reading(chapter)?.Selected?.DraftDigest == prose.DraftDigest;

    internal OriginBookReadingChapter? Reading(OriginNarrativeChapterProjection chapter)
        => Chapters.Contains(chapter) ? Readings?.Chapters.SingleOrDefault(c => c.ChapterId == chapter.ChapterId) : null;
    internal OriginBookProseDraft? Pending(OriginNarrativeChapterProjection chapter)
        => Reading(chapter)?.Pending;

    // Core's SR5 foundation journey commits metatype + birth background in its
    // first decision, then Formative Years in its second. Those are an opening
    // situation, not two paid chapters. Keep the sealed decision chapters intact;
    // the second boundary already includes all three facts in the authoring input.
    internal bool UsesSr5Opening => Projection.CurrentTurn.JourneyId == "sr5-life-modules-foundation";

    internal bool OpeningSetupComplete
    {
        get
        {
            if (!UsesSr5Opening) return true;
            var decisions = Projection.CanonicalLayer.AcceptedDecisionIds;
            if (decisions.Count < 2 || decisions.Distinct(StringComparer.Ordinal).Count() != decisions.Count
                || Projection.CurrentTurn.StageOrder < LifeModuleJourneyStageOrders.TeenYears) return false;
            bool Has(string decision, string kind) => Projection.CanonicalLayer.Facts.Any(f =>
                f.AcceptedDecisionId == decision && f.FactKind == kind
                && !string.IsNullOrWhiteSpace(f.LocalizedSummary) && Projection.AllowedCanonicalFactIds.Contains(f.FactId));
            return Has(decisions[0], "accepted-metatype") && Has(decisions[0], "accepted-life-module")
                && Has(decisions[1], "accepted-life-module")
                && decisions.Take(2).All(id => Chapters.Count(c => c.ThroughAcceptedDecisionId == id) == 1);
        }
    }

    internal bool IsOpeningSetup(OriginNarrativeChapterProjection chapter)
        => UsesSr5Opening && Chapters.Contains(chapter)
            && Projection.CanonicalLayer.AcceptedDecisionIds.FirstOrDefault() == chapter.ThroughAcceptedDecisionId;

    // Finishing the module selection seals a rules transition, not another
    // life event to write. Retained prose is preserved, but a bare finish marker
    // must never create a paid request or hold Career behind nonexistent prose.
    internal bool IsSelectionFinish(OriginNarrativeChapterProjection chapter)
        => UsesSr5Opening && Chapters.Contains(chapter)
            && Projection.CanonicalLayer.Facts.Any(f => f.AcceptedDecisionId == chapter.ThroughAcceptedDecisionId
                && f.FactKind == "accepted-module-selection-finish"
                && Projection.AllowedCanonicalFactIds.Contains(f.FactId));

    private bool HasRetainedAuthoring(OriginNarrativeChapterProjection chapter)
        => new[] { Reading(chapter)?.Selected, Pending(chapter) }.Any(draft =>
            draft is not null && draft.IsValid() && draft.Matches(chapter, Locale));

    internal bool CanOpenAuthoring(OriginNarrativeChapterProjection chapter)
        => Chapters.Contains(chapter) && (HasRetainedAuthoring(chapter)
            || TryGetAuthoringPredecessor(chapter, out _));

    // Phone pacing only, not rules/mutation authority. A generated draft is not
    // a presented story: Selected is written by explicit confirmation in the
    // prose reader. Recompute from the retained edition after Back/restart.
    internal bool HasReadCurrentStory
    {
        get
        {
            if (!OpeningSetupComplete) return false;
            var narrative = Chapters.Where(c => (!IsOpeningSetup(c) && !IsSelectionFinish(c)) || HasRetainedAuthoring(c)).ToArray();
            if (narrative.Length == 0) return false;
            try
            {
                return narrative.All(chapter => Reading(chapter)?.Selected is { } selected
                    && selected.IsValid() && selected.Matches(chapter, Locale)
                    && selected.JobId == OriginChapterSourceIdentity.RequestId(
                        AuthoringSource(chapter)));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return false; }
        }
    }

    internal bool TryGetAuthoringPredecessor(OriginNarrativeChapterProjection chapter,
        out OriginChapterPredecessor? previous)
    {
        previous = null;
        if (!Chapters.Contains(chapter) || !OpeningSetupComplete || IsOpeningSetup(chapter) || IsSelectionFinish(chapter)) return false;
        var decisions = Projection.CanonicalLayer.AcceptedDecisionIds.ToArray();
        if (decisions.Distinct(StringComparer.Ordinal).Count() != decisions.Length) return false;
        int boundary = Array.IndexOf(decisions, chapter.ThroughAcceptedDecisionId);
        if (boundary < 0) return false;
        var ordered = Chapters.Select(c => (Chapter: c, Index: Array.IndexOf(decisions, c.ThroughAcceptedDecisionId))).ToArray();
        if (ordered.Any(c => c.Index < 0)) return false;
        var earlier = ordered.Where(c => c.Index < boundary).OrderBy(c => c.Index).ToArray();
        // Core's decision order defines chronology, not sorted chapter IDs or
        // the private provider's slot numbering. Ambiguous boundaries stop.
        if (earlier.GroupBy(c => c.Index).Any(group => group.Count() != 1)
            || Chapters.Count(c => c.ThroughAcceptedDecisionId == chapter.ThroughAcceptedDecisionId) != 1)
            return false;
        // A previously generated opening is preserved and must still be read.
        // New books have no paid foundation chapter to acknowledge or invent.
        earlier = earlier.Where(c => (!IsOpeningSetup(c.Chapter) && !IsSelectionFinish(c.Chapter))
            || HasRetainedAuthoring(c.Chapter)).ToArray();
        if (earlier.Length == 0) return true;
        var preceding = earlier[^1].Chapter;
        if (Reading(preceding)?.Selected is not { } selected || !selected.IsValid()
            || !selected.Matches(preceding, Locale)) return false;
        try
        {
            var source = AuthoringSource(preceding);
            if (selected.JobId != OriginChapterSourceIdentity.RequestId(source)) return false;
            previous = new(selected.JobId, OriginChapterSourceIdentity.Digest(source), selected.ProviderReceiptDigest,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(selected.Text))).ToLowerInvariant());
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return false; }
    }

    // No executable HTML, remote resources or private workspace metadata. The
    // Display text is escaped, not sent to a provider. Original chapter bytes
    // remain untouched even when a legacy template needs a confirmed-facts view.
    public string ToHtml(AndroidSurfaceCopy copy)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        var html = new StringBuilder("<!doctype html><html lang=\"").Append(E(Locale))
            .Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Append("<meta name=\"author\" content=\"chummer.run\"><title>").Append(E(RunnerName))
            .Append("</title><style>body{color:#192c35;background:#fff;max-width:48rem;margin:2rem auto;padding:0 1rem;font:1.15rem/1.65 serif}h1,h2{line-height:1.2}.prose{white-space:pre-wrap;overflow-wrap:anywhere}section{break-before:page}img{max-width:100%;height:auto}figure{margin:1em 0}footer{margin-top:3rem}</style></head><body><h1>")
            .Append(E(RunnerName)).Append("</h1><p>").Append(E(copy["Origin.BookSavedChapters"]))
            .Append("</p><p>").Append(E(copy.Format("Origin.BookLanguage", Locale))).Append("</p>");
        foreach (var chapter in Chapters.Where(IsExportableChapter))
        {
            html.Append("<section><h2>").Append(E(IsOpeningSetup(chapter)
                ? copy["Origin.OpeningSetupTitle"] : chapter.Title)).Append("</h2>");
            if (Scene(chapter) is { } scene)
            {
                using var image = scene.Open();
                using var bytes = new MemoryStream(); image.CopyTo(bytes);
                html.Append("<figure><img src=\"data:").Append(scene.Identity.MediaType).Append(";base64,")
                    .Append(Convert.ToBase64String(bytes.ToArray())).Append("\" alt=\"")
                    .Append(E(scene.Identity.AltText)).Append("\"></figure>");
            }
            html.Append("<div class=\"prose\">")
                .Append(E(ChapterText(chapter))).Append("</div></section>");
        }
        return html.Append("<footer>").Append(E(copy.Format("Origin.BookMetadata", OriginTechnicalPublicationMetadata.ChummerRunId)))
            .Append("</footer></body></html>").ToString();
    }
}

internal static class OriginBookOpportunityContext
{
    internal static OriginChapterNarrativeContext? Create(OriginStoryArcSeed projection,
        LifeModuleDecisionAvailabilitySnapshot availability, long savedRevision)
    {
        var turn = projection.CurrentTurn;
        if (turn.IsTerminal || savedRevision < 0
            || !LifeModuleDecisionAcceptanceIntegrity.IsDigest(turn.DecisionDigest)
            || availability.Binding != new LifeModuleDecisionAvailabilityRequest(
                turn.WorkspaceId, turn.WorkspaceRevision, savedRevision, turn.TurnId, turn.DecisionDigest)
            || availability.ContentDigest != turn.ContentDigest || availability.SourceDigest != turn.SourceDigest
            || availability.RulesDigest != turn.RulesDigest || availability.RuntimeDigest != turn.RuntimeDigest
            || availability.Options is null) return null;
        // Core evaluates affordability. Excluded options are intentionally absent
        // from LegalChoices; inspecting only that list would lose every setback.
        // This adapter never turns an excluded option into a decision command.
        var candidates = new List<OriginChapterStoryOpportunity>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in availability.Options)
        {
            if (option is null || string.IsNullOrWhiteSpace(option.ChoiceId)
                || option.ChoiceId.Length > 256 || option.ChoiceId.Any(char.IsControl)
                || option.ChoiceId != option.ChoiceId.Trim() || !identities.Add(option.ChoiceId)
                || string.IsNullOrWhiteSpace(option.Label) || option.SourceAnchorIds is null
                || !option.SourceAnchorIds.Any(anchor => anchor is not null
                    && anchor.StartsWith("lifemodules.xml#module:", StringComparison.Ordinal))) return null;
            string caption = string.Join(" ", option.Label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (caption.Length > 1024 || caption.Any(char.IsControl)) return null;
            var choices = turn.LegalChoices.Where(choice => choice.ChoiceId == option.ChoiceId).ToArray();
            string state;
            if (option.Availability == LifeModuleOptionAvailabilityStates.Available)
            {
                if (!projection.AllowedChoiceIds.Contains(option.ChoiceId) || choices.Length != 1
                    || !choices[0].IsLegal || choices[0].Blockers.Count != 0
                    || choices[0].Label != option.Label
                    || !choices[0].SourceAnchorIds.SequenceEqual(option.SourceAnchorIds)) return null;
                state = OriginChapterOpportunityAvailability.Available;
            }
            else if (option.Availability == LifeModuleOptionAvailabilityStates.BudgetExcluded)
            {
                if (projection.AllowedChoiceIds.Contains(option.ChoiceId) || choices.Length != 0) return null;
                state = OriginChapterOpportunityAvailability.Unavailable;
            }
            else return null; // Unknown/other blockers are not fictional refusal reasons.
            candidates.Add(new(option.ChoiceId, caption, state));
        }
        var sample = new[] { OriginChapterOpportunityAvailability.Available, OriginChapterOpportunityAvailability.Unavailable }
            .SelectMany(availability => candidates.Where(c => c.Availability == availability)
                .OrderBy(c => c.ChoiceId, StringComparer.Ordinal).DistinctBy(c => c.Caption).Take(2)).ToArray();
        return sample.Length == 0 ? null : new(turn.TurnId, turn.DecisionDigest, Array.AsReadOnly(sample));
    }
}

public sealed partial class RunnerSessionCoordinator
{
    private readonly IOwnerBoundLifeModuleBookService? _lifeModuleBookService;
    private readonly OriginBookReadingStore? _originBookReadings;
    private readonly OriginBookSceneStore? _originBookScenes;
    private readonly IAndroidImageDocumentService? _originSceneDocuments;
    private readonly ConditionalWeakTable<RetainedOriginBook, CharacterOverviewState> _retainedBooks = new();
    private readonly SemaphoreSlim _originReaderAcceptanceGate = new(1, 1);
    private readonly ConditionalWeakTable<RetainedOriginBook, CharacterOverviewState> _retainedStoryBooks = new();
    private readonly ConditionalWeakTable<OriginBookReadingState, CharacterOverviewState> _openingStoryDetails = new();

    private sealed record StoryEditorAuthority(CharacterOverviewState Display, string TurnSeedDigest);
    private readonly ConditionalWeakTable<OriginBookReadingState, StoryEditorAuthority> _chapterStoryDetails = new();

    internal async Task<OriginBookReadingState?> LoadOpeningStoryDetailsAsync(
        LifeModuleOriginDossierDraftCheckpoint checkpoint, Func<bool> isCurrentPage)
    {
        var original = State;
        if (checkpoint.Projection.CurrentTurn.JourneyId != "sr5-life-modules-foundation"
            || checkpoint.Projection.CurrentTurn.WorkspaceId != original.WorkspaceId?.Value
            || checkpoint.Projection.CurrentTurn.WorkspaceRevision != original.ContentRevision)
            return null;
        return await WithWorkspaceActivationGateAsync(async () =>
        {
            if (!isCurrentPage() || !CanReadRetainedOriginBook(original)
                || !IsNativeEditDisplayCurrent(original) || _originBookReadings is not { } store
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id) return null;
            var saved = await ReadOriginBookAsync(owner, () =>
            {
                if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease)) return null;
                using (lease) return store.Load(owner.Owner.Value, id.Value);
            }, CancellationToken.None);
            if (saved is null || !isCurrentPage()
                || !IsNativeEditDisplayCurrent(original)) return null;
            // Later decisions can display the frozen book language. Only a
            // still-unrequested edition receives an editable capability.
            if (saved.Chapters.Count == 0) _openingStoryDetails.Add(saved, original);
            _chapterStoryDetails.Add(saved, new(original, checkpoint.Projection.CurrentTurn.SeedDigest));
            return saved;
        }, CancellationToken.None);
    }

    internal Task<OriginBookReadingState?> SaveOpeningStoryDetailsAsync(OriginBookReadingState expected,
        OriginStoryProfile? profile, Func<bool> isCurrentPage)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!_openingStoryDetails.TryGetValue(expected, out var original)
                || !isCurrentPage() || !IsNativeEditDisplayCurrent(original)
                || _originBookReadings is not { } store || expected.Chapters.Count != 0
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id)
                return null;
            if (profile is { IsEmpty: true }) profile = null;
            var next = expected with { StoryProfile = profile };
            var saved = await Task.Run(() =>
            {
                if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease)) return null;
                using (lease) return store.Save(expected, next,
                    () => isCurrentPage() && IsNativeEditDisplayCurrent(original), CancellationToken.None);
            });
            _openingStoryDetails.Remove(expected);
            if (saved is null || !isCurrentPage() || !IsNativeEditDisplayCurrent(original)) return null;
            _openingStoryDetails.Add(saved, original);
            if (_chapterStoryDetails.TryGetValue(expected, out var chapterEditor))
            {
                _chapterStoryDetails.Remove(expected);
                _chapterStoryDetails.Add(saved, chapterEditor);
            }
            return saved;
        }, CancellationToken.None);

    internal Task<OriginBookReadingState?> SaveChapterRefinementAsync(OriginBookReadingState expected,
        LifeModuleOriginDossierDraftCheckpoint checkpoint, OriginChapterRefinement? brief, Func<bool> isCurrentPage)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!_chapterStoryDetails.TryGetValue(expected, out var authority)
                || !isCurrentPage() || !IsNativeEditDisplayCurrent(authority.Display)
                || _originBookReadings is not { } store || checkpoint.PendingPreview is not { EffectReview: not null } preview
                || checkpoint.Projection.CurrentTurn.SeedDigest != authority.TurnSeedDigest
                || checkpoint.WorkspaceRevision != authority.Display.ContentRevision
                || authority.Display.DisplayOwnerContext is not { } owner || authority.Display.WorkspaceId is not { } id
                || checkpoint.OwnerId != owner.Owner.Value || checkpoint.WorkspaceId != id.Value
                || expected.Owner != owner.Owner.Value || expected.Workspace != id.Value)
                return null;
            if (brief is { IsEmpty: true }) brief = null;
            if (brief is not null && (!brief.IsValid || brief.Module != ChapterRefinementModule(preview.SelectedChoice.Label)))
                return null;
            var pending = brief is null ? null : new OriginPendingChapterRefinement(preview.PreviewDigest,
                authority.TurnSeedDigest, preview.SelectedChoice.ChoiceId,
                checkpoint.Projection.CanonicalLayer.AcceptedDecisionIds.Count, brief);
            var next = expected with { PendingRefinement = pending };
            var saved = await Task.Run(() =>
            {
                if (!isCurrentPage() || !IsNativeEditDisplayCurrent(authority.Display)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease)) return null;
                using (lease) return store.Save(expected, next,
                    () => isCurrentPage() && IsNativeEditDisplayCurrent(authority.Display), CancellationToken.None);
            });
            _chapterStoryDetails.Remove(expected);
            if (saved is null || !isCurrentPage() || !IsNativeEditDisplayCurrent(authority.Display)) return null;
            _chapterStoryDetails.Add(saved, authority);
            if (_openingStoryDetails.TryGetValue(expected, out var openingAuthority))
            {
                _openingStoryDetails.Remove(expected);
                _openingStoryDetails.Add(saved, openingAuthority);
            }
            return saved;
        }, CancellationToken.None);

    internal static string ChapterRefinementModule(string label)
        => label.Length <= 160 ? label.Trim() : label[..159].TrimEnd() + "…";

    internal bool CanReadRetainedOriginBook(CharacterOverviewState? original = null)
    {
        original ??= State;
        return _lifeModuleBookService is not null
            && original.Profile?.BuildMethod == CharacterCreationBuildMethods.LifeModules
            && string.Equals(original.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            && IsNativeEditDisplayCurrent(original);
    }

    internal bool IsRetainedOriginBookCurrent(RetainedOriginBook book)
        => _retainedBooks.TryGetValue(book, out var original) && IsNativeEditDisplayCurrent(original);

    internal bool IsOriginStoryReadinessCurrent(OriginStoryReadiness story)
        => CanReadRetainedOriginBook(story.Display)
            && (story.ReadingEdition is null ? story.OpeningNotStarted
                : _retainedStoryBooks.TryGetValue(story.ReadingEdition, out var original)
                    && IsNativeEditDisplayCurrent(original));

    internal bool CanRequestOriginChapter(RetainedOriginBook book)
        => _account is IAndroidOriginChapterTransport && _account.Snapshot.IsLinked
            && IsRetainedOriginBookCurrent(book);

    internal async Task<bool> HasReadCurrentLifeModuleStoryAsync(
        LifeModuleOriginDossierDraftCheckpoint checkpoint, Func<bool> isCurrentPage)
    {
        var story = await LoadOriginStoryReadinessAsync(CancellationToken.None, isCurrentPage);
        return isCurrentPage() && IsOriginStoryReadinessCurrent(story)
            && story.SeedDigest == checkpoint.Projection.SeedDigest && story.HasReadCurrentStory;
    }

    internal OriginChapterSource? PrepareOriginChapterSource(RetainedOriginBook book, OriginNarrativeChapterProjection chapter)
    {
        if (!CanRequestOriginChapter(book) || !book.CanOpenAuthoring(chapter)) return null;
        try { return book.AuthoringSource(chapter); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return null; }
    }

    internal async Task<(AndroidOriginChapterResult Result, RetainedOriginBook? Book)> SyncOriginChapterAsync(
        RetainedOriginBook book, OriginNarrativeChapterProjection chapter, OriginChapterSource approvedSource,
        bool consentToCreate, Func<bool> isCurrentPage, CancellationToken ct,
        bool reconcileReaderAcceptance = true, bool consentToAutomaticIllustrations = false,
        bool recoverMissingRegistration = false, Action? onRequesting = null)
    {
        bool Current() => isCurrentPage() && CanRequestOriginChapter(book);
        if (!Current() || !_retainedBooks.TryGetValue(book, out var original)
            || original.DisplayOwnerContext is not { } owner || _account is not IAndroidOriginChapterTransport transport)
            return (new(AndroidOriginChapterOutcome.Unauthorized), null);
        var source = book.AuthoringSource(chapter);
        if (OriginChapterSourceIdentity.Digest(source) != OriginChapterSourceIdentity.Digest(approvedSource))
            return (new(AndroidOriginChapterOutcome.Conflict), null);
        // Read first. A frozen source alone does not prove that registration
        // reached Hub. Recover only the exact authenticated primary absence,
        // through the same idempotent request; ordinary reads stay read-only.
        var result = await transport.ReadChapterAsync(owner, source, ct);
        if (!Current() || ct.IsCancellationRequested) return (new(AndroidOriginChapterOutcome.Unauthorized), null);
        if (result.Outcome == AndroidOriginChapterOutcome.Available && result.Job is { } recovered)
        {
            if (recovered.RequestId != OriginChapterSourceIdentity.RequestId(recovered.Source)
                || recovered.SourceDigest != OriginChapterSourceIdentity.Digest(recovered.Source))
                return (new(AndroidOriginChapterOutcome.Conflict), book);
            // A second device may already have admitted this chapter with its
            // own optional hints. Adopt only authenticated readback of the same
            // history; never overwrite a local draft/acceptance or reissue it.
            var retained = await RetainOriginChapterSourceAsync(book, chapter, recovered.Source,
                recoveredFromHub: true, isCurrentPage, ct, consentToCreate && consentToAutomaticIllustrations);
            if (retained is null) return (new(AndroidOriginChapterOutcome.Conflict), null);
            book = retained;
            source = book.AuthoringSource(chapter);
        }
        bool recoverRegistration = recoverMissingRegistration && result.MissingRegistrationConfirmed
            && book.Reading(chapter)?.AuthoringSource is not null;
        if (result.Outcome == AndroidOriginChapterOutcome.NotFound && (consentToCreate || recoverRegistration))
        {
            if (!book.TryGetAuthoringPredecessor(chapter, out var previous))
                return (new(AndroidOriginChapterOutcome.Conflict), book);
            // A previous explicit reader decision may be durable locally while
            // its Hub acknowledgement was lost. Recover that exact outbox before
            // the new request, not by making the user reopen the old chapter.
            // Status-only reads never acknowledge, adopt or generate anything.
            if (previous is not null)
            {
                var recovery = await ReconcileOriginPredecessorAsync(book, previous, owner, transport, Current, ct);
                if (!Current() || ct.IsCancellationRequested)
                    return (new(AndroidOriginChapterOutcome.Unauthorized), null);
                if (recovery is not null) return (recovery, book);
            }
            var retained = await RetainOriginChapterSourceAsync(book, chapter, source,
                recoveredFromHub: false, isCurrentPage, ct, consentToAutomaticIllustrations);
            if (retained is null) return (new(AndroidOriginChapterOutcome.Conflict), null);
            book = retained;
            if (!Current() || ct.IsCancellationRequested) return (new(AndroidOriginChapterOutcome.Unauthorized), null);
            onRequesting?.Invoke();
            result = await transport.RequestChapterAsync(owner, source, true, ct, previous);
        }
        if (!Current() || ct.IsCancellationRequested) return (result with { Job = null }, null);
        if (result.Outcome != AndroidOriginChapterOutcome.Available
            || result.Job is not { State: OriginChapterAuthoringStates.ReviewRequired } job)
            return (result, book);
        var draft = OriginBookProseDraft.Create(chapter, book.Locale, job.RequestId,
            job.ProviderReceiptDigest!, job.DraftText!);
        if (book.Reading(chapter)?.Selected?.DraftDigest == draft.DraftDigest)
        {
            // The durable selected edition is the local acceptance outbox.
            // Recover a lost acknowledgement without regenerating or adopting
            // an unselected draft. A read alone never grants new acceptance.
            if (reconcileReaderAcceptance && job.ReaderAcceptedTextDigest is null)
                await RecordOriginBookReaderAcceptanceAsync(book, draft, isCurrentPage, ct);
            return (result, Current() ? book : null);
        }
        // An authenticated editorial correction may replace only the exact
        // unread draft it supersedes. A selected edition is never rewritten,
        // even if its acknowledgement has not reached Hub yet. Ordinary draft
        // staging remains immutable; this exception is readback-only and does
        // not acknowledge reading or dispatch a new provider request.
        var reading = book.Reading(chapter);
        if (reading?.Selected is not null) return (new(AndroidOriginChapterOutcome.Conflict), book);
        string? supersededDraftDigest = null;
        if (reading?.Pending is { } pending && pending.DraftDigest != draft.DraftDigest)
        {
            if (job.ReaderAcceptedTextDigest is not null || job.Editorial is not { } editorial
                || editorial.Method is not ("ea_ai" or "ea_ai_with_codex_edit")
                || editorial.OriginalTextDigest != Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pending.Text)))
                || editorial.OriginalProviderReceiptDigest != pending.ProviderReceiptDigest
                || pending.JobId != draft.JobId || !pending.IsValid() || !pending.Matches(chapter, book.Locale))
                return (new(AndroidOriginChapterOutcome.Conflict), book);
            supersededDraftDigest = pending.DraftDigest;
        }
        var updated = await ChangeBookReadingAsync(book, draft, stage: true, useForReading: false,
            isCurrentPage, ct, supersededDraftDigest);
        return (result, updated);
    }

    private async Task<AndroidOriginChapterResult?> ReconcileOriginPredecessorAsync(RetainedOriginBook book,
        OriginChapterPredecessor previous, Chummer.Application.Owners.OwnerContextStamp owner,
        IAndroidOriginChapterTransport transport, Func<bool> current, CancellationToken ct)
    {
        var chapter = book.Chapters.SingleOrDefault(c => book.Reading(c)?.Selected?.JobId == previous.RequestId);
        if (chapter is null || book.Reading(chapter)?.Selected is not { } selected)
            return new(AndroidOriginChapterOutcome.Conflict);
        var source = book.AuthoringSource(chapter);
        var read = await transport.ReadChapterAsync(owner, source, ct);
        if (!current() || ct.IsCancellationRequested) return new(AndroidOriginChapterOutcome.Unauthorized);
        if (read.Outcome != AndroidOriginChapterOutcome.Available)
            return read with { Job = null, Outcome = read.Outcome == AndroidOriginChapterOutcome.NotFound
                ? AndroidOriginChapterOutcome.Conflict : read.Outcome };
        // Never accept replacement prose or expose the prior chapter's job as
        // the successor's progress. Both identities must match the saved edition.
        if (read.Job is not { } job || !MatchesOriginReadingSelection(job, source, selected)
            || job.RequestId != previous.RequestId || job.SourceDigest != previous.SourceDigest
            || job.ProviderReceiptDigest != previous.ProviderReceiptDigest || job.DraftText != selected.Text
            || previous.TextDigest != OriginReadingTextDigest(selected.Text)
            || job.ReaderAcceptedTextDigest is not null && job.ReaderAcceptedTextDigest != previous.TextDigest)
            return new(AndroidOriginChapterOutcome.Conflict);
        if (job.ReaderAcceptedTextDigest == previous.TextDigest) return null;
        var acknowledged = await RecordOriginBookReaderAcceptanceResultAsync(book, selected, current, ct);
        return acknowledged.Outcome == AndroidOriginChapterOutcome.Available ? null : acknowledged with { Job = null };
    }

    internal async Task<bool> RecordOriginBookReaderAcceptanceAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, Func<bool> isCurrentPage, CancellationToken ct)
        => (await RecordOriginBookReaderAcceptanceResultAsync(book, draft, isCurrentPage, ct)).Outcome
            == AndroidOriginChapterOutcome.Available;

    private static string OriginReadingTextDigest(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static bool MatchesOriginReadingSelection(OriginChapterAuthoringJob job,
        OriginChapterSource source, OriginBookProseDraft selected)
        => job.State == OriginChapterAuthoringStates.ReviewRequired && job.Source is not null
            && job.RequestId == selected.JobId && job.RequestId == OriginChapterSourceIdentity.RequestId(source)
            && job.SourceDigest == OriginChapterSourceIdentity.Digest(source)
            && OriginChapterSourceIdentity.Digest(job.Source) == job.SourceDigest
            && job.ProviderReceiptDigest == selected.ProviderReceiptDigest && job.DraftText == selected.Text;

    private async Task<AndroidOriginChapterResult> RecordOriginBookReaderAcceptanceResultAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, Func<bool> isCurrentPage, CancellationToken ct)
    {
        // Reader selection and scene observation can arrive concurrently. Keep
        // them off the UI action gate, and re-read after acquiring this gate so
        // the second caller observes the first acknowledgement instead of
        // sending it again. The durable selected edition remains the outbox.
        try { await _originReaderAcceptanceGate.WaitAsync(ct); }
        catch (OperationCanceledException) { return new(AndroidOriginChapterOutcome.Unauthorized); }
        try { return await RecordOriginBookReaderAcceptanceCoreAsync(book, draft, isCurrentPage, ct); }
        finally { _originReaderAcceptanceGate.Release(); }
    }

    private async Task<AndroidOriginChapterResult> RecordOriginBookReaderAcceptanceCoreAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, Func<bool> isCurrentPage, CancellationToken ct)
    {
        bool Current() => isCurrentPage() && CanRequestOriginChapter(book);
        if (!Current() || !_retainedBooks.TryGetValue(book, out var original)
            || original.DisplayOwnerContext is not { } owner || _account is not IAndroidOriginChapterTransport transport)
            return new(AndroidOriginChapterOutcome.Unauthorized);
        var chapter = book.Chapters.SingleOrDefault(c => c.ChapterId == draft.ChapterId);
        if (chapter is null || !draft.Matches(chapter, book.Locale)
            || book.Reading(chapter)?.Selected?.DraftDigest != draft.DraftDigest)
            return new(AndroidOriginChapterOutcome.Conflict);
        var source = book.AuthoringSource(chapter);
        if (draft.JobId != OriginChapterSourceIdentity.RequestId(source)) return new(AndroidOriginChapterOutcome.Conflict);
        var prior = await transport.ReadChapterAsync(owner, source, ct);
        if (!Current() || ct.IsCancellationRequested) return new(AndroidOriginChapterOutcome.Unauthorized);
        if (prior.Outcome != AndroidOriginChapterOutcome.Available)
            return prior with { Job = null, Outcome = prior.Outcome == AndroidOriginChapterOutcome.NotFound
                ? AndroidOriginChapterOutcome.Conflict : prior.Outcome };
        if (prior.Job is not { } existing || !MatchesOriginReadingSelection(existing, source, draft)
            || existing.ReaderAcceptedTextDigest is not null && existing.ReaderAcceptedTextDigest != OriginReadingTextDigest(draft.Text))
            return new(AndroidOriginChapterOutcome.Conflict);
        if (existing.ReaderAcceptedTextDigest is not null) return prior;
        var result = await transport.AcceptChapterAsync(owner, source, draft.ProviderReceiptDigest,
            draft.Text, explicitlyConfirmed: true, ct);
        if (!Current() || ct.IsCancellationRequested) return new(AndroidOriginChapterOutcome.Unauthorized);
        if (result.Outcome != AndroidOriginChapterOutcome.Available)
        {
            if (!result.UnknownRemoteOutcome && !result.RetryableReadFailure) return result with { Job = null };
            // The exact local selection is the existing acceptance outbox. A lost
            // response is reconciled by ONE authenticated read, never an immediate
            // second acceptance or a replacement chapter/image request.
            result = await transport.ReadChapterAsync(owner, source, ct);
            if (!Current() || ct.IsCancellationRequested) return new(AndroidOriginChapterOutcome.Unauthorized);
            if (result.Outcome == AndroidOriginChapterOutcome.NotFound) return new(AndroidOriginChapterOutcome.Conflict);
            if (result.Outcome != AndroidOriginChapterOutcome.Available)
                return result with { Job = null, UnknownRemoteOutcome = true };
        }
        if (result.Job is not { } job || !MatchesOriginReadingSelection(job, source, draft)
            || job.ReaderAcceptedTextDigest is not null && job.ReaderAcceptedTextDigest != OriginReadingTextDigest(draft.Text))
            return new(AndroidOriginChapterOutcome.Conflict);
        if (job.ReaderAcceptedTextDigest is null)
            return new(AndroidOriginChapterOutcome.Unavailable, UnknownRemoteOutcome: true, RetryableReadFailure: true);
        return result;
    }

    internal async Task<RetainedOriginBook?> LoadRetainedOriginBookAsync(CancellationToken ct, Func<bool> isCurrentPage)
        => (await LoadOriginBookReaderAsync(ct, isCurrentPage)).Book;

    internal Task<OriginBookReaderLoad> LoadOriginBookReaderAsync(CancellationToken ct, Func<bool> isCurrentPage)
        => LoadOriginBookAsync(ct, isCurrentPage, includeIllustrations: true);

    internal async Task<OriginStoryReadiness> LoadOriginStoryReadinessAsync(CancellationToken ct, Func<bool> isCurrentPage)
    {
        var loaded = await LoadOriginBookAsync(ct, isCurrentPage, includeIllustrations: false);
        var book = loaded.Book;
        return new(loaded.Display, book?.Digest, loaded.OpeningNotStarted,
            book?.OpeningSetupComplete == true, book?.HasReadCurrentStory == true,
            book?.Chapters.Any(chapter => book.ReadableChapter(chapter) is not null
                && !book.IsExportableChapter(chapter)) == true) { ReadingEdition = book };
    }

    private Task<OriginBookReaderLoad> LoadOriginBookAsync(CancellationToken ct, Func<bool> isCurrentPage,
        bool includeIllustrations)
    {
        var original = State;
        var unavailable = new OriginBookReaderLoad(original, null);
        return WithWorkspaceActivationGateAsync(async () =>
        {
            if (!isCurrentPage() || !CanReadRetainedOriginBook() || !IsNativeEditDisplayCurrent(original)
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id
                || _lifeModuleBookService is not { } service) return unavailable;
            var result = await ReadOriginBookAsync(owner,
                () => service.Load(owner, id, original.ContentRevision, original.SavedRevision), ct);
            ct.ThrowIfCancellationRequested();
            if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)) return unavailable;
            // Core has verified the owner and revisions before reporting an
            // absent decision ledger. This is a new story, not a lost book or
            // an account error. Never infer this from corruption/stale reads.
            if (original.Profile?.Created == false && result.Outcome == LifeModuleOriginDossierOutcomes.Missing
                && result.Blockers.SequenceEqual(["life-module-origin-history-unavailable"]))
                return unavailable with { OpeningNotStarted = true };
            if (result.Outcome != LifeModuleOriginDossierOutcomes.Success || result.Value is not { } projection
                || projection.CurrentTurn.WorkspaceId != id.Value || projection.VisibleChapters.Count == 0) return unavailable;
            OriginBookReadingState? readings = null;
            if (_originBookReadings is { } readingStore)
                readings = await ReadOriginBookAsync(owner, () =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)
                        || !TryAcquireDamageJournalOwner(owner, id, out var lease))
                        throw new OperationCanceledException("The book context changed.");
                    using (lease)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)) return null;
                        return readingStore.Load(owner.Owner.Value, id.Value);
                    }
                }, ct);
            OriginBookScenes? scenes = null;
            bool scenesUnavailable = false;
            if (includeIllustrations && _originBookScenes is { } sceneStore)
            {
                try
                {
                    scenes = await ReadOriginBookAsync(owner, () =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)
                            || !TryAcquireDamageJournalOwner(owner, id, out var lease))
                            throw new OperationCanceledException("The book context changed.");
                        using (lease) return sceneStore.Load(owner.Owner.Value, id.Value);
                    }, ct);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
                { scenesUnavailable = true; } // Damaged optional artwork must not make prose unreadable.
            }
            ct.ThrowIfCancellationRequested();
            if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)) return unavailable;
            OriginChapterNarrativeContext? opportunities = null;
            // Only the complete reader/authoring edition needs next-module
            // hints. Story readiness must not rebuild that catalog or depend
            // on its availability just to check saved reading acknowledgements.
            // Read the exact owner/turn from Core; no display-budget inference
            // and no timeline Open/Restore merely to obtain optional hints.
            if (includeIllustrations && !projection.CurrentTurn.IsTerminal
                && _originLifeModuleRuntime is { } originRuntime)
            {
                var request = new LifeModuleDecisionAvailabilityRequest(id.Value, original.ContentRevision,
                    original.SavedRevision, projection.CurrentTurn.TurnId, projection.CurrentTurn.DecisionDigest);
                var loaded = await ReadOriginBookAsync(owner, () => originRuntime.LoadAvailability(owner, request), ct);
                if (loaded.Outcome == LifeModuleOriginDossierOutcomes.Success && loaded.Value is { } availability)
                    opportunities = OriginBookOpportunityContext.Create(projection, availability, original.SavedRevision);
            }
            ct.ThrowIfCancellationRequested();
            if (!isCurrentPage() || !IsNativeEditDisplayCurrent(original)) return unavailable;
            // A lightweight read still retires changed prose, but knows
            // nothing about artwork. Never mistake unobserved scenes for an
            // empty archive, nor admit this incomplete edition for export.
            RetireDifferentBookEditions(original, readings?.Digest, scenes?.Digest,
                compareScenes: includeIllustrations);
            var book = new RetainedOriginBook(projection, readings, scenes, scenesUnavailable, opportunities);
            if (includeIllustrations) _retainedBooks.Add(book, original);
            else _retainedStoryBooks.Add(book, original);
            return new OriginBookReaderLoad(original, book);
        }, ct);
    }

    private Task<T> ReadOriginBookAsync<T>(Chummer.Application.Owners.OwnerContextStamp owner,
        Func<T> read, CancellationToken ct)
        => _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
            ? androidOwner.RunReadAsync(owner, read, ct) : Task.Run(read, ct);

    private Task<RetainedOriginBook?> RetainOriginChapterSourceAsync(RetainedOriginBook book,
        OriginNarrativeChapterProjection chapter, OriginChapterSource source, bool recoveredFromHub,
        Func<bool> isCurrentPage, CancellationToken ct, bool consentToAutomaticIllustrations = false)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (_originBookReadings is not { } store || book.Readings is not { } expected
                || !_retainedBooks.TryGetValue(book, out var original)
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id
                || !isCurrentPage() || !IsRetainedOriginBookCurrent(book) || !book.Chapters.Contains(chapter)) return null;
            var captured = OriginChapterSourceIdentity.Capture(source);
            var currentSource = book.AuthoringSource(chapter);
            string requestId = OriginChapterSourceIdentity.RequestId(captured);
            if (requestId != OriginChapterSourceIdentity.RequestId(currentSource)) return null;
            var existing = book.Reading(chapter) ?? new(chapter.ChapterId, null, null);
            // Legacy editions have no frozen source. A different retained job
            // is a conflict, not permission to rebind its prose or dispatch.
            if (existing.Selected is { } selected && selected.JobId != requestId
                || existing.Pending is { } pending && pending.JobId != requestId) return null;
            string digest = OriginChapterSourceIdentity.Digest(captured);
            if (existing.AuthoringSource is { } frozen && OriginChapterSourceIdentity.Digest(frozen) == digest
                && (!consentToAutomaticIllustrations || expected.IllustrationPolicy == OriginBookReadingState.AutomaticIllustrations)) return book;
            if (OriginChapterSourceIdentity.Digest(currentSource) != digest
                && (!recoveredFromHub || existing.Pending is not null || existing.Selected is not null)) return null;
            var next = expected with { IllustrationPolicy = consentToAutomaticIllustrations
                ? OriginBookReadingState.AutomaticIllustrations : expected.IllustrationPolicy,
                Chapters = expected.Chapters.Where(c => c.ChapterId != chapter.ChapterId)
                .Append(existing with { AuthoringSource = captured }).OrderBy(c => c.ChapterId, StringComparer.Ordinal).ToArray() };
            var saved = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!isCurrentPage() || !IsRetainedOriginBookCurrent(book)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease))
                    throw new OperationCanceledException("The book context changed.");
                using (lease) return store.Save(expected, next,
                    () => isCurrentPage() && IsRetainedOriginBookCurrent(book), ct);
            }, ct);
            bool current = isCurrentPage() && IsRetainedOriginBookCurrent(book);
            RetireDifferentBookEditions(original, saved.Digest, book.Scenes?.Digest);
            if (!current) return null;
            var updated = new RetainedOriginBook(book.Projection, saved, book.Scenes, book.ScenesUnavailable, book.Opportunities);
            _retainedBooks.Add(updated, original);
            return updated;
        }, ct);

    // The authenticated Hub job adapter will call this only after validating its
    // response provenance. It stages prose, never invokes a provider or adopts it.
    internal Task<RetainedOriginBook?> StageOriginBookProseDraftAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, Func<bool> isCurrentPage, CancellationToken ct)
        => ChangeBookReadingAsync(book, draft, stage: true, useForReading: false, isCurrentPage, ct);

    internal Task<RetainedOriginBook?> ReviewOriginBookProseDraftAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, bool useForReading, bool explicitlyConfirmed,
        Func<bool> isCurrentPage, CancellationToken ct)
        => useForReading && !explicitlyConfirmed ? Task.FromResult<RetainedOriginBook?>(null)
            : ChangeBookReadingAsync(book, draft, stage: false, useForReading, isCurrentPage, ct);

    private Task<RetainedOriginBook?> ChangeBookReadingAsync(RetainedOriginBook book,
        OriginBookProseDraft draft, bool stage, bool useForReading, Func<bool> isCurrentPage, CancellationToken ct,
        string? supersededDraftDigest = null)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (_originBookReadings is not { } store || book.Readings is not { } expected
                || !_retainedBooks.TryGetValue(book, out var original)
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id
                || !isCurrentPage() || !IsRetainedOriginBookCurrent(book)) return null;
            var chapter = book.Chapters.SingleOrDefault(c => c.ChapterId == draft.ChapterId);
            // Stale prose can be discarded, never selected for a changed chapter.
            if (chapter is null || !draft.IsValid() || (stage || useForReading) && !draft.Matches(chapter, book.Locale)) return null;
            var existing = book.Reading(chapter) ?? new(chapter.ChapterId, null, null);
            if (supersededDraftDigest is not null && (!stage || useForReading || existing.Selected is not null
                || existing.Pending?.DraftDigest != supersededDraftDigest)) return null;
            if (stage && existing.Selected?.DraftDigest == draft.DraftDigest) return book;
            if (stage && existing.Pending?.DraftDigest == draft.DraftDigest) return book;
            if (stage && existing.Pending is not null && existing.Pending.DraftDigest != draft.DraftDigest
                    && supersededDraftDigest is null
                || !stage && existing.Pending?.DraftDigest != draft.DraftDigest) return null;
            var nextChapter = stage ? existing with { Pending = draft }
                : existing with { Pending = null, Selected = useForReading ? draft : existing.Selected };
            var next = expected with { Chapters = expected.Chapters.Where(c => c.ChapterId != chapter.ChapterId)
                .Append(nextChapter).OrderBy(c => c.ChapterId, StringComparer.Ordinal).ToArray() };
            var saved = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!isCurrentPage() || !IsRetainedOriginBookCurrent(book)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease))
                    throw new OperationCanceledException("The book context changed.");
                using (lease) return store.Save(expected, next,
                    () => isCurrentPage() && IsRetainedOriginBookCurrent(book), ct);
            }, ct);
            // The durable reading edition changed, even if navigation changed
            // immediately after commit. Old open readers/export callbacks must
            // not keep treating their previous edition as current.
            bool current = isCurrentPage() && IsRetainedOriginBookCurrent(book);
            RetireDifferentBookEditions(original, saved.Digest, book.Scenes?.Digest);
            if (!current) return null;
            var updated = new RetainedOriginBook(book.Projection, saved, book.Scenes, book.ScenesUnavailable, book.Opportunities);
            _retainedBooks.Add(updated, original);
            return updated;
        }, ct);

    private void RetireDifferentBookEditions(CharacterOverviewState original, string? readingDigest, string? sceneDigest,
        bool compareScenes = true)
    {
        foreach (var entry in _retainedBooks)
            if (entry.Value.WorkspaceId == original.WorkspaceId
                && entry.Value.DisplayOwnerContext == original.DisplayOwnerContext
                && (entry.Key.Readings?.Digest != readingDigest || compareScenes && entry.Key.Scenes?.Digest != sceneDigest))
                _retainedBooks.Remove(entry.Key);
        foreach (var entry in _retainedStoryBooks)
            if (entry.Value.WorkspaceId == original.WorkspaceId
                && entry.Value.DisplayOwnerContext == original.DisplayOwnerContext
                && entry.Key.Readings?.Digest != readingDigest)
                _retainedStoryBooks.Remove(entry.Key);
    }

    internal bool CanSelectOriginBookScene(RetainedOriginBook book)
        => _originSceneDocuments is not null && CanRetainOriginBookScene(book);

    private bool CanRetainOriginBookScene(RetainedOriginBook book)
        => _originBookScenes is not null && book.Scenes is not null
            && !book.ScenesUnavailable && IsRetainedOriginBookCurrent(book);

    internal async Task<OriginBookScene?> PickOriginBookSceneAsync(RetainedOriginBook book,
        OriginNarrativeChapterProjection chapter, string description, Func<bool> isCurrentPage, CancellationToken ct)
    {
        bool Current() => isCurrentPage() && CanSelectOriginBookScene(book);
        if (!Current() || !book.Chapters.Contains(chapter)) return null;
        var candidate = await _originSceneDocuments!.OpenValidatedAsync(ct);
        if (candidate is null || !Current()) return null;
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!Current()) return null;
            if (candidate.EncodedLength is < 1 or > 4 * 1024 * 1024
                || candidate.EncodedBase64.Length > 4 * ((4 * 1024 * 1024 + 2) / 3)
                || candidate.DecodedMediaType is not ("image/png" or "image/jpeg")
                || candidate.PixelWidth is < 1 or > 4096 || candidate.PixelHeight is < 1 or > 4096)
                throw new InvalidDataException("The book scene must be a PNG/JPEG up to 4 MB and 4096 pixels per side.");
            byte[] bytes = Convert.FromBase64String(candidate.EncodedBase64);
            try
            {
                if (bytes.Length != candidate.EncodedLength || OriginBookScene.Hash(bytes) != candidate.EncodedSha256)
                    throw new InvalidDataException("The selected scene changed identity.");
                var scene = OriginBookScene.ForChapter(book, chapter, description, bytes);
                return Current() ? scene : null;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }, ct);
    }

    internal Task<RetainedOriginBook?> SaveOriginBookSceneAsync(RetainedOriginBook book,
        OriginNarrativeChapterProjection chapter, OriginBookScene? scene, bool explicitlyConfirmed,
        Func<bool> isCurrentPage, CancellationToken ct)
        => explicitlyConfirmed && CanSelectOriginBookScene(book)
            ? PersistOriginBookSceneAsync(book, chapter, scene, isCurrentPage, ct)
            : Task.FromResult<RetainedOriginBook?>(null);

    private Task<RetainedOriginBook?> PersistOriginBookSceneAsync(RetainedOriginBook book,
        OriginNarrativeChapterProjection chapter, OriginBookScene? scene,
        Func<bool> isCurrentPage, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (!isCurrentPage() || !CanRetainOriginBookScene(book)
                || !book.Chapters.Contains(chapter) || scene is not null && !scene.Matches(book, chapter)
                || !_retainedBooks.TryGetValue(book, out var original)
                || original.DisplayOwnerContext is not { } owner || original.WorkspaceId is not { } id) return null;
            var expected = book.Scenes!;
            var next = new OriginBookScenes(expected.Owner, expected.Workspace,
                expected.Scenes.Where(s => s.Identity.ChapterId != chapter.ChapterId)
                    .Concat(scene is null ? [] : new[] { scene }).OrderBy(s => s.Identity.ChapterId, StringComparer.Ordinal));
            var saved = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!isCurrentPage() || !IsRetainedOriginBookCurrent(book)
                    || !TryAcquireDamageJournalOwner(owner, id, out var lease))
                    throw new OperationCanceledException("The book context changed.");
                using (lease) return _originBookScenes!.Save(expected, next,
                    () => isCurrentPage() && IsRetainedOriginBookCurrent(book), ct);
            }, ct);
            bool current = isCurrentPage() && IsRetainedOriginBookCurrent(book);
            RetireDifferentBookEditions(original, book.Readings?.Digest, saved.Digest);
            if (!current) return null;
            var updated = new RetainedOriginBook(book.Projection, book.Readings, saved, opportunities: book.Opportunities);
            _retainedBooks.Add(updated, original);
            return updated;
        }, ct);

    internal async Task<bool> ExportRetainedOriginBookAsync(RetainedOriginBook book, AndroidSurfaceCopy copy,
        Func<bool> isCurrentPage, CancellationToken ct, bool epub = false)
    {
        // Admit an exact current edition once. After that, Save As owns its
        // immutable bytes: a newly completed chapter/image must not invalidate
        // an open picker. Runner revisions, page lifetime and the full owner
        // stamp still guard every write, including an owner A -> B -> A change.
        if (!IsRetainedOriginBookCurrent(book) || !_retainedBooks.TryGetValue(book, out var original))
            throw new OperationCanceledException("The book context changed.");
        bool Current() => isCurrentPage() && IsNativeEditDisplayCurrent(original);
        if (!Current()) throw new OperationCanceledException("The book context changed.");
        if (!book.HasExportableChapters) return false;
        byte[] bytes = await Task.Run(() => epub ? OriginBookEpub.Create(book, copy) : Encoding.UTF8.GetBytes(book.ToHtml(copy)), ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!Current()) throw new OperationCanceledException("The book context changed.");
            await using var stream = new MemoryStream(bytes, writable: false);
            return await _documents.SaveAsAsync(epub ? "origin-dossier.epub" : "origin-dossier.html",
                epub ? "application/epub+zip" : "text/html", stream, Current, ct);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
