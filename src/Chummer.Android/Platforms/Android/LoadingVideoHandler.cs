using Android.Animation;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using Chummer.Android.Native;
using Microsoft.Maui.Handlers;
using MauiWindow = Microsoft.Maui.Controls.Window;

namespace Chummer.Android.Platform;

public sealed class LoadingVideoHandler : ViewHandler<LoadingVideoView, FrameLayout>
{
    public static readonly IPropertyMapper<LoadingVideoView, LoadingVideoHandler> Mapper =
        new PropertyMapper<LoadingVideoView, LoadingVideoHandler>(ViewMapper)
        {
            [nameof(LoadingVideoView.IsPlaying)] = (handler, _) => handler.UpdatePlayback()
        };

    private ImageView? _poster;
    private ClipTexture? _video;
    private MauiWindow? _window;
    private bool _loaded;
    private bool _foreground = true;
    private bool _failed;

    public LoadingVideoHandler() : base(Mapper) { }

    protected override FrameLayout CreatePlatformView()
    {
        var frame = new FrameLayout(Context)
        {
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants,
            Clickable = false,
            Focusable = false
        };
        frame.SetBackgroundColor(global::Android.Graphics.Color.Black);
        _poster = new ImageView(Context);
        _poster.SetScaleType(ImageView.ScaleType.FitCenter);
        int posterId = Context.Resources?.GetIdentifier("loading_poster", "drawable", Context.PackageName) ?? 0;
        if (posterId != 0) _poster.SetImageResource(posterId);
        frame.AddView(_poster, FullSize());
        return frame;
    }

    private static FrameLayout.LayoutParams FullSize() => new(
        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Center);

    protected override void ConnectHandler(FrameLayout platformView)
    {
        base.ConnectHandler(platformView);
        VirtualView.Loaded += OnLoaded;
        VirtualView.Unloaded += OnUnloaded;
        if (VirtualView.IsLoaded) OnLoaded(this, EventArgs.Empty);
    }

    private void OnLoaded(object? sender, EventArgs args)
    {
        _loaded = true;
        UnsubscribeWindow();
        _window = VirtualView.Window;
        if (_window is not null)
        {
            _window.Stopped += OnStopped;
            _window.Resumed += OnResumed;
        }
        UpdatePlayback();
    }

    private void OnUnloaded(object? sender, EventArgs args)
    {
        _loaded = false;
        StopPlayback();
        UnsubscribeWindow();
    }

    private void OnStopped(object? sender, EventArgs args)
    {
        _foreground = false;
        StopPlayback();
    }

    private void OnResumed(object? sender, EventArgs args)
    {
        _foreground = true;
        UpdatePlayback();
    }

    private bool MotionEnabled()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            return ValueAnimator.AreAnimatorsEnabled();

        // The API 26 convenience method is unavailable on API 24/25.
        float duration = global::Android.Provider.Settings.Global.GetFloat(
            Context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f);
        var power = Context.GetSystemService(global::Android.Content.Context.PowerService) as PowerManager;
        return duration != 0 && power?.IsPowerSaveMode != true;
    }

    private void UpdatePlayback()
    {
        if (!_loaded || !_foreground || !VirtualView.IsPlaying || !MotionEnabled())
        {
            StopPlayback();
            return;
        }
        if (_failed || _video is not null) return;
        int resourceId = Context.Resources?.GetIdentifier("loading_loop", "raw", Context.PackageName) ?? 0;
        if (resourceId == 0) { _failed = true; return; }

        // TextureView does not open a player. All media calls, including the
        // MediaPlayer constructor (AudioFlinger IPC), belong to MediaLane.
        _video = new ClipTexture(Context, this, resourceId);
        PlatformView.AddView(_video, 0, FullSize());
    }

    private void StopPlayback()
    {
        if (_poster is not null) _poster.Visibility = ViewStates.Visible;
        ClipTexture? video = _video;
        _video = null; // Reject callbacks from this lifetime before removing it.
        if (video is null) return;
        video.Cancel();
        PlatformView.RemoveView(video);
        // TextureView's destruction callback transfers texture ownership to the
        // lane. Do not dispose a live surface or wait for media teardown here.
    }

    private void SurfaceLost(ClipTexture video)
    {
        if (ReferenceEquals(_video, video) && _poster is not null)
            _poster.Visibility = ViewStates.Visible;
    }

    private void PlaybackChanged(Playback session, bool rendering)
    {
        if (!_loaded || !_foreground || _video?.Session != session || !VirtualView.IsPlaying) return;
        if (rendering)
        {
            if (_poster is not null) _poster.Visibility = ViewStates.Gone;
        }
        else
        {
            _failed = true;
            StopPlayback();
        }
    }

    private void UnsubscribeWindow()
    {
        if (_window is null) return;
        _window.Stopped -= OnStopped;
        _window.Resumed -= OnResumed;
        _window = null;
    }

    protected override void DisconnectHandler(FrameLayout platformView)
    {
        VirtualView.Loaded -= OnLoaded;
        VirtualView.Unloaded -= OnUnloaded;
        _loaded = false;
        StopPlayback();
        UnsubscribeWindow();
        base.DisconnectHandler(platformView);
    }

    private sealed class ClipTexture : TextureView, TextureView.ISurfaceTextureListener, Java.Lang.IRunnable
    {
        private readonly WeakReference<LoadingVideoHandler> _owner;
        private readonly int _resourceId;
        private bool _cancelled;
        private SurfaceTexture? _available;
        private long _admissionDeadline;
        public Playback? Session { get; private set; }

        public ClipTexture(global::Android.Content.Context context, LoadingVideoHandler owner, int resourceId)
            : base(context)
        {
            _owner = new(owner);
            _resourceId = resourceId;
            Focusable = false;
            Clickable = false;
            SetOpaque(false);
            SurfaceTextureListener = this;
        }

        public void Cancel()
        {
            _cancelled = true;
            RemoveCallbacks(this);
            Session?.Cancel();
        }

        public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height)
        {
            FitClip(width, height);
            _available = surface;
            _admissionDeadline = SystemClock.UptimeMillis() + 3000;
            Run();
        }

        public void Run()
        {
            RemoveCallbacks(this);
            if (_cancelled || Session is not null || _available is null) return;
            Session = MediaLane.TryStart(Context!.ApplicationContext!, _available, _resourceId, _owner);
            // A quick disable/reattach can overlap the previous release. Keep at
            // most one cancellable UI admission check; never enqueue another
            // player on a stalled media Looper. The poster covers this interval.
            if (Session is null && SystemClock.UptimeMillis() < _admissionDeadline)
                PostDelayed(this, 100);
        }

        public bool OnSurfaceTextureDestroyed(SurfaceTexture surface)
        {
            RemoveCallbacks(this);
            _available = null;
            if (_owner.TryGetTarget(out LoadingVideoHandler? owner)) owner.SurfaceLost(this);
            Playback? session = Session;
            Session = null;
            if (session is null) return true; // TextureView still owns the unused texture.
            session.Detach();
            return false; // The lane releases it after MediaPlayer/Surface teardown.
        }

        public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) => FitClip(width, height);
        public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

        private void FitClip(int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            // The retained Kling clip is 540x960, matching the FitCenter poster.
            float scale = Math.Min(width / 540f, height / 960f);
            using var transform = new Matrix();
            transform.SetScale(540f * scale / width, 960f * scale / height, width / 2f, height / 2f);
            SetTransform(transform);
        }
    }

    // Exactly one process-owned media thread and one admitted lifetime. A native
    // IPC that never returns can retain at most that one player/surface. It cannot
    // block the UI, grow a work queue per navigation, or spawn replacement threads.
    private static class MediaLane
    {
        private static readonly object Gate = new();
        private static readonly Handler Main = new(Looper.MainLooper!);
        private static readonly MediaThread Thread = new();
        private static Handler? _handler;
        private static Playback? _current;

        static MediaLane() => Thread.Start();

        public static Playback? TryStart(global::Android.Content.Context context, SurfaceTexture texture,
            int resourceId, WeakReference<LoadingVideoHandler> owner)
        {
            Playback session;
            Handler? handler;
            lock (Gate)
            {
                if (_current is not null) return null;
                session = new Playback(context, texture, resourceId, owner);
                _current = session;
                handler = _handler;
            }
            // No HandlerThread.Looper getter/Join on the caller: that getter waits
            // for thread initialization. OnLooperPrepared takes the initial slot.
            handler?.Post(session.Start);
            return session;
        }

        public static void Cleanup(Playback session)
        {
            Handler? handler;
            lock (Gate) handler = _handler;
            handler?.Post(session.Release);
        }

        public static void Finished(Playback session)
        {
            lock (Gate)
            {
                if (ReferenceEquals(_current, session)) _current = null;
            }
        }

        public static void Notify(Playback session, WeakReference<LoadingVideoHandler> owner, bool rendering) =>
            Main.Post(() =>
            {
                if (owner.TryGetTarget(out LoadingVideoHandler? handler)) handler.PlaybackChanged(session, rendering);
            });

        private sealed class MediaThread() : HandlerThread("ChummerLoadingMedia")
        {
            protected override void OnLooperPrepared()
            {
                Playback? initial;
                lock (Gate)
                {
                    _handler = new Handler(Looper.MyLooper()!);
                    initial = _current;
                }
                initial?.Start();
            }
        }
    }

    // Native fields below are owned exclusively by the media Looper. The UI only
    // sets cancellation/detachment flags and posts at most two cleanup messages.
    private sealed class Playback(global::Android.Content.Context context, SurfaceTexture texture,
        int resourceId, WeakReference<LoadingVideoHandler> owner) : Java.Lang.Object,
        MediaPlayer.IOnPreparedListener, MediaPlayer.IOnInfoListener, MediaPlayer.IOnErrorListener
    {
        private MediaPlayer? _player;
        private Surface? _surface;
        private int _cancelled;
        private int _detached;
        private bool _finished;
        private bool _renderingNotified;
        private bool _failureNotified;
        private bool Cancelled => Volatile.Read(ref _cancelled) != 0;

        public void Cancel()
        {
            if (Interlocked.Exchange(ref _cancelled, 1) == 0) MediaLane.Cleanup(this);
        }

        public void Detach()
        {
            if (Interlocked.Exchange(ref _detached, 1) != 0) return;
            Cancel();
            MediaLane.Cleanup(this);
        }

        public void Start()
        {
            if (_finished) return;
            if (Cancelled) { Release(); return; }
            try
            {
                _player = new MediaPlayer();
                if (Cancelled) { Release(); return; }
                _player.SetOnPreparedListener(this);
                _player.SetOnInfoListener(this);
                _player.SetOnErrorListener(this);
                _player.SetVolume(0, 0); // No audio focus request, on every supported API.
                _player.Looping = true;
                if (Cancelled) { Release(); return; }
                _surface = new Surface(texture);
                _player.SetSurface(_surface);
                if (Cancelled) { Release(); return; }
                using var asset = context.Resources!.OpenRawResourceFd(resourceId);
                if (asset is null) { Fail(); return; }
                _player.SetDataSource(asset.FileDescriptor, asset.StartOffset, asset.Length);
                if (Cancelled) { Release(); return; }
                _player.PrepareAsync();
            }
            catch (Exception error) when (IsMediaFailure(error)) { Fail(); }
        }

        public void OnPrepared(MediaPlayer? player)
        {
            if (Cancelled || _finished || player is null || !ReferenceEquals(_player, player)) return;
            try { player.Start(); }
            catch (Exception error) when (IsMediaFailure(error)) { Fail(); }
        }

        public bool OnInfo(MediaPlayer? player, MediaInfo what, int extra)
        {
            if (!Cancelled && !_finished && ReferenceEquals(_player, player)
                && what == MediaInfo.VideoRenderingStart && !_renderingNotified)
            {
                _renderingNotified = true;
                MediaLane.Notify(this, owner, true);
            }
            return true;
        }

        public bool OnError(MediaPlayer? player, MediaError what, int extra)
        {
            if (!_finished && ReferenceEquals(_player, player)) Fail();
            return true; // Decorative media never opens Android's modal error dialog.
        }

        private void Fail()
        {
            if (!_failureNotified)
            {
                _failureNotified = true;
                MediaLane.Notify(this, owner, false);
            }
            Cancel(); // Release after returning from a native callback.
        }

        public void Release()
        {
            if (_finished) return;
            MediaPlayer? player = _player;
            _player = null; // Reject already queued callbacks before native release.
            if (player is not null)
            {
                try
                {
                    player.SetOnPreparedListener(null);
                    player.SetOnInfoListener(null);
                    player.SetOnErrorListener(null);
                    player.Release();
                }
                catch (Exception error) when (IsMediaFailure(error)) { }
                finally { player.Dispose(); }
            }
            if (Volatile.Read(ref _detached) == 0) return;
            // No texture can be reused by another lifetime while release is stalled.
            _surface?.Release();
            _surface?.Dispose();
            _surface = null;
            texture.Release();
            texture.Dispose();
            _finished = true;
            MediaLane.Finished(this);
            Dispose();
        }

        private static bool IsMediaFailure(Exception error) =>
            error is Java.Lang.RuntimeException or Java.IO.IOException or InvalidOperationException;
    }
}
