using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunOwnedGearRevisionAsync(string contentRoot)
    {
        const string ownedGear = """
            <gears><gear><guid>b804c113-330c-4de7-8d5e-53aa9d92d108</guid>
            <sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid>
            <name>Flashlight</name><source>SR5</source><page>449</page>
            <category>Survival Gear</category><rating>0</rating><qty>1</qty>
            <equipped>True</equipped><extra/><notes>Keep this note</notes></gear></gears>
            """;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var gear = new LoadoutGear10819();
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true);
            gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(LoadoutRunnerXml10819.Replace("<gears/>", ownedGear, StringComparison.Ordinal));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var (page, navigation, parentNavigation) = await LoadoutPage10819(runtime, ui, ownedGear: true);
            Button Button(string suffix) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "gear1946-" + suffix);
            bool Visible(string suffix) => IssuedElements(page).Any(x => x.AutomationId == "gear1946-" + suffix);
            try
            {
                await ClickLoadout10819(ui, Button("review-no"));
                var staleConfirm = Button("confirm");
                var reward = await runtime.PrepareRewardAsync();
                await reward.ConfirmAsync();
                var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                await ClickLoadout10819(ui, staleConfirm);
                Require(gear.Commits == 0 && !Visible("confirm") && Visible("revision-changed") && Visible("refresh"),
                    "A detached gear confirmation must show same-runner refresh and cannot save.");
                RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                var priorCulture = CultureInfo.CurrentUICulture;
                try
                {
                    foreach (var (culture, title) in new[] { ("en", "Refresh gear"), ("de", "Ausrüstung aktualisieren"), ("es", "Actualizar equipo") })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        typeof(Sr5BeforeRunGearPage).GetMethod("Refresh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(page, null);
                        var refresh = Button("refresh");
                        Require(refresh.Text == title && refresh.FontAutoScalingEnabled && refresh.MinimumHeightRequest >= 48,
                            "Missing localized, accessible refresh for " + culture);
                    }
                }
                finally { CultureInfo.CurrentUICulture = priorCulture; }
                await ClickLoadout10819(ui, Button("refresh"));
                Require(gear.Commits == 0 && Button("review-no").IsEnabled && !Visible("confirm"), "Refreshing gear changed equipment or reused the review.");
                await ClickLoadout10819(ui, Button("review-no"));
                await ClickLoadout10819(ui, staleConfirm);
                Require(gear.Commits == 0 && Visible("confirm"), "Detached confirmation affected a fresh review.");
                await ClickLoadout10819(ui, Button("confirm"));
                Require(gear.Commits == 1 && Button("review-yes").IsEnabled && !Visible("confirm"),
                    "A new explicit gear confirmation did not save the selected item exactly once.");
                Console.WriteLine("PASS owned gear: stale confirm denied, same runner refresh in EN/DE/ES, unchanged data before confirmation, explicit save once.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
                GC.KeepAlive(parentNavigation);
            }
        });
    }
}
