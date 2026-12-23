using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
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
            int shellLists = 0;
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true,
                beforeShellWorkspaceList: () => Interlocked.Increment(ref shellLists));
            gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(LoadoutRunnerXml10819.Replace("<gears/>", ownedGear, StringComparison.Ordinal));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var (page, navigation, parentNavigation) = await LoadoutPage10819(runtime, ui, ownedGear: true);
            Button Button(string suffix) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "gear1946-" + suffix);
            bool Visible(string suffix) => IssuedElements(page).Any(x => x.AutomationId == "gear1946-" + suffix);
            Picker Picker() => IssuedElements(page).OfType<Picker>().Single(x => x.AutomationId == "gear1946-chooser");
            CharacterGearEquipmentState SelectedGear()
            {
                var picker = Picker();
                object option = picker.ItemsSource!.Cast<object>().ElementAt(picker.SelectedIndex);
                return (CharacterGearEquipmentState)option.GetType().GetProperty("Node")!.GetValue(option)!;
            }
            void RefreshGear() => typeof(Sr5BeforeRunGearPage).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
            async Task HeldAction(LoadoutReadGate10819 held, Button button, string source, Action? during = null)
            {
                Task pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                try
                {
                    await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    string status = Sr5CareerFlowStrings.Text(source);
                    var indicators = IssuedElements(page).OfType<ActivityIndicator>().ToArray();
                    Require(indicators.Length == 1 && indicators[0].AutomationId == "gear1946-action-progress"
                        && indicators[0].IsRunning && SemanticProperties.GetDescription(indicators[0]) == status
                        && IssuedElements(page).OfType<Label>().Any(label => label.Text == status)
                        && IssuedElements(page).OfType<Button>().All(control => !control.IsEnabled)
                        && IssuedElements(page).OfType<Picker>().All(control => !control.IsEnabled),
                        "A held gear action needs immediate, specific accessible progress and disabled controls: " + source);
                    Require(!Visible("saved-result")
                        && typeof(Sr5BeforeRunGearPage).GetField("_message", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page) is null,
                        "A pending gear action must not report feedback from the previous action.");
                    during?.Invoke();
                }
                finally
                {
                    held.Release.Set();
                    await JoinIssuedPageAsync(pending);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Require(!Visible("action-progress"), "Completed or departed gear actions must clear their busy indicator.");
            }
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
                int beforeConfirm = shellLists;
                await ClickLoadout10819(ui, Button("confirm"));
                Require(shellLists == beforeConfirm + 1, "A successful gear save must synchronize the roster exactly once.");
                Require(gear.Commits == 1 && Button("review-yes").IsEnabled && !Visible("confirm"),
                    "A new explicit gear confirmation did not save the selected item exactly once.");

                var selectedIdentity = SelectedGear().Identity;
                var savedAfterFirstChange = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                Button beforeFailedRead = Button("review-yes");
                int previewsBeforeFailedRead = gear.Previews;
                IssuedPageLifecycle(page, "OnDisappearing");
                gear.FailNextRead = true;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(Visible("read-only") && Button("refresh").IsEnabled
                    && !Picker().IsEnabled && !Button("review-yes").IsEnabled && !Button("review-no").IsEnabled
                    && !Visible("saved-result") && !Visible("confirm"),
                    "A failed re-entry read must keep cached gear read-only with a usable refresh and no previous saved result.");
                await ClickLoadout10819(ui, beforeFailedRead);
                // MAUI suppresses the disabled click, so there is no async-void entry to join.
                ((IButtonController)Button("review-yes")).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Picker().SelectedIndex = -1;
                Require(gear.Previews == previewsBeforeFailedRead && gear.Commits == 1 && !Visible("confirm"),
                    "Failed-read controls or previously issued callbacks must not review or save cached gear.");
                RequireSameRewardDocument(savedAfterFirstChange, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                await ClickLoadout10819(ui, Button("refresh"));
                Require(!Visible("read-only") && Picker().IsEnabled && Button("review-yes").IsEnabled
                    && CharacterGearEquipmentRules.IdentityEquals(selectedIdentity, SelectedGear().Identity),
                    "A successful refresh must restore the same selected gear and allow a fresh review.");

                int readsBeforeReentry = gear.Reads;
                using (var held = gear.HoldNextPreview())
                    await HeldAction(held, Button("review-yes"), "Reviewing the gear change.", () =>
                    {
                        var current = runtime.Coordinator.State;
                        SetLoadoutState10819(runtime, LoadoutRevision10819(current, current.ContentRevision + 1, current.SavedRevision + 1));
                        RefreshGear();
                        Require(!Visible("action-progress") && Visible("revision-changed"),
                            "An action from a stale revision must not advertise current progress.");
                        SetLoadoutState10819(runtime, current);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        RefreshGear();
                        Require(!Visible("action-progress"), "A departed page must not advertise action progress.");
                        // HeldAction already tracks async-void work. Issue re-entry on
                        // that same UI pump before releasing the stale preview.
                        IssuedPageLifecycle(page, "OnAppearing");
                        Require(!Visible("action-progress") && !Visible("confirm"),
                            "Re-entry must read current gear without restoring an earlier action or review.");
                    });
                Require(gear.Reads > readsBeforeReentry && Button("review-yes").IsEnabled
                        && !Visible("confirm") && gear.Commits == 1,
                    "A late review result from an earlier appearance must not create a confirmation or save.");

                await ClickLoadout10819(ui, Button("review-yes"));
                Button unknownConfirm = Button("confirm");
                int lookupsBeforeLostReply = gear.Lookups;
                gear.HideLookup = true;
                gear.LoseCommitReply = true;
                using (var held = gear.HoldNextCommit())
                    await HeldAction(held, unknownConfirm, "Saving the gear change.");
                Require(gear.Commits == 2 && Visible("check-original") && !Visible("confirm") && !Visible("chooser"),
                    "A saved change with a lost reply must retain its original operation and expose only recovery.");
                Require(gear.Lookups == lookupsBeforeLostReply + 1,
                    "Retaining the pending original must not depend on looking up the earlier saved action.");
                int readsBeforePendingReopen = gear.Reads;
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(gear.Reads == readsBeforePendingReopen && gear.Lookups == lookupsBeforeLostReply + 1
                        && gear.Commits == 2 && Visible("check-original") && !Visible("chooser") && !Visible("confirm"),
                    "Reopening while history is offline must keep the original check without replaying or opening a new review.");
                var originalCommand = gear.LastCommand!;
                var savedUnknown = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;

                // A retained-only frame has no catalog. Exercise the failed-read
                // rendering state without fabricating or retiring its checkpoint.
                typeof(Sr5BeforeRunGearPage).GetField("_reloadFailed", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, true);
                RefreshGear();
                Require(Visible("read-only") && Button("refresh").IsEnabled && Button("check-original").IsEnabled,
                    "A failed read must preserve both refresh and checking retained work even without a catalog.");
                using (var held = gear.HoldNextLookup())
                    await HeldAction(held, Button("check-original"), "Checking the earlier gear change.");
                await ClickLoadout10819(ui, unknownConfirm);
                Require(gear.Commits == 2 && Visible("check-original") && !Visible("confirm"),
                    "Checking retained work or invoking an earlier confirmation must never replay it.");
                RequireSameRewardDocument(savedUnknown, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                gear.HideLookup = false;
                int beforeRecovery = shellLists;
                await ClickLoadout10819(ui, Button("check-original"));
                Require(shellLists == beforeRecovery + 1, "Recovering a saved gear change must synchronize the roster exactly once.");
                Require(gear.Commits == 2 && gear.LastCommand!.Request.OperationId == originalCommand.Request.OperationId
                    && !Visible("check-original") && Button("review-no").IsEnabled
                    && CharacterGearEquipmentRules.IdentityEquals(selectedIdentity, SelectedGear().Identity),
                    "Recovery must only resolve the original operation, refresh its selected gear and permit a fresh review.");
                RequireSameRewardDocument(savedUnknown, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Console.WriteLine("PASS owned gear: stale confirmation denied; localized refresh; failed reads stay read-only; specific accessible review/save/check progress; late review ignored; retained operation checked without replay.");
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
