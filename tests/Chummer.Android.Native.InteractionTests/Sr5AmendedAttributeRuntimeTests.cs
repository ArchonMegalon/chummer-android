using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI/Core integration on disposable synthetic data; no device or Play claim.
    internal static async Task RunSr5AmendedAttributeRouteAsync()
    {
        string baseline = Chummer.Tests.AppliedAmendFixtureData.RequireBaseSources(
            Path.Combine(AppContext.BaseDirectory, "sync-inputs", "base"));
        var root = Directory.CreateTempSubdirectory("chummer-sr5-amended-attribute-");
        string sources = Path.Combine(root.FullName, "sources");
        string state = Path.Combine(root.FullName, "state");
        const string profileId = "497f868a-962a-45d6-8e1f-571088607fd7";
        try
        {
            // Copy only the existing test source inputs; never amend shared engine data.
            foreach (string folder in new[] { "data", "lang" })
            foreach (string file in Directory.EnumerateFiles(Path.Combine(baseline, folder), "*.xml", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(sources, Path.GetRelativePath(baseline, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
                File.SetAttributes(destination, FileAttributes.Normal);
            }
            string settingsPath = Path.Combine(sources, "data", "settings-all-sources.xml");
            var settings = XDocument.Load(settingsPath);
            var profile = settings.Descendants("setting").Single(row => row.Element("id")?.Value == profileId);
            Require(profile.Element("buildmethod")?.Value == "Priority", "Expected the real Priority fixture profile.");
            var multiplier = profile.Element("karmacost")!.Element("karmaattribute")!;
            Require((int)multiplier == 5, "Expected the unchanged Core attribute multiplier of five.");

            // Start from an actual finalized Priority runner. A hand-authored
            // subset of the XML cannot supply the current-rule closure.
            string finalized = await CreateRunContactImportAsync(sources,
                Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc01"),
                Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc02"));
            var imported = XElement.Parse(finalized);
            imported.SetElementValue("karma", 100);
            imported.SetElementValue("name", "Synthetic amended attribute route");
            string importXml = imported.ToString(SaveOptions.DisableFormatting);

            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                var previousApp = Application.Current;
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
                var app = new ReviewRouteApplication();
                Application.Current = app;
                var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                try
                {
                    using var account = new ActualAccountFixture();
                    await account.Owner.InitializeAsync();
                    var preferences = new RuntimePreferences();
                    CharacterWorkspaceId id = default;
                    WorkspacePrivateRuleSourceClosure original = null!;
                    WorkspaceStoredDocument before = null!;
                    CharacterCareerAttributeAdvanceQuote baselineQuote = null!;
                    CharacterCareerAttributeAdvanceQuote nextQuote = null!;
                    CharacterCareerAttributeAdvanceReceipt receipt = null!;
                    byte[] paidBytes = [];
                    string retainedEnvironment = string.Empty;
                    long paidRevision = 0;

                    FileWorkspaceStore Store(NativeRewardRuntime runtime) =>
                        (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
                    IOwnerContextLeaseAccessor Owners(NativeRewardRuntime runtime) =>
                        (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
                    WorkspaceStoredDocument Saved(NativeRewardRuntime runtime) =>
                        Store(runtime).WithCurrentRuleEnvironment(Owners(runtime), Owners(runtime).Capture(), id,
                            (saved, _) => saved);
                    WorkspacePrivateRuleSourceClosure Export(NativeRewardRuntime runtime) =>
                        Store(runtime).ExportCurrentRuleEnvironmentClosure(Owners(runtime), Owners(runtime).Capture(), id,
                            WorkspacePrivateRuleSourceClosureBinding.MaximumBytes, runtime.SourceResolver);
                    static string SourceIdentity(WorkspacePrivateRuleSourceClosure closure)
                    {
                        var binding = closure.InspectCurrentEnvironment()
                            ?? throw new InvalidOperationException("The private closure lacks its current rules.");
                        return JsonSerializer.Serialize(new
                        {
                            binding.EffectivePolicyDigest, binding.ChosenRuleProfileId, binding.CompatibilityProfile,
                            binding.CompatibilityDefinitionFingerprint, binding.ResolverSemantics, binding.SourceOrder,
                            binding.RequiredPackageSetDigest, binding.RequiredRulePacks, binding.RequiredAssets,
                            binding.OrderedCustomSources, binding.RetainedSettingsFile, binding.ExecutionProfile,
                            binding.ExecutionProfileFingerprint
                        });
                    }
                    async Task<CharacterCareerAttributeAdvanceQuote> BodyAsync(NativeRewardRuntime runtime)
                    {
                        var editor = await new RunnerSessionSr5CareerAttributePresenter(runtime.Coordinator)
                            .LoadAttributesAsync(default);
                        Require(editor is not null, "The actual SR5 attribute presenter did not load.");
                        return editor!.Attributes.Single(quote => quote.Identity ==
                            new CharacterCareerAttributeIdentity("BOD", CharacterCareerAttributeKind.Normal));
                    }
                    T Field<T>(object page, string name) => (T)page.GetType()
                        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    T Control<T>(Page page, string automationId) where T : Element =>
                        IssuedElements(page).OfType<T>().Single(element => element.AutomationId == automationId);
                    async Task AppearAsync(Page page)
                    {
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                        IssuedPageLifecycle((NativePageBase)page, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle((NativePageBase)page, "OnAppearing")));
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    }
                    async Task ClickAsync(Page page, string automationId)
                    {
                        var button = Control<Button>(page, automationId);
                        Require(button.IsEnabled, "The actual Career route is not available.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
                            .WaitAsync(TimeSpan.FromSeconds(45));
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    }
                    async Task<(NavigationPage Navigation, Sr5CareerAttributeWizardPage Page)> OpenRouteAsync(
                        NativeRewardRuntime runtime, bool recoverPaid = false)
                    {
                        var hub = new Sr5CareerWizardPage(runtime.Coordinator);
                        var navigation = new NavigationPage(hub);
                        window.Page = navigation;
                        async Task OpenAttributesAsync()
                        {
                            await AppearAsync(hub);
                            var action = Sr5CareerWizardPhoneCatalog.RequireAction(Sr5CareerWizardActionIds.AdvanceAttribute);
                            var family = Sr5CareerWizardPhoneCatalog.RequireFamily(action.FamilyId);
                            await ClickAsync(hub, family.RouteId);
                            Require(navigation.CurrentPage is Sr5CareerActionFamilyPage,
                                "The Career hub did not open the actual attribute action family.");
                            var familyPage = navigation.CurrentPage!;
                            await AppearAsync(familyPage);
                            await ClickAsync(familyPage, action.AutomationId);
                        }
                        await OpenAttributesAsync();
                        if (recoverPaid)
                        {
                            // The first runtime ended before Continue. Recovery must first
                            // present that same expense and must never apply it again.
                            Require(navigation.CurrentPage is Sr5CareerAttributeReceiptPage,
                                "Opening Advance Attribute offline must recover the unacknowledged receipt.");
                            var recovered = (Sr5CareerAttributeReceiptPage)navigation.CurrentPage!;
                            Require(JsonSerializer.Serialize(Field<CharacterCareerAttributeAdvanceReceipt>(recovered, "_receipt"))
                                == JsonSerializer.Serialize(receipt), "Offline recovery displayed a different receipt.");
                            RequirePaid(Saved(runtime));
                            using (var alerts = new IssuedPageAlerts(recovered, window))
                            {
                                await AppearAsync(recovered);
                                // Continue consults the real training store before deleting the checkpoint.
                                await WithCareerAppDataAsync(runtime.StateDirectory,
                                    () => ClickAsync(recovered, "sr5-career-attribute-receipt-acknowledge"));
                                Require(alerts.Titles.Count == 0,
                                    "Career could not release the saved receipt. " + string.Join(" / ", alerts.Messages));
                            }
                            Require(ReferenceEquals(navigation.CurrentPage, hub),
                                "Acknowledging the original purchase did not return to Career.");
                            RequirePaid(Saved(runtime));
                            await OpenAttributesAsync();
                        }
                        Require(navigation.CurrentPage is Sr5CareerAttributeWizardPage,
                            "Advance Attribute did not open the actual chooser.");
                        var chooser = (Sr5CareerAttributeWizardPage)navigation.CurrentPage!;
                        await AppearAsync(chooser);
                        var editor = Field<CareerAttributeAdvanceEditorState>(chooser, "_editor");
                        int bodyIndex = editor.Attributes.Select((quote, index) => (quote, index))
                            .Single(row => row.quote.Identity.Abbreviation == "BOD").index;
                        Control<Picker>(chooser, "sr5-career-attribute-picker").SelectedIndex = bodyIndex;
                        return (navigation, chooser);
                    }
                    void RequirePaid(WorkspaceStoredDocument saved)
                    {
                        var storedReceipt = saved.Document.AuxiliaryState.WorkspaceWizardReceipts!.Single();
                        Require(saved.ContentRevision == paidRevision && saved.SavedRevision == paidRevision
                            && storedReceipt.PreviousRevision == paidRevision - 1
                            && storedReceipt.CommittedRevision == paidRevision,
                            "The purchase must advance the adopted revision exactly once and be durably saved.");
                        Require(JsonSerializer.Serialize(storedReceipt.AttributeReceipt) == JsonSerializer.Serialize(receipt),
                            "The single saved attribute receipt must equal the displayed purchase.");
                        Require(storedReceipt.OwnerId == account.Owner.Capture().Owner.NormalizedValue,
                            "The single saved purchase belongs to a different owner.");
                        var character = XElement.Parse(saved.Document.Content);
                        var body = character.Element("attributes")!.Elements("attribute")
                            .Single(row => row.Element("name")?.Value == "BOD");
                        var expense = character.Element("expenses")!.Elements("expense").Single();
                        Require(character.Element("settings")?.Value == profileId
                            && (int)character.Element("karma")! == 88
                            && (int)body.Element("base")! == 0 && (int)body.Element("karma")! == 1
                            && Guid.Parse(expense.Element("guid")!.Value) == receipt.ExpenseId
                            && expense.Element("type")?.Value == "Karma" && (decimal)expense.Element("amount")! == -12m,
                            "The saved runner must contain Body 2, 88 Karma and exactly one matching 12-Karma expense.");
                    }

                    await using (var runtime = new NativeRewardRuntime(sources, governedConsequences: true,
                        linkedOwners: account.Owner, accountService: account.Account, preferenceStore: preferences,
                        retainedStateDirectory: state, retainedRuleSources: true))
                    {
                        await runtime.Coordinator.InitializeAsync();
                        await runtime.LoadRunnerAsync(importXml);
                        id = runtime.Id;
                        await CaptureNativeRunnerRulesAsync(runtime, id);
                        await runtime.Presenter.LoadAsync(id, default);
                        original = Export(runtime);
                        before = Saved(runtime);
                        baselineQuote = await BodyAsync(runtime);
                        Require(baselineQuote is { EffectiveValue: 1, TargetValue: 2, KarmaCost: 10, AvailableKarma: 100, CanAdvance: true },
                            "The real baseline quote must be Body 1 to 2 for 10 of 100 Karma.");
                    }

                    multiplier.Value = "6";
                    settings.Save(settingsPath);
                    // Reopen with a fresh real resolver, so cached source inputs cannot supply the amendment.
                    await using (var runtime = new NativeRewardRuntime(sources, governedConsequences: true,
                        linkedOwners: account.Owner, accountService: account.Account, preferenceStore: preferences,
                        retainedStateDirectory: state, retainedRuleSources: true))
                    {
                        await runtime.Coordinator.InitializeAsync();
                        await runtime.Presenter.LoadAsync(id, default);
                        Require(await BodyAsync(runtime) is { KarmaCost: 10 },
                            "Editing source inputs changed the retained baseline before an amendment was confirmed.");
                        var restore = new WorkspacePrivateRuleSourceClosureRestoreService(Store(runtime), Owners(runtime),
                            runtime.Services.GetRequiredService<ICharacterFileQueries>(), reviewLifetime: TimeSpan.FromMinutes(30));
                        using (var amend = restore.ReviewAuthoredUpdate(Owners(runtime).Capture(), original.Binding, runtime.SourceResolver))
                        {
                            Require(amend.UpdatePreview?.Calculated is not null,
                                "The real authored amendment did not produce a calculated review.");
                            Require(amend.UpdatePreview!.NewLocalRevision == checked(before.ContentRevision + 1),
                                "Adopting the amended branch must allocate a new local revision.");
                            Require(restore.Confirm(amend, true).Outcome == WorkspaceContinuationRestoreOutcome.Applied,
                                "The retained attribute multiplier amendment was not applied.");
                        }
                        var amended = Export(runtime);
                        retainedEnvironment = amended.Binding.CurrentEnvironmentDigest;
                        // Same-revision source adoption creates its own local revision.
                        // The subsequent purchase is a separate, single new revision.
                        var adopted = Saved(runtime);
                        Require(adopted.ContentRevision == checked(before.ContentRevision + 1)
                            && adopted.SavedRevision == adopted.ContentRevision
                            && amended.Binding.ContentRevision == adopted.ContentRevision
                            && retainedEnvironment != original.Binding.CurrentEnvironmentDigest
                            && adopted.Document.Content == before.Document.Content
                            && JsonSerializer.Serialize(adopted.Document.AuxiliaryState) == JsonSerializer.Serialize(before.Document.AuxiliaryState),
                            "The amendment must change retained rules while preserving original runner and receipt history.");
                        paidRevision = checked(adopted.ContentRevision + 1);
                        await runtime.Presenter.LoadAsync(id, default);
                        var quote = await BodyAsync(runtime);
                        Require(quote is { EffectiveValue: 1, TargetValue: 2, KarmaCost: 12, AvailableKarma: 100, CanAdvance: true }
                            && quote.RuleDigest != baselineQuote.RuleDigest, "The real amended quote must be Body 1 to 2 for 12 of 100 Karma.");

                        var (navigation, chooser) = await OpenRouteAsync(runtime);
                        Require(Control<Label>(chooser, "sr5-career-attribute-cost").Text == "Cost 12 Karma · available 100 · after 88"
                            && Control<Label>(chooser, "sr5-career-attribute-rating").Text == "Current 1 · after 2 · natural maximum 6"
                            && JsonSerializer.Serialize(Field<CharacterCareerAttributeAdvanceQuote>(chooser, "_selected")) == JsonSerializer.Serialize(quote),
                            "The actual Career chooser must display the exact amended Core quote and resulting balance.");
                        await ClickAsync(chooser, "sr5-career-attribute-review");
                        Require(navigation.Navigation.NavigationStack.Last() is Sr5CareerAttributeReviewPage,
                            "The actual attribute chooser did not issue its durable review.");
                        var review = (Sr5CareerAttributeReviewPage)navigation.Navigation.NavigationStack.Last();
                        await AppearAsync(review);
                        var draft = Field<Sr5CareerAttributeDraft>(review, "_draft");
                        Require(JsonSerializer.Serialize(draft.Quote) == JsonSerializer.Serialize(quote),
                            "The durable review changed the exact Core quote.");
                        var apply = Control<Button>(review, "sr5-career-attribute-apply");
                        Require(apply.IsEnabled, "The actual reviewed attribute purchase cannot be confirmed.");
                        // Exercise the shipping button's double-tap guard, forwarding both events to the real handler.
                        await ui.BeginAsyncVoid(() =>
                        {
                            ((IButtonController)apply).SendClicked();
                            ((IButtonController)apply).SendClicked();
                        });
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                        Require(navigation.Navigation.NavigationStack.OfType<Sr5CareerAttributeReceiptPage>().Count() == 1,
                            "The attribute route must issue exactly one real receipt page.");
                        var receiptPage = navigation.Navigation.NavigationStack.OfType<Sr5CareerAttributeReceiptPage>().Single();
                        receipt = Field<CharacterCareerAttributeAdvanceReceipt>(receiptPage, "_receipt");
                        Require(CharacterCareerAttributeAdvanceRules.IsCoherent(receipt)
                            && receipt.Identity == quote.Identity && receipt.ExpenseId == draft.Plan.ExpenseId
                            && receipt.CharacterKarmaBefore == 100 && receipt.CharacterKarmaAfter == 88
                            && receipt.ExpenseAmount == -12 && receipt.RuleDigest == quote.RuleDigest
                            && receipt.SourceRevision == quote.SourceRevision && receipt.LogicalRevision == quote.LogicalRevision,
                            "The actual purchase did not retain the exact 12-Karma Core receipt.");
                        RequirePaid(Saved(runtime));
                        nextQuote = await BodyAsync(runtime);
                        Require(nextQuote is { EffectiveValue: 2, TargetValue: 3, KarmaCost: 18, AvailableKarma: 88, CanAdvance: true },
                            "The paid runner must retain multiplier six for the next exact Core quote.");
                        // The purchase binds a new revision and XML digest. Its rule
                        // inputs must match the adopted ones. Compare the entire new
                        // private closure when reopening that exact revision.
                        var paid = Export(runtime);
                        Require(paid.Binding.ContentRevision == paidRevision && paid.Binding.SavedRevision == paidRevision
                            && paid.Binding.CurrentEnvironmentDigest != retainedEnvironment,
                            "The purchase did not bind the new revision and content.");
                        Require(SourceIdentity(paid) == SourceIdentity(amended),
                            "The purchase changed the adopted source identities.");
                        retainedEnvironment = paid.Binding.CurrentEnvironmentDigest!;
                        paidBytes = paid.ExportPrivateBytes();
                        foreach (var page in navigation.Navigation.NavigationStack.Reverse())
                            IssuedPageLifecycle((NativePageBase)page, "OnDisappearing");
                        window.Page = new ContentPage();
                    }

                    // Offline devices still have their bundled catalogs, including
                    // Life Modules. Remove the entire edited source tree and use
                    // the unmodified stock profile, whose price would be 15.
                    Directory.Delete(sources, recursive: true);
                    var stock = XDocument.Load(Path.Combine(baseline, "data", "settings-all-sources.xml"));
                    Require((int)stock.Descendants("setting").Single(row => row.Element("id")?.Value == profileId)
                        .Element("karmacost")!.Element("karmaattribute")! == 5,
                        "The bundled fallback must not contain the amendment.");
                    int requests = account.Requests;
                    await using (var reopened = new NativeRewardRuntime(baseline, governedConsequences: true,
                        linkedOwners: account.Owner, accountService: account.Account, preferenceStore: preferences,
                        retainedStateDirectory: state, retainedRuleSources: true))
                    {
                        await reopened.Coordinator.InitializeAsync();
                        await reopened.Presenter.LoadAsync(id, default);
                        var retained = Export(reopened);
                        Require(!Directory.Exists(sources), "Offline reopen recreated the deleted amendments.");
                        Require(retained.Binding.CurrentEnvironmentDigest == retainedEnvironment,
                            "Offline reopen changed the exact paid environment.");
                        Require(paidBytes.SequenceEqual(retained.ExportPrivateBytes()),
                            "Offline reopen changed the exact paid closure.");
                        RequirePaid(Saved(reopened));
                        var reopenedQuote = await BodyAsync(reopened);
                        Require(JsonSerializer.Serialize(reopenedQuote) == JsonSerializer.Serialize(nextQuote),
                            "Offline reopen did not reproduce the exact amended Core quote and source binding.");
                        var (navigation, chooser) = await OpenRouteAsync(reopened, recoverPaid: true);
                        Require(Control<Label>(chooser, "sr5-career-attribute-cost").Text == "Cost 18 Karma · available 88 · after 70",
                            "The actual offline Career route did not display the retained amended quote.");
                        RequirePaid(Saved(reopened));
                        Require(requests == account.Requests && !Directory.Exists(sources),
                            "Offline Career issued an account request or recreated deleted amendments.");
                        Require(paidBytes.SequenceEqual(Export(reopened).ExportPrivateBytes()),
                            "Offline Career reads changed retained source bytes or repeated the purchase.");
                        foreach (var page in navigation.Navigation.NavigationStack.Reverse())
                            IssuedPageLifecycle((NativePageBase)page, "OnDisappearing");
                        window.Page = new ContentPage();
                    }
                    Console.WriteLine("PASS managed SR5 Career Advance Attribute: retained 5-to-6 amendment, Core 12, one purchase, 88 Karma, exact offline reopen.");
                }
                finally
                {
                    Application.Current = previousApp;
                    CultureInfo.CurrentUICulture = previousCulture;
                }
            });
        }
        finally { root.Delete(recursive: true); }
    }
}
