using System.Globalization;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using static Chummer.Android.Native.Sr5QuickDiceRollText;

namespace Chummer.Android.Native;

// Only the live table opts in. A modal navigation would retire its admitted
// Play frame, clear the condition draft and reload the runner on every roll.
internal interface ISr5QuickDiceHost
{
    bool TryShowDiceResult(View result, Action dismiss);
    void HideDiceResult(View result, bool ownerCurrent);
}

/// <summary>Shared free-dice action for Play and favorites. Never spends runner resources.</summary>
public sealed class Sr5QuickDiceRollView : ContentPage
{
    internal const string AnimationPreferenceKey = "chummer.android.sr5.quick-dice.animate";
    private const string Pulse = "sr5-quick-dice-pulse";
    private readonly Func<bool> _ownerCurrent;
    private readonly Label _summary;
    private readonly CheckBox _animate;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _visible;
    private bool _retired;
    private bool _pulseActive;
    private bool _popping;
    private ContentPage? _hostPage;
    private View? _hostedResult;

    /// <param name="isCurrent">Admission guard for the calling visual. The result page takes
    /// over visual lifetime after navigation; runner ownership remains fenced throughout.</param>
    public static Task ShowAsync(RunnerSessionCoordinator coordinator, int pool, string label, Func<bool> isCurrent)
        => MainThread.InvokeOnMainThreadAsync(() => ShowCoreAsync(coordinator, pool, label, isCurrent));

    private static async Task ShowCoreAsync(RunnerSessionCoordinator coordinator, int pool, string label, Func<bool> isCurrent)
    {
        if (!isCurrent() || coordinator.CaptureSr5QuickDiceOwner() is not { } ownerCurrent
            || Shell.Current?.CurrentPage is not { } source || Microsoft.Maui.Controls.Application.Current is not { } application) return;
        bool CanStart() => isCurrent() && ownerCurrent() && ReferenceEquals(Shell.Current?.CurrentPage, source);
        Sr5QuickDiceRollSession.Roll? roll;
        try
        {
            if (!coordinator.QuickDiceSession.TryBegin(pool, CanStart, coordinator.SaveSr5QuickDiceRoll, out roll)) return;
        }
        catch (Sr5QuickDiceEvaluatorUnavailableException)
        {
            if (CanStart()) await source.DisplayAlertAsync(Text("Dice"), Text("The dice roller needs an updated SR5 rules component."), "OK");
            return;
        }
        using (roll)
        {
            var page = new Sr5QuickDiceRollView(roll!.Result, label, ownerCurrent);
            void Popped(object? sender, ModalPoppedEventArgs args)
            {
                if (ReferenceEquals(args.Modal, page)) page._closed.TrySetResult();
            }
            application.ModalPopped += Popped;
            coordinator.Changed += page.OnCoordinatorChanged;
            try
            {
                if (!CanStart()) return; // Result is already stored, never reroll on a navigation failure.
                if (source is ContentPage content && source is ISr5QuickDiceHost host)
                {
                    if (!page.ShowOnTable(content, host)) return;
                }
                else
                    await source.Navigation.PushModalAsync(page, animated: false);
                if (page._retired || !ownerCurrent()) await page.RetireAsync();
                await page._closed.Task;
            }
            finally
            {
                page._retired = true;
                page.StopPulse();
                page.RemoveFromTable();
                page.Content = null;
                application.ModalPopped -= Popped;
                coordinator.Changed -= page.OnCoordinatorChanged;
                if (ownerCurrent()) coordinator.PublishSr5QuickDiceRoll();
            }
        }
    }

    private Sr5QuickDiceRollView(Sr5QuickDiceRollResult result,
        string label, Func<bool> ownerCurrent)
    {
        _ownerCurrent = ownerCurrent;
        Title = Text("Dice result");
        AutomationId = "sr5-quick-dice-result";
        NativeTheme.BindColor(this, VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        VerticalStackLayout body = new() { Padding = new Thickness(20), Spacing = 12 };
        body.Add(NativeTheme.Title(Title));
        body.Add(NativeTheme.Body(string.IsNullOrWhiteSpace(label) ? Text("Free dice") : label));
        _summary = AddResultHeading(body, result, "sr5-quick-dice");

        _animate = new CheckBox { IsChecked = Preferences.Default.Get(AnimationPreferenceKey, true), AutomationId = "sr5-quick-dice-animation" };
        SemanticProperties.SetDescription(_animate, Text("Animate dice"));
        HorizontalStackLayout preference = new() { Spacing = 8 };
        preference.Add(_animate);
        preference.Add(NativeTheme.Body(Text("Animate dice")));
        body.Add(preference);
        if (!SystemMotionEnabled()) body.Add(NativeTheme.Body(Text("System motion is off. Results appear immediately.")));
        _animate.CheckedChanged += (_, args) =>
        {
            if (!IsCurrentView()) return;
            Preferences.Default.Set(AnimationPreferenceKey, args.Value);
            if (!args.Value) StopPulse();
        };

        AddResultFaces(body, result, "sr5-quick-dice");
        Button close = NativeTheme.PrimaryButton(Text("Close"));
        close.AutomationId = "sr5-quick-dice-close";
        close.Clicked += async (_, _) => { if (IsCurrentView()) await RetireAsync(); };
        body.Add(close);
        Content = new ScrollView { Content = body };
    }

    // Inline reviews retain their own form/appearance fence; opening a modal would
    // retire the table wizard. Both presentations use the same scored result.
    internal static View CreateInlineResult(Sr5QuickDiceRollResult result, string label, string id)
    {
        VerticalStackLayout body = new() { Spacing = 8, AutomationId = id + "-result" };
        body.Add(NativeTheme.Body(label));
        AddResultHeading(body, result, id);
        AddResultFaces(body, result, id);
        return body;
    }

    private static Label AddResultHeading(VerticalStackLayout body, Sr5QuickDiceRollResult result, string id)
    {
        Label summary = NativeTheme.Title(Summary(result), 24);
        summary.AutomationId = id + "-summary";
        SemanticProperties.SetHeadingLevel(summary, SemanticHeadingLevel.Level1);
        body.Add(summary);
        Label outcome = NativeTheme.Body(Outcome(result));
        outcome.AutomationId = id + "-outcome";
        body.Add(outcome);
        if (result.Summary.Ones > 0)
        {
            Label explanation = NativeTheme.Body(ExplainGlitch(result));
            explanation.AutomationId = id + "-glitch-explanation";
            body.Add(explanation);
        }
        return summary;
    }

    private static void AddResultFaces(VerticalStackLayout body, Sr5QuickDiceRollResult result, string id)
    {
        body.Add(NativeTheme.Body(Text("Individual faces")));
        // Bounded wrapping text groups support all 1,000 dice and large system fonts.
        // Explicit ranges preserve each die's identity for screen readers.
        for (int first = 0; first < result.Faces.Count; first += 25)
        {
            int count = Math.Min(25, result.Faces.Count - first);
            string faces = string.Join(", ", result.Faces.Skip(first).Take(count));
            Label row = NativeTheme.Body(count == 1
                ? string.Format(CultureInfo.CurrentUICulture, Text("Die {0}: {1}"), first + 1, faces)
                : string.Format(CultureInfo.CurrentUICulture, Text("Dice {0}–{1}: {2}"), first + 1, first + count, faces));
            row.LineBreakMode = LineBreakMode.WordWrap;
            row.AutomationId = $"{id}-faces-{first + 1}";
            body.Add(row);
        }
    }

    private bool ShowOnTable(ContentPage source, ISr5QuickDiceHost host)
    {
        var result = Content!;
        Content = null;
        result.AutomationId = AutomationId;
        _hostPage = source;
        _hostedResult = result;
        if (!host.TryShowDiceResult(result, () => _ = RetireAsync())) return false;
        _visible = true;
        if (result.IsLoaded) StartPulse();
        else result.Loaded += ResultLoaded;
        return true;
    }

    private void ResultLoaded(object? sender, EventArgs args)
    {
        if (_hostedResult is not { } result || !ReferenceEquals(result, sender)) return;
        result.Loaded -= ResultLoaded;
        StartPulse();
    }

    private void RemoveFromTable()
    {
        if (_hostedResult is not { } result || _hostPage is not ISr5QuickDiceHost host) return;
        _hostPage = null;
        _hostedResult = null;
        result.Loaded -= ResultLoaded;
        host.HideDiceResult(result, _ownerCurrent());
    }

    private bool IsCurrentView() => !_retired && _visible && _ownerCurrent()
        && (_hostPage is { } source
            ? ReferenceEquals(source.Content, _hostedResult) && ReferenceEquals(Shell.Current?.CurrentPage, source)
            : ReferenceEquals(Navigation.ModalStack.LastOrDefault(), this));

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (_retired || !_ownerCurrent()) { _ = RetireAsync(); return; }
        StartPulse();
    }

    private void StartPulse()
    {
        if (!Sr5QuickDiceRollSession.ShouldAnimate(_animate.IsChecked, SystemMotionEnabled(), IsCurrentView())) return;
        // The readable final result is present from the first frame. Only its heading pulses.
        _pulseActive = true;
        new Animation(value =>
        {
            if (!Sr5QuickDiceRollSession.ShouldAnimate(_animate.IsChecked, SystemMotionEnabled(), IsCurrentView()))
            { StopPulse(); return; }
            _summary.Scale = 1 + .025 * Math.Sin(Math.PI * value);
        }).Commit(_summary, Pulse, length: 240, finished: (_, _) => { if (IsCurrentView()) _summary.Scale = 1; });
    }

    protected override void OnDisappearing()
    {
        _visible = false;
        StopPulse();
        base.OnDisappearing();
    }

    private void StopPulse()
    {
        if (_pulseActive)
        {
            _pulseActive = false;
            _summary.AbortAnimation(Pulse);
        }
        _summary.Scale = 1;
    }

    private async void OnCoordinatorChanged(object? sender, EventArgs args)
    {
        if (_retired) return;
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (!_retired && !_ownerCurrent()) await RetireAsync();
        });
    }

    private async Task RetireAsync()
    {
        _retired = true;
        StopPulse();
        Content = null;
        if (_popping) return;
        _popping = true;
        try
        {
            if (_hostedResult is not null)
                RemoveFromTable();
            else if (ReferenceEquals(Navigation.ModalStack.LastOrDefault(), this))
                await Navigation.PopModalAsync(animated: false);
        }
        catch (Exception error) { _closed.TrySetException(error); }
        finally { _popping = false; _closed.TrySetResult(); }
    }

    internal static bool SystemMotionEnabled()
    {
#if ANDROID
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                return global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();
            var context = global::Android.App.Application.Context;
            return global::Android.Provider.Settings.Global.GetFloat(context.ContentResolver,
                global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) > 0;
        }
        catch (Exception error) when (error is Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        { return false; }
#else
        return false;
#endif
    }
}
