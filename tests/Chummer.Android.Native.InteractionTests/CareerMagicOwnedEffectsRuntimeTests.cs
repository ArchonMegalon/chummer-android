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
            foreach (string scenario in new[] { "en", "de", "es", "unchanged", "stock", "unsupported" })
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
                    var tx = new MagicInteractionTransactions(runtime, owners, "unknown-initiation");
                    var updates = fixture.RecompiledMetamagics;
                    if (scenario == "unchanged") updates = updates.Select(x => x with { EffectsAfter = x.EffectsBefore }).ToArray();
                    if (scenario == "unsupported") updates = updates.Select(x => x with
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
                    SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore",
                        new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "owned-effect-recovery")));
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
                    Require(MinimalVisibleText(page).Contains(MagicCatalogStrings.OptionName("metamagic",
                        fixture.SelectedBenefit.SourceId.ToString("D"), fixture.SelectedBenefit.Name), StringComparison.Ordinal),
                        "Ordinary confirmation lost the selected new benefit.");
                    var effects = EffectText();
                    Console.WriteLine($"RENDER {scenario}: {string.Join(" | ", effects)}");
                    Require(!effects.Any(x => x.Contains('<') || x.Contains(fixture.RecompiledMetamagics[0].InstanceId.ToString("D"))),
                        "Owned-effect review exposed XML or opaque identity.");
                    if (scenario == "stock") Require(effects.Length == 0, "Stock quote gained invented owned effects.");
                    else if (scenario == "unchanged")
                        Require(effects.SequenceEqual(new[] { "Owned benefits stay unchanged." }), "No-delta quote showed a change.");
                    else
                    {
                        Require(effects.Any(x => x.Contains("Centering (grade-effects fixture)", StringComparison.Ordinal)),
                            "Renamed portable owned benefit lost its readable identity.");
                        if (scenario == "unsupported")
                            Require(effects.Contains("Effect details cannot be displayed here.") && !effects.Any(x => x.Contains('+')),
                                "Unsupported snapshot fabricated a numeric modifier.");
                        else
                        {
                            string expected = scenario switch
                            {
                                "de" => "Modifikator für Wahrnehmung: +1 → +2.",
                                "es" => "Modificador de Percepción: +1 → +2.",
                                _ => "Perception modifier: +1 → +2."
                            };
                            Require(effects.Contains(expected), "Ordinary rendered confirmation omitted/localized the authoritative delta incorrectly.");
                            Require(effects.Contains(Sr5CareerFlowStrings.Format("Learned at initiation grade {0}.", 1)),
                                "Owned benefit's acquisition grade was lost.");
                            Require(MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId == "career-magic-owned-effect")
                                .All(x => SemanticProperties.GetDescription(x) == x.Text), "Accessible descriptions lost effect text.");
                        }
                    }
                    Require(tx.Commits == 0, "Preview changed the runner.");
                    if (scenario is "en" or "de" or "es")
                    {
                        await Click("career-magic-cancel-review");
                        Require(tx.Commits == 0, "Cancel changed the runner.");
                        await Click("career-magic-review-initiation");
                        await Click("career-magic-confirm");
                        Require(tx.Commits == 1 && !EffectText().Any(), "Uncertain result displayed a saved effect before receipt recovery.");
                        tx.FailLookup = false;
                        await Click("career-magic-recover");
                        effects = EffectText();
                        Require(effects.Contains(Sr5CareerFlowStrings.Text("Owned effects saved by this initiation"))
                            && effects.Any(x => x.EndsWith(": +2.", StringComparison.Ordinal))
                            && !effects.Any(x => x.Contains('→')) && tx.Commits == 1,
                            "Verified saved outcome omitted the operation's effect or replayed purchase.");
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Console.WriteLine($"PASS ordinary owned-effects confirmation: {scenario}");
                }
                finally { CultureInfo.CurrentUICulture = previous; }
            }
        });
    }
}
