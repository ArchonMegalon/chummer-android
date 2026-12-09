namespace Chummer.Android.Native;

// Decorative local media only. Startup completion and retry stay with HomePage.
public sealed class LoadingVideoView : View
{
    public static readonly BindableProperty IsPlayingProperty = BindableProperty.Create(
        nameof(IsPlaying), typeof(bool), typeof(LoadingVideoView), false);

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }
}
