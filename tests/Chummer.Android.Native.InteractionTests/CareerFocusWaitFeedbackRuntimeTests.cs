using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerFocusWaitFeedbackAsync(string contentRoot)
    {
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                foreach (bool cancel in new[] { false, true })
                {
                    using var release = new ManualResetEventSlim();
                    var service = new WaitingFocusService(release);
                    await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, focusBonding: service);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync("""
                        <character><name>Focus feedback fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                        <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                        <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                        <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                        <newskills><skills/></newskills><contacts/><expenses/><improvements/>
                        <notes>Retain unrelated data</notes></character>
                        """);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                    var page = new CareerFocusBondingPage(runtime.Coordinator, entry);
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    Task? waiting = null;
                    const string stopId = "sr5-career-focus-bonding-stop";
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    Button? FindStop() => body.Children.OfType<Button>().SingleOrDefault(x => x.AutomationId == stopId);
                    try
                    {
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        var pickers = body.Children.OfType<Picker>().ToArray();
                        var editable = pickers.Where(x => x.IsEnabled).ToArray();
                        Require(editable.Length == 3 && pickers.Length == 4, "Expected weapon, spirit and power choices plus a fixed weapon.");
                        var fixedWeapon = pickers.Single(x => !x.IsEnabled);
                        foreach (var picker in editable) picker.SelectedIndex = 0;
                        var actions = body.Children.OfType<Button>()
                            .Where(x => x.AutomationId?.StartsWith("focus-bonding-review-", StringComparison.Ordinal) == true).ToArray();
                        var button = actions.Single(x => x.AutomationId == "focus-bonding-review-" + service.Focus.ToString("N"));
                        var close = body.Children.OfType<Button>().Single(x => x.AutomationId == "sr5-career-focus-bonding-close");
                        var label = button.Text;
                        Require(FindStop() is not { IsVisible: true }, "Idle focus page offered Stop waiting.");
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        var request = await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(request.GearId == service.Focus && request.PowerId == service.Power.PowerId, "The selected Qi power did not reach preview.");
                        var stop = FindStop() ?? throw new InvalidOperationException("No stop action during preview.");
                        Require(stop.IsVisible && stop.IsEnabled && body.Children.IndexOf(stop) == body.Children.IndexOf(button) + 1
                            && button.Text == Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"),
                            "Progress or Stop waiting moved away from the reviewed focus.");
                        Require(close.IsEnabled && actions.All(x => !x.IsEnabled) && pickers.All(x => !x.IsEnabled),
                            "A focus choice could change during review or Close became inaccessible.");
                        ((IButtonController)button).SendClicked();
                        if (cancel) ((IButtonController)stop).SendClicked();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(service.PreviewCalls == 1 && service.OtherCalls == 0, "Review admitted a duplicate request or a write.");
                        Require(!stop.IsVisible && button.Text == label && actions.All(x => x.IsEnabled)
                            && editable.All(x => x.IsEnabled) && !fixedWeapon.IsEnabled,
                            "The original enabled states or label were lost after waiting.");
                        Require(FindStop() is not { IsVisible: true } && body.Children.OfType<Picker>().Count(x => x.IsEnabled) == 3,
                            "The refreshed page did not return to idle.");
                        bool refused = body.Children.OfType<Label>().Any(x => x.AutomationId == "sr5-career-focus-bonding-notice");
                        Require(refused == !cancel, "A canceled preview must not be reported as a refusal.");
                    }
                    finally
                    {
                        release.Set();
                        if (waiting is not null) await JoinIssuedPageAsync(waiting);
                        IssuedPageLifecycle(page, "OnDisappearing");
                        window.Page = null;
                    }
                }
            });
            Console.WriteLine("PASS Focus bonding waiting feedback, fixed pickers, single preview and cancellation.");
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
    }

    private sealed class WaitingFocusService(ManualResetEventSlim release) : ICharacterCareerFocusBondingService
    {
        internal readonly TaskCompletionSource<CharacterCareerFocusBondingRequest> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Focus = Guid.NewGuid();
        internal readonly CharacterCareerFocusBondingPower Power = new(Guid.NewGuid(), "Improved Reflexes", "");
        internal int PreviewCalls;
        internal int OtherCalls;

        public CharacterCareerFocusBondingListResult List(OwnerContextStamp owner, CharacterWorkspaceId workspaceId, long expectedRevision)
        {
            var weapon = new CharacterCareerFocusBondingWeapon(Guid.NewGuid(), "Sword");
            return new(CharacterCareerFocusBondingOutcome.Available, [
                new(Guid.NewGuid(), "Weapon Focus", 1, true) { Weapons = [weapon], WeaponId = weapon.WeaponId },
                new(Guid.NewGuid(), "Weapon Focus", 1, false) { Weapons = [weapon] },
                new(Guid.NewGuid(), "Summoning Focus", 1, false),
                new(Focus, "Qi Focus", 1, false) { Powers = [Power] }
            ], expectedRevision);
        }

        public CharacterCareerFocusBondingPreviewResult Preview(OwnerContextStamp owner, CharacterCareerFocusBondingRequest request)
        {
            Interlocked.Increment(ref PreviewCalls);
            Entered.TrySetResult(request);
            if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Focus preview was not released.");
            return new(CharacterCareerFocusBondingOutcome.Unavailable);
        }

        private CharacterCareerFocusBondingResult Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            throw new InvalidOperationException("Preview must not dispatch or recover a change.");
        }

        public CharacterCareerFocusBondingResult Commit(OwnerContextStamp owner, CharacterCareerFocusBondingCommand command,
            CancellationToken cancellationToken = default) => Unexpected();
        public CharacterCareerFocusBondingResult Lookup(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Guid originalOperationId, string originalCommandDigest) => Unexpected();
        public CharacterCareerFocusBondingResult FinalizeDispatch(OwnerContextStamp owner, CharacterCareerFocusBondingCommand originalCommand,
            CancellationToken cancellationToken = default) => Unexpected();
    }
}
