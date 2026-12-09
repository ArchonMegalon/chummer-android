using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    public async Task EnrollWorkspaceOriginAsync(FileWorkspaceStore store,
        IOwnerContextLeaseAccessor owners, OwnerContextStamp stamp, Guid originalOperation, CancellationToken ct = default)
    {
        var expected = RequireContinuationOwner(stamp);
        var grant = await ReadContinuationGrantAsync(expected, ct);
        await WorkspaceOriginEnrollmentClient.EnrollAsync(store.WorkspaceOriginTrust, owners, stamp, grant.InstallationId,
            originalOperation, new OriginTransport(this, expected, grant), ct);
        RequireContinuationOwnerCurrent(expected);
    }

    public async Task<FileWorkspaceStore.OriginTrustDomain.VerifiedOriginEnrollment> AuthorizeWorkspaceOriginHistoryAsync(
        FileWorkspaceStore store, IOwnerContextLeaseAccessor owners, OwnerContextStamp stamp,
        Guid originalRead, string exactHistoryDigest, CancellationToken ct = default)
        => await AuthorizeWorkspaceOriginHistoryAsync(store, owners, stamp, originalRead, exactHistoryDigest, null, ct);

    private async Task<FileWorkspaceStore.OriginTrustDomain.VerifiedOriginEnrollment> AuthorizeWorkspaceOriginHistoryAsync(
        FileWorkspaceStore store, IOwnerContextLeaseAccessor owners, OwnerContextStamp stamp,
        Guid originalRead, string exactHistoryDigest, Action<WorkspaceOriginSnapshot>? observed, CancellationToken ct)
    {
        var expected = RequireContinuationOwner(stamp);
        var grant = await ReadContinuationGrantAsync(expected, ct);
        var transport = new OriginTransport(this, expected, grant);
        await WorkspaceOriginEnrollmentClient.EnsureEnrolledAsync(store.WorkspaceOriginTrust, owners, stamp,
            grant.InstallationId, grant.GrantId, transport, ct);
        var result = await WorkspaceOriginEnrollmentClient.RefreshAsync(store.WorkspaceOriginTrust, owners, stamp, grant.InstallationId,
            originalRead, exactHistoryDigest, transport, ct);
        RequireContinuationOwnerCurrent(expected);
        // Observe only after Core has accepted issuer evidence for this exact read.
        observed?.Invoke(transport.LastSnapshot ?? throw InvalidEnvironment());
        return result;
    }

    public async Task<WorkspaceOriginPublicationProof> PrepareWorkspaceOriginPublicationAsync(FileWorkspaceStore store,
        IOwnerContextLeaseAccessor owners, OwnerContextStamp stamp, Guid operation, ReadOnlyMemory<byte> bytes,
        WorkspaceRuleEnvironmentTransfer transfer, CancellationToken ct = default)
    {
        string history = store.InspectOriginHistoryDigest(bytes, transfer.Binding) ?? "";
        var verified = await AuthorizeWorkspaceOriginHistoryAsync(store, owners, stamp, Guid.NewGuid(), history, ct);
        return store.WorkspaceOriginTrust.CreatePublicationProof(owners, stamp, verified, operation, transfer, history);
    }

    private sealed class OriginTransport(AndroidAccountLinkService service, AndroidAccountOwnerState expected, StoredGrant grant)
        : IWorkspaceOriginEnrollmentTransport
    {
        internal WorkspaceOriginSnapshot? LastSnapshot { get; private set; }
        internal WorkspaceOriginSnapshot? ReviewedAuthority { get; init; }

        public async Task<T> SendAsync<T>(string action, WorkspaceOriginRequest request, WorkspaceOriginProof? proof, CancellationToken ct)
        {
            if (action is not ("begin" or "prove" or "recover" or "snapshot")) throw new InvalidDataException();
            service.RequireContinuationOwnerCurrent(expected);
            var body = CaptureContinuationRequest(new { installationId = grant.InstallationId, request, proof });
            if (System.Text.Encoding.UTF8.GetByteCount(body.GetRawText()) > WorkspaceOriginProtocol.MaximumWireBytes) throw new InvalidDataException();
            using var response = await service.PostWorkspaceTransferAsync(expected, grant,
                "/api/v2/install-linking/origins/" + action, body, ct);
            service.RequireContinuationOwnerCurrent(expected);
            if (!response.IsSuccessStatusCode) throw new IOException("origin-authority-refused; reconcile original operation");
            var json = await service._httpTransport.ReadJsonAsync<JsonElement>(response, ct);
            service.RequireContinuationOwnerCurrent(expected);
            RejectContinuationWireDuplicates(json);
            if (System.Text.Encoding.UTF8.GetByteCount(json.GetRawText()) > WorkspaceOriginProtocol.MaximumWireBytes) throw new InvalidDataException();
            var value = json.Deserialize<T>(WorkspaceOriginProtocol.Json) ?? throw new InvalidDataException();
            if (value is WorkspaceOriginSigned<WorkspaceOriginSnapshot> signed)
            {
                if (ReviewedAuthority is { } reviewed && !SameReviewedOriginAuthority(reviewed, signed.Payload))
                    throw InvalidEnvironment();
                LastSnapshot = signed.Payload;
            }
            return value;
        }
    }
}
