using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerMartialWaitFeedbackAsync(string contentRoot)
    {
        string sources = Directory.CreateTempSubdirectory("chummer-martial-feedback-").FullName;
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            // Use the owned corpus and a fixture profile enabling the martial arts source.
            string data = Directory.Exists(Path.Combine(contentRoot, "data"))
                ? Path.Combine(contentRoot, "data") : Path.Combine(contentRoot, "Chummer", "data");
            string target = Directory.CreateDirectory(Path.Combine(sources, "data")).FullName;
            foreach (string file in Directory.EnumerateFiles(data))
                if (Path.GetFileName(file) != "settings.xml")
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            var settings = XDocument.Load(Path.Combine(data, "settings.xml"));
            var books = settings.Root!.Element("settings")!.Elements("setting")
                .Single(x => x.Element("id")!.Value == "223a11ff-80e0-428b-89a9-6ef1c243b8b6").Element("books")!;
            if (!books.Elements("book").Any(x => x.Value == "RG")) books.Add(new XElement("book", "RG"));
            settings.Save(Path.Combine(target, "settings.xml"));
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                foreach (bool cancel in new[] { false, true })
                {
                    var service = DispatchProxy.Create<ICharacterCareerMartialAcquisitionService, CareerMartialFeedbackProxy>();
                    var gate = (CareerMartialFeedbackProxy)service;
                    using var release = new ManualResetEventSlim();
                    using var listRelease = new ManualResetEventSlim();
                    gate.Release = release;
                    gate.ListRelease = listRelease;
                    await using var runtime = new NativeRewardRuntime(sources, retainedRuleSources: true,
                        martialAcquisitionDecorator: inner => { gate.Inner = inner; return service; });
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync("""
                        <character><name>Martial feedback fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                        <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                        <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                        <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                        <newskills><skills/></newskills><martialarts/><contacts/><expenses/><improvements/>
                        <notes>Retain unrelated data</notes></character>
                        """);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                    var page = new CareerMartialAcquisitionPage(runtime.Coordinator, entry);
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    void RequireLoading()
                    {
                        Require(body.Children.Count == 3
                            && body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading"
                                && x.IsVisible && x.Text == Sr5CareerFlowStrings.Text("Loading…"))
                            && body.Children.OfType<ActivityIndicator>().SingleOrDefault() is { IsVisible: true, IsRunning: true }
                            && !body.Children.Any(x => x is Button or Picker),
                            "Martial catalog loading must show localized feedback and activity without old content or actions.");
                    }
                    RequireLoading();
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    Task? waiting = null;
                    Task? loading = null;
                    Button Find(string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                    async Task Click(Button button)
                    {
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    try
                    {
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(!loading.IsCompleted, "The initial martial catalog read was not held.");
                        RequireLoading();
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Martial loading feedback remained after the initial catalog read.");
                        Require(!Find("sr5-career-martial-stop").IsVisible, "Stop waiting was visible while idle.");
                        await Click(Find("sr5-career-martial-art"));
                        var reviews = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("sr5-career-martial-review-", StringComparison.Ordinal) == true).ToArray();
                        Require(reviews.Length >= 20, "SETUP: fixture needs a long, available martial arts catalog.");
                        var button = reviews[^1];
                        var oldChoice = Find("sr5-career-martial-art");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        listRelease.Reset();
                        gate.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        RequireLoading();
                        await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        ((IButtonController)button).SendClicked();
                        ((IButtonController)oldChoice).SendClicked();
                        Require(gate.PreviewCalls == 0 && reviews.All(x => !body.Children.Contains(x)),
                            "Martial re-entry retained the old catalog or admitted an old review callback.");
                        RequireLoading();
                        if (cancel)
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            var departedBody = body.Children.ToArray();
                            listRelease.Set();
                            await JoinIssuedPageAsync(loading);
                            await ui.DrainDispatchedAsyncVoidAsync();
                            Require(body.Children.SequenceEqual(departedBody), "A departed martial catalog read rendered its stale return.");
                            listRelease.Reset();
                            gate.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                            await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            RequireLoading();
                        }
                        listRelease.Set();
                        await JoinIssuedPageAsync(loading);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-martial-loading")
                            && !body.Children.OfType<ActivityIndicator>().Any(x => x.IsVisible && x.IsRunning),
                            "Martial re-entry did not replace loading feedback with the current catalog.");
                        reviews = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("sr5-career-martial-review-", StringComparison.Ordinal) == true).ToArray();
                        Require(reviews.Length >= 20, "Martial re-entry did not restore the selected art catalog.");
                        button = reviews[^1];
                        var normalLabel = button.Text;
                        var stop = Find("sr5-career-martial-stop");
                        var close = Find("sr5-career-martial-close");
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(ReferenceEquals(body, ((ScrollView)page.Content!).Content)
                            && body.Children.Contains(button) && button.Text == Sr5CareerFlowStrings.Text("Checking learning…"),
                            "The tapped catalog action did not show localized progress in place.");
                        Require(stop.IsVisible && stop.IsEnabled && body.Children.IndexOf(stop) == body.Children.IndexOf(button) + 1,
                            "Stop waiting must sit immediately below the waiting catalog action.");
                        Require(close.IsVisible && close.IsEnabled && reviews.All(x => !x.IsEnabled),
                            "Waiting must keep Close available and disable catalog actions.");
                        // The original callback owns the pump's async-void admission until it settles.
                        ((IButtonController)button).SendClicked();
                        Require(gate.PreviewCalls == 1, "A repeated tap admitted another preview.");
                        if (cancel) ((IButtonController)stop).SendClicked();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(button.Text == normalLabel && !stop.IsVisible,
                            "The original action label or idle cancellation visibility was not restored.");
                        Require(!Find("sr5-career-martial-stop").IsVisible,
                            "Stop waiting remained visible after the action settled.");
                        bool hasReview = IssuedElements(page).Any(x => x.AutomationId == "sr5-career-martial-confirm");
                        Require(hasReview == !cancel, "Completion/cancellation did not preserve the preview outcome.");
                        if (!cancel) await Click(Find("sr5-career-martial-cancel"));
                        Require(Find(button.AutomationId!).Text == normalLabel,
                            "The idle catalog retained the waiting label.");
                        await Click(Find("sr5-career-martial-close"));
                        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), root), "Ordinary Close did not leave the page.");
                    }
                    finally
                    {
                        listRelease.Set();
                        release.Set();
                        if (loading is not null) await JoinIssuedPageAsync(loading);
                        if (waiting is not null) await JoinIssuedPageAsync(waiting);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        window.Page = null;
                    }
                }
            });
            Console.WriteLine("PASS Martial arts catalog loading, re-entry, stale returns, preview, cancellation and Close.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            Directory.Delete(sources, true);
        }
    }
}

// Delay real Core catalog and preview responses; the shipping service supplies all results.
public class CareerMartialFeedbackProxy : DispatchProxy
{
    public ICharacterCareerMartialAcquisitionService Inner = null!;
    public ManualResetEventSlim Release = null!;
    public ManualResetEventSlim ListRelease = null!;
    public TaskCompletionSource ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int PreviewCalls;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(ICharacterCareerMartialAcquisitionService.List))
        {
            ListEntered.TrySetResult();
            if (!ListRelease.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Martial catalog read was not released.");
        }
        if (targetMethod!.Name == nameof(ICharacterCareerMartialAcquisitionService.Preview))
        {
            Interlocked.Increment(ref PreviewCalls);
            Entered.TrySetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Martial preview gate was not released.");
        }
        try { return targetMethod.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is { } inner)
        { ExceptionDispatchInfo.Capture(inner).Throw(); throw; }
    }
}
