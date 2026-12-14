using Chummer.Application.Owners;

namespace Chummer.Android.Platform;

public enum AndroidAccountLinkStatus
{
    Loading,
    Unlinked,
    Pending,
    Linked,
    Error
}

public sealed record AndroidAccountLinkSnapshot(
    AndroidAccountLinkStatus Status,
    string Label,
    string? Detail = null,
    DateTimeOffset? GrantExpiresAtUtc = null)
{
    public bool IsLinked => Status == AndroidAccountLinkStatus.Linked;
    public bool IsPending => Status == AndroidAccountLinkStatus.Pending;
    public bool IsLoading => Status == AndroidAccountLinkStatus.Loading;
}

public static class AndroidAccountErasureConfirmation
{
    public const string RequiredPhrase = "ERASE MY CHUMMER ACCOUNT";
}

public sealed record AndroidAccountErasureComponentReceipt(
    string Component,
    bool Completed,
    int RecordsRemoved,
    string ReceiptSha256);

public sealed record AndroidAccountErasureReceipt(
    bool Erased,
    string SubjectKeySha256,
    string? UserKeySha256,
    IReadOnlyList<AndroidAccountErasureComponentReceipt> Components,
    DateTimeOffset ErasedAtUtc,
    string ReceiptSha256)
{
    // Only the account service may attach this process-local correlation after
    // authenticating the exact grant used for erasure. A serialized receipt,
    // UI snapshot, installation ID or receipt HMAC cannot mint this authority.
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? LocalWorkspaceOwnerKey { get; init; }
}

public sealed record AndroidOnlineCharacter(
    string WorkspaceId,
    string RulesetId,
    string Format,
    string Payload,
    DateTimeOffset UpdatedAtUtc,
    string Name,
    string Alias,
    string Metatype);

public sealed record AndroidLinkedGroupMember(string Role, string? RunnerHandle);

public sealed record AndroidLinkedGroup(
    string GroupId,
    string Name,
    string GroupType,
    string Visibility,
    string Role,
    bool CanManage,
    string? RunnerDossierId,
    string? RunnerHandle,
    IReadOnlyList<AndroidLinkedGroupMember> Members,
    DateTimeOffset UpdatedAtUtc)
{
    // Optional on older Hub replies. This is the signed-in member's own ticket.
    public string? RunnerTicketId { get; init; }
    public override string ToString() => nameof(AndroidLinkedGroup);
}

/// <summary>Exact selected runner and ticket context, captured from fresh owner-bound reads.</summary>
public sealed record AndroidRunnerGrantReviewContext(
    OwnerContextStamp OriginalOwner, string GroupId, string RunnerTicketId, string RunnerDossierId,
    string BriefRevision, string WorkspaceId, long ExpectedRemoteRevision,
    string ExpectedServerToken, string ExpectedContinuationDigest)
{
    public override string ToString() => nameof(AndroidRunnerGrantReviewContext);
}

public enum AndroidRunnerGrantReviewOutcome
{
    Review, Confirmed, Missing, Stale, OwnerChanged, OwnerLeaseHeld, ConsentRequired,
    InvalidRequest, InvalidResponse, Rejected, Canceled, Unavailable, UnknownConfirmation
}

/// <summary>Verified review information only; never permission to apply grants to a character.</summary>
public sealed record AndroidRunnerGrantReview(
    string ReviewId, long BindingVersion, string RunnerDossierId, string WorkspaceId,
    long RemoteRevision, string ContinuationDigest, AndroidRunnerGrantsReview Grants)
{
    public override string ToString() => nameof(AndroidRunnerGrantReview);
}

public sealed record AndroidRunnerGrantReviewResult(
    AndroidRunnerGrantReviewOutcome Outcome, AndroidRunnerGrantReview? Review = null,
    bool UnknownConfirmationOutcome = false)
{
    public override string ToString() => nameof(AndroidRunnerGrantReviewResult);
}

public sealed record AndroidChronicleDraft(
    string Title,
    string BookKind,
    string Audience,
    string SourceSummary,
    string ModelKey,
    int TargetChapterCount,
    int TargetWordsPerChapter,
    bool IncludeRunnerRoster,
    bool IncludeCover,
    bool IncludeTranslation,
    bool IncludeAudiobook,
    bool ExternalProcessingConsent,
    bool ParticipantConsentConfirmed,
    bool RedactionReviewed,
    bool SourceRightsConfirmed,
    bool SpoilerReviewConfirmed = false);

public sealed record AndroidChronicleProject(
    string ChronicleProjectId,
    string Title,
    string BookKind,
    string Audience,
    string Status,
    string SourceSummary,
    string ModelKey,
    int TargetChapterCount,
    int TargetWordsPerChapter,
    bool IncludeRunnerRoster,
    IReadOnlyList<string> RunnerRoster,
    bool IncludeCover,
    bool IncludeTranslation,
    bool IncludeAudiobook,
    bool ExternalProcessingConsent,
    bool ParticipantConsentConfirmed,
    bool RedactionReviewed,
    bool SourceRightsConfirmed,
    int SourcePacketVersion,
    string SourcePacketSha256,
    int EstimatedCredits,
    string Provider,
    bool OperatorRequired,
    bool UnattendedAutomationAllowed,
    string? ExternalProjectRef,
    string? ArtifactUrl,
    string? ArtifactSha256,
    string? ExportFormat,
    DateTimeOffset? SourceApprovedAtUtc,
    DateTimeOffset? HandoffApprovedAtUtc,
    DateTimeOffset? OutlineApprovedAtUtc,
    DateTimeOffset? ArtifactImportedAtUtc,
    DateTimeOffset? PublicationApprovedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    bool SpoilerReviewConfirmed = false,
    DateTimeOffset? GenerationApprovedAtUtc = null,
    DateTimeOffset? ExternalSendApprovedAtUtc = null,
    DateTimeOffset? UploadApprovedAtUtc = null);

public sealed record AndroidChroniclePacket(
    string FileName,
    string MediaType,
    string ContentBase64,
    string Sha256);

/// <summary>Local credential hydration required before an owner-bound Shell can load.</summary>
public interface IAndroidAccountLocalIdentityInitializer
{
    Task InitializeLocalIdentityAsync(CancellationToken cancellationToken = default);
}

/// <summary>Opaque, process-local approval for one credential or pending-link generation.</summary>
public sealed class AndroidAccountUnlinkRequest
{
    internal AndroidAccountUnlinkRequest(AndroidAccountOwnerState owner,
        AndroidAccountLinkSnapshot? pendingSnapshot = null)
        => (Owner, PendingSnapshot) = (owner, pendingSnapshot);
    internal AndroidAccountOwnerState Owner { get; }
    internal AndroidAccountLinkSnapshot? PendingSnapshot { get; }
    public override string ToString() => "AndroidAccountUnlinkRequest [REDACTED]";
}

public interface IAndroidAccountLinkService
{
    event EventHandler? Changed;

    AndroidAccountLinkSnapshot Snapshot { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task BeginLinkAsync(CancellationToken cancellationToken = default);

    Task ResumePendingLinkAsync(Uri? callbackUri = null, CancellationToken cancellationToken = default);

    Task UnlinkAsync(CancellationToken cancellationToken = default);

    AndroidAccountUnlinkRequest? CaptureUnlinkRequest() => null;

    // False means expired approval; true means the attempt belongs to this binding.
    // Snapshot still describes the actual outcome (including offline retention).
    // Implementations without a credential authority cannot authorize a delayed prompt.
    Task<bool> UnlinkAsync(AndroidAccountUnlinkRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(false);

    Task OpenAccountAsync(CancellationToken cancellationToken = default);

    Task<AndroidAccountErasureReceipt> EraseAccountAsync(
        string confirmation,
        CancellationToken cancellationToken = default);

    Task<AndroidAccountErasureReceipt> EraseAccountAsync(
        string confirmation, Func<bool> isOriginalContextCurrent,
        CancellationToken cancellationToken = default)
        => Task.FromException<AndroidAccountErasureReceipt>(
            new InvalidOperationException("Context-bound account deletion is unavailable."));

    Task<IReadOnlyList<AndroidOnlineCharacter>> ListOnlineCharactersAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AndroidLinkedGroup>> ListGroupsAsync(CancellationToken cancellationToken = default);

    // The thread-safe callback must observe the original owner, exact selected runner, ticket and
    // fresh continuation/brief context. Return null if any selection or approval is no longer current.
    // This signed read is also the only recovery operation after an unknown confirmation.
    Task<AndroidRunnerGrantReviewResult> ReadRunnerGrantReviewAsync(
        AndroidRunnerGrantReviewContext context, Func<AndroidRunnerGrantReviewContext?> captureCurrentContext,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new AndroidRunnerGrantReviewResult(AndroidRunnerGrantReviewOutcome.Unavailable));

    // Explicit owner approval applies only to this context and its reviewed revision.
    // A confirmation associates the runner only. It never applies grants or activates hosted AI.
    Task<AndroidRunnerGrantReviewResult> ConfirmRunnerGrantReviewAsync(
        AndroidRunnerGrantReviewContext context, bool ownerApproved,
        Func<AndroidRunnerGrantReviewContext?> captureCurrentContext, CancellationToken cancellationToken = default)
        => Task.FromResult(new AndroidRunnerGrantReviewResult(AndroidRunnerGrantReviewOutcome.Unavailable));

    Task<AndroidLinkedGroup> CreateGroupAsync(
        string name,
        string visibility,
        CancellationToken cancellationToken = default);

    Task<AndroidLinkedGroup> UpdateGroupAsync(
        string groupId,
        string name,
        string visibility,
        CancellationToken cancellationToken = default);

    Task<Uri> CreateGroupInviteAsync(string groupId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AndroidChronicleProject>> ListChroniclesAsync(
        string groupId,
        CancellationToken cancellationToken = default);

    Task<AndroidChronicleProject> CreateChronicleAsync(
        string groupId,
        AndroidChronicleDraft draft,
        CancellationToken cancellationToken = default);

    Task<AndroidChronicleProject> ReviseChronicleAsync(
        string groupId,
        string chronicleProjectId,
        AndroidChronicleDraft draft,
        CancellationToken cancellationToken = default);

    Task<AndroidChronicleProject> AdvanceChronicleAsync(
        string groupId,
        string chronicleProjectId,
        string action,
        string? externalProjectRef = null,
        string? artifactUrl = null,
        string? artifactSha256 = null,
        string? exportFormat = null,
        CancellationToken cancellationToken = default);

    Task<AndroidChroniclePacket> DownloadChroniclePacketAsync(
        string groupId,
        string chronicleProjectId,
        CancellationToken cancellationToken = default);

    Task<AndroidChroniclePacket> DownloadChronicleHandoffAsync(
        string groupId,
        string chronicleProjectId,
        CancellationToken cancellationToken = default);
}
