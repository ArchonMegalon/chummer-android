using System.Globalization;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Controlled transaction/receipt double through the ordinary native wizard.
    // The snapshots are copied verbatim from the separate real Core grade-two
    // fixture: selected portable Centering amendment, NOT stock SR5 Centering.
    // This test establishes rendered UI, not Core execution or device behavior.
    private sealed record InitiationEffectsFixture(CharacterCareerInitiationMetamagicRecompilation[] RecompiledMetamagics,
        CharacterCareerInitiationBenefit SelectedBenefit, int CurrentGrade, int NextGrade, int KarmaBefore, int KarmaCost);

    internal static async Task RunCareerMagicOwnedEffectsAsync(string contentRoot)
    {
        using var stream = typeof(AfterRunAuthorityHarness).Assembly.GetManifestResourceStream("Sr5InitiationOwnedEffects.json")!;
        var fixture = JsonSerializer.Deserialize<InitiationEffectsFixture>(stream)!;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await RunCareerMagicStoredOwnedEffectsAsync(contentRoot, fixture, ui);
            foreach (string scenario in new[] { "en", "de", "es", "unchanged", "unchanged-de", "unchanged-es",
                "equivalent", "stock", "unsupported", "unsupported-unchanged" })
            {
                var previous = CultureInfo.CurrentUICulture;
                string language = scenario is "de" or "unchanged-de" ? "de"
                    : scenario is "es" or "unchanged-es" ? "es" : "en";
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language == "en" ? "en-GB" : language);
                try
                {
                    var owners = new ControlledLinkedOwner();
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync();
                    var tx = new MagicInteractionTransactions(runtime, owners, "unknown-initiation");
                    var updates = fixture.RecompiledMetamagics;
                    bool retained = scenario.StartsWith("unchanged", StringComparison.Ordinal)
                        || scenario is "equivalent" or "unsupported-unchanged";
                    if (retained) updates = updates.Select(x => x with { EffectsAfter = x.EffectsBefore }).ToArray();
                    // Same authoritative value with different numeric serialization.
                    if (scenario == "equivalent") updates = updates.Select(x => x with
                    {
                        EffectsAfter = x.EffectsAfter.Select(s => s.Replace("<val>1</val>", "<val>1.0</val>", StringComparison.Ordinal)).ToArray()
                    }).ToArray();
                    bool unsupported = scenario.StartsWith("unsupported", StringComparison.Ordinal);
                    if (unsupported) updates = updates.Select(x => x with
                    {
                        EffectsBefore = x.EffectsBefore.Select(s => s.Replace("<improvementttype>Skill</improvementttype>",
                            "<improvementttype>FutureEffect</improvementttype>", StringComparison.Ordinal)).ToArray(),
                        EffectsAfter = x.EffectsAfter.Select(s => s.Replace("<improvementttype>Skill</improvementttype>",
                            "<improvementttype>FutureEffect</improvementttype>", StringComparison.Ordinal)).ToArray()
                    }).ToArray();
                    tx.InitiationPresentation = q => q with
                    {
                        CurrentGrade = fixture.CurrentGrade, NextGrade = fixture.NextGrade,
                        KarmaBefore = fixture.KarmaBefore, KarmaCost = fixture.KarmaCost,
                        Benefits = [fixture.SelectedBenefit], RecompiledMetamagics = scenario == "stock" ? null : updates,
                        Blockers = q.Blockers.Where(x => x != "benefit_required")
                            .Concat(q.Selection.BenefitSourceId == fixture.SelectedBenefit.SourceId ? [] : new[] { "benefit_required" }).ToArray()
                    };
                    SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
                    string pendingDirectory = Path.Combine(runtime.StateDirectory, "owned-effect-recovery");
                    var journal = new CareerMagicPendingStore(pendingDirectory);
                    SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
                    var navigation = new NavigationPage(new ContentPage());
                    var page = new CareerMagicPage(runtime.Coordinator);
                    await navigation.PushAsync(page, false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
                    Task Click(string id) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button(id)).SendClicked()));
                    string[] EffectText() => MinimalVisible(page).OfType<Label>()
                        .Where(x => x.AutomationId == "career-magic-owned-effect").Select(x => x.Text).ToArray();
                    await Click("career-magic-initiation");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<Picker>()
                        .Single(x => x.AutomationId == "career-magic-benefit").SelectedIndex = 0));
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<CheckBox>()
                        .Single(x => x.AutomationId == "career-magic-obligations").IsChecked = true));
                    await Click("career-magic-review-initiation");
                    Require(Button("career-magic-confirm").IsEnabled && Button("career-magic-cancel-review").IsEnabled,
                        "Ordinary confirmation lost explicit confirm/cancel.");
                    string selectedBenefit = MagicCatalogStrings.OptionName("metamagic",
                        fixture.SelectedBenefit.SourceId.ToString("D"), fixture.SelectedBenefit.Name);
                    Require(MinimalVisibleText(page).Contains(Sr5CareerFlowStrings.Format("Benefit: {0}", selectedBenefit), StringComparison.Ordinal),
                        "Ordinary confirmation lost the selected new benefit.");
                    Require(MinimalVisibleText(page).Contains(Sr5CareerFlowStrings.Format("Initiation grade {0} → {1}",
                        fixture.CurrentGrade, fixture.NextGrade), StringComparison.Ordinal), "The next grade review was lost.");
                    var effects = EffectText();
                    string? retainedValue = null;
                    Console.WriteLine($"RENDER {scenario}: {string.Join(" | ", effects)}");
                    Require(!effects.Any(x => x.Contains('<') || x.Contains(fixture.RecompiledMetamagics[0].InstanceId.ToString("D"))),
                        "Owned-effect review exposed XML or opaque identity.");
                    Require(!effects.Any(x => x.Contains(selectedBenefit, StringComparison.Ordinal)),
                        "The new benefit was folded into the retained owned effects.");
                    if (scenario == "stock") Require(effects.Length == 0, "Stock quote gained invented owned effects.");
                    else
                    {
                        Require(effects.Contains(PhoneStrings.Get("CareerMagicOwnedBenefits", "Owned benefits")),
                            "Owned benefits lost their separate heading.");
                        Require(effects.Any(x => x.Contains("Centering (grade-effects fixture)", StringComparison.Ordinal)),
                            "Renamed portable owned benefit lost its readable identity.");
                        if (unsupported)
                            Require(effects.Contains("Effect details cannot be displayed here.") && !effects.Any(x => x.Contains('+')),
                                "Unsupported snapshot fabricated a numeric modifier.");
                        else
                        {
                            if (retained) retainedValue = language switch
                            {
                                "de" => "Modifikator für Wahrnehmung bleibt bei +1.",
                                "es" => "Modificador de Percepción se mantiene en +1.",
                                _ => "Perception modifier stays at +1."
                            };
                            string expected = retainedValue ?? (language switch
                            {
                                "de" => "Modifikator für Wahrnehmung: +1 → +2.",
                                "es" => "Modificador de Percepción: +1 → +2.",
                                _ => "Perception modifier: +1 → +2."
                            });
                            Require(effects.Contains(expected), "Ordinary rendered confirmation omitted/localized the authoritative value incorrectly.");
                            if (retained) Require(!effects.Any(x => x.Contains('→')),
                                "A retained value was presented as a new effect or grade delta.");
                            Require(effects.Contains(Sr5CareerFlowStrings.Format("Learned at initiation grade {0}.", 1)),
                                "Owned benefit's acquisition grade was lost.");
                            Require(MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId == "career-magic-owned-effect")
                                .All(x => SemanticProperties.GetDescription(x) == x.Text), "Accessible descriptions lost effect text.");
                        }
                    }
                    Require(tx.Commits == 0, "Preview changed the runner.");
                    if (scenario != "stock" && !unsupported)
                    {
                        await Click("career-magic-cancel-review");
                        Require(tx.Commits == 0 && EffectText().SequenceEqual(effects)
                            && journal.Read(owners.Capture(), runtime.Id) is null,
                            "Cancel changed the runner, retained values or pending intent.");
                        await Click("career-magic-review-initiation");
                        Require(EffectText().SequenceEqual(effects), "Re-review changed the retained values or deltas.");
                        await Click("career-magic-confirm");
                        Require(tx.Commits == 1 && !EffectText().Any(), "Uncertain result displayed a saved effect before receipt recovery.");
                        var pending = journal.Read(owners.Capture(), runtime.Id);
                        Require(pending?.Initiation is { } initiation
                            && CharacterCareerInitiationRules.Same(initiation.Quote.RecompiledMetamagics, updates),
                            "Pending recovery did not retain the exact reviewed snapshots.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await navigation.PopAsync(animated: false);
                        SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", new CareerMagicPendingStore(pendingDirectory));
                        page = new CareerMagicPage(runtime.Coordinator);
                        await navigation.PushAsync(page, animated: false);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Require(!EffectText().Any(), "Reloaded pending operation claimed effects before receipt verification.");
                        tx.FailLookup = false;
                        await Click("career-magic-recover");
                        effects = EffectText();
                        Require(effects.Contains(Sr5CareerFlowStrings.Text("Owned effects saved by this initiation"))
                            && (retainedValue is null ? effects.Any(x => x.EndsWith(": +2.", StringComparison.Ordinal)) : effects.Contains(retainedValue))
                            && effects.Contains(Sr5CareerFlowStrings.Format("Learned at initiation grade {0}.", 1))
                            && !effects.Any(x => x.Contains('→')) && tx.Commits == 1
                            && tx.Lookups.All(x => x == pending!.Operation),
                            "Verified saved outcome omitted the operation's effect or replayed purchase.");
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Console.WriteLine($"PASS ordinary owned-effects confirmation: {scenario}");
                }
                finally { CultureInfo.CurrentUICulture = previous; }
            }
        });
    }

    // Controlled current reads complement the actual imported-store return/restart case.
    private static async Task RunCareerMagicStoredOwnedEffectsAsync(string contentRoot,
        InitiationEffectsFixture fixture, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "en", "de", "es", "unavailable", "empty", "unsupported",
            "foreign-effect", "foreign-binding", "stale-binding", "inapplicable", "campaign", "resonance", "adept" })
        {
            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario is "de" or "es" ? scenario : "en-GB");
            try
            {
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync();
                var tx = new MagicCoreQuoteProbe(new MagicInteractionTransactions(runtime, owners, "stored-owned-effects"))
                {
                    ReadPresentation = read =>
                    {
                        var owned = fixture.RecompiledMetamagics.Select(x => x with { EffectsBefore = x.EffectsAfter }).ToArray();
                        if (scenario == "unsupported") owned = owned.Select(x => x with
                        {
                            EffectsAfter = x.EffectsAfter.Select(s => s.Replace("<improvementttype>Skill</improvementttype>",
                                "<improvementttype>FutureEffect</improvementttype>", StringComparison.Ordinal)).ToArray()
                        }).ToArray();
                        if (scenario == "foreign-effect") owned = owned.Select(x => x with
                        {
                            EffectsAfter = x.EffectsAfter.Select(s => s.Replace(x.InstanceId.ToString("D"),
                                Guid.NewGuid().ToString("D"), StringComparison.OrdinalIgnoreCase)).ToArray()
                        }).ToArray();
                        var catalog = read with
                        {
                            IsAdept = scenario == "adept", OwnedPowers = scenario == "adept" ? read.OwnedPowers : [],
                            Choices = scenario == "adept" ? read.Choices : [],
                            OwnedMetamagics = scenario is "unavailable" or "adept" ? null : scenario == "empty" ? [] : owned
                        };
                        return scenario switch
                        {
                            "foreign-binding" => catalog with { Binding = catalog.Binding with { OwnerId = "foreign-owner" } },
                            "stale-binding" => catalog with { Binding = catalog.Binding with { WorkspaceRevision = catalog.Binding.WorkspaceRevision + 1 } },
                            "inapplicable" => catalog with { Applicable = false },
                            "campaign" => catalog with { AllowsOwnerManagedTransactions = false },
                            "resonance" => catalog with { Family = CharacterCareerInitiationFamily.Resonance },
                            _ => catalog
                        };
                    }
                };
                SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
                SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore",
                    new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "stored-owned-effects")));
                var navigation = new NavigationPage(new ContentPage());
                var page = new CareerMagicPage(runtime.Coordinator);
                await navigation.PushAsync(page, animated: false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var effects = ImportedGradeEffectText(page);
                    if (scenario is "unavailable" or "empty" or "foreign-binding" or "stale-binding" or "inapplicable"
                        or "campaign" or "resonance" or "adept")
                        Require(effects.Length == 0, "Unavailable or foreign current effects leaked into the settled page: " + scenario);
                    else if (scenario is "unsupported" or "foreign-effect")
                        Require(effects.Contains(Sr5CareerFlowStrings.Text("Effect details cannot be displayed here."))
                            && !effects.Any(x => x.Contains('+')), "Unvalidated stored snapshot fabricated a number: " + scenario);
                    else
                    {
                        string expected = scenario switch
                        {
                            "de" => "Modifikator für Wahrnehmung: +2.",
                            "es" => "Modificador de Percepción: +2.",
                            _ => "Perception modifier: +2."
                        };
                        Require(effects.Contains(expected)
                            && effects.Contains(Sr5CareerFlowStrings.Format("Learned at initiation grade {0}.", 1))
                            && effects.Any(x => x.Contains("Centering (grade-effects fixture)", StringComparison.Ordinal))
                            && !effects.Any(x => x.Contains('→')),
                            "Settled page lost the localized current value, identity or earned grade: " + scenario);
                    }
                    Require(!effects.Any(x => x.Contains('<') || x.Contains(fixture.RecompiledMetamagics[0].InstanceId.ToString("D")))
                        && MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId == "career-magic-owned-effect")
                            .All(x => SemanticProperties.GetDescription(x) == x.Text),
                        "Settled page exposed snapshots/identity or lost accessible text.");
                    if (scenario == "adept") Require(MagicCoreHas(page, "career-magic-power")
                        && MinimalVisibleText(page).Contains("Existing power", StringComparison.Ordinal), "Existing adept powers were lost.");
                    Require(tx.Reads == 1 && tx.Quotes == 0 && tx.Commits == 0,
                        "Settled current-effects display dispatched another read, quote or commit.");
                    Console.WriteLine($"PASS settled owned effects: {scenario}");
                }
                finally { IssuedPageLifecycle(page, "OnDisappearing"); }
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }
    }
}
