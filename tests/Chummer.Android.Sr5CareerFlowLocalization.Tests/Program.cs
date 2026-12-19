using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Chummer.Android.Native;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string workspace = FindWorkspace();
string localization = Path.Combine(
    workspace,
    "src",
    "Chummer.Android",
    "Resources",
    "Localization");
Dictionary<string, string> neutral = ReadResource(
    Path.Combine(localization, "Sr5CareerFlowStrings.resx"));
Dictionary<string, string> german = ReadResource(
    Path.Combine(localization, "Sr5CareerFlowStrings.de.resx"));
Dictionary<string, string> spanish = ReadResource(
    Path.Combine(localization, "Sr5CareerFlowStrings.es.resx"));

HashSet<string> purchaseKeys = AugmentationPurchaseTextTests.Run(workspace, neutral, german, spanish,
    ReadCoverageDeclaration(workspace).SourceProducers.Single(producer => producer.File == "Sr5CareerAugmentationPurchaseService.cs"));
if (args is ["--augmentation-purchase-text"])
{
    Console.WriteLine($"Augmentation purchase wrapper passed in EN/DE/ES ({purchaseKeys.Count} proven keys, missing-resource and Render-call regressions).");
    return;
}

ExpenseFeedbackTests.Run(workspace, neutral, german, spanish);
if (args is ["--expense-feedback"])
{
    Console.WriteLine("Career expense feedback resources and correction renderer passed in EN/DE/ES.");
    return;
}

foreach (var (culture, catalog) in new[] { ("en-GB", neutral), ("de-AT", german), ("es-MX", spanish) })
{
    var locale = CultureInfo.GetCultureInfo(culture);
    foreach (string key in new[]
    {
        "Review the runner's saved wounds. Changing damage requires a separate review and confirmation.",
        "The runner or account changed. Reopen Playtime to review current injuries. Saved wounds have not been changed.",
        "The current injury correction could not be opened. Reopen Playtime to review the saved runner.",
        "Advance an active skill",
        "Advance an attribute",
        "Advance Knowledge or Language",
        "Advancement",
        "Calendar",
        "Career",
        "Finish or resolve the pending action before correcting injuries. Use After Run to review and save Play changes first.",
        "Original-account damage history is unavailable."
    })
    {
        Assert(catalog.TryGetValue(key, out string? expected) && !string.IsNullOrWhiteSpace(expected),
            $"{culture}: missing saved-injury message for {key}");
        Assert(Sr5CareerFlowStrings.Text(key, locale) == expected && (culture == "en-GB" || expected != key),
            $"{culture}: wrong saved-injury message for {key}");
    }
}
if (args.Contains("--saved-injuries", StringComparer.Ordinal))
{
    Console.WriteLine("Saved injury guidance and recovery messages passed in English, German and Spanish.");
    return;
}

// Only a confirmed absence can offer sending the saved request. An uncertain outcome offers inspection.
foreach (var (culture, send, inspect, reload) in new[]
{
    ("en-GB", "Send saved original request", "Recover original local result", "Reload current local play"),
    ("de-AT", "Gespeicherte Anfrage senden", "Ursprüngliches Ergebnis prüfen", "Aktuellen Spielstand neu laden"),
    ("es-MX", "Enviar la solicitud guardada", "Consultar el resultado original", "Volver a cargar la partida actual")
})
{
    var locale = CultureInfo.GetCultureInfo(culture);
    foreach (var (status, action) in new[]
    {
        ("Core has no prepared operation for this ID. Only the exact saved request may be explicitly sent while its version is current.", send),
        ("Core has no prepared operation for this ID. You may explicitly send the saved original request if its runner version is still current.", send),
        ("The original request is prepared but its outcome is uncertain. Retain it for inspection; it cannot be replayed.", inspect),
        ("Original mechanical custody could not be verified. Keep this request and inspect again.", inspect),
        ("Local play could not read its saved requests. Reload this runner to try again. No action was sent.", null),
        ("Original local action recovered. Reload current play to continue.", reload),
    })
    {
        string? message = Sr5LocalPlayRecoveryText.ForMessage(status, locale);
        Assert(!string.IsNullOrWhiteSpace(message) && message != status, $"{culture}: missing recovery message");
        if (action is not null)
            Assert(message!.Contains(action, StringComparison.Ordinal), $"{culture}: recovery points to the wrong action");
        if (action != send)
            Assert(!message!.Contains(send, StringComparison.Ordinal), $"{culture}: recovery incorrectly offers a resend");
    }
    Assert(Sr5LocalPlayRecoveryText.ForMessage("Unrecognized result", locale) is null,
        $"{culture}: unrelated results must use the existing presentation path");
}

// Exercise the exact shared-presenter notices through the native display mapper
// and production resources, including the CurrentUICulture overload used on phones.
foreach (var (culture, reload, indirect, action) in new[]
{
    ("en-GB", "Reload current local play",
        "The original indirect cast was not applied. It made no changes. Choose “Reload current local play” to continue.",
        "The original local action was not applied. It made no changes. Choose “Reload current local play” to continue."),
    ("de-AT", "Aktuellen Spielstand neu laden",
        "Der ursprüngliche indirekte Zauber wurde nicht angewendet. Es wurde nichts verändert. Wähle „Aktuellen Spielstand neu laden“, um fortzufahren.",
        "Die ursprüngliche lokale Aktion wurde nicht angewendet. Es wurde nichts verändert. Wähle „Aktuellen Spielstand neu laden“, um fortzufahren."),
    ("es-MX", "Volver a cargar la partida actual",
        "El lanzamiento indirecto original no se aplicó. No se realizó ningún cambio. Elige «Volver a cargar la partida actual» para continuar.",
        "La acción local original no se aplicó. No se realizó ningún cambio. Elige «Volver a cargar la partida actual» para continuar.")
})
{
    var locale = CultureInfo.GetCultureInfo(culture);
    var prior = CultureInfo.CurrentUICulture;
    try
    {
        CultureInfo.CurrentUICulture = locale;
        foreach (var (source, expected) in new[]
        {
            ("The original indirect cast was not applied. It made no changes. Choose Reload current local play to continue.", indirect),
            ("The original local action was not applied. It made no changes. Choose Reload current local play to continue.", action)
        })
        {
            Assert(Sr5LocalPlayRecoveryText.ForMessage(source) == expected, $"{culture}: incomplete no-effect feedback");
            Assert(Sr5LocalPlayRecoveryText.ForMessage(source, locale) == expected, $"{culture}: explicit locale mismatch");
            Assert(expected.Contains(Sr5CareerFlowStrings.Text("Reload current local play"), StringComparison.Ordinal)
                && Sr5CareerFlowStrings.Text("Reload current local play") == reload, $"{culture}: no-effect feedback must name the visible Reload action");
            string key = source.Replace("Choose Reload current local play", "Choose “Reload current local play”", StringComparison.Ordinal);
            Assert(neutral.GetValueOrDefault(key) == key && german.ContainsKey(key) && spanish.ContainsKey(key),
                "No-effect feedback must use the production resource catalogs");
            Assert(Sr5LocalPlayRecoveryText.ForMessage(source, CultureInfo.GetCultureInfo("fr-FR")) == key,
                "Unsupported locales must retain complete English no-effect feedback");
            Assert(Sr5LocalPlayRecoveryText.ForMessage("Unverified: " + source, locale) is null
                && Sr5LocalPlayRecoveryText.ForMessage(source + " ", locale) is null,
                "Only exact verified presenter notices may select no-effect feedback");
        }
        string uncertain = Sr5LocalPlayRecoveryText.ForMessage(
            "The original request is prepared but its outcome is uncertain. Retain it for inspection; it cannot be replayed.")!;
        Assert(uncertain.Contains(Sr5CareerFlowStrings.Text("Recover original local result"), StringComparison.Ordinal)
            && !uncertain.Contains(reload, StringComparison.Ordinal) && uncertain != indirect && uncertain != action,
            $"{culture}: an unknown result must still offer inspection rather than no-effect feedback");
        Assert(Sr5LocalPlayRecoveryText.ForMessage("local-operation-not-applied") is null,
            "A failure code alone must not select verified no-effect feedback");
    }
    finally { CultureInfo.CurrentUICulture = prior; }
}
if (args is ["--play-no-effect"])
{
    Console.WriteLine("PASS native Play recovery mapper: exact no-effect notices, full en/de/es resources, Reload labels, unknown results and English fallback.");
    return;
}

// Resource generation treats keys case-insensitively. Check both the stand-alone
// statuses in the RCC review and the lowercase forms used inside sentences.
foreach (var (culture, none, inlineNone, unavailable, inlineUnavailable) in new[]
{
    ("en-GB", "None", "none", "Unavailable", "unavailable"),
    ("de-AT", "Keine", "keine", "Nicht verfügbar", "nicht verfügbar"),
    ("es-MX", "Ninguno", "ninguna", "No disponible", "no disponible")
})
{
    var locale = CultureInfo.GetCultureInfo(culture);
    foreach (var (source, expected) in new[]
    {
        ("None", none), ("none", inlineNone), ("Unavailable", unavailable), ("unavailable", inlineUnavailable)
    })
    {
        var actual = Sr5CareerFlowStrings.Text(source, locale);
        Assert(actual == expected, $"{culture}: expected '{expected}' for '{source}', got '{actual}'");
    }
}
if (args.Contains("--gear-status", StringComparer.Ordinal))
{
    Console.WriteLine("RCC and Career gear statuses passed in English, German and Spanish.");
    return;
}

// The case-distinct source aliases are normalized by ReadResource below. Every
// other neutral key is the friendly English source phrase used by the caller.
Assert(neutral.All(static pair => pair.Key == pair.Value), "neutral values must equal keys");
foreach (var (source, de, es) in new[]
{
    ("Choose an attribute to review its next value and Karma cost.",
        "Wähle ein Attribut, um seinen nächsten Wert und die Karmakosten zu prüfen.",
        "Elige un atributo para revisar su siguiente valor y coste de karma."),
    ("Choose a skill to review its next rating and Karma cost.",
        "Wähle eine Fertigkeit, um ihre nächste Stufe und die Karmakosten zu prüfen.",
        "Elige una habilidad para revisar su siguiente nivel y coste de karma."),
    ("Name the recipe, choose a grade and one Foundation, then add Blocks or Enhancers. Review the effects before saving one free, unstolen initial dose.",
        "Benenne das Rezept, wähle eine Qualität und eine Grundlage und füge Blöcke oder Verstärker hinzu. Prüfe die Effekte, bevor du eine kostenlose, nicht gestohlene Erstdosis speicherst.",
        "Dale un nombre a la receta, elige un grado y una base y añade bloques o potenciadores. Revisa los efectos antes de guardar una dosis inicial gratuita y no robada."),
    ("Choose a chassis, add modifications and weapon mounts, then review cost and legality before buying.",
        "Wähle ein Fahrgestell und füge Modifikationen und Waffenhalterungen hinzu. Prüfe vor dem Kauf Kosten und Legalität.",
        "Elige un chasis, añade modificaciones y monturas de armas y revisa el coste y la legalidad antes de comprar."),
    ("View past attribute training purchases without changing your runner.",
        "Sieh dir bisherige Attributtrainingskäufe an, ohne deinen Runner zu ändern.",
        "Consulta las compras anteriores de entrenamiento de atributos sin modificar a tu runner."),
    ("Review costs or sale proceeds before confirming. Removing gear leaves Nuyen and expense history unchanged.",
        "Prüfe Kosten oder Verkaufserlös vor der Bestätigung. Das Entfernen von Ausrüstung ändert weder Nuyen noch die Ausgabenhistorie.",
        "Revisa los costes o ingresos de la venta antes de confirmar. Retirar equipo no cambia los nuyen ni el historial de gastos."),
    ("The purchase result is unknown. Check the saved result again. The purchase will not be repeated.",
        "Das Kaufergebnis ist unklar. Prüfe den gespeicherten Stand erneut. Der Kauf wird nicht wiederholt.",
        "Se desconoce el resultado de la compra. Vuelve a comprobar el estado guardado. La compra no se repetirá."),
    ("This advancement was not saved. Discard the old review, then review the advancement again.",
        "Die Steigerung wurde nicht gespeichert. Verwirf die alte Vorschau und prüfe die Steigerung erneut.",
        "La mejora no se guardó. Descarta la revisión anterior y vuelve a revisar la mejora."),
    ("This review uses an earlier version. Discard it, then review the advancement again before spending Karma.",
        "Diese Vorschau ist veraltet. Verwirf sie und prüfe die Steigerung erneut, bevor du Karma ausgibst.",
        "Esta revisión corresponde a una versión anterior. Descártala y vuelve a revisar la mejora antes de gastar karma."),
    ("The purchase result is not verified. Selections are locked to prevent a second charge.",
        "Der Kauf konnte noch nicht bestätigt werden. Die Auswahl ist gesperrt, damit du nicht doppelt zahlst.",
        "Aún no se ha podido confirmar la compra. Las opciones están bloqueadas para evitar un segundo cobro."),
    ("Return to the workshop and edit the reviewed purchase to change these choices.",
        "Kehre zur Werkstatt zurück und bearbeite den geprüften Kauf, um diese Auswahl zu ändern.",
        "Vuelve al taller y edita la compra revisada para cambiar estas opciones."),
    ("The vehicle workshop draft is no longer available.",
        "Der Entwurf aus der Fahrzeugwerkstatt ist nicht mehr verfügbar.",
        "El borrador del taller de vehículos ya no está disponible."),
    ("Check whether the group advanced", "Gruppensteigerung prüfen", "Comprobar si mejoró el grupo"),
    ("Checking saved advancement…", "Gespeicherte Steigerung wird geprüft…", "Comprobando la mejora guardada…"),
    ("Check whether settlement was saved", "Prüfen, ob die Abrechnung gespeichert wurde", "Comprobar si se guardó la liquidación"),
    ("Checking whether settlement was saved…", "Gespeicherte Abrechnung wird geprüft…", "Comprobando si se guardó la liquidación…"),
    ("No owned programs on this RCC.", "Keine eigenen Programme auf dieser Riggerkonsole.", "No hay programas propios en esta RCC."),
    ("An owned drone is required to configure the RCC or attack. Owned programs are shown for reference.",
        "Eine eigene Drohne ist erforderlich, um die Riggerkonsole zu konfigurieren oder anzugreifen. Eigene Programme werden zur Übersicht angezeigt.",
        "Se necesita un dron propio para configurar la RCC o atacar. Los programas propios se muestran como referencia.")
})
{
    Assert(neutral.GetValueOrDefault(source) == source,
        $"Missing friendly English source key: {source}");
    foreach (var (culture, expected) in new[] { ("en-GB", source), ("de-AT", de), ("es-MX", es) })
        Assert(Sr5CareerFlowStrings.Text(source, CultureInfo.GetCultureInfo(culture)) == expected,
            $"{culture}: player-facing translation changed for {source}");
    Assert(Sr5CareerFlowStrings.Text(source, CultureInfo.GetCultureInfo("fr-FR")) == source,
        $"Unsupported cultures must fall back to the friendly English source: {source}");
}
foreach (var (culture, expected) in new[]
{
    ("en-GB", "Owned RCC: Targeting · AK-97 · Rating 3 · copy 2"),
    ("de-AT", "Eigene Riggerkonsole: Targeting · AK-97 · Stufe 3 · Exemplar 2"),
    ("es-MX", "RCC propio: Targeting · AK-97 · Nivel 3 · copia 2")
})
{
    var locale = CultureInfo.GetCultureInfo(culture);
    string program = Sr5CareerFlowStrings.Format(locale, "{0} · {1} · Rating {2}", "Targeting", "AK-97", 3);
    string copy = Sr5CareerFlowStrings.Format(locale, "{0} · copy {1}", program, 2);
    Assert(Sr5CareerFlowStrings.Format(locale, "Owned RCC: {0}", copy) == expected,
        $"{culture}: inventory formatting must preserve Core names and copy numbers");
    Assert(Sr5CareerFlowStrings.Text("Missing.Resource.Key", locale) == "Missing.Resource.Key",
        $"{culture}: missing resources must fall back to the English source");
}
if (args is ["--loadout-recovery"])
{
    AssertSameKeys(neutral, german, "de");
    AssertSameKeys(neutral, spanish, "es");
    AssertSamePlaceholders(neutral, german, "de");
    AssertSamePlaceholders(neutral, spanish, "es");
    AssertSameLayoutTokens(neutral, german, "de");
    AssertSameLayoutTokens(neutral, spanish, "es");
    AssertLoadoutRecovery(workspace, neutral, german, spanish);
    Console.WriteLine("Loadout recovery copy passed (EN/DE/ES, regional fallback, resource parity, literal preset names and isolated outcome renderer). No native UI or Core lookup executed.");
    return;
}
if (args is ["--recovery-inventory"])
{
    Console.WriteLine("Career recovery/RCC localization passed (all neutral source identities; EN/DE/ES exact text, regional formatting and fallback).");
    return;
}

string[] initialPlayKeys =
[
    "Loading saved runner…",
    "Edge: {0} of {1} available",
    "Review spending 1 Edge",
    "Open all Play actions",
    "Play could not be loaded. Reopen Play to try again."
];
foreach (string key in initialPlayKeys)
{
    Assert(neutral.GetValueOrDefault(key) == key, $"Missing English initial Play text: {key}");
    foreach (var (culture, catalog) in new[] { ("de-AT", german), ("es-MX", spanish) })
    {
        Assert(catalog.TryGetValue(key, out string? translation)
            && !string.IsNullOrWhiteSpace(translation) && translation != key,
            $"Missing {culture} initial Play text: {key}");
        string actual = Sr5CareerFlowStrings.Text(key, CultureInfo.GetCultureInfo(culture));
        Assert(actual == translation, $"Initial Play {culture} expected '{translation}', got '{actual}'");
    }
}
const string edgeBalance = "Edge: {0} of {1} available";
Assert(string.Format(Sr5CareerFlowStrings.Text(edgeBalance, CultureInfo.GetCultureInfo("de-AT")), 2, 5)
    == "Edge: 2 von 5 verfügbar", "German must show available Edge before the total");
Assert(string.Format(Sr5CareerFlowStrings.Text(edgeBalance, CultureInfo.GetCultureInfo("es-MX")), 2, 5)
    == "Edge disponible: 2 de 5", "Spanish must show available Edge before the total");
if (args is ["--initial-edge"])
{
    Console.WriteLine("Initial Play localization passed for en, de-AT and es-MX.");
    return;
}

Assert(neutral.Count > 0, "neutral Sr5CareerFlowStrings catalog must not be empty");
Assert(
    neutral.All(static pair => pair.Key == pair.Value),
    "neutral values must equal keys");
Assert(
    neutral.All(static pair => !string.IsNullOrWhiteSpace(pair.Value)),
    "neutral must not contain blank values");
AssertSameKeys(neutral, german, "de");
AssertSameKeys(neutral, spanish, "es");
AssertSamePlaceholders(neutral, german, "de");
AssertSamePlaceholders(neutral, spanish, "es");
AssertSameLayoutTokens(neutral, german, "de");
AssertSameLayoutTokens(neutral, spanish, "es");
AssertLoadoutRecovery(workspace, neutral, german, spanish);

const string rewardContext = "These rewards come from the reviewed run context. This settlement only applies Heat, reputation, contacts and their Karma cost; it does not duplicate the reward ledger.";
Assert(Sr5CareerFlowStrings.Text(rewardContext, CultureInfo.GetCultureInfo("en-GB"))
        == rewardContext, "reviewed reward context must retain its English meaning");
Assert(Sr5CareerFlowStrings.Text(rewardContext, CultureInfo.GetCultureInfo("de-AT"))
        == german[rewardContext] && german[rewardContext].Contains("geprüften Run-Kontext"),
    "German must not present a manual proposal as cryptographically signed");
Assert(Sr5CareerFlowStrings.Text(rewardContext, CultureInfo.GetCultureInfo("es-MX"))
        == spanish[rewardContext] && spanish[rewardContext].Contains("contexto revisado"),
    "Spanish must not present a manual proposal as cryptographically signed");

Assert(
    Sr5CareerFlowStrings.Text("Advance attribute", CultureInfo.GetCultureInfo("en-GB"))
        == "Advance attribute",
    "en-GB must fall back to the neutral English catalog");
Assert(
    Sr5CareerFlowStrings.Text("Advance attribute", CultureInfo.GetCultureInfo("de-AT"))
        == "Attribut steigern",
    "de-AT must fall back to the German satellite catalog");
Assert(
    Sr5CareerFlowStrings.Text("Advance attribute", CultureInfo.GetCultureInfo("es-MX"))
        == "Mejorar un atributo",
    "es-MX must fall back to the Spanish satellite catalog");
Assert(
    Sr5CareerFlowStrings.Format(
        CultureInfo.GetCultureInfo("de-AT"),
        "Cost {0} Karma · available {1} · after {2}",
        5,
        10,
        5) == "Kosten 5 Karma · verfügbar 10 · danach 5",
    "regional formatting must preserve exact placeholders");
Assert(
    Sr5CareerFlowStrings.Format(
        CultureInfo.GetCultureInfo("es-MX"),
        "Cost {0} Karma · available {1} · after {2}",
        5,
        10,
        5) == "Coste 5 Karma · disponible 10 · después 5",
    "Spanish regional formatting must preserve exact placeholders");
Assert(
    Sr5CareerFlowStrings.Text(
        "Missing.Resource.Key",
        CultureInfo.GetCultureInfo("es-MX")) == "Missing.Resource.Key",
    "missing resources must fail closed to the English source");

if (args is ["--coverage-regression"])
{
    CatalogUsageTests.Run(NativeRoot(workspace));
    Console.WriteLine("Catalog consumer regressions passed (real helper, aliases, ownership, parameters, whole constants, unused/missing keys and resource casing).");
    return;
}
if (args is ["--diagnose-usage"])
{
    var diagnosticUsage = CatalogUsage.Read(NativeRoot(workspace));
    diagnosticUsage.Keys.UnionWith(purchaseKeys);
    AddDeclaredSources(diagnosticUsage);
    AddDeclaredProducers(workspace, diagnosticUsage, ReadCoverageDeclaration(workspace));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
        diagnosticUsage.Dynamic, diagnosticUsage.Calls, diagnosticUsage.CandidateCalls,
        Missing = diagnosticUsage.Keys.Except(neutral.Keys).Order().ToArray(),
        Unused = neutral.Keys.Except(diagnosticUsage.Keys).Order().ToArray()
    }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    return;
}
CatalogUsageTests.Run(NativeRoot(workspace));
CatalogUsage usage = CatalogUsage.Read(NativeRoot(workspace));
usage.Keys.UnionWith(purchaseKeys);
HashSet<string> usedKeys = usage.Keys;
AddDeclaredSources(usage);
var declaration = ReadCoverageDeclaration(workspace);
AddDeclaredProducers(workspace, usage, declaration);
string[] missingUsedKeys = usedKeys.Except(neutral.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
string[] unusedKeys = neutral.Keys.Except(usedKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
Assert(missingUsedKeys.Length == 0,
    "resource calls missing from the neutral catalog: " + string.Join(", ", missingUsedKeys));
// This fixed inventory preserves inherited translations without pretending they are
// all live. A new unused entry or an obsolete declaration still fails the suite.
Assert(unusedKeys.ToHashSet(StringComparer.Ordinal).SetEquals(declaration.RetainedWithoutProvenConsumer),
    "Unattributed catalog inventory changed; inspect actual consumers. New: " +
    string.Join(", ", unusedKeys.Except(declaration.RetainedWithoutProvenConsumer)) + "; now resolved: " +
    string.Join(", ", declaration.RetainedWithoutProvenConsumer.Except(unusedKeys)));
Assert(usage.Dynamic.ToHashSet(StringComparer.Ordinal).SetEquals(declaration.UnresolvedTemplates),
    "Computed template boundary changed; declare and review its source ownership. New: " +
    string.Join(" | ", usage.Dynamic.Except(declaration.UnresolvedTemplates)) + "; now resolved: " +
    string.Join(" | ", declaration.UnresolvedTemplates.Except(usage.Dynamic)));
Assert(usedKeys.Contains("No owned programs on this RCC."),
    "Real RCC consumer outside the old page list must keep its live resource");
AssertSourceBoundary(workspace, usage);
AssertSourcesParse(workspace);
Console.WriteLine($"SR5 career flow localization tests passed ({neutral.Count} parity-checked keys; "
    + $"{usedKeys.Count} source-resolved/declared keys; {unusedKeys.Length} inherited keys retained without a proven consumer; "
    + $"{usage.Dynamic.Distinct().Count()} bounded unresolved expressions; "
    + $"{usage.CandidateCalls} helper-owned calls with incomplete platform overload binding). "
    + "en-GB/de-AT/es-MX fallback verified. This is not a full native UI localization proof.");
return;

static void AssertLoadoutRecovery(string workspace, Dictionary<string, string> neutral,
    Dictionary<string, string> german, Dictionary<string, string> spanish)
{
    string source = File.ReadAllText(Path.Combine(NativeRoot(workspace), "Sr5BeforeRunLoadoutsPage.cs"));
    var shared = File.ReadAllText(Path.Combine(NativeRoot(workspace), "Sr5BeforeRunGearRecoveryText.cs"));
    var tree = ParseTree(shared);
    Assert(!tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "Gear recovery text must parse");
    var usage = CatalogUsage.ReadSources(new Dictionary<string, string>
    {
        ["Sr5BeforeRunLoadoutsPage.cs"] = source,
        ["Sr5BeforeRunGearRecoveryText.cs"] = shared,
        ["Sr5CareerFlowStrings.cs"] = File.ReadAllText(Path.Combine(NativeRoot(workspace), "Sr5CareerFlowStrings.cs"))
    });
    var recovery = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(m => m.Identifier.ValueText == "RecoveryResult")
        .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword)));
    // Execute the actual pure renderer, without a MAUI/Core harness or a native build.
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(Sr5CareerFlowStrings).Assembly.Location).Distinct()
        .Select(path => MetadataReference.CreateFromFile(path));
    var compilation = CSharpCompilation.Create("LoadoutRecoveryCopy",
        [ParseTree("#nullable enable\nusing System; using Chummer.Android.Native; public static class RecoveryCopy { " + recovery.NormalizeWhitespace().ToFullString() + " }")],
        references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    using var bytes = new MemoryStream();
    var emitted = compilation.Emit(bytes);
    Assert(emitted.Success, "Recovery renderer failed to compile: " + string.Join(" | ", emitted.Diagnostics));
    var render = System.Reflection.Assembly.Load(bytes.ToArray()).GetType("RecoveryCopy")!
        .GetMethod("RecoveryResult")!.CreateDelegate<Func<bool, bool, string, CultureInfo, string>>();
    string[] copy =
    [
        "Was the preset saved?", "Check preset save", "Was the preset applied?", "Check preset application",
        "Was the preset renamed?", "Check preset rename", "Was the preset deleted?", "Check preset deletion",
        "Was the equipment change saved?", "Check equipment change", "Was the preset change completed?", "Check preset change",
        "Preset: {0}", "New preset name: {0}", "Presets unavailable", "Reload presets",
        "Equipment could not be loaded. Reload the presets to try again.",
        "The review or result is unavailable. Reload to inspect the original operation before trying another change.",
        "Check whether this earlier change completed before making another change.",
        "This check only reads the result of that earlier change. It cannot submit the change again. You can close this page and check later."
    ];
    foreach (var (culture, catalog) in new[] { ("en-GB", neutral), ("de-AT", german), ("es-MX", spanish) })
    {
        var locale = CultureInfo.GetCultureInfo(culture);
        foreach (string key in copy)
        {
            Assert(usage.Keys.Contains(key), $"Catalog inventory must discover the recovery consumer of {key}");
            Assert(catalog.TryGetValue(key, out string? expected) && !string.IsNullOrWhiteSpace(expected), $"{culture}: missing {key}");
            Assert(Sr5CareerFlowStrings.Text(key, locale) == expected, $"{culture}: resource lookup failed for {key}");
            Assert(culture == "en-GB" || expected != key, $"{culture}: untranslated {key}");
            Assert(Sr5CareerFlowStrings.Text(key, CultureInfo.GetCultureInfo("fr-FR")) == key, $"English fallback changed for {key}");
        }
        const string name = "Save <A & B> {0} \"für später\"";
        foreach (string key in new[] { "Preset: {0}", "New preset name: {0}" })
            Assert(Sr5CareerFlowStrings.Format(locale, key, name) == catalog[key].Replace("{0}", name),
                $"{culture}: preset name must remain literal data");
        foreach (var (resolved, applied, message, key) in new[]
        {
            (false, false, "untrusted external failure", "The previous result is still unknown. Check again before making another change."),
            (true, false, "The original operation was rejected before changing Gear. Reopen to review current state.", "The previous change was not completed. Reopen the runner to review its equipment."),
            (true, true, "Gear Equipped saved. Nuyen and Karma unchanged.", "The previous change was completed. Nuyen and Karma are unchanged."),
            (true, true, "That equipment change was saved for the original runner. Your current runner is unchanged.", "The previous change was completed for the original runner. Your current runner is unchanged."),
            (true, false, "That equipment change was not saved. Your current runner is unchanged.", "The previous change was not completed. Your current runner is unchanged."),
            (true, true, "Gear was saved. Reopen the original runner to refresh.", "The previous change was completed. Reopen the original runner to refresh; do not apply it again."),
            (true, true, "Gear was saved. The active view changed during refresh.", "The previous change was completed. Reopen the original runner to refresh; do not apply it again."),
            (true, true, "Gear was saved. Reopen the original runner to refresh; do not reapply.", "The previous change was completed. Reopen the original runner to refresh; do not apply it again.")
        })
        {
            Assert(usage.Keys.Contains(key), $"Catalog inventory must discover the outcome consumer of {key}");
            Assert(render(resolved, applied, message, locale) == catalog[key], $"{culture}: wrong outcome for {message}");
        }
        const string hint = " Already localized sync hint.";
        Assert(render(true, true, "Gear Equipped saved. Nuyen and Karma unchanged." + hint, locale)
            == catalog["The previous change was completed. Nuyen and Karma are unchanged."] + hint,
            $"{culture}: keep the existing sync hint");
    }
}

static void AddDeclaredSources(CatalogUsage usage)
{
    // Actual product-created rows, including all admitted Before Run branches.
    foreach (var capability in Sr5CareerRunCapabilityCatalog.BeforeRun
                 .Concat(Sr5CareerRunCapabilityCatalog.AfterRun)
                 .Concat(Sr5CareerRunCapabilityCatalog.BeforeRunWithGear(true, true, true, preparationPurchasesAdmitted: true))
                 .Concat(Sr5CareerRunCapabilityCatalog.BeforeRunWithGear(false, false, false, true)))
    {
        usage.Keys.Add(capability.LabelKey);
        usage.Keys.Add(capability.AuthorityKey);
    }
}

static CoverageDeclaration ReadCoverageDeclaration(string workspace)
    => System.Text.Json.JsonSerializer.Deserialize<CoverageDeclaration>(File.ReadAllText(
        Path.Combine(workspace, "tests", "Chummer.Android.Sr5CareerFlowLocalization.Tests", "SourceCoverage.json")))!;

static void AddDeclaredProducers(string workspace, CatalogUsage usage, CoverageDeclaration declaration)
{
    foreach (var producer in declaration.SourceProducers)
    {
        Assert(usage.Dynamic.Contains(producer.Consumer), $"Declared consumer no longer exists: {producer.Consumer}");
        string source = File.ReadAllText(Path.Combine(NativeRoot(workspace), producer.File));
        var literals = ParseTree(source).GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(literal => literal.Token.ValueText).ToHashSet(StringComparer.Ordinal);
        foreach (string key in producer.Keys)
        {
            Assert(literals.Contains(key), $"Declared producer {producer.File} no longer contains: {key}");
            usage.Keys.Add(key);
        }
    }
}

static string FindWorkspace()
{
    foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        DirectoryInfo? dir = new(start);
        while (dir is not null)
        {
            string candidate = Path.Combine(
                dir.FullName,
                "src",
                "Chummer.Android",
                "Resources",
                "Localization",
                "Sr5CareerFlowStrings.resx");
            if (File.Exists(candidate))
                return dir.FullName;
            dir = dir.Parent;
        }
    }

    throw new InvalidOperationException(
        "workspace root with Sr5CareerFlowStrings.resx was not found");
}

static Dictionary<string, string> ReadResource(string path)
{
    var document = XDocument.Load(path);
    var names = document.Root!.Elements("data").Select(element => (string)element.Attribute("name")!).ToArray();
    Assert(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length,
        $"{path}: resource keys must also be unique ignoring case (ResGen)");
    return document
        .Root!
        .Elements("data")
        .ToDictionary(
            element => ((string)element.Attribute("name")!) switch
            {
                "Standalone.None" => "None",
                "Standalone.Unavailable" => "Unavailable",
                "Standalone.Stable" => "Stable",
                "Standalone.NotStable" => "Not stable",
                "Inline.Rounds" => "rounds",
                "Action.LearnKnowledgeSkill" => "Learn a knowledge skill",
                var key => key
            },
            element => element.Element("value")?.Value ?? string.Empty,
            StringComparer.Ordinal);
}

static void AssertSameKeys(
    IReadOnlyDictionary<string, string> neutral,
    IReadOnlyDictionary<string, string> localized,
    string culture)
{
    string[] missing = neutral.Keys.Except(localized.Keys, StringComparer.Ordinal).Order().ToArray();
    string[] extra = localized.Keys.Except(neutral.Keys, StringComparer.Ordinal).Order().ToArray();
    Assert(
        missing.Length == 0 && extra.Length == 0,
        $"{culture} key parity failed; missing [{string.Join(", ", missing)}], "
        + $"extra [{string.Join(", ", extra)}]");
    Assert(
        localized.All(static pair => !string.IsNullOrWhiteSpace(pair.Value)),
        $"{culture} must not contain blank translations");
}

static void AssertSamePlaceholders(
    IReadOnlyDictionary<string, string> neutral,
    IReadOnlyDictionary<string, string> localized,
    string culture)
{
    foreach ((string key, string value) in neutral)
    {
        string[] expected = Placeholders(value);
        string[] actual = Placeholders(localized[key]);
        Assert(
            expected.SequenceEqual(actual, StringComparer.Ordinal),
            $"{culture} placeholder parity failed for {key}: "
            + $"expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}]");
    }
}

static void AssertSameLayoutTokens(
    IReadOnlyDictionary<string, string> neutral,
    IReadOnlyDictionary<string, string> localized,
    string culture)
{
    foreach ((string key, string value) in neutral)
    {
        string translated = localized[key];
        Assert(
            LeadingWhitespace(value) == LeadingWhitespace(translated)
            && TrailingWhitespace(value) == TrailingWhitespace(translated)
            && Count(value, '\n') == Count(translated, '\n')
            && Count(value, '·') == Count(translated, '·')
            && Count(value, '→') == Count(translated, '→')
            && Count(value, '…') == Count(translated, '…'),
            $"{culture} layout-token parity failed for {key}");
    }
}

static int LeadingWhitespace(string value) => value.Length - value.TrimStart().Length;

static int TrailingWhitespace(string value) => value.Length - value.TrimEnd().Length;

static int Count(string value, char token) => value.Count(character => character == token);

static string[] Placeholders(string value)
    => Regex.Matches(value, @"\{\d+[^}]*\}")
        .Select(match => match.Value)
        .Order(StringComparer.Ordinal)
        .ToArray();

static string[] TargetPages()
    =>
    [
        "CareerManualKarmaPage.cs",
        "CareerManualNuyenPage.cs",
        "CareerKarmaExpensePage.cs",
        "CareerNuyenExpensePage.cs",
        "Sr5CareerAttributeWizardPage.cs",
        "Sr5CareerActiveSkillWizardPage.cs",
        "Sr5CareerSkillGroupWizardPage.cs",
        "Sr5CareerKnowledgeSkillWizardPage.cs",
        "Sr5CareerSpecializationWizardPage.cs",
        "Sr5CareerQualityWizardPage.cs",
        "Sr5AfterRunSettlementWizardPage.cs",
        "Sr5DowntimeCalendarWizardPage.cs",
        "Sr5PlaytimeDamageWizardPage.cs",
        "Sr5LocalPlayPanel.InitialEdge.cs",
        "Sr5TableWizardPage.cs",
        "Sr5CareerCommercePages.cs",
        "Sr5CareerCustomDrugRecipePages.cs",
        "Sr5CareerVehicleWorkshopPages.cs",
        "PhoneShellPages.cs"
    ];

static void AssertSourceBoundary(string workspace, CatalogUsage usage)
{
    var otherHelpers = new Regex(
        @"\b(WizardStrings|PhoneStrings|CreationFlowStrings|AndroidSurfaceStrings)\b");
    var rawChrome = new Regex(
        @"(?:Title\s*=|NativeTheme\.(?:Eyebrow|Title|Body|Metric|FieldLabel|PrimaryButton|SecondaryButton|NavigationRow)\(|DisplayAlertAsync\()\s*""");
    var interpolatedChrome = new Regex(
        @"(?:Title\s*=|NativeTheme\.(?:Eyebrow|Title|Body|Metric|FieldLabel|PrimaryButton|SecondaryButton|NavigationRow)\(|DisplayAlertAsync\()\s*\$""(?<template>(?:\\.|[^""])*)""");
    foreach (string file in TargetPages())
    {
        string source = File.ReadAllText(Path.Combine(NativeRoot(workspace), file));
        string boundarySource = source;
        if (file == "PhoneShellPages.cs")
        {
            ClassDeclarationSyntax[] tablePages = ParseTree(source).GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Where(static declaration =>
                    declaration.Identifier.Text == "PhoneTablePage")
                .ToArray();
            Assert(
                tablePages.Length == 1,
                "PhoneShellPages.cs must contain exactly one PhoneTablePage localization boundary");
            boundarySource = tablePages[0].ToFullString();
        }
        Assert(
            source.Contains(
                "using static Chummer.Android.Native.Sr5CareerFlowStrings;",
                StringComparison.Ordinal),
            $"{file} must use Sr5CareerFlowStrings");
        Assert(
            !otherHelpers.IsMatch(boundarySource),
            $"{file} must not call other localization helpers");
        Assert(
            !rawChrome.IsMatch(boundarySource),
            $"{file} contains direct visible copy outside Sr5CareerFlowStrings");
        foreach (Match match in interpolatedChrome.Matches(boundarySource))
        {
            string leftover = Regex.Replace(match.Groups["template"].Value, @"\{[^{}]+\}", "");
            Assert(
                !Regex.IsMatch(leftover, @"[A-Za-z]{2,}"),
                $"{file} interpolates chrome copy outside Sr5CareerFlowStrings: {match.Value}");
        }

        foreach (InvocationExpressionSyntax invocation in ParseInvocations(
                     workspace,
                     file,
                     boundarySource))
        {
            ExpressionSyntax template = TemplateExpression(invocation);
            Assert(
                IsLiteralOrLiteralConditional(template)
                    || usage.FiniteTemplates.Contains(CatalogUsage.Identity(template, file)),
                $"{file} passes a non-literal template through Text/Format: {template}");
            Assert(
                !ContainsCoreProjectedMember(template),
                $"{file} passes a Core-projected name, message, ID, or digest through Text/Format: {template}");
        }
    }
}

static void AssertSourcesParse(string workspace)
{
    foreach (string file in TargetPages()
                 .Append("Sr5CareerFlowStrings.cs")
                 .Append("Sr5CareerRunCapabilityCatalog.cs"))
    {
        SyntaxTree tree = ParseTree(File.ReadAllText(Path.Combine(NativeRoot(workspace), file)));
        string[] errors = tree.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();
        Assert(errors.Length == 0, $"{file} has syntax errors: {string.Join(" | ", errors)}");
    }
}

static IEnumerable<InvocationExpressionSyntax> ParseInvocations(
    string workspace,
    string file,
    string? source = null)
{
    source ??= File.ReadAllText(Path.Combine(NativeRoot(workspace), file));
    foreach (InvocationExpressionSyntax invocation in ParseTree(source)
                 .GetRoot()
                 .DescendantNodes()
                 .OfType<InvocationExpressionSyntax>())
    {
        if (invocation.Expression is IdentifierNameSyntax name
            && name.Identifier.Text is "Text" or "Format")
        {
            yield return invocation;
        }
    }
}

static ExpressionSyntax TemplateExpression(InvocationExpressionSyntax invocation)
{
    SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
    Assert(arguments.Count > 0, $"Text/Format call has no arguments: {invocation}");
    ExpressionSyntax first = arguments[0].Expression;
    if (IsLiteralOrLiteralConditional(first) || StringLiterals(first).Any())
        return first;
    if (arguments.Count > 1)
        return arguments[1].Expression;
    return first;
}

static IEnumerable<string> StringLiterals(ExpressionSyntax expression)
{
    switch (expression)
    {
        case LiteralExpressionSyntax literal
            when literal.IsKind(SyntaxKind.StringLiteralExpression)
                 && literal.Token.Value is string value:
            yield return value;
            yield break;
        case ParenthesizedExpressionSyntax parenthesized:
            foreach (string value in StringLiterals(parenthesized.Expression))
                yield return value;
            yield break;
        case ConditionalExpressionSyntax conditional:
            foreach (string value in StringLiterals(conditional.WhenTrue))
                yield return value;
            foreach (string value in StringLiterals(conditional.WhenFalse))
                yield return value;
            yield break;
        case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
            foreach (string value in StringLiterals(binary.Left))
                yield return value;
            foreach (string value in StringLiterals(binary.Right))
                yield return value;
            yield break;
        default:
            yield break;
    }
}

static bool IsLiteralOrLiteralConditional(ExpressionSyntax expression)
{
    return Unwrap(expression) switch
    {
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression)
            => true,
        ConditionalExpressionSyntax conditional
            => IsLiteralOrLiteralConditional(conditional.WhenTrue)
               && IsLiteralOrLiteralConditional(conditional.WhenFalse),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression)
            => IsLiteralOrLiteralConditional(binary.Left)
               && IsLiteralOrLiteralConditional(binary.Right),
        _ => false
    };
}

static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    => expression is ParenthesizedExpressionSyntax parenthesized
        ? Unwrap(parenthesized.Expression)
        : expression;

static bool ContainsCoreProjectedMember(ExpressionSyntax expression)
{
    foreach (SyntaxNode node in expression.DescendantNodesAndSelf())
    {
        if (node is not MemberAccessExpressionSyntax member)
            continue;
        if (node.Ancestors().OfType<LiteralExpressionSyntax>().Any())
            continue;
        string name = member.Name.Identifier.Text;
        if (name is "Message"
            or "Name"
            or "SourceId"
            or "InternalId"
            or "Digest"
            or "RuleDigest"
            or "ContentDigest"
            or "RuntimeDigest"
            or "Blocker"
            or "Definition")
        {
            return true;
        }
    }

    return false;
}

static SyntaxTree ParseTree(string source)
    => CSharpSyntaxTree.ParseText(
        source,
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));

static string NativeRoot(string workspace)
    => Path.Combine(workspace, "src", "Chummer.Android", "Native");

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed record SourceProducer(string File, string Consumer, string[] Keys);
internal sealed record CoverageDeclaration(SourceProducer[] SourceProducers,
    string[] RetainedWithoutProvenConsumer, string[] UnresolvedTemplates);
