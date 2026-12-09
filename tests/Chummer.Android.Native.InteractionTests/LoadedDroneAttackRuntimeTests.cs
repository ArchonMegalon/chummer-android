using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

// Exact retained loaded XML enters through the real import, source review, owner
// activation and attached page. No equipment, review or authority DTO is replaced.
internal static class LoadedDroneAttackRuntimeTests
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static int assertions;
    public static async Task RunAsync(string contentRoot, string xmlPath, Assembly runtimeHarness, string name, string output)
    {
        Directory.CreateDirectory(output);
        var binaries = new[] { typeof(Sr5TableWizardPage).Assembly, typeof(CharacterSheetDerivedQuery).Assembly,
            typeof(FileWorkspaceStore).Assembly, typeof(Sr5LocalPlayPresenter).Assembly };
        File.WriteAllText(Path.Combine(output, "binaries.json"), JsonSerializer.Serialize(binaries.ToDictionary(
            a => a.GetName().Name!, a => new { a.Location, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location))).ToLowerInvariant() })));
        var harness = runtimeHarness.GetType("AfterRunAuthorityHarness", true)!;
        using var ui = (IDisposable)Activator.CreateInstance(harness.GetNestedType("IssuedPageUiContext", BindingFlags.NonPublic)!)!;
        await (Task)Call(ui, "RunAsync", (Func<Task>)(async () =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            await RunCaseAsync(harness, ui, contentRoot, File.ReadAllText(xmlPath), name, output);
        }));
        File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new { name, assertions, passed = true,
            boundary = "attached managed MAUI controls; no device/emulator", diceOnly = true }));
    }

    private static async Task RunCaseAsync(Type harness, object ui, string contentRoot, string xml, string name, string output)
    {
        void Dump(string file, object? value) => File.WriteAllText(Path.Combine(output, file + ".json"), JsonSerializer.Serialize(value));
        using var application = new LoadedDroneApplication();
        var accountType = harness.GetNestedType("ActualAccountFixture", BindingFlags.NonPublic)!;
        using var account = (IDisposable)accountType.GetConstructors(Members).Single().Invoke([null, null]);
        var owners = Activator.CreateInstance(harness.GetNestedType("ControlledLinkedOwner", BindingFlags.NonPublic)!)!;
        var client = DispatchProxy.Create<ISessionClient, LoadedDroneSessionObserver>();
        var observer = (LoadedDroneSessionObserver)client;
        var constructor = harness.GetNestedType("NativeRewardRuntime", BindingFlags.NonPublic)!.GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(p => p.Name switch
        {
            "contentRoot" => (object)contentRoot,
            "retainedStateDirectory" => Path.Combine(output, "state"),
            "retainedRuleSources" => true,
            "beforeRunGear" => true,
            "accountService" => Get(account, "Account"),
            "linkedOwners" => owners,
            "durablePlay" => true,
            "localPlayClientDecorator" => (Func<ISessionClient, ISessionClient>)(inner => { observer.Inner = inner; return client; }),
            _ => p.DefaultValue
        }).ToArray();
        await using var runtime = (IAsyncDisposable)constructor.Invoke(arguments);
        var services = (IServiceProvider)Get(runtime, "Services");
        Check(services.GetRequiredService<ICharacterCareerGearEquipmentService>() is WorkspaceCharacterCareerGearEquipmentService,
            "Normal production equipment service is installed without a decorator.");
        Check(observer.Inner.GetType() == services.GetRequiredService<ISessionClient>().GetType()
            && observer.Inner.SupportsDurableLocalPlay, "Pass-through observes the production durable session client.");
        Dump("session-client", new { type = observer.Inner.GetType().FullName });
        var coordinator = (RunnerSessionCoordinator)Get(runtime, "Coordinator");
        await coordinator.InitializeAsync();
        await ((Task)harness.GetMethod("AccountStartupTask", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [coordinator])!).WaitAsync(TimeSpan.FromSeconds(10));
        await (Task)Call(runtime, "LoadRunnerAsync", xml);
        var id = (CharacterWorkspaceId)Get(runtime, "Id");
        var activate = harness.GetMethod("ActivateSavedOwnedRuntimeAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        await (Task)activate.Invoke(null, [runtime, owners, 1L])!;
        var store = (FileWorkspaceStore)services.GetRequiredService<IWorkspaceStore>();
        var owner = (IOwnerContextLeaseAccessor)owners;
        var imported = store.Get(id).Value!;
        Check(imported.Document.Content == xml, "Phone imports the exact retained XML bytes.");
        var bridge = new WorkspaceRoamingRuleEnvironmentBridge(store, owner,
            services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>());
        using (var exported = bridge.Export(owner.Capture(), id))
        using (var review = bridge.ReviewLocalCapture(owner.Capture(), exported))
        {
            Dump("source-review", review.Result);
            Check(review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                "Ordinary source review admits loaded runner: " + string.Join(",", review.Result.Blockers ?? []));
            var result = bridge.ConfirmLocalCapture(review);
            Dump("source-confirm", result);
            Check(result.Outcome == WorkspaceContinuationRestoreOutcome.Applied, "Ordinary source confirmation applies.");
        }
        WorkspaceStoredDocument Saved() => store.WithCurrentRuleEnvironment(owner, owner.Capture(), id, (saved, _) => saved);
        var before = Saved();
        Check(before.Document.Content == xml, "Source admission preserves the complete loaded runner.");
        await (Task)activate.Invoke(null, [runtime, owners, before.ContentRevision])!;
        var page = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.Playtime);
        application.Window.Page = new NavigationPage(page);
        var body = (VerticalStackLayout)Get(page, "_body");
        var panel = Get(page, "_durablePlay");
        Check(ReferenceEquals(page.GetParentWindow(), application.Window)
            && ReferenceEquals(application.Window.Parent, Application.Current) && ReferenceEquals(body.Dispatcher, ui),
            "Page is attached to the real application/window/dispatcher.");
        using var alerts = (IDisposable)Activator.CreateInstance(harness.GetNestedType("IssuedPageAlerts", BindingFlags.NonPublic)!,
            [page, application.Window, (Action<AlertArguments>)(args => args.SetResult(true))])!;
        await (Task)Call(alerts, "PreflightAsync");
        Button Button(string suffix) => body.Children.OfType<Button>().Single(b => b.AutomationId == "sr5-local-play-" + suffix);
        Picker Picker(string suffix) => body.Children.OfType<Picker>().Single(p => p.AutomationId == "sr5-local-play-drone-" + suffix);
        string Label(string suffix) => body.Children.OfType<Label>().Single(l => l.AutomationId == "sr5-local-play-drone-" + suffix).Text;
        bool Has(string suffix) => body.Children.OfType<VisualElement>().Any(v => v.AutomationId == "sr5-local-play-drone-" + suffix);
        async Task Click(Button button)
        {
            Check(button.IsEnabled && button.IsVisible && body.Children.Contains(button), "Click uses an enabled visible attached control: " + button.AutomationId);
            await (Task)Call(ui, "BeginAsyncVoid", (Action)(() => ((IButtonController)button).SendClicked()));
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
        }
        async Task SelectAndReview(int range)
        {
            await Click(Button("drone-read"));
            var weapon = Picker("weapon");
            weapon.SelectedIndex = -1;
            weapon.SelectedIndex = 0;
            Check(Picker("weapon").SelectedItem?.ToString()?.Contains("Colt America L36") == true, "Visible weapon picker selects mounted Colt America L36.");
            Picker("running").SelectedIndex = 1;
            Picker("range").SelectedIndex = range;
            await Click(Button("drone-review"));
        }
        try
        {
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            Call(page, "OnDisappearing");
            await (Task)Call(ui, "BeginAsyncVoid", (Action)(() => Call(page, "OnAppearing")));
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            var open = body.Children.OfType<Button>().SingleOrDefault(b => b.AutomationId == "sr5-local-play-open-all-actions");
            if (open is not null) await Click(open);
            var presenter = (Sr5LocalPlayPresenter)Get(panel, "_presenter");
            Check(presenter.Screen.Frame is { } current && presenter.IsCurrent(current) && current.Snapshot.Play is not null,
                "Real loaded runner has a current Play frame: " + presenter.Screen.ProjectionFailure?.Code);
            var initial = presenter.Screen.Frame!.Snapshot;
            Dump("before", initial);
            await SelectAndReview(1);
            var shortReview = (SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview");
            Dump("short-review", shortReview);
            Check(shortReview.DicePool == 6 && shortReview.Source?.Accuracy == 7,
                "Actual Core short-range review is pool 6 / Accuracy 7.");
            Check(Label("attack-preview") == "Autonomous attack preview: 3 Pilot + 3 Targeting with range modifier = 6 dice [Accuracy 7].",
                "Visible preview contains exact Core pool, Pilot, Targeting and Accuracy.");
            if (name == "empty")
            {
                Check(!shortReview.CanRoll && shortReview.Source?.Readiness == SessionDroneAttackReadiness.EmptyMagazine
                    && Label("attack-blocker").Contains("empty magazine") && !Has("roll"), "Actual empty magazine keeps the preview and refuses Roll.");
                Check(observer.Applies == 0, "Empty magazine dispatches zero rolls.");
                Dump("display", new { preview = Label("attack-preview"), readiness = Label("attack-blocker") });
            }
            else
            {
                Check(shortReview.CanRoll && shortReview.Source?.Readiness == SessionDroneAttackReadiness.Ready
                    && Label("attack-blocker") == "Attack readiness: Ready for an attack test." && Has("roll"), "Actual loaded source makes the visible roll ready.");
                var ammo = initial.Play!.Ammunition!;
                Check(ammo.Weapons.Single(w => w.WeaponId == shortReview.Selection.WeaponId).LoadedRounds == 10,
                    "Authoritative mounted magazine starts with 10 rounds.");
                // Preview and cancel the separate ammunition action through ordinary controls.
                var fire = body.Children.OfType<Button>().First(b => b.AutomationId == "sr5-local-play-drone-ammo-review");
                await Click(fire);
                Check(presenter.Screen.AmmunitionReview5706 is not null, "Real fire action produces an ammunition review.");
                Dump("canceled-fire-review", presenter.Screen.AmmunitionReview5706);
                await Click(Button("ammo-cancel"));
                Check(presenter.Screen.AmmunitionReview5706 is null && observer.Applies == 0
                    && JsonSerializer.Serialize(presenter.Screen.Frame!.Snapshot) == JsonSerializer.Serialize(initial),
                    "Canceling fire review preserves authoritative state and dispatches no mutation.");
                await SelectAndReview(2);
                var medium = (SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview");
                int mediumPool = name == "amended" ? 3 : 5;
                Check(medium.CanRoll && medium.DicePool == mediumPool && medium.Source?.Accuracy == 7,
                    "Actual medium pool reflects " + name + " source modifier: " + mediumPool);
                Check(Label("attack-preview") == $"Autonomous attack preview: 3 Pilot + 3 Targeting with range modifier = {mediumPool} dice [Accuracy 7].",
                    "Visible medium preview matches real source-backed calculation.");
                Dump("medium-review", medium);
                int rolledPool = name == "amended" ? 3 : 6;
                if (name == "stock")
                {
                    Picker("range").SelectedIndex = 1;
                    await Click(Button("drone-review"));
                }
                var accepted = (SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview");
                Dump("display", new { preview = Label("attack-preview"), readiness = Label("attack-blocker"), loaded = Label("ammo-loaded") });
                Check(observer.Applies == 0, "All selection, previews and cancellation remain read-only.");
                await Click(Button("drone-roll"));
                var after = presenter.Screen.Frame!.Snapshot;
                Dump("after", after);
                Check(observer.Applies == 1 && observer.Requests.Count == 1 && observer.Results.Count == 1,
                    "One actual visible click produces exactly one production session request and result.");
                Check(observer.Requests.Single().Events.Count == 1
                    && observer.Requests.Single().Events.Single().EventType == SessionEventTypes.NoteAppend,
                    "Attack roll is explicitly one dice-only note, never a fire/action-cost event.");
                var added = after.Notes.Skip(initial.Notes.Count).ToArray();
                Check(added.Length == 1 && added[0].Contains($"pool {rolledPool}; Accuracy 7")
                    && added[0].Contains(accepted.Selection.WeaponId.ToString("D")), "Core persisted exactly the selected weapon roll.");
                var dice = Regex.Match(added[0], @"Dice \[([1-6](?:, [1-6])*)\]");
                Check(dice.Success && dice.Groups[1].Value.Split(", ").Length == rolledPool, "Recorded dice count and faces match actual selected pool.");
                foreach (string field in new[] { "Ammunition", "Weapons", "Derived", "InitiativeScore", "Condition5412" })
                    Check(SameField(initial.Play!, after.Play!, field), "Dice-only roll preserves authoritative " + field + ".");
                Check(JsonSerializer.Serialize(initial.Trackers) == JsonSerializer.Serialize(after.Trackers)
                    && JsonSerializer.Serialize(initial.ActiveEffects) == JsonSerializer.Serialize(after.ActiveEffects),
                    "Dice-only roll preserves trackers and effects.");
                Check(!Has("roll"), "Consumed review does not expose a second Roll control.");
                await Click(Button("reload"));
                Check(presenter.Screen.Frame!.Snapshot.Notes.Count == initial.Notes.Count + 1 && observer.Applies == 1,
                    "Ordinary reload retains exactly one durable roll without replay.");
                Dump("reloaded", presenter.Screen.Frame!.Snapshot);
            }
            Check(JsonSerializer.Serialize(Saved()) == JsonSerializer.Serialize(before),
                "Complete canonical character and saved/content revisions remain unchanged.");
            Dump("requests", observer.Requests);
            Dump("results", observer.Results);
            Dump("calls", observer.Calls);
            Console.WriteLine($"PASS {name}: actual loaded owner/source admission; attached MAUI controls; concrete pool/Accuracy/readiness; applies={observer.Applies}; canonical XML preserved");
        }
        finally
        {
            Dump("calls", observer.Calls);
            Call(page, "OnDisappearing");
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
        }
    }
    private static bool SameField(object left, object right, string field)
        => JsonNode.DeepEquals(JsonSerializer.SerializeToNode(left)![field], JsonSerializer.SerializeToNode(right)![field]);
    private static object Get(object value, string name) => value.GetType().GetField(name, Members)?.GetValue(value)
        ?? value.GetType().GetProperty(name, Members)!.GetValue(value)!;
    private static object Call(object value, string name, params object?[] args) => value.GetType().GetMethods(Members)
        .Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(value, args)!;
    private static void Check(bool success, string reason)
    { if (!success) throw new InvalidOperationException(reason); assertions++; Console.WriteLine("PASS " + reason); }
}

public class LoadedDroneSessionObserver : DispatchProxy
{
    public ISessionClient Inner = null!;
    public int Applies;
    public List<string> Calls = [];
    public List<SessionPatchRequest> Requests = [];
    public List<object?> Results = [];
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Calls.Add(method!.Name);
        bool apply = method.Name == "ApplyLocalCharacterPatchesAsync";
        if (apply) { Applies++; Requests.Add(args!.OfType<SessionPatchRequest>().Single()); }
        var actual = method.Invoke(Inner, args);
        if (!apply) return actual;
        return typeof(LoadedDroneSessionObserver).GetMethod(nameof(Observe), BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(method.ReturnType.GenericTypeArguments).Invoke(this, [actual]);
    }
    private async Task<T> Observe<T>(Task<T> actual)
    { T result = await actual; Results.Add(result); return result; }
}

internal sealed class LoadedDroneApplication : IDisposable
{
    private readonly Application? previous = Application.Current;
    public Window Window { get; }
    public LoadedDroneApplication()
    {
        var app = new FixtureApp(); Application.Current = app;
        try { Window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!); }
        catch { Application.Current = previous; throw; }
    }
    private sealed class FixtureApp : Application
    { protected override Window CreateWindow(Microsoft.Maui.IActivationState? state) => new(new ContentPage()); }
    public void Dispose() => Application.Current = previous;
}
