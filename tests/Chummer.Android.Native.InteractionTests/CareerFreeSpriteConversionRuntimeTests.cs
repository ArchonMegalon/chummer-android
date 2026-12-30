using System.Reflection;
using Chummer.Application.Characters;
using Chummer.Android.Native;
using Microsoft.Maui.Controls;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerFreeSpriteConversionAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync("""
                <character><name>Free Sprite return fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Machine Sprite</metatype><metatypecategory>Sprite</metatypecategory>
                <buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <contacts/><expenses/><improvements/><notes>Retain unrelated data</notes></character>
                """);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
            var page = new FreeSpriteConversionPage(runtime.Coordinator, entry);
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            var root = new ContentPage();
            var navigation = new NavigationPage(root);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();

                // Supply the page boundary states; Core owns conversion eligibility and saved readback.
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(FreeSpriteConversionPage).GetField("_careerScreen", flags)!
                    .SetValue(page, new CareerFreeSpriteConversionScreen(entry, null));
                IssuedPageLifecycle(page, "Refresh");
                var preview = body.Children.OfType<Button>().Single(x => x.AutomationId == "free-sprite-conversion-preview");
                var current = (Func<bool>)typeof(FreeSpriteConversionPage).GetMethod("CareerPageCurrent", flags)!
                    .Invoke(page, null)!;
                Require(current(), "SETUP: conversion page was not current.");
                typeof(FreeSpriteConversionPage).GetMethod("CompleteCareerConversion", flags)!.Invoke(page,
                    new object[] { new CareerFreeSpriteConversionResolution(CareerFreeSpriteConversionStatus.Saved, entry, null),
                        current, CancellationToken.None });
                IssuedPageLifecycle(page, "Refresh");

                void RequireSavedReturn()
                {
                    Require(body.Children.OfType<Label>().Any(x => x.AutomationId == "free-sprite-conversion-notice"
                            && x.Text?.StartsWith("Conversion saved.", StringComparison.Ordinal) == true),
                        "The verified conversion lost its saved acknowledgement.");
                    var actions = body.Children.OfType<Button>().ToArray();
                    Require(actions.Length == 1 && actions[0].AutomationId == "free-sprite-conversion-close"
                            && actions[0].Text == "Return to runner" && actions[0].IsEnabled,
                        "A saved conversion must offer return without another preview, confirmation or status check.");
                }
                RequireSavedReturn();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                RequireSavedReturn();

                var close = body.Children.OfType<Button>().Single();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)close).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(navigation.Navigation.NavigationStack.Count == 1 && ReferenceEquals(navigation.Navigation.NavigationStack[0], root),
                    "Return to runner did not dismiss the saved conversion page.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                window.Page = null;
            }
        });
        await RunCareerFreeSpritePendingReturnAsync(contentRoot);
        Console.WriteLine("PASS Free Sprite saved acknowledgement, stale preview and return to runner.");
    }

    private static async Task RunCareerFreeSpritePendingReturnAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync("""
                <character><name>Free Sprite return fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Machine Sprite</metatype><metatypecategory>Sprite</metatypecategory>
                <buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <contacts/><expenses/><improvements/><notes>Retain unrelated data</notes></character>
                """);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var service = DispatchProxy.Create<ICharacterCareerFreeSpriteConversionService, FreeSpriteReturnProbe>();
            var probe = (FreeSpriteReturnProbe)(object)service;
            probe.Inner = ActivatorUtilities.CreateInstance<CharacterCareerFreeSpriteConversionService>(
                runtime.Services, runtime.SourceResolver);
            var journal = new CareerFreeSpriteConversionJournal(Path.Combine(runtime.StateDirectory, "sprite-return"));
            SetMagicDependency(runtime.Coordinator, "_careerFreeSpriteConversion", service);
            SetMagicDependency(runtime.Coordinator, "_careerFreeSpriteConversionJournal", journal);
            var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
            var page = new FreeSpriteConversionPage(runtime.Coordinator, entry);
            var root = new ContentPage();
            var navigation = new NavigationPage(root);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            Task? waiting = null;
            Button Find(string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
            async Task Tap(Button button)
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                var preview = Find("free-sprite-conversion-preview");
                await Tap(preview);
                var confirm = Find("free-sprite-conversion-confirm");
                waiting = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var pending = journal.Read(entry.Owner, entry.Runner.WorkspaceId);
                Require(pending is not null && probe.Commits == 1 && probe.Lookups == 2
                    && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry),
                    "SETUP: hold the second receipt lookup after conversion advanced the saved revision.");
                var revision = runtime.Coordinator.State.SavedRevision;
                var close = Find("free-sprite-conversion-close");
                ((IButtonController)close).SendClicked();
                await Task.Yield();
                Require(ReferenceEquals(navigation.CurrentPage, root) && !waiting.IsCompleted,
                    "Close must leave while the post-load receipt lookup is held.");
                IssuedPageLifecycle(page, "OnDisappearing");
                var departed = IssuedElements(page).ToArray();
                probe.Release.Set();
                await JoinIssuedPageAsync(waiting);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(IssuedElements(page).SequenceEqual(departed)
                    && journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending,
                    "Late receipt must not render or clear the pending operation after departure.");
                await navigation.PushAsync(page, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                await Tap(preview);
                await Tap(confirm);
                await Tap(close);
                Require(ReferenceEquals(navigation.CurrentPage, page)
                    && journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending
                    && journal.Read(entry.Owner, entry.Runner.WorkspaceId)!.CommandDigest == pending!.CommandDigest
                    && probe.Commits == 1 && probe.Lookups == 2,
                    "Reappearance or stale actions changed the original operation or dispatched work.");
                Require(!IssuedElements(page).OfType<Button>().Any(x => x.AutomationId is
                    "free-sprite-conversion-preview" or "free-sprite-conversion-confirm"),
                    "Pending reappearance must not offer approval actions.");
                await Tap(Find("free-sprite-conversion-recover"));
                Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                    && probe.Commits == 1 && probe.Lookups == 4 && runtime.Coordinator.State.SavedRevision == revision
                    && IssuedElements(page).OfType<Label>().Any(x => x.Text?.StartsWith("Conversion saved.", StringComparison.Ordinal) == true),
                    "Explicit recovery must reach saved without another commit.");
                Require(await runtime.Coordinator.LoadCareerFreeSpriteConversionAsync(entry, () => true, default) is null,
                    "A stale entry without a pending journal must not rebind.");
            }
            finally
            {
                probe.Release.Set();
                if (waiting is not null) await JoinIssuedPageAsync(waiting);
                IssuedPageLifecycle(page, "OnDisappearing");
                window.Page = null;
                probe.Release.Dispose();
            }
        });
    }

    public class FreeSpriteReturnProbe : DispatchProxy
    {
        public ICharacterCareerFreeSpriteConversionService Inner = null!;
        public int Commits, Lookups;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "Commit") Commits++;
            if (method.Name == "Lookup" && ++Lookups == 2)
            {
                Entered.TrySetResult();
                Require(Release.Wait(TimeSpan.FromSeconds(15)), "Post-load conversion receipt lookup was not released.");
            }
            return method.Invoke(Inner, args);
        }
    }
}
