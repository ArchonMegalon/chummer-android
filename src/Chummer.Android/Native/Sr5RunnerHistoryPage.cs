using System.Globalization;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Read-only, local saved-history surface; entering never initializes or recovers operations.</summary>
public sealed class Sr5RunnerHistoryPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20), Spacing = 12 };
    private readonly Sr5RunnerHistorySession _session;
    private CancellationToken _appearanceToken = new(canceled: true);

    internal Sr5RunnerHistoryPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _session = new(() => coordinator.IsSr5RunnerHistoryCurrent(entry),
            token => coordinator.LoadSr5RunnerHistoryAsync(entry, token));
        Title = Text("Recent runner changes");
        AutomationId = "sr5-runner-history-page";
        Content = new ScrollView { Content = _body };
        AddStatus("Loading saved changes…", "loading");
    }

    protected override Task InitializeForAppearanceAsync(CancellationToken token) => Task.CompletedTask;

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        _appearanceToken = token;
        TrackPageWork(LoadAsync());
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        _appearanceToken = new CancellationToken(canceled: true);
        _session.Stop();
        _body.Clear();
        base.OnDisappearing();
    }

    private async Task LoadAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        CancellationToken token = _appearanceToken;
        Task work = _session.LoadAsync(token);
        Refresh();
        await work;
        if (!token.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance)) Refresh();
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (!_session.ObserveCurrent())
        {
            AddStatus("Runner, account or saved revision changed. Reopen Recent runner changes from Career with a saved SR5 runner.", "retired");
            return;
        }
        AddStatus("Read recorded changes from this device's saved runner.", "detail");
        if (_session.Status == Sr5RunnerHistoryStatus.Loading)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-runner-history-progress" });
            AddStatus("Loading saved changes…", "loading");
            return;
        }
        if (_session.Result is { } result)
        {
            var culture = CultureInfo.CurrentUICulture;
            foreach (string line in Sr5RunnerHistoryText.Coverage(result, culture))
                _body.Add(NativeTheme.Body(line, NativeTheme.Muted));
            if (result.Rows.Count == 0)
                AddStatus("No supported entries were found in this saved runner. Other changes may be missing.", "empty");
            int index = 0;
            foreach (var row in result.Rows)
            {
                var card = new VerticalStackLayout { Spacing = 6, AutomationId = $"sr5-runner-history-row-{index++}" };
                card.Add(NativeTheme.Title(Sr5RunnerHistoryText.Title(row.Kind, culture)));
                foreach (string line in Sr5RunnerHistoryText.Details(row, culture))
                    card.Add(NativeTheme.Body(line));
                _body.Add(NativeTheme.Card(card));
            }
        }
        else AddStatus("Saved changes are unavailable. Reload this view or reopen the saved runner.", "unavailable");

        long appearance = CaptureAppearanceGeneration();
        var reload = NativeTheme.SecondaryButton(Text("Reload saved changes"));
        reload.AutomationId = "sr5-runner-history-reload";
        reload.Clicked += (_, _) =>
        {
            if (!_appearanceToken.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance)
                && _session.Status != Sr5RunnerHistoryStatus.Loading && _session.ObserveCurrent()
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                TrackPageWork(LoadAsync());
        };
        _body.Add(reload);
    }

    private void AddStatus(string source, string id)
    {
        Label label = NativeTheme.Body(Text(source), NativeTheme.Muted);
        label.AutomationId = "sr5-runner-history-" + id;
        _body.Add(label);
    }
}
