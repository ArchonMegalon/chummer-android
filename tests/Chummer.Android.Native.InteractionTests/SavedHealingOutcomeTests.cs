using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSavedHealingOutcomeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var bridge = DispatchProxy.Create<ISr5SessionRecoveryBridge, SavedHealingOutcomeProbe>();
                var probe = (SavedHealingOutcomeProbe)(object)bridge;
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true, sessionRecovery: bridge);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureNaturalRecoveryEntry() ?? throw new Exception("Healing fixture requires a saved runner.");
                probe.Entry = entry;
                var start = new DateTimeOffset(2088, 1, 5, 9, 0, 0, TimeSpan.Zero);
                var activity = Guid.NewGuid();
                var quote = new CharacterSr5HealingQuote(runtime.Id, entry.Runner.SavedRevision, 1, activity,
                    CharacterSr5HealingTrack.Stun, 3, 3, 4, 7, [], 7, 0, TimeSpan.FromHours(1), start,
                    "runtime", "source", "content", "calendar", new("SR5", "recovery", "source"), [],
                    true, CharacterSr5HealingBlocker.None, "quote");
                var plan = new CharacterSr5HealingPlan(Guid.NewGuid(), activity, runtime.Id, entry.Runner.SavedRevision,
                    1, start, start.AddHours(1), "quote", "plan");
                probe.Saved = new(quote, new(1, plan, start, "reservation", "receipt"), Sr5RecoveryPhase.Reserved, "auxiliary");

                // This runtime can read the prior result, but has no canonical recovery planner.
                var page = new Sr5NaturalRecoveryPage(runtime.Coordinator);
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var outcome = IssuedElements(page).OfType<Label>().SingleOrDefault(x => x.AutomationId == "sr5-healing-saved-outcome");
                Require(outcome?.Text?.Contains("3 damage", StringComparison.Ordinal) == true
                    && outcome.Text.Contains("7 dice", StringComparison.Ordinal),
                    "A saved healing receipt must stay visible after current rules fail to load.");
                var buttons = IssuedElements(page).OfType<Button>().Where(x => x.IsEnabled).ToArray();
                var reload = buttons.Single(x => x.AutomationId == "sr5-healing-reload");
                Require(!buttons.Any(x => x.AutomationId is "sr5-healing-roll" or "sr5-healing-confirm" or "sr5-healing-complete"),
                    "A read-only saved outcome cannot enable a recovery action.");
                int reads = probe.Reads;
                probe.Saved = null;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.Reads > reads && !IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr5-healing-saved-outcome"),
                    "Reload must clear the old outcome when no current receipt is returned.");
                Require(probe.UnexpectedCalls == 0, "Reading and reloading the saved result must never dispatch a write.");
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    public class SavedHealingOutcomeProbe : DispatchProxy
    {
        internal CareerSocialEntry? Entry { get; set; }
        internal Sr5RecoveryActivity? Saved { get; set; }
        internal int Reads { get; private set; }
        internal int UnexpectedCalls { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(ISr5SessionRecoveryBridge.ReadSavedOutcome) || Entry is not { } entry
                || args is not [OwnerContextStamp owner, IOwnerContextLease lease, string characterId, long revision]
                || owner != entry.Owner || lease.Stamp != owner || characterId != entry.Runner.WorkspaceId.Value
                || revision != entry.Runner.SavedRevision)
            {
                UnexpectedCalls++;
                throw new InvalidOperationException("Expected a read-only receipt lookup for the current runner.");
            }
            Reads++;
            return Saved;
        }
    }
}
