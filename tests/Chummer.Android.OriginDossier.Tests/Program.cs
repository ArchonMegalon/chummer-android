using System.Globalization;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

int assertions = 0;
void Require(bool condition, string message)
{
    assertions++;
    if (!condition) throw new InvalidOperationException(message);
}

var profile = JsonSerializer.Deserialize<CharacterProfileSection>("{}")!;
CharacterOverviewState Display(string edition, string method, string id = "runner-a")
{
    var workspace = new CharacterWorkspaceId(id);
    var open = new OpenWorkspaceState(workspace, id, id, DateTimeOffset.UtcNow, edition, 3, 3);
    return CharacterOverviewState.Empty with
    {
        WorkspaceId = workspace,
        Session = new WorkspaceSessionState(workspace, [open], []),
        Profile = profile with { BuildMethod = method },
        Rules = new CharacterRulesSection(edition, "", "", 0, 0, 0, 0, [])
    };
}

foreach (string edition in new[] { "sr5", "SR5", " sr5 " })
foreach (string method in new[] { CharacterCreationBuildMethods.LifeModules, "LifeModules", "lifemodule", "life-modules", "life_module", " LIFE-MODULES " })
    Require(OriginDossierAvailability.BlockReasonKey(edition, method) == "Origin.DossierOwnedByLifeModules", $"SR5 alias: {edition}/{method}");
foreach (string edition in new[] { "sr6", "SR6", " sr6 " })
foreach (string method in new[] { Sr6CharacterCreationBuildMethods.LifePath, "lifepath", "life-path", "life_path", " LIFE-PATH " })
    Require(OriginDossierAvailability.BlockReasonKey(edition, method) == "Origin.DossierOwnedByLifePath", $"SR6 alias: {edition}/{method}");
foreach (var pair in new[] { ("sr5", "Priority"), ("sr5", "Karma"), ("sr6", "Priority"), ("sr6", "PointBuy"), ("sr5", "LifePath"), ("sr6", "LifeModule"), ("sr4", "LifeModule") })
    Require(OriginDossierAvailability.BlockReasonKey(pair.Item1, pair.Item2) is null, $"Unrelated method disabled: {pair}");

var coordinator = new RunnerSessionCoordinator();
int launches = 0;
Task Open() { launches++; return Task.CompletedTask; }
foreach (var (edition, owned, normal) in new[]
{
    ("sr5", CharacterCreationBuildMethods.LifeModules, CharacterCreationBuildMethods.Priority),
    ("sr6", Sr6CharacterCreationBuildMethods.LifePath, Sr6CharacterCreationBuildMethods.PointBuy)
})
{
    var before = Display(edition, normal);
    coordinator.State = before;
    Require(coordinator.CanOpenStandaloneOriginDossier(before), "Normal method unavailable.");
    int start = launches;
    await coordinator.OpenStandaloneOriginDossierAsync(before, Open);
    Require(launches == start + 1, "Normal method did not open.");
    var blocked = before with { Profile = before.Profile! with { BuildMethod = owned } };
    Require(OriginDossierAvailability.BlockReasonKey(blocked with { Profile = blocked.Profile! with { Created = true } }) is not null,
        "A previously finalized runner lost its method restriction.");
    Require(OriginDossierAvailability.BlockReasonKey(before with { Rules = null }) is null,
        "Normal method disabled through workspace edition fallback.");
    Require(OriginDossierAvailability.BlockReasonKey(blocked with { Rules = null }) is not null,
        "Method restriction lost through workspace edition fallback.");
    coordinator.State = blocked;
    Require(!coordinator.CanOpenStandaloneOriginDossier(blocked), "Method change did not disable.");
    await coordinator.OpenStandaloneOriginDossierAsync(before, Open);
    await coordinator.OpenStandaloneOriginDossierAsync(blocked, Open);
    Require(launches == start + 1, "Blocked/stale control dispatched.");
    coordinator.State = before with { Profile = before.Profile! with { BuildMethod = normal } };
    Require(coordinator.CanOpenStandaloneOriginDossier(coordinator.State), "Normal method did not re-enable.");
    await coordinator.OpenStandaloneOriginDossierAsync(coordinator.State, Open);
    Require(launches == start + 2, "Re-enabled method did not open.");

    var other = Display(edition, normal, "runner-b");
    coordinator.State = other;
    await coordinator.OpenStandaloneOriginDossierAsync(before, Open);
    Require(launches == start + 2, "Old runner control dispatched into new runner.");
    await coordinator.OpenStandaloneOriginDossierAsync(other, Open);
    Require(launches == start + 3, "New normal runner did not open.");

    // Admission must use the method after waiting for a runner activation.
    await coordinator.ActivationGate.WaitAsync();
    Task queued = coordinator.OpenStandaloneOriginDossierAsync(other, Open);
    coordinator.State = Display(edition, owned, "runner-c");
    coordinator.ActivationGate.Release();
    await queued;
    Require(launches == start + 3, "Queued command ignored method/runner switch.");

    // Even an A -> B -> A return to the same display must retire old controls.
    coordinator.State = other;
    int render = 1;
    await coordinator.ActivationGate.WaitAsync();
    Task staleControl = coordinator.OpenStandaloneOriginDossierAsync(other, Open, () => render == 1);
    render = 3;
    coordinator.ActivationGate.Release();
    await staleControl;
    Require(launches == start + 3, "Queued retired control launched after an A -> B -> A switch.");

    // A current canonical wizard beats an old profile; a foreign/stale one cannot.
    var wizard = new CharacterCreationWizardSnapshot("test", "runner-a", 3, "", "", edition, "", owned,
        false, "", [], [], new Dictionary<string, IReadOnlyList<CharacterCreationLegalOption>>(), [], [], false, "");
    var pending = before with { CreationWizard = wizard };
    Require(OriginDossierAvailability.BlockReasonKey(pending) is not null, "Current wizard method ignored.");
    Require(OriginDossierAvailability.BlockReasonKey(pending with { CreationWizard = wizard with { WorkspaceId = "other" } }) is null,
        "Foreign wizard disabled current runner.");
    Require(OriginDossierAvailability.BlockReasonKey(pending with { CreationWizard = wizard with { WorkspaceRevision = 2 } }) is null,
        "Stale wizard disabled current runner.");
    var changed = blocked with { CreationWizard = wizard with { BuildMethod = normal } };
    Require(OriginDossierAvailability.BlockReasonKey(changed) is null, "Current normal wizard did not re-enable.");
}

foreach (string locale in new[] { "en-US", "de-DE", "es-ES" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
    var copy = AndroidSurfaceStrings.Resolve(locale);
    foreach (var (edition, method, name) in new[]
    {
        ("sr5", "LifeModule", locale == "de-DE" ? "Lebensmodule" : locale == "es-ES" ? "Módulos de vida" : "Life Modules"),
        ("sr6", "LifePath", locale == "de-DE" ? "Lebenspfad" : locale == "es-ES" ? "Trayectoria vital" : "Life Path")
    })
    {
        string reason = coordinator.StandaloneOriginDossierBlockReason(Display(edition, method))!;
        Require(reason.Contains(name, StringComparison.OrdinalIgnoreCase) && reason.Length <= 160,
            $"Missing/long localized method reason: {locale}/{edition}");
    }
    Require(copy["Origin.Dossier"].Length > 0 && copy["Origin.DossierDetail"].Length > 0, "Missing entry copy.");
}

string repo = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath("../..");
string Source(string file) => File.ReadAllText(Path.Combine(repo, "src/Chummer.Android/Native", file));
// Syntax and wiring checks supplement the command probe; these are not device UI tests.
foreach (string file in new[] { "BuildPage.cs", "TabletBuildPage.cs", "OriginDossierPage.cs", "RunnerSessionCoordinator.cs", "RunnerSessionCoordinator.OriginDossier.cs", "OriginDossierAvailability.cs", "AndroidSurfaceStrings.cs" })
    Require(!CSharpSyntaxTree.ParseText(Source(file)).GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), $"C# syntax: {file}");
foreach (var (file, id) in new[] { ("BuildPage.cs", "build-origin-dossier"), ("TabletBuildPage.cs", "tablet-origin-dossier") })
{
    var root = CSharpSyntaxTree.ParseText(Source(file)).GetRoot();
    var route = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(call =>
        call.Expression.ToString() == "NativeTheme.NavigationRow" && call.ArgumentList.Arguments.Any(arg =>
            arg.NameColon?.Name.Identifier.Text == "automationId" && arg.Expression.ToString() == $"\"{id}\""));
    Require(route.ArgumentList.Arguments.Any(arg => arg.NameColon?.Name.Identifier.Text == "enabled"
        && arg.Expression.ToString().Contains("originBlockedReason is null")), $"Entry remains enabled: {file}");
    Require(route.ToString().Contains("OpenStandaloneOriginDossierAsync"), $"Entry bypasses command guard: {file}");
    Require(Source(file).Contains("CanReadRetainedOriginBook(original)"), $"Reader not retained: {file}");
}
string dossier = Source("OriginDossierPage.cs");
Require(dossier.IndexOf("origin-dossier-retained-book", StringComparison.Ordinal)
    < dossier.IndexOf("StandaloneOriginDossierBlockReason", StringComparison.Ordinal), "Dossier reader is behind the block.");
Require(Source("RunnerSessionCoordinator.cs").Contains("if (StandaloneOriginDossierBlockReason(State) is { } reason)"), "Stale editor lacks command guard.");
Require(!Source("OriginDossierAvailability.cs").Contains("Created"), "Availability accidentally depends on finalization.");
Console.WriteLine($"PASS Origin dossier: {assertions} assertions; production policy/command probe with real contracts, localization and source wiring. No provider/Android/device execution.");
