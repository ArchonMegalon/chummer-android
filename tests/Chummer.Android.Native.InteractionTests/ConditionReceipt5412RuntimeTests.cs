using System.Reflection;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Content;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunConditionReceipt5412Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var account = DispatchProxy.Create<IAndroidAccountLinkService, ConditionReceipt5412Account>();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                creationFinalization: true, accountService: account);
            var coordinator = runtime.Coordinator;
            var client = DispatchProxy.Create<ISessionClient, ConditionReceipt5412Client>();
            var writes = (ConditionReceipt5412Client)client;
            writes.Inner = runtime.Services.GetRequiredService<ISessionClient>();
            void Inject(string name, object value) => typeof(RunnerSessionCoordinator)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(coordinator, value);
            Inject("_localPlayClient", client);
            Inject("_localPlayRuntime", runtime.Services.GetRequiredService<IActiveRuntimeStatusService>());
            Inject("_localPlayJournal", new Sr5LocalPlayJournal(Path.Combine(runtime.StateDirectory, "condition-play")));
            await coordinator.InitializeAsync();
            PrepareActualFinalizationReadyContext(runtime);
            await runtime.Shell.InitializeAsync(CancellationToken.None);
            await runtime.Presenter.InitializeAsync(CancellationToken.None);
            await runtime.Presenter.LoadAsync(runtime.Id, CancellationToken.None);
            var ready = coordinator.LoadCreationFinalization().Value!;
            var finalReview = await coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
            Require(finalReview.Value is { CanConfirm: true }, "Condition fixture finalization review failed.");
            var finalized = await coordinator.ConfirmCreationFinalizationAsync(finalReview.Value!, "condition-form-finalization");
            Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Condition fixture was not finalized by Core.");
            // Prime the real active-runtime observation normally supplied by the host.
            typeof(RunnerSessionCoordinator).GetMethod("ReadLocalPlayRuntime", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(coordinator, [coordinator.CaptureLocalPlayContext(1)]);
            string savedPath = Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json");
            var body = new VerticalStackLayout();
            int reviews = 0, injuryInvalidations = 0;
            bool accept = false;
            string? lastReview = null;
            var panel = new Sr5LocalPlayPanel(coordinator, body, (_, message) =>
            {
                reviews++;
                lastReview = message;
                return Task.FromResult(accept);
            }, invalidateSavedDamage: () => injuryInvalidations++);
            try
            {
                await panel.AppearAsync(CancellationToken.None);
                panel.Render();
                string Labels() => string.Join(" | ", body.Children.OfType<Label>().Select(l => l.Text))
                    + " / " + ((Sr5LocalPlayPresenter?)typeof(Sr5LocalPlayPanel).GetField("_presenter",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel))?.Screen.Message;
                T Find<T>(string id) where T : Element => body.Children.OfType<T>()
                    .SingleOrDefault(e => e.AutomationId == "sr5-condition5412-" + id)
                    ?? throw new InvalidOperationException("Missing condition control " + id + ": " + Labels());
                Task Click(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
                    .WaitAsync(TimeSpan.FromSeconds(60));
                var presenter = (Sr5LocalPlayPresenter)typeof(Sr5LocalPlayPanel).GetField("_presenter",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                var damage = presenter.Screen.Frame!.Actions.Single(a => a.EventType == SessionEventTypes.TrackerIncrement
                    && a.Payload.TryGetValue("trackerId", out var tracker) && tracker.StringValue == "physical");
                accept = true;
                await Click(body.Children.OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-" + damage.Id));
                Require(writes.ApplyCount == 1 && presenter.Screen.Frame?.Snapshot.Play?.Condition5412?.Current.Physical == 1,
                    "SETUP: real physical damage action did not produce a healable condition.");
                // Baseline the admitted, healable Play frame, after its initial materialization.
                byte[] original = File.ReadAllBytes(savedPath);
                reviews = writes.ApplyCount = 0;
                accept = false;
                var values = new Dictionary<string, string>
                {
                    ["physical"] = "0", ["stun"] = "0", ["overflow"] = "0", ["excess-stun"] = "0",
                    ["minutes"] = "17", ["table-action"] = "condition-form-once", ["adjudicator"] = "Test table",
                    ["evidence"] = "Actual synthetic table result"
                };
                void Fill()
                {
                    var kind = Find<Picker>("kind");
                    kind.SelectedIndex = 0;
                    foreach (string id in new[] { "physical", "stun", "overflow", "excess-stun", "minutes" })
                        Require(!Find<Entry>(id).IsVisible, "A stabilization fact should not request " + id);
                    kind.SelectedIndex = 3;
                    Require(Find<Entry>("minutes").IsVisible, "An unattended interval must request elapsed minutes.");
                    Find<Entry>("minutes").Text = values["minutes"];
                    kind.SelectedIndex = 1;
                    Require(!Find<Entry>("minutes").IsVisible, "Stabilization should not request elapsed minutes.");
                    kind.SelectedIndex = 2;
                    Require(Find<Entry>("physical").IsVisible && !Find<Entry>("minutes").IsVisible,
                        "Healing should request damage without asking for elapsed minutes.");
                    Find<Picker>("stable").SelectedIndex = 1;
                    foreach (var (id, value) in values.Where(field => field.Key != "minutes")) Find<Entry>(id).Text = value;
                }
                void Retained()
                {
                    Require(Find<Picker>("kind").SelectedIndex == 2 && Find<Picker>("stable").SelectedIndex == 1,
                        "Receipt picker choices were lost on rerender.");
                    foreach (var (id, value) in values)
                        Require(Find<Entry>(id).Text == value, "Receipt draft lost " + id + " after review/rerender.");
                }
                void Cleared()
                {
                    Require(Find<Picker>("kind").SelectedIndex == -1 && Find<Picker>("stable").SelectedIndex == -1,
                        "Fresh condition context retained picker choices.");
                    foreach (string id in values.Keys.Where(id => id != "excess-stun"))
                        Require(string.IsNullOrEmpty(Find<Entry>(id).Text), "Fresh condition context retained " + id);
                    Require(Find<Entry>("excess-stun").Text == "0", "Fresh context lost the source-owned carry default.");
                }
                async Task RefuseLocally(string field)
                {
                    int prior = injuryInvalidations, confirmations = reviews;
                    var button = Find<Button>("review");
                    await Click(button);
                    var error = Find<Label>("input-error");
                    Require(error.IsVisible && error.Text!.Contains(field, StringComparison.Ordinal)
                        && ReferenceEquals(button, Find<Button>("review")) && injuryInvalidations == prior
                        && reviews == confirmations && writes.ApplyCount == 0,
                        "Invalid condition input reloaded injuries, lost the form or missed the field.");
                }
                await RefuseLocally(Find<Picker>("kind").Title!);
                Fill();
                var tableAction = Find<Entry>("table-action");
                tableAction.Text = "  ";
                await RefuseLocally(tableAction.Placeholder!);
                tableAction.Text = values["table-action"];
                Require(!Find<Label>("input-error").IsVisible, "A corrected field retained the validation error.");
                int beforeReview = injuryInvalidations;
                await Click(Find<Button>("review"));
                Require(injuryInvalidations > beforeReview, "A valid review bypassed ordinary admission.");
                Require(reviews == 1 && writes.ApplyCount == 0, "Valid cancelled review must preview without writing: " + Labels());
                Require(lastReview is not null && lastReview.Contains(Find<Picker>("kind").Items[2], StringComparison.Ordinal)
                    && lastReview.Contains(values["table-action"], StringComparison.Ordinal),
                    "The review must identify the treatment and the original table action.");
                Console.WriteLine("PASS actual condition button reaches valid Core preview/review; cancel writes=0");
                Retained();
                panel.Render();
                Retained();
                Console.WriteLine("PASS cancel and same-frame rerender retain eight entries and both pickers");

                foreach (string invalid in new[] { "0000001x", "2147483648", "1.5", "-1", "" })
                {
                    values["physical"] = invalid;
                    var entry = Find<Entry>("physical");
                    Require(entry.MaxLength >= "0000001x".Length, "Native numeric MaxLength truncates pasted invalid text.");
                    entry.Text = invalid;
                    await RefuseLocally(entry.Placeholder!);
                    Require(reviews == 1 && writes.ApplyCount == 0, "Invalid result reached confirmation/write: " + invalid);
                    Retained();
                }
                Console.WriteLine("PASS incomplete and malformed receipts keep the issued form and saved injuries");
                // A syntactically valid but illegal treatment must be refused by Core.
                values["physical"] = "999";
                Find<Entry>("physical").Text = "999";
                await Click(Find<Button>("review"));
                Require(reviews == 1 && writes.ApplyCount == 0, "Illegal Core preview reached confirmation/write.");
                Retained();
                Require(!Directory.EnumerateFiles(runtime.StateDirectory, "*.json", SearchOption.AllDirectories)
                    .Any(p => File.ReadAllText(p).Contains(values["evidence"], StringComparison.Ordinal)),
                    "Unconfirmed private table evidence was persisted.");
                Console.WriteLine("PASS invalid whole numeric text and Core refusal retain draft; no writes");

                values["physical"] = "0";
                Find<Entry>("physical").Text = "0";
                var staleReview = Find<Button>("review");
                var staleEntry = Find<Entry>("adjudicator");
                accept = true;
                await Click(staleReview);
                Require(reviews == 2 && writes.ApplyCount == 1, "Ordinary confirmation must apply exactly once: " + Labels());
                Cleared();
                staleEntry.Text = "retired control";
                staleReview.IsEnabled = true;
                await Click(staleReview);
                Require(writes.ApplyCount == 1 && string.IsNullOrEmpty(Find<Entry>("adjudicator").Text),
                    "Retired controls resurrected or resubmitted the receipt.");
                byte[] after = File.ReadAllBytes(savedPath);
                using var originalJson = System.Text.Json.JsonDocument.Parse(original);
                using var afterJson = System.Text.Json.JsonDocument.Parse(after);
                string changedKeys = string.Join(",", originalJson.RootElement.EnumerateObject()
                    .Where(p => !afterJson.RootElement.TryGetProperty(p.Name, out var value)
                        || p.Value.GetRawText() != value.GetRawText()).Select(p => p.Name));
                Require(original.AsSpan().SequenceEqual(after),
                    "Play condition receipt changed saved record fields: " + changedKeys);
                Console.WriteLine("PASS ordinary confirmation commits once; draft clears; retired controls cannot replay; character unchanged");

                Fill();
                panel.Disappear();
                await panel.AppearAsync(CancellationToken.None);
                Cleared();
                Console.WriteLine("PASS fresh appearance clears condition draft");

                var admissionField = typeof(Sr5LocalPlayPanel).GetField("_admission", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var admission = (Sr5LocalPlayContext)admissionField.GetValue(panel)!;
                foreach (var obsolete in new[]
                {
                    admission with { Owner = new(admission.Owner.Owner, Guid.NewGuid().ToString("N"), admission.Owner.TransitionRevision + 1) },
                    admission with { CharacterId = Guid.NewGuid().ToString("N") },
                    admission with { SelectionGeneration = admission.SelectionGeneration + 1 }
                })
                {
                    Fill();
                    // Simulate an obsolete admitted owner/workspace stamp, without changing an account.
                    admissionField.SetValue(panel, obsolete);
                    panel.Render();
                    admissionField.SetValue(panel, admission);
                    panel.Render();
                    Cleared();
                }
                Fill();
                presenter = (Sr5LocalPlayPresenter)typeof(Sr5LocalPlayPanel).GetField("_presenter",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                await presenter.LoadAsync(CancellationToken.None);
                panel.Render();
                Cleared();
                Require(writes.ApplyCount == 1, "Context clearing sent a mutation.");
                Console.WriteLine("PASS obsolete owner/workspace/selection admission and fresh Core frame clear the draft without writes");
            }
            finally { panel.Disappear(); }
        });
    }
}

public class ConditionReceipt5412Client : DispatchProxy
{
    public ISessionClient Inner = null!;
    public int ApplyCount;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "ApplyLocalCharacterPatchesAsync") ApplyCount++;
        try
        {
            var result = method.Invoke(Inner, args);
            return method.Name == "GetLocalCharacterProjectionAsync"
                ? Observe((Task<SessionApiResult<SessionDashboardProjection>>)result!) : result;
        }
        catch (TargetInvocationException error)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException!).Throw(); throw; }
    }
    private static async Task<SessionApiResult<SessionDashboardProjection>> Observe(Task<SessionApiResult<SessionDashboardProjection>> task)
    {
        var result = await task;
        if (result.Failure is { } failure) Console.WriteLine("Condition projection failure: " + System.Text.Json.JsonSerializer.Serialize(failure));
        return result;
    }
}

public class ConditionReceipt5412Account : DispatchProxy
{
    private readonly AndroidAccountLinkSnapshot _snapshot = new(AndroidAccountLinkStatus.Unlinked, "Local test owner");
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
    {
        "get_Snapshot" => _snapshot,
        "add_Changed" or "remove_Changed" => null,
        _ => throw new InvalidOperationException("Unexpected condition account test call: " + method.Name)
    };
}
