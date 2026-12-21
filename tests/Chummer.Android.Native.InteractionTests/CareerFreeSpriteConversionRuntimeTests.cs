using System.Reflection;
using Chummer.Android.Native;
using Microsoft.Maui.Controls;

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
        Console.WriteLine("PASS Free Sprite saved acknowledgement, stale preview and return to runner.");
    }
}
