using Chummer.Presentation.Overview;
using Custody = Chummer.Android.Native.RunnerSessionCoordinator.CompletionAiCustodyState;

namespace Chummer.Android.Native;

/// <summary>
/// UI-thread state for one suggestions page. Only the coordinator can inspect or
/// change durable requests. An absent observation never authorizes another Send.
/// </summary>
internal sealed class CompletionSuggestionSession
{
    internal sealed class Observation(CharacterOverviewState display, long appearance, Custody custody, bool confirmed)
    {
        internal CharacterOverviewState Display { get; } = display;
        internal long Appearance { get; } = appearance;
        internal Custody State { get; } = custody;
        internal bool ConfirmedQuality { get; } = confirmed && custody == Custody.Retained;
    }

    internal sealed class Send(CancellationToken pageToken) : IDisposable
    {
        private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(pageToken);
        internal CancellationToken Token => _lifetime.Token;
        internal RunnerSessionCoordinator.CompletionAiAttempt Attempt { get; } = new();
        internal void Cancel() => _lifetime.Cancel();
        public void Dispose() => _lifetime.Dispose();
    }

    private long? _pendingRead;
    internal Observation? Observed { get; private set; }
    internal long ReadVersion { get; private set; }
    internal bool HasOriginal => Observed?.State == Custody.Retained;
    internal Send? Pending { get; private set; }
    internal bool Recovering { get; private set; }
    internal bool CanSend => Pending is null && !Recovering && Observed?.State == Custody.Empty;

    internal void ForgetObservation()
    {
        Observed = null;
        _pendingRead = null;
    }

    internal long BeginRead()
    {
        Observed = null;
        _pendingRead = ++ReadVersion;
        return ReadVersion;
    }

    internal bool Publish(long read, Observation observation)
    {
        if (read != _pendingRead) return false;
        _pendingRead = null;
        Observed = observation;
        return true;
    }

    internal async Task<bool> ReadAsync(RunnerSessionCoordinator coordinator, CharacterOverviewState display,
        long appearance, Func<bool> scopeCurrent, CancellationToken token)
    {
        bool Current() => !token.IsCancellationRequested && scopeCurrent();
        if (!Current()) return false;
        long read = BeginRead();
        Custody custody;
        bool confirmed = false;
        try
        {
            custody = await coordinator.ReadCreationCompletionAiCustodyAsync(token);
            if (read != _pendingRead || !Current()) return false;
            confirmed = custody == Custody.Retained && await coordinator.HasConfirmedCreationCompletionQualityAsync(token);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception error) when (error is not OutOfMemoryException) { custody = Custody.Unavailable; }
        return read == _pendingRead && Current() && Publish(read, new(display, appearance, custody,
            confirmed && coordinator.IsCreationFinalizationDisplayCurrent(display)));
    }

    internal Send? StartSend(CancellationToken pageToken)
    {
        if (!CanSend || pageToken.IsCancellationRequested) return null;
        ForgetObservation();
        return Pending = new Send(pageToken);
    }

    internal void EndSend(Send send)
    {
        if (ReferenceEquals(Pending, send)) Pending = null;
        send.Dispose();
    }

    // Stop can overlap a pending Send. It owns the recovery read even when the
    // canceled Send reaches its finally block before Stop has finished.
    internal bool StartRecovery()
    {
        if (Recovering) return false;
        Recovering = true;
        return true;
    }

    internal void EndRecovery() => Recovering = false;
}
