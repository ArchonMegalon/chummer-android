using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Reuses the existing managed MAUI/runtime fixture; invokes the production renderer.
    public static async Task RunRccPlayEntryAsync(string contentRoot)
    {
        using var resources = new ProductionApplicationResources();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            using var gear = new LoadoutGear10819();
            using var account = new ActualAccountFixture();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                retainedRuleSources: true, beforeRunGearService: gear, accountService: account.Account);
            Sr5LocalPlayPanel? panel = null;
            try
            {
                gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(RccSavedCopyFixture(withDrone: false));
                await runtime.Coordinator.SwitchWorkspaceAsync(
                    runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var frame = await runtime.Coordinator.PrepareBeforeRunGearAsync();
                Require(frame.Catalog is not null, "SETUP: saved RCC catalog required.");
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                var navigation = new NavigationPage(parent);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", flags)!.GetValue(parent)!;
                var type = panel.GetType();
                var body = (VerticalStackLayout)typeof(Sr5TableWizardPage).GetField("_body", flags)!.GetValue(parent)!;
                await panel.AppearAsync(CancellationToken.None, openAllActions: true);
                void Set(string name, object? value) => type.GetField(name, flags)!.SetValue(panel, value);
                object? Get(string name) => type.GetField(name, flags)!.GetValue(panel);
                bool Render()
                {
                    body.Clear();
                    return (bool)type.GetMethod("RenderRccRecoveryEntry", flags)!.Invoke(panel, null)!;
                }
                Button Button(string suffix) => body.Children.OfType<Button>()
                    .Single(b => b.AutomationId == "sr5-local-play-rcc-" + suffix);
                string Labels() => string.Join(" | ", body.Children.OfType<Label>().Select(l => l.Text));
                async Task Click(Button button) => await JoinIssuedPageAsync(
                    ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                void Seed(Sr5BeforeRunGearFrame value)
                {
                    (Get("_rccConfiguration") as IDisposable)?.Dispose();
                    Set("_rccConfiguration", null);
                    Set("_droneAttackGear", value);
                    Set("_reviewRccConfiguration", true);
                    Require(Render(), "An opened RCC entry must consume rendering.");
                    Require(Button("open").Text == "Refresh gear", "Recovery must offer refresh.");
                    _ = Button("close");
                    Require(Get("_rccConfiguration") is null, "Unavailable gear must not construct RCC setup.");
                }

                Require(!Render(), "Closed entry must leave ordinary Play rendering available.");
                var open = Button("open");
                await Click(open);
                Require(Get("_reviewRccConfiguration") is true && Get("_droneAttackGear") is Sr5BeforeRunGearFrame,
                    "Opening the entry must load gear without a drone attack selection.");

                Seed(frame with { Catalog = null, Blocker = "Equipped gear is unavailable for this runner." });
                Require(Labels().Contains("Equipped gear is unavailable for this runner."), "Typed blocker must stay visible.");
                Seed(frame with { Catalog = null });
                Require(Labels().Contains("Gear could not be loaded. Try again."), "Missing catalog must explain recovery.");
                await Click(Button("close"));
                Require(Get("_reviewRccConfiguration") is false && !Render(), "Back must leave RCC recovery.");

                var stale = frame with { Selection = frame.Selection with { ContentRevision = frame.Selection.ContentRevision + 1 } };
                Seed(stale);
                Require(Labels().Contains("This runner has changed."), "A stale frame must require refresh.");
                await Click(Button("open"));
                Require(Get("_droneAttackGear") is Sr5BeforeRunGearFrame refreshed
                    && runtime.Coordinator.IsBeforeRunGearCurrent(refreshed), "Refresh must replace the stale frame.");

                var request = new CharacterCareerGearEquipmentRequest(frame.Selection.WorkspaceId,
                    Guid.NewGuid(), new CharacterGearEquipmentIdentity([Guid.NewGuid()]), "revision", true);
                var command = new CharacterCareerGearEquipmentCommand(request, frame.Catalog!.Binding, null);
                var retained = frame with { Catalog = null,
                    Retained = new(Guid.NewGuid(), command, "render-only-checkpoint") };
                Seed(retained);
                var staleRecovery = Button("saved-gear");
                Set("_droneAttackGear", frame);
                await Click(staleRecovery);
                Require(navigation.Navigation.NavigationStack.Count == 1,
                    "A recovery button for a replaced frame must not navigate.");
                Seed(retained);
                await Click(Button("saved-gear"));
                Require(navigation.Navigation.NavigationStack.Last() is Sr5BeforeRunGearPage savedPage
                    && ReferenceEquals(typeof(Sr5BeforeRunGearPage).GetField("_frame", flags)!.GetValue(savedPage), retained),
                    "Retained gear must open the existing Before Run page with the exact frame.");
                Require(gear.Commits == 0, "Opening, refreshing and recovering RCC gear must not repeat a command.");
                Console.WriteLine("PASS RCC local Play entry: blocker, missing catalog, refresh/back, stale frame, retained navigation; managed MAUI only.");
            }
            finally
            {
                panel?.Disappear();
                CultureInfo.CurrentUICulture = culture;
            }
        });
    }
}
