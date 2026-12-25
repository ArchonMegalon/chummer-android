using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    // Only signed READ requests are prepared. No response, grant of campaign permission,
    // paid command, private key or bearer escapes the account service. A finite budget
    // fails closed; it never replenishes credentials under Core's non-reentrant lease.
    internal async Task<NativeCampaignOperation?> AdmitNativeCampaignOperationAsync(
        OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationCompletionIdentity identity, Func<bool> isCurrent,
        CancellationToken ct = default, AndroidNativeCampaignHttpTransport? transport = null,
        CharacterCreationCampaignPhase admittedPhase = CharacterCreationCampaignPhase.Preparation,
        bool purchaseExecution = false, bool sourcebookSelection = false, string? nativeResultSchema = null,
        TimeProvider? clock = null, bool singleObservation = false)
        => (await AdmitNativeCampaignOperationWithFailureAsync(owner, selection, identity, isCurrent, ct, transport,
            admittedPhase, purchaseExecution, sourcebookSelection, nativeResultSchema, clock, singleObservation)
            .ConfigureAwait(false)).Operation;

    // Keep the nullable admission contract for existing callers. Preparation alone
    // consumes this static reason; no exception or credential data crosses the seam.
    internal readonly record struct NativeCampaignAdmissionResult(
        NativeCampaignOperation? Operation, NativeCampaignCurrentFailure? Failure);

    internal Task<NativeCampaignAdmissionResult> AdmitNativeCampaignOperationWithFailureAsync(
        OwnerContextStamp owner, CompletionRoundSelection selection,
        WorkspaceContinuationCompletionIdentity identity, Func<bool> isCurrent,
        CancellationToken ct = default, AndroidNativeCampaignHttpTransport? transport = null,
        CharacterCreationCampaignPhase admittedPhase = CharacterCreationCampaignPhase.Preparation,
        bool purchaseExecution = false, bool sourcebookSelection = false, string? nativeResultSchema = null,
        TimeProvider? clock = null, bool singleObservation = false)
    {
        if (admittedPhase is not (CharacterCreationCampaignPhase.Preparation or CharacterCreationCampaignPhase.Review
                or CharacterCreationCampaignPhase.Apply) || OwnerAuthority.IsLeaseHeldOnCurrentThread
            || sourcebookSelection && !purchaseExecution
            || nativeResultSchema is not null && (nativeResultSchema != CompletionNativeCampaignProtocol.ResultSchema
                || !purchaseExecution || !sourcebookSelection))
            return Task.FromResult(new NativeCampaignAdmissionResult(null, NativeCampaignCurrentFailure.Failed));
        AndroidAccountOwnerState expected;
        try { expected = RequireContinuationOwner(owner); }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(new NativeCampaignAdmissionResult(null, NativeCampaignCurrentFailure.Failed));
        }
        return Task.Run(async () =>
        {
            var prepared = new List<NativeCampaignPacket>();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var admissionClock = clock ?? TimeProvider.System;
            long signingStartedAt = 0;
            var signingBudget = TimeSpan.FromSeconds(CompletionNativeCampaignProtocol.MaximumSeconds);
            // Keep the real cancellation timer and the separate post-signing lifetime.
            deadline.CancelAfter(signingBudget);
            void Current()
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (admissionClock.GetElapsedTime(signingStartedAt) >= signingBudget)
                    throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.Expired);
                RequireContinuationOwnerCurrent(expected);
                if (!ReferenceEquals(RequireContinuationOwner(owner), expected) || !isCurrent())
                    throw new UnauthorizedAccessException();
            }
            try
            {
                signingStartedAt = admissionClock.GetTimestamp();
                Current();
                var grant = await ReadContinuationGrantAsync(expected, deadline.Token).ConfigureAwait(false);
                Current();
                // Detached quality planning disposes each admission after one read.
                // Other callers retain their existing per-phase packet budget.
                int observationCount = singleObservation ? 1 : NativeCampaignOperation.ObservationsPerPhase;
                foreach (var phase in new[] { admittedPhase })
                for (int i = 0; i < observationCount; i++)
                {
                    Current();
                    var comparison = new CompletionNativeCampaignRequest(nativeResultSchema == CompletionNativeCampaignProtocol.ResultSchema
                        ? CompletionNativeCampaignProtocol.ResultSchema
                        : sourcebookSelection ? CompletionNativeCampaignProtocol.SourcebookSchema : purchaseExecution
                            ? CompletionNativeCampaignProtocol.PurchaseSchema : CompletionNativeCampaignProtocol.Schema,
                        grant.InstallationId, Guid.NewGuid().ToString("N"),
                        new(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision), selection, identity, phase);
                    if (!(nativeResultSchema == CompletionNativeCampaignProtocol.ResultSchema
                        ? CompletionNativeCampaignProtocol.ValidResultRequest(comparison)
                        : sourcebookSelection ? CompletionNativeCampaignProtocol.ValidSourcebookRequest(comparison)
                        : purchaseExecution ? CompletionNativeCampaignProtocol.ValidPurchaseRequest(comparison)
                        : CompletionNativeCampaignProtocol.ValidRequest(comparison))) throw new InvalidDataException();
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(comparison, NativeCampaignJson);
                    var packet = new NativeCampaignPacket(comparison, bytes);
                    prepared.Add(packet); // owns bytes even when signing fails
                    if (bytes.Length > CompletionNativeCampaignProtocol.MaximumRequestBytes) throw new InvalidDataException();
                    await CreateContinuationAuthority(expected, grant, static () => { })
                        .ApplyAsync(packet.Message, bytes, deadline.Token).ConfigureAwait(false);
                    Current();
                    packet.Message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", grant.AccessToken);
                }
                Current();
                var result = new NativeCampaignOperation(this, expected, owner, isCurrent, prepared.ToArray(),
                    transport ?? _nativeCampaignTransportFactory(), ct, clock);
                prepared.Clear(); // ownership transferred only after the complete capture
                return new NativeCampaignAdmissionResult(result, null);
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                // No raw signing, transport, identity or credential error leaves this seam.
                // Caller cancellation stays distinct from the admission deadline.
                var failure = !ct.IsCancellationRequested
                    && (error is NativeCampaignCurrentException { Failure: NativeCampaignCurrentFailure.Expired }
                        || error is OperationCanceledException && deadline.IsCancellationRequested)
                    ? NativeCampaignCurrentFailure.Expired : NativeCampaignCurrentFailure.Failed;
                return new NativeCampaignAdmissionResult(null, failure);
            }
            finally { foreach (var packet in prepared) packet.Dispose(); }
        }, ct);
    }

    internal sealed class NativeCampaignPacket : IDisposable
    {
        internal CompletionNativeCampaignRequest Comparison { get; }
        internal HttpRequestMessage Message { get; }
        private readonly byte[] bytes;
        private int disposed;
        internal NativeCampaignPacket(CompletionNativeCampaignRequest comparison, byte[] bytes)
        {
            Comparison = comparison;
            this.bytes = bytes;
            Message = new NativeCampaignRequestMessage(new(AndroidAccountLinkHttpTransport.TrustedOrigin,
                comparison.Schema is CompletionNativeCampaignProtocol.PurchaseSchema or CompletionNativeCampaignProtocol.SourcebookSchema
                    or CompletionNativeCampaignProtocol.ResultSchema
                    ? CompletionNativeCampaignProtocol.PurchasePath : CompletionNativeCampaignProtocol.Path))
            {
                Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new ByteArrayContent(bytes)
            };
            Message.Content.Headers.ContentType = new("application/json");
            Message.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            Message.Headers.Authorization = null;
            Message.Headers.Clear();
            Message.Dispose();
            CryptographicOperations.ZeroMemory(bytes);
        }
        public override string ToString() => nameof(NativeCampaignPacket);
    }

    private sealed class NativeCampaignRequestMessage(Uri uri) : HttpRequestMessage(HttpMethod.Post, uri)
    {
        public override string ToString() => nameof(NativeCampaignRequestMessage);
    }

    // Static failure categories only: no account, credential or character data.
    // These do not relax the predicate or confer any recovery/retry authority.
    internal enum NativeCampaignCurrentFailure { Disposed, Failed, Expired, CredentialChanged, OwnerChanged, HostChanged }
    internal sealed class NativeCampaignCurrentException(NativeCampaignCurrentFailure failure) : UnauthorizedAccessException
    {
        internal NativeCampaignCurrentFailure Failure { get; } = failure;
    }

    internal sealed class NativeCampaignOperation : ICharacterCreationCampaignAuthority, IDisposable
    {
        internal const int ObservationsPerPhase = 32;
        private readonly AndroidAccountLinkService account;
        private readonly AndroidAccountOwnerState credential;
        private readonly OwnerContextStamp owner;
        private readonly Func<bool> isCurrent;
        private readonly NativeCampaignPacket[] packets;
        private readonly AndroidNativeCampaignHttpTransport transport;
        private readonly CancellationToken operationToken;
        private readonly TimeProvider clock;
        private readonly long admittedAt;
        private readonly int[] next = new int[3];
        private int busy, disposed, failed, currentFailure;
        private CharacterCreationCampaignObservation? firstObservation;
        internal bool HasFailed => Volatile.Read(ref failed) != 0;
        internal bool HasExpired => Volatile.Read(ref currentFailure) == (int)NativeCampaignCurrentFailure.Expired + 1;
        // Comparison evidence only; never a reusable campaign capability.
        internal CharacterCreationCampaignObservation? InitialObservation => firstObservation;
        internal NativeCampaignOperation(AndroidAccountLinkService account, AndroidAccountOwnerState credential,
            OwnerContextStamp owner, Func<bool> isCurrent, NativeCampaignPacket[] packets,
            AndroidNativeCampaignHttpTransport transport, CancellationToken operationToken, TimeProvider? clock = null)
        {
            this.account = account; this.credential = credential; this.owner = owner;
            this.isCurrent = isCurrent; this.packets = packets; this.transport = transport;
            this.operationToken = operationToken;
            this.clock = clock ?? TimeProvider.System;
            admittedAt = this.clock.GetTimestamp();
        }
        private void Current(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); operationToken.ThrowIfCancellationRequested();
            // Preserve the original evaluation order, short circuiting and single reads.
            if (Volatile.Read(ref disposed) != 0) throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.Disposed);
            if (Volatile.Read(ref failed) != 0) throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.Failed);
            if (clock.GetElapsedTime(admittedAt) >= TimeSpan.FromSeconds(60))
                throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.Expired);
            if (!ReferenceEquals(account.OwnerAuthority.Capture(), credential))
                throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.CredentialChanged);
            if (!ReferenceEquals(account.RequireContinuationOwner(owner), credential))
                throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.OwnerChanged);
            if (!isCurrent()) throw new NativeCampaignCurrentException(NativeCampaignCurrentFailure.HostChanged);
        }
        public CharacterCreationCampaignObservation Observe(CharacterCreationCampaignPhase phase, CancellationToken ct)
        {
            // Core calls this synchronously on its worker, including after temp-file flush.
            // No async credential/signing work, UI dispatch or owner reacquisition occurs here.
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref failed, 1);
                return Unavailable();
            }
            CancellationToken observationDeadlineToken = default;
            try
            {
                Current(ct);
                int index = phase switch
                {
                    CharacterCreationCampaignPhase.Preparation => 0,
                    CharacterCreationCampaignPhase.Review => 1,
                    CharacterCreationCampaignPhase.Apply => 2,
                    _ => -1
                };
                if (index < 0
                    || packets[0].Comparison.Phase != phase
                    || next[index] >= ObservationsPerPhase || next[index] >= packets.Length)
                    throw new InvalidOperationException();
                // Consumed before I/O. Never resend a packet after unknown transport outcome.
                var packet = packets[next[index]++];
                using (packet)
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, operationToken))
                {
                    observationDeadlineToken = deadline.Token;
                    deadline.CancelAfter(TimeSpan.FromSeconds(CompletionNativeCampaignProtocol.MaximumSeconds));
                    var response = transport.Observe(packet.Message, packet.Comparison, deadline.Token);
                    Current(deadline.Token);
                    var state = response.State switch
                    {
                        CompletionNativeCampaignState.AuthenticatedAbsence => CharacterCreationCampaignState.AuthenticatedAbsence,
                        CompletionNativeCampaignState.AdmittedCampaign => CharacterCreationCampaignState.AdmittedUnchangedPolicy,
                        CompletionNativeCampaignState.Denied => CharacterCreationCampaignState.Denied,
                        _ => CharacterCreationCampaignState.Unavailable
                    };
                    var failure = response.Failure switch
                    {
                        CompletionNativeCampaignFailure.None => CharacterCreationCampaignFailure.None,
                        CompletionNativeCampaignFailure.UnsupportedRequirement => CharacterCreationCampaignFailure.UnsupportedRequirement,
                        CompletionNativeCampaignFailure.Denied => CharacterCreationCampaignFailure.Denied,
                        _ => CharacterCreationCampaignFailure.Unavailable
                    };
                    if (failure != CharacterCreationCampaignFailure.None)
                    {
                        Interlocked.Exchange(ref failed, 1);
                    }
                    var observation = new CharacterCreationCampaignObservation(state,
                        response.AuthorityTransitionDigest is { } transition
                            ? new(CharacterCreationCampaignBinding.SchemaV1, packet.Comparison.CoreIdentity, transition) : null, failure);
                    // Core rejects state/binding drift even when transport succeeded.
                    // Latch that refusal too, so a blocked review cannot admit a new
                    // phase after the authority changes back. Return the actual read.
                    if (firstObservation is not null && firstObservation != observation)
                        Interlocked.Exchange(ref failed, 1);
                    firstObservation ??= observation;
                    return observation;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Interlocked.Exchange(ref failed, 1);
                throw;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                if (error is NativeCampaignCurrentException currentError)
                    Interlocked.CompareExchange(ref currentFailure, (int)currentError.Failure + 1, 0);
                // Only cancellation of this observation's deadline, without either
                // parent cancelling, proves internal expiry. Keep other failures generic.
                else if (error is OperationCanceledException cancellation
                    && cancellation.CancellationToken == observationDeadlineToken
                    && observationDeadlineToken.IsCancellationRequested
                    && !ct.IsCancellationRequested && !operationToken.IsCancellationRequested)
                    Interlocked.CompareExchange(ref currentFailure, (int)NativeCampaignCurrentFailure.Expired + 1, 0);
                Interlocked.Exchange(ref failed, 1);
                return Unavailable();
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
        private static CharacterCreationCampaignObservation Unavailable()
            => new(CharacterCreationCampaignState.Unavailable, null, CharacterCreationCampaignFailure.Unavailable);
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            transport.Dispose();
            foreach (var packet in packets) packet.Dispose();
        }
        public override string ToString() => nameof(NativeCampaignOperation);
    }
}
