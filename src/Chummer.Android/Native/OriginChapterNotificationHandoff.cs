using Chummer.Android.Platform;

namespace Chummer.Android.Native;

internal enum OriginChapterOpenResult { Deferred, Opened, Rejected }

// In-memory custody of opaque taps, separate from the durable notification queue.
// Only successful navigation or definitive rejection retires a tap. No timer,
// startup timeout, generation request, or background navigation belongs here.
internal sealed class OriginChapterNotificationHandoff(
    Func<string, CancellationToken, Task<OriginChapterOpenResult>> open,
    Func<Func<Task>, bool> dispatch)
{
    private readonly object _gate = new();
    private readonly Queue<string> _pending = new();
    private readonly HashSet<string> _tokens = new(StringComparer.Ordinal);
    private CancellationTokenSource? _attempt;
    private bool _foreground;
    private bool _scheduled;
    private long _revision;

    internal int PendingCount { get { lock (_gate) return _pending.Count; } }

    internal bool Capture(string token)
    {
        lock (_gate)
        {
            if (!OriginChapterNotificationQueue.IsToken(token)) return false;
            if (_tokens.Contains(token)) return true;
            if (_pending.Count >= OriginChapterNotificationQueue.MaximumEntries) return false;
            _tokens.Add(token);
            _pending.Enqueue(token);
        }
        Signal();
        return true;
    }

    internal void Resume()
    {
        lock (_gate) _foreground = true;
        Signal();
    }

    internal void Pause()
    {
        lock (_gate)
        {
            _foreground = false;
            ++_revision;
            _attempt?.Cancel();
        }
    }

    internal void Interrupt()
    {
        lock (_gate)
        {
            // Cancellation can finish on another thread immediately. Mark the
            // wakeup before canceling so that attempt cannot retire the drain
            // using the old readiness revision.
            ++_revision;
            _attempt?.Cancel();
        }
        Signal();
    }

    internal void Signal()
    {
        long revision;
        lock (_gate)
        {
            revision = ++_revision;
            if (_scheduled || !_foreground || _pending.Count == 0) return;
            _scheduled = true;
        }
        // Dispatch must always post, even on the UI thread: Changed can still
        // own a credential writer. A rejected dispatcher leaves custody intact.
        if (!dispatch(DrainAsync))
        {
            bool changed;
            lock (_gate)
            {
                _scheduled = false;
                changed = revision != _revision;
            }
            if (changed) Signal();
        }
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            string token;
            long revision;
            CancellationTokenSource attempt;
            lock (_gate)
            {
                if (!_foreground || _pending.Count == 0) { _scheduled = false; return; }
                token = _pending.Peek();
                revision = _revision;
                _attempt = attempt = new();
            }

            OriginChapterOpenResult result;
            bool failed = false;
            try { result = await open(token, attempt.Token); }
            catch (OperationCanceledException) { result = OriginChapterOpenResult.Deferred; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // A platform failure is not evidence of rejection or success.
                // Wait for another lifecycle/readiness event; never spin/replay.
                result = OriginChapterOpenResult.Deferred;
                failed = true;
            }
            lock (_gate)
            {
                _attempt = null;
                attempt.Dispose();
                if (result != OriginChapterOpenResult.Deferred)
                {
                    _pending.Dequeue();
                    _tokens.Remove(token);
                }
                else if (failed || !_foreground || revision == _revision)
                {
                    _scheduled = false;
                    return;
                }
                // Includes an event/tap arriving during the awaited open. This
                // release and dirty check share the capture lock: no lost wakeup.
            }
        }
    }

    internal static async Task WaitWhilePendingAsync(
        Func<bool> pending, Action<EventHandler> subscribe, Action<EventHandler> unsubscribe,
        CancellationToken ct)
    {
        // Subscribe before observing state, including after every wakeup. The
        // caller's appearance lifetime bounds the wait and removes the observer.
        while (true)
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler handler = (_, _) => changed.TrySetResult();
            subscribe(handler);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (!pending()) return;
                await changed.Task.WaitAsync(ct);
            }
            finally { unsubscribe(handler); }
        }
    }
}
