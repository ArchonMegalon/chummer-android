using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

internal enum Sr5RunnerHistoryStatus { Idle, Loading, Ready, Unavailable, Retired }

/// <summary>Ephemeral UI lifetime only. No persisted history or operation authority.</summary>
internal sealed class Sr5RunnerHistorySession(
    Func<bool> current, Func<CancellationToken, Task<WorkspaceChangeHistoryResult?>> load)
{
    private CancellationTokenSource? _pending;
    private long _generation;
    internal Sr5RunnerHistoryStatus Status { get; private set; }
    internal WorkspaceChangeHistoryResult? Result { get; private set; }

    internal bool ObserveCurrent()
    {
        if (Status == Sr5RunnerHistoryStatus.Retired) return false;
        bool valid;
        try { valid = current(); }
        catch (Exception error) when (error is not OutOfMemoryException) { valid = false; }
        if (valid) return true;
        Stop();
        Status = Sr5RunnerHistoryStatus.Retired;
        return false;
    }

    internal void Stop()
    {
        ++_generation;
        CancellationTokenSource? pending = _pending;
        _pending = null;
        Result = null;
        if (Status != Sr5RunnerHistoryStatus.Retired) Status = Sr5RunnerHistoryStatus.Idle;
        pending?.Cancel();
        pending?.Dispose();
    }

    internal async Task LoadAsync(CancellationToken appearanceToken)
    {
        if (!ObserveCurrent() || Status == Sr5RunnerHistoryStatus.Loading) return;
        Stop();
        long generation = _generation;
        var pending = CancellationTokenSource.CreateLinkedTokenSource(appearanceToken);
        _pending = pending;
        CancellationToken token = pending.Token;
        Status = Sr5RunnerHistoryStatus.Loading;
        try
        {
            // Let the page paint loading feedback before local work begins.
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            if (!ObserveCurrent()) return;
            WorkspaceChangeHistoryResult? result = await load(token);
            token.ThrowIfCancellationRequested();
            if (generation != _generation || !ObserveCurrent()) return;
            Result = result;
            Status = result is null ? Sr5RunnerHistoryStatus.Unavailable : Sr5RunnerHistoryStatus.Ready;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Neither exception text nor diagnostic payloads belong on this surface.
            if (generation == _generation && ObserveCurrent()) Status = Sr5RunnerHistoryStatus.Unavailable;
        }
        finally
        {
            if (ReferenceEquals(_pending, pending))
            {
                _pending = null;
                pending.Dispose();
                if (Status == Sr5RunnerHistoryStatus.Loading) Status = Sr5RunnerHistoryStatus.Idle;
            }
        }
    }
}
