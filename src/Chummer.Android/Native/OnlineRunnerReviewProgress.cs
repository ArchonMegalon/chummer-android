using Chummer.Android.Platform;

namespace Chummer.Android.Native;

internal sealed record OnlineRunnerReviewUpdate(AndroidRuleEnvironmentReadProgress Download, Func<bool> IsCurrent);

// Producers only replace a scalar snapshot. Home samples it on its UI timer;
// a completed chunk never queues a UI callback or rebuilds the screen.
internal sealed class OnlineRunnerReviewProgress : IProgress<OnlineRunnerReviewUpdate>, IDisposable
{
    private readonly object _gate = new();
    private OnlineRunnerReviewUpdate? _latest;
    private bool _pending;
    private bool _active = true;

    public bool IsActive { get { lock (_gate) return _active; } }

    public void Report(OnlineRunnerReviewUpdate value)
    {
        lock (_gate)
        {
            if (!_active) return;
            var next = value.Download;
            if (next.TotalBytes < 0 || next.TotalChunks < 0 || next.CompletedBytes < 0
                || next.CompletedBytes > next.TotalBytes || next.CompletedChunks < 0
                || next.CompletedChunks > next.TotalChunks
                || next.Phase is not (AndroidRuleEnvironmentReadPhase.Downloading or AndroidRuleEnvironmentReadPhase.Verifying)
                || next.Phase == AndroidRuleEnvironmentReadPhase.Verifying
                    && (next.CompletedBytes != next.TotalBytes || next.CompletedChunks != next.TotalChunks)) return;
            if (_latest is { } previous)
            {
                var last = previous.Download;
                if (next.TotalBytes != last.TotalBytes || next.TotalChunks != last.TotalChunks
                    || next.Phase < last.Phase || next.CompletedBytes < last.CompletedBytes
                    || next.CompletedChunks < last.CompletedChunks || next == last) return;
            }
            _latest = value;
            _pending = true;
        }
    }

    public bool TryTake(out AndroidRuleEnvironmentReadProgress? value)
    {
        lock (_gate)
        {
            value = null;
            if (!_active || _latest is null) return false;
            // Check at presentation time too: a queued report cannot acquire
            // authority from a new owner, session, operation or catalog.
            if (!_latest.IsCurrent()) { Retire(); return false; }
            if (!_pending) return false;
            value = _latest.Download;
            _pending = false;
            return true;
        }
    }

    public void Dispose() { lock (_gate) Retire(); }
    private void Retire() { _active = false; _pending = false; _latest = null; }
}

internal sealed class RuleEnvironmentReadObserver(Action<AndroidRuleEnvironmentReadProgress> observe)
    : IProgress<AndroidRuleEnvironmentReadProgress>
{
    public void Report(AndroidRuleEnvironmentReadProgress value) => observe(value);
}
