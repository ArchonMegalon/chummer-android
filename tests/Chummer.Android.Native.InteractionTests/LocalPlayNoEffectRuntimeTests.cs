using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI only: the actual Playtime page/panel, with presenter notices
    // supplied at the display boundary. No operation is prepared or submitted.
    public static async Task RunLocalPlayNoEffectAsync(string contentRoot)
    {
        using var resources = new ProductionApplicationResources();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var prior = CultureInfo.CurrentUICulture;
            var account = DispatchProxy.Create<IAndroidAccountLinkService, ConditionReceipt5412Account>();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                durablePlay: true, accountService: account);
            Sr5LocalPlayPanel? panel = null;
            try
            {
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(RccSavedCopyFixture(withDrone: false));
                await runtime.Coordinator.SwitchWorkspaceAsync(
                    runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var page = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", flags)!.GetValue(page)!;
                var body = (VerticalStackLayout)typeof(Sr5TableWizardPage).GetField("_body", flags)!.GetValue(page)!;
                await panel.AppearAsync(CancellationToken.None, openAllActions: true);
                var presenter = typeof(Sr5LocalPlayPanel).GetField("_presenter", flags)!.GetValue(panel) as Sr5LocalPlayPresenter
                    ?? throw new InvalidOperationException("The saved runner must open with a durable local Play presenter.");
                var context = typeof(Sr5LocalPlayPanel).GetMethod("Capture", flags)!.Invoke(panel, null);
                Require(context is not null, "SETUP: a current saved runner is required.");
                var publish = typeof(Sr5LocalPlayPresenter).GetMethod("PublishScreen", flags)!;
                string[] notices =
                [
                    "The original indirect cast was not applied. It made no changes. Choose Reload current local play to continue.",
                    "The original local action was not applied. It made no changes. Choose Reload current local play to continue.",
                    "The original request is prepared but its outcome is uncertain. Retain it for inspection; it cannot be replayed.",
                    "Original mechanical custody could not be verified. Keep this request and inspect again.",
                    "Unrecognized result"
                ];
                foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    foreach (string notice in notices)
                    {
                        publish.Invoke(presenter, [context, new Sr5LocalPlayScreen(null, null, notice)]);
                        panel.Render();
                        string expected = Sr5LocalPlayRecoveryText.ForMessage(notice) ?? Sr5CareerFlowStrings.Text(notice);
                        var message = body.Children.OfType<Border>().Select(card => card.Content).OfType<Label>()
                            .Single(label => label.Text == expected);
                        Require(message.LineBreakMode == LineBreakMode.WordWrap && message.MaxLines <= 0,
                            $"{culture}: all feedback must wrap without a line limit.");
                        Require(page.Content is ScrollView, "The phone must scroll to the full feedback and Reload action.");
                        var reload = body.Children.OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-reload");
                        Require(reload.IsEnabled && reload.Text == Sr5CareerFlowStrings.Text("Reload current local play"),
                            $"{culture}: the current Reload action must remain visible and available without an action frame.");
                        if (notices.Take(2).Contains(notice, StringComparer.Ordinal))
                        {
                            Require(message.Text.Contains(reload.Text, StringComparison.Ordinal),
                                $"{culture}: no-effect feedback must refer to the displayed Reload label.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()));
                            Require(presenter.Screen.Message != notice,
                                "Reload must load current local play, replacing the historical no-effect notice.");
                        }
                    }
                }
                Console.WriteLine("PASS native Playtime no-effect feedback: full wrapped en/de/es text, unknown results, visible Reload and local reload click; managed MAUI only.");
            }
            finally
            {
                panel?.Disappear();
                CultureInfo.CurrentUICulture = prior;
            }
        });
    }
}
