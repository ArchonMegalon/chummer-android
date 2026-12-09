using Microsoft.Maui.Dispatching;

namespace Chummer.Android.Native;

// Display only. The view check must not acquire Core's owner lease: that
// lease may be held by the rules read whose wait this timer describes.
internal sealed class NativePlayOpeningProgress : IDisposable
{
    private readonly TimeProvider _clock;
    private readonly long _started;
    private readonly IDispatcherTimer _timer;
    private readonly Func<bool> _isCurrent;
    private readonly Action<long> _showElapsed;
    private bool _disposed;

    internal NativePlayOpeningProgress(TimeProvider clock, IDispatcherTimer timer,
        Func<bool> isCurrent, Action<long> showElapsed)
    {
        _clock = clock;
        _started = clock.GetTimestamp();
        _timer = timer;
        _isCurrent = isCurrent;
        _showElapsed = showElapsed;
        _timer.Interval = TimeSpan.FromSeconds(5);
        _timer.IsRepeating = true;
        _timer.Tick += Tick;
        _timer.Start();
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (_disposed) return;
        if (!_isCurrent()) { Dispose(); return; }
        long seconds = (long)_clock.GetElapsedTime(_started).TotalSeconds;
        if (seconds >= 5) _showElapsed(seconds);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
    }
}
