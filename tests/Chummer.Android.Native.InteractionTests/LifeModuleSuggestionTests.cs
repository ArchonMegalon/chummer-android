using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.LifeModules;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.OriginBooks;
using Chummer.Run.Contracts.Community;
using Microsoft.Maui.Controls;
using System.Reflection;

internal static class LifeModuleSuggestionTests
{
    internal static AndroidLifeModuleSuggestionInput Input(string prompt = "city")
    {
        var context = new LifeModuleSuggestionContext("sr5", 2075, "en-US", "city", "Anarchist city",
            [new("city-fact", "city", "City: Berlin", "accepted-1", ["source#city"], new('a', 64))], ["city-fact"]);
        return new(new("runner", 7, "choice", prompt, new('b', 64), new('c', 64), new('d', 64),
            LifeModuleSuggestionIdentity.ContextDigest(context)), context, new('e', 64));
    }
    internal static LifeModuleSuggestionResponse Response(AndroidLifeModuleSuggestionInput input, string status = "completed")
        => new(LifeModuleSuggestionIdentity.ResponseSchema, input.Binding, status,
            input.Context.LocationFactIds.Length == 0 ? "location-missing" : "installation-supplied-location",
            status == "completed" ? [new("Berlin", "An established place."), new("Hamburg", "A nearby large city."), new("Bremen", "Another possibility.")] : [],
            status == "context-needed" ? "unknown" : status is "not-requested" or "provider-not-ready" ? "not-admitted" : "admitted");
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static void RunConsentStore9734()
    {
        string directory = Path.Combine(Path.GetTempPath(), "life-consent-" + Guid.NewGuid().ToString("N"));
        string account = new('a', 64), other = new('b', 64), key = new('c', 64), scope = new('d', 64), changed = new('e', 64);
        try
        {
            var store = new LifeModuleSuggestionConsentStore(directory);
            Check(store.BindAccount(account), "Initial consent account bind failed.");
            LifeModuleSuggestionConsentStore.Grant? Read(string binding, bool acknowledge = false)
            {
                Check(store.TryResolve(account, key, binding, store.CaptureIntent(account, key), acknowledge, true, out var grant),
                    "Synchronous consent intent unexpectedly changed.");
                return grant;
            }
            LifeModuleSuggestionConsentStore.Grant Grant(string binding) => Read(binding, true)
                ?? throw new InvalidOperationException("Explicit acknowledgement was not saved.");
            Check(Read(scope) is null, "Absent acknowledgement was inferred.");
            var first = Grant(scope);
            store = new(directory); Check(store.BindAccount(account), "Cold bind failed.");
            Check(Read(scope) == first, "Exact reconstructed grant identity was lost.");
            Check(Read(changed) is null && Read(scope) is null, "Changed source/revision revived old consent.");
            var newer = Grant(changed);
            Check(!store.Matches(account, key, scope, first) && store.Matches(account, key, changed, newer),
                "Late old transport invalidated newer consent.");
            var delayedIntent = store.CaptureIntent(account, key);
            store.Revoke(account, key);
            store = new(directory); Check(store.BindAccount(account), "Revoked cold bind failed.");
            Check(Read(changed) is null && !store.TryResolve(account, key, changed, delayedIntent, true, true, out _),
                "Durable revocation tombstone accepted an earlier intent.");
            var regranted = Grant(changed);
            Check(regranted.Id != newer.Id && regranted.Revision > newer.Revision
                && !store.Matches(account, key, changed, newer) && store.Matches(account, key, changed, regranted),
                "Same-binding revoke/regrant revived an old continuation.");
            store.BindAccount(other); store.BindAccount(account);
            Check(Read(scope) is null, "Account away/back revived acknowledgement.");
            Grant(scope); store.BindAccount(null); store.BindAccount(account);
            Check(Read(scope) is null, "Unlink revived acknowledgement.");
            var beforeFailure = Grant(scope);
            string file = Path.Combine(directory, "life-module-suggestion-consent-v1.json");
            Directory.CreateDirectory(file + ".pending"); // Deterministic write failure, including under root.
            bool failed = false;
            try { store.Revoke(account, key); }
            catch (Exception error) when (LifeModuleSuggestionConsentStore.StorageFailure(error)) { failed = true; }
            Check(failed && !store.Matches(account, key, scope, beforeFailure), "Failed revoke retained process authority.");
            Directory.Delete(file + ".pending");
            Check(!store.Matches(account, key, scope, beforeFailure), "Removing the I/O fault silently restored consent.");
            store.Revoke(account, key); // Explicit reconciliation drops all unresolved grants.
            Check(Read(scope) is null, "Reconciliation restored an uncertain grant.");
            Grant(scope);
            File.WriteAllText(file, File.ReadAllText(file).Replace(LifeModuleSuggestionConsentStore.DisclosureVersion, "old-disclosure"));
            store = new(directory); store.BindAccount(account);
            Check(Read(scope) is null, "Old disclosure authorized sharing.");
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { version = 1,
                disclosure = LifeModuleSuggestionConsentStore.DisclosureVersion, account,
                entries = new[] { new { key, binding = scope } } }));
            store = new(directory); Check(store.BindAccount(account) && Read(scope) is null,
                "Legacy entry without grant identity was implicitly upgraded.");
            var beforeCorruption = Grant(scope);
            File.WriteAllText(file, "{broken");
            Check(!store.BindAccount(null) && !store.Matches(account, key, scope, beforeCorruption),
                "Corrupt account invalidation retained suggestion authority.");
            Check(store.BindAccount(account) && Read(scope) is null, "Account reconciliation resurrected corrupt consent.");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    public static async Task RunAsync()
    {
        RunConsentStore9734();
        var input = Input();
        Check(AndroidLifeModuleSuggestions.Matches(Response(input), input), "Exact response refused.");
        foreach (var binding in new[] { input.Binding with { WorkspaceId = "foreign" }, input.Binding with { WorkspaceRevision = 8 },
            input.Binding with { PromptId = "different" }, input.Binding with { CheckpointDigest = new('f', 64) },
            input.Binding with { DecisionDigest = new('f', 64) }, input.Binding with { ContextDigest = new('f', 64) },
            input.Binding with { SourceDigest = new('f', 64) }, input.Binding with { DecisionId = "foreign" } })
            Check(!AndroidLifeModuleSuggestions.Matches(Response(input) with { Binding = binding }, input), "Foreign binding admitted.");
        foreach (string bad in new[] { "Custom", "Custom · eigene Angabe", "https://example.invalid", "<b>City</b>", "City\nName", "City\u202e", "City\ud800", new string('a', 121) })
            Check(!AndroidLifeModuleSuggestions.Matches(Response(input) with { Suggestions =
                [new(bad, ""), new("Hamburg", ""), new("Bremen", "")] }, input), "Unsafe display answer admitted.");
        Check(!AndroidLifeModuleSuggestions.Matches(Response(input) with { Suggestions =
            [new("Berlin", ""), new("berlin", ""), new("Bremen", "")] }, input), "Duplicate answers admitted.");
        Check(!AndroidLifeModuleSuggestions.Matches(Response(input, "not-requested") with { Suggestions = Response(input).Suggestions }, input),
            "Non-completed response displayed choices.");
        var captured = AndroidLifeModuleSuggestions.Capture(input);
        input.Context.Facts[0].SourceAnchorIds[0] = "caller-mutated";
        Check(captured.Context.Facts[0].SourceAnchorIds[0] == "source#city", "Mutable context escaped capture.");
        input = Input();
        var missingContext = input.Context with { Facts = [], LocationFactIds = [] };
        var missing = input with { Context = missingContext,
            Binding = input.Binding with { ContextDigest = LifeModuleSuggestionIdentity.ContextDigest(missingContext) } };
        Check(AndroidLifeModuleSuggestions.Matches(Response(missing, "context-needed"), missing)
            && !AndroidLifeModuleSuggestions.Matches(Response(missing), missing), "Missing geography became a known location.");

        string directory = Path.Combine(Path.GetTempPath(), "life-suggestions-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LifeModuleSuggestionFenceStore(directory);
            string scope = new('a', 64), binding = new('b', 64);
            int reads = 0, requests = 0;
            Task<AndroidLifeModuleSuggestionResult> Send(bool create)
            {
                if (create) { requests++; throw new HttpRequestException("Synthetic unknown outcome."); }
                reads++; return Task.FromResult(new AndroidLifeModuleSuggestionResult("not-requested", Response(input, "not-requested")));
            }
            var none = await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, false, false, false, () => true, Send);
            await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, true, true, false, () => true, Send);
            Check(reads == 0 && requests == 0 && none.Status == "not-requested", "Unconsented reopen dispatched.");
            var unknown = await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, true, true, true, () => true, Send);
            Check(unknown.Admitted && unknown.Status == "outcome-unknown" && reads == 1 && requests == 1, "Explicit request did not read then fence/send once.");
            // New instance represents process reconstruction; misleading absence
            // after an unknown outcome never becomes generation permission.
            store = new LifeModuleSuggestionFenceStore(directory);
            await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, true, true, true, () => true, Send);
            await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, false, false, false, () => true, Send);
            Check(reads == 3 && requests == 1, "Cold reopen or repeat click replayed generation.");
            var conflict = await LifeModuleSuggestionProtocol.RunAsync(store, scope, new('c', 64), true, true, true, () => true, Send);
            Check(conflict.Status == "conflict" && reads == 3 && requests == 1, "Changed seed/context reused a scope.");

            bool current = true;
            var late = await LifeModuleSuggestionProtocol.RunAsync(store, new('d', 64), binding, true, true, true, () => current,
                _ => { current = false; return Task.FromResult(new AndroidLifeModuleSuggestionResult("completed", Response(input))); });
            Check(late.Status == "stale" && late.Response is null, "Late owner/workspace response displayed.");
            current = true;
            var cached = await LifeModuleSuggestionProtocol.RunAsync(store, new('e', 64), binding, true, true, true, () => current,
                create => { Check(!create, "Remote cache was regenerated."); return Task.FromResult(new AndroidLifeModuleSuggestionResult("completed", Response(input))); });
            Check(cached.Admitted && cached.Status == "completed", "Remote cache was not retained for status reuse.");
            var contextNeeded = await LifeModuleSuggestionProtocol.RunAsync(store, new('2', 64), binding,
                true, true, true, () => true, create => { Check(!create, "Missing context dispatched.");
                    return Task.FromResult(new AndroidLifeModuleSuggestionResult("context-needed", Response(missing, "context-needed"))); });
            Check(!contextNeeded.Admitted && store.Read(new('2', 64), binding) == SuggestionFenceState.Absent,
                "A context-needed observation created a fence.");
            string unavailableScope = new('f', 64);
            int unavailableSends = 0;
            var unavailable = await LifeModuleSuggestionProtocol.RunAsync(store, unavailableScope, binding,
                true, true, true, () => true, create =>
                {
                    Check(!create, "Provider-not-ready dispatched a request."); unavailableSends++;
                    return Task.FromResult(new AndroidLifeModuleSuggestionResult("provider-not-ready", Response(input, "provider-not-ready")));
                });
            Check(!unavailable.Admitted && store.Read(unavailableScope, binding) == SuggestionFenceState.Absent,
                "Known pre-admission outage consumed the question.");
            int firstRequest = 0;
            var race = await LifeModuleSuggestionProtocol.RunAsync(store, unavailableScope, binding,
                true, true, true, () => true, create =>
                {
                    if (create) firstRequest++;
                    string status = create ? "admitted-not-started" : "not-requested";
                    return Task.FromResult(new AndroidLifeModuleSuggestionResult(status, Response(input, status)));
                });
            Check(race.Admitted && firstRequest == 1 && unavailableSends == 1, "Readiness race lost admission.");
            store = new LifeModuleSuggestionFenceStore(directory);
            int resumes = 0;
            Task<AndroidLifeModuleSuggestionResult> Recover(bool create)
            {
                if (create) resumes++;
                string status = create ? "completed" : "admitted-not-started";
                return Task.FromResult(new AndroidLifeModuleSuggestionResult(status, Response(input, status)));
            }
            await LifeModuleSuggestionProtocol.RunAsync(store, unavailableScope, binding, false, false, false, () => true, Recover);
            Check(resumes == 0, "Status/reopen started recovery automatically.");
            var resumed = await LifeModuleSuggestionProtocol.RunAsync(store, unavailableScope, binding,
                false, false, false, () => true, Recover, explicitRecovery: true);
            Check(resumed.Status == "completed" && resumes == 1 && store.Read(unavailableScope, binding) == SuggestionFenceState.Admitted,
                "Explicit recovery did not retain its original fence.");
            foreach (string ambiguous in new[] { "not-requested", "not-dispatched", "outcome-unknown", "unavailable", "provider-not-ready" })
                await LifeModuleSuggestionProtocol.RunAsync(store, unavailableScope, binding, true, true, true, () => true,
                    create => { Check(!create, "Ambiguous status authorized recovery.");
                        return Task.FromResult(new AndroidLifeModuleSuggestionResult(ambiguous, Response(input, ambiguous))); }, true);
            await LifeModuleSuggestionProtocol.RunAsync(store, new('1', 64), binding, true, true, true, () => true,
                _ => Task.FromResult(new AndroidLifeModuleSuggestionResult("unauthorized")));
            Check(store.Read(new('1', 64), binding) == SuggestionFenceState.Absent,
                "Permission denial consumed an unused question.");
            var corruptPath = Path.Combine(directory, "life-module-suggestion-fences-v1.json");
            File.WriteAllText(corruptPath, "{broken");
            bool refused = false;
            try { await LifeModuleSuggestionProtocol.RunAsync(store, scope, binding, true, true, true, () => true, Send); }
            catch (System.Text.Json.JsonException) { refused = true; }
            Check(refused && requests == 1, "Corrupt inventory authorized replay.");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }

        var choices = new OriginSuggestionChoices([], null); choices.Initialize();
        choices.Receive(["Berlin", "Hamburg", "Bremen"]);
        Check(choices.CustomIndex == 3 && choices.SelectedIndex == -1 && choices.Answer is null, "Receipt selected an answer.");
        choices.Select(1); Check(choices.Answer == "Hamburg", "Explicit selection did not preserve exact answer.");
        choices.Select(choices.CustomIndex); Check(choices.Answer is null, "Custom inherited a suggestion.");
        choices.Edit("My exact city"); choices.Select(0); choices.Select(choices.CustomIndex);
        Check(choices.Answer == "My exact city", "Custom draft was lost.");
        choices.Receive(["Kiel", "Bonn", "Essen"]);
        Check(choices.Answer == "My exact city" && choices.SelectedIndex == choices.CustomIndex, "New cache changed an explicit answer.");
        foreach (string locale in new[] { "en-US", "de-DE", "es-ES" })
        {
            var copy = AndroidSurfaceStrings.Resolve(locale);
            Check(copy["Origin.SuggestionsRequest"].Length > 0 && copy["Origin.SuggestionsUnknown"].Length > 0,
                "Missing localized suggestion controls.");
        }
        Console.WriteLine("PASS suggestion bindings, text validation, consent, durable no-replay, late state and explicit Custom-last choice policy.");
    }
}

internal static partial class OriginDossierBookRuntimeTests
{
    public static async Task RunSuggestionUi9694Async(string contentRoot)
    {
        await RunSuggestionStop9738Async(contentRoot);
        var catalog = new XmlLifeModulesCatalogService(Path.Combine(contentRoot, "data", "lifemodules.xml"));
        var question = catalog.GetOptionProjections().SelectMany(m => m.FollowUps).First(p => p.Label == "Vehicle Models");
        var authority = new DecisionAuthority(3);
        authority.Current = authority.Current with { LegalChoices = [authority.Current.LegalChoices.Single() with { FollowUps = [question] }] };
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var checkpoint = interaction.Start("workspace-1").Value!;
        var opened = new OriginDossierLifeModulePhoneResult(LifeModuleOriginDossierOutcomes.Success,
            OriginDossierLifeModuleInteractionProjector.Project(checkpoint), [],
            LifeModuleBudget: new(Chummer.Contracts.Characters.CharacterCreationBudgetIds.LifeModules, "Karma", 750, 0, 750, true, [], "karma"),
            FoundationSnapshotDigest: "sha256:" + Digest("foundation"), BoundContentDigest: checkpoint.BoundContentDigest,
            BoundSourceDigest: checkpoint.BoundSourceDigest, BoundMechanicsSnapshotDigest: checkpoint.BoundMechanicsSnapshotDigest,
            StoryCheckpoint: checkpoint);
        var proxy = new SuggestionUiAccount();
        IAndroidLifeModuleSuggestionTransport account = proxy;
        bool current = true;
        int requested = 0, previews = 0;
        IReadOnlyDictionary<string, string>? reviewed = null;
        // UI fixture only; production obtains this DTO from the bound reader.
        var admittedCatalog = new CharacterCreationLifeModuleCatalogProjection(
            new CharacterCreationFoundationBinding(new CharacterWorkspaceId(checkpoint.WorkspaceId),
                checkpoint.WorkspaceRevision, 0, checkpoint.BoundContentDigest, "fixture-content",
                checkpoint.BoundSourceDigest, "fixture-source", true, []),
            opened.FoundationSnapshotDigest!, catalog.GetAuthority().RawXmlDigest,
            Digest("environment"), catalog.GetOptionProjections());
        string environment = admittedCatalog.EnvironmentDigest;
        var session = new OriginLifeModuleSuggestionSession(account, TestOwner, 2075,
            _ => current && environment == admittedCatalog.EnvironmentDigest, admittedCatalog);
        proxy.Handler = args =>
        {
            var input = (AndroidLifeModuleSuggestionInput)args[1]!;
            bool request = (bool)args[2]!;
            if (request) requested++;
            return Task.FromResult(new AndroidLifeModuleSuggestionResult(request ? "completed" : "not-requested",
                request ? LifeModuleSuggestionTests.Response(input) with { Suggestions =
                    [new("Exact original answer", "Context one"), new("Second answer", "Context two"), new("Third answer", "Context three")] } : null, request));
        };
        using var ui = new AfterRunAuthorityHarness.IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            OriginDossierLifeModuleDecisionPage Page() => new(opened, "en-US",
                (_, answers) => { previews++; reviewed = answers; return Task.FromResult<OriginDossierLifeModulePhoneResult?>(null); },
                (_, _) => throw new InvalidOperationException("Suggestions must never confirm."), languageCatalog: catalog, lifeSuggestions: session);
            var page = Page();
            Button Button(string id) => Elements(page).OfType<Button>().Single(b => b.AutomationId == id);
            Task Click(string id) => ui.BeginAsyncVoid(() => ((IButtonController)Button(id)).SendClicked());
            await Click("origin-life-choice-0");
            var picker = Elements(page).OfType<Picker>().Single(p => p.AutomationId == "origin-life-answer-suggestions-" + question.PromptId);
            var entry = Elements(page).OfType<Entry>().Single(e => e.AutomationId == "origin-life-answer-" + question.PromptId);
            Task Refresh() => ((Func<Task>)typeof(OriginDossierLifeModuleDecisionPage)
                .GetField("_refreshStorySuggestions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!)();
            await Refresh();
            var requestButton = Button("origin-life-suggestions-story-allow");
            Require(requestButton.IsVisible && requested == 0 && picker.SelectedIndex == -1,
                "UI sent facts before story acknowledgement or auto-selected an example.");
            Require(!Elements(page).OfType<CheckBox>().Any(c => c.AutomationId?.StartsWith("origin-life-suggestions-", StringComparison.Ordinal) == true),
                "Per-question consent checkboxes returned.");
            await Click(requestButton.AutomationId!);
            Require(requested == 1 && previews == 0 && picker.SelectedIndex == -1 && string.IsNullOrEmpty(entry.Text)
                && picker.Items.Count == 4 && picker.Items.Last() == AndroidSurfaceStrings.Resolve("en-US")["Origin.SetupCustom"],
                "Response auto-applied an answer or moved Custom.");
            picker.SelectedIndex = 0;
            Require(entry.Text == "Exact original answer" && !entry.IsVisible && previews == 0,
                "Explicit suggestion selection changed the source value or prepared without review.");
            await Click("origin-life-review-answers");
            Require(previews == 1 && reviewed![question.PromptId] == "Exact original answer", "Preview received an index or translated value.");
            picker.SelectedIndex = picker.Items.Count - 1;
            Require(entry.IsVisible && string.IsNullOrEmpty(entry.Text), "Custom retained a remote suggestion.");
            entry.Text = "My own exact answer";
            picker.SelectedIndex = 1; picker.SelectedIndex = picker.Items.Count - 1;
            Require(entry.Text == "My own exact answer", "Explicit custom draft was lost.");

            var customLabel = Elements(page).OfType<Label>().Single(l => l.AutomationId == "origin-life-answer-custom-label-" + question.PromptId);
            Require(customLabel.IsVisible && customLabel.Text.Contains(AndroidSurfaceStrings.Resolve("en-US")["Origin.SetupCustom"], StringComparison.Ordinal),
                "Custom text has no visible label.");
            ((IButtonController)Button("origin-life-suggestions-story-details")).SendClicked();
            await Click("origin-life-suggestions-story-revoke");
            Require(Button("origin-life-suggestions-story-allow").IsVisible && entry.Text == "My own exact answer"
                && !picker.Items.Contains("Exact original answer"), "Revocation retained remote choices or lost the user's answer.");
            await Click("origin-life-suggestions-story-allow");

            page = Page(); await Click("origin-life-choice-0");
            await Refresh();
            Require(!Button("origin-life-suggestions-story-allow").IsVisible,
                "Valid story consent was requested again on reopen.");
            proxy.Handler = _ => Task.FromResult(new AndroidLifeModuleSuggestionResult("completed"));
            await Refresh();
            Require(Elements(page).OfType<Label>().Single(l => l.AutomationId == "origin-life-suggestion-status-" + question.PromptId).Text
                != AndroidSurfaceStrings.Resolve("en-US")["Origin.SuggestionsReady"],
                "A status without validated backend answers labelled built-in examples as AI output.");
            async Task<AndroidLifeModuleSuggestionResult> ChangedEnvironment(object?[] args)
            {
                await Task.Yield();
                environment = Digest("changed-environment");
                return new("completed", LifeModuleSuggestionTests.Response((AndroidLifeModuleSuggestionInput)args[1]!), true);
            }
            proxy.Handler = args => ChangedEnvironment(args);
            await Refresh();
            Require(!Elements(page).OfType<Picker>().SelectMany(p => p.Items).Contains("Berlin"),
                "Late changed-environment suggestions reached UI.");
            environment = admittedCatalog.EnvironmentDigest;
            proxy.Handler = args =>
            {
                current = false; // account/workspace changed during the read
                return Task.FromResult(new AndroidLifeModuleSuggestionResult("completed",
                    LifeModuleSuggestionTests.Response((AndroidLifeModuleSuggestionInput)args[1]!), true));
            };
            await Refresh();
            Require(!Elements(page).OfType<Picker>().SelectMany(p => p.Items).Contains("Berlin"), "Late foreign suggestions reached UI.");
            ui.AssertHealthy();
        });
        Console.WriteLine("PASS suggestion UI consent, explicit selection, Custom-last draft retention, exact preview value and late response refusal.");
    }

    private static async Task RunSuggestionStop9738Async(string contentRoot)
    {
        var catalog = new XmlLifeModulesCatalogService(Path.Combine(contentRoot, "data", "lifemodules.xml"));
        var prompts = catalog.GetOptionProjections().SelectMany(m => m.FollowUps).ToArray();
        var question = prompts.First(p => p.Label == "Vehicle Models");
        var second = prompts.First(p => p.PromptId != question.PromptId && p.InputKind == "text" && p.Options.Count == 0);
        var authority = new DecisionAuthority(3);
        authority.Current = authority.Current with { LegalChoices = [authority.Current.LegalChoices.Single() with { FollowUps = [question, second] }] };
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var checkpoint = interaction.Start("workspace-1").Value!;
        var opened = new OriginDossierLifeModulePhoneResult(LifeModuleOriginDossierOutcomes.Success,
            OriginDossierLifeModuleInteractionProjector.Project(checkpoint), [],
            LifeModuleBudget: new(Chummer.Contracts.Characters.CharacterCreationBudgetIds.LifeModules, "Karma", 750, 0, 750, true, [], "karma"),
            FoundationSnapshotDigest: "sha256:" + Digest("foundation"), BoundContentDigest: checkpoint.BoundContentDigest,
            BoundSourceDigest: checkpoint.BoundSourceDigest, BoundMechanicsSnapshotDigest: checkpoint.BoundMechanicsSnapshotDigest,
            StoryCheckpoint: checkpoint);
        var proxy = new SuggestionUiAccount();
        // UI fixture only; production obtains this DTO from the bound reader.
        var admittedCatalog = new CharacterCreationLifeModuleCatalogProjection(
            new CharacterCreationFoundationBinding(new CharacterWorkspaceId(checkpoint.WorkspaceId),
                checkpoint.WorkspaceRevision, 0, checkpoint.BoundContentDigest, "fixture-content",
                checkpoint.BoundSourceDigest, "fixture-source", true, []),
            opened.FoundationSnapshotDigest!, catalog.GetAuthority().RawXmlDigest, Digest("environment"),
            catalog.GetOptionProjections());
        var session = new OriginLifeModuleSuggestionSession(proxy, TestOwner, 2075, _ => true, admittedCatalog);
        int requests = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool hold = false;
        proxy.Handler = args => Reply((AndroidLifeModuleSuggestionInput)args[1]!);
        async Task<AndroidLifeModuleSuggestionResult> Reply(AndroidLifeModuleSuggestionInput input)
        {
            requests++;
            if (hold) { started.TrySetResult(); await release.Task; }
            return new("completed", LifeModuleSuggestionTests.Response(input) with { Suggestions =
                [new("Late remote choice", "One"), new("Second remote choice", "Two"), new("Third remote choice", "Three")] }, true);
        }
        using var ui = new AfterRunAuthorityHarness.IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            OriginDossierLifeModuleDecisionPage Page() => new(opened, "en-US",
                (_, _) => throw new InvalidOperationException("Suggestions must not preview."),
                (_, _) => throw new InvalidOperationException("Suggestions must not confirm."), languageCatalog: catalog, lifeSuggestions: session);
            var page = Page();
            Button Button(string id) => Elements(page).OfType<Button>().Single(b => b.AutomationId == id);
            Task Click(string id) => ui.BeginAsyncVoid(() => ((IButtonController)Button(id)).SendClicked());
            Task Refresh() => ((Func<Task>)typeof(OriginDossierLifeModuleDecisionPage)
                .GetField("_refreshStorySuggestions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!)();
            await Click("origin-life-choice-0"); await Refresh();
            await Click("origin-life-suggestions-story-allow");
            Require(requests == 2, "SETUP: both question loads must participate in the automatic queue.");
            requests = 0; hold = true;
            Task pending = Refresh(); // Task entry keeps the existing async-void harness available for Stop.
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                ((IButtonController)Button("origin-life-suggestions-story-details")).SendClicked();
                var stop = Button("origin-life-suggestions-story-revoke");
                Require(stop.IsVisible && stop.IsEnabled, "Local stop was disabled during an automatic request.");
                await Click(stop.AutomationId!);
                Require(proxy.RevokeCalls == 1 && !Elements(page).OfType<Picker>().SelectMany(p => p.Items).Contains("Late remote choice"),
                    "Local stop did not revoke/clear immediately.");
            }
            finally { release.TrySetResult(); }
            await pending;
            Require(requests == 1 && !Elements(page).OfType<Picker>().SelectMany(p => p.Items).Contains("Late remote choice"),
                "Stopped refresh displayed late output or dispatched the next queued question.");
            hold = false;
            await Click("origin-life-suggestions-story-allow");
            proxy.PreferenceUnavailable = true;
            page = Page(); await Click("origin-life-choice-0"); await Refresh();
            ((IButtonController)Button("origin-life-suggestions-story-details")).SendClicked();
            Require(Button("origin-life-suggestions-story-revoke").IsVisible && Button("origin-life-suggestions-story-revoke").IsEnabled,
                "Offline preference read hid the persisted consent's local stop.");
            int before = requests;
            await Click("origin-life-suggestions-story-revoke");
            Require(proxy.RevokeCalls == 2, "Offline stop did not reach local revocation.");
            proxy.PreferenceUnavailable = false;
            await Refresh();
            Require(requests == before && Button("origin-life-suggestions-story-allow").IsVisible,
                "Connectivity recovery silently restored revoked sharing.");

            await Click("origin-life-suggestions-story-allow");
            proxy.FailRevoke = true;
            before = requests;
            await Click("origin-life-suggestions-story-revoke");
            Require(Button("origin-life-suggestions-story-revoke").IsEnabled && !Button("origin-life-suggestions-story-allow").IsVisible
                && Elements(page).OfType<Label>().Single(l => l.AutomationId == "origin-life-suggestions-story-state").Text
                    == AndroidSurfaceStrings.Resolve("en-US")["Origin.SuggestionsConsentUnresolved"],
                "Failed local save claimed success or removed the retry control.");
            await Refresh();
            Require(requests == before, "Unresolved local stop allowed another automatic request.");
            proxy.FailRevoke = false;
            await Click("origin-life-suggestions-story-revoke");
            Require(Button("origin-life-suggestions-story-allow").IsVisible, "Explicit local stop retry could not reconcile.");
            ui.AssertHealthy();
        });
    }

    public sealed class SuggestionUiAccount : IAndroidLifeModuleSuggestionTransport, IAndroidLifeModuleSuggestionConsentTransport
    {
        internal Func<object?[], object?> Handler = _ => throw new InvalidOperationException("Unconfigured test account.");
        private bool _consent;
        internal bool PreferenceUnavailable, FailRevoke;
        internal int RevokeCalls;
        public Task<AndroidLifeModuleSuggestionConsentResult> LifeModuleSuggestionConsentAsync(
            Chummer.Application.Owners.OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
            bool? acknowledged, Func<bool> current)
        {
            if (!current()) return Task.FromResult(new AndroidLifeModuleSuggestionConsentResult("stale"));
            if (acknowledged == false)
            {
                RevokeCalls++;
                if (FailRevoke) return Task.FromResult(new AndroidLifeModuleSuggestionConsentResult("consent-storage-unavailable"));
            }
            else if (PreferenceUnavailable) return Task.FromResult(new AndroidLifeModuleSuggestionConsentResult("unavailable"));
            if (acknowledged is { } value) _consent = value;
            return Task.FromResult(new AndroidLifeModuleSuggestionConsentResult(_consent ? "ready" : "consent-required", _consent));
        }
        public Task<AndroidLifeModuleSuggestionResult> PreparedLifeModuleSuggestionsAsync(
            Chummer.Application.Owners.OwnerContextStamp owner, AndroidLifeModuleSuggestionConsentScope scope,
            AndroidLifeModuleSuggestionInput input, Func<bool> current, bool explicitRecovery = false)
            => !_consent || !current() ? Task.FromResult(new AndroidLifeModuleSuggestionResult("consent-required"))
                : LifeModuleSuggestionsAsync(owner, input, !explicitRecovery, true, true, current, explicitRecovery: explicitRecovery);
        public Task<AndroidLifeModuleSuggestionResult> LifeModuleSuggestionsAsync(
            Chummer.Application.Owners.OwnerContextStamp owner, AndroidLifeModuleSuggestionInput input,
            bool request, bool aiConsent, bool externalConsent, Func<bool> current,
            CancellationToken cancellationToken = default, bool explicitRecovery = false)
            => (Task<AndroidLifeModuleSuggestionResult>)Handler([owner, input, request, aiConsent, externalConsent, current])!;
    }

    public static async Task RunSuggestionAcceptedTurn9714Async(string contentRoot)
    {
        var catalog = new XmlLifeModulesCatalogService(Path.Combine(contentRoot, "data", "lifemodules.xml"));
        var question = catalog.GetOptionProjections().SelectMany(m => m.FollowUps).First(p => p.Label == "Vehicle Models");
        var authority = new DecisionAuthority(3);
        authority.Current = authority.Current with { LegalChoices = [authority.Current.LegalChoices.Single() with { FollowUps = [question] }] };
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var initial = interaction.Start("workspace-1").Value!;
        var choice = initial.Projection.CurrentTurn.LegalChoices.Single();
        AndroidLifeModuleSuggestionInput Project(LifeModuleOriginDossierDraftCheckpoint c) =>
            OriginLifeModuleSuggestionProjection.Create(c, OriginDossierLifeModuleInteractionProjector.Project(c),
                choice.ChoiceId, question, 2075, catalog.GetOptionProjections())!;
        var before = Project(initial);
        var prepared = interaction.Prepare(initial, choice.ChoiceId, new Dictionary<string, string> { [question.PromptId] = "A delivery van" }).Value!;
        Require(prepared is not null && prepared.CheckpointDigest != initial.CheckpointDigest && authority.MutationCount == 0,
            "Core preparation did not reseal the full pending checkpoint.");
        var cold = System.Text.Json.JsonSerializer.Deserialize<LifeModuleOriginDossierDraftCheckpoint>(
            System.Text.Json.JsonSerializer.Serialize(prepared))!;
        var reopened = interaction.Restore(cold).Value!;
        Require(reopened is not null && Project(prepared).Binding == before.Binding && Project(reopened).Binding == before.Binding,
            "Prepare/reopen changed suggestion custody for the same accepted turn.");
        Require(OriginLifeModuleSuggestionProjection.Create(prepared, OriginDossierLifeModuleInteractionProjector.Project(initial),
            choice.ChoiceId, question, 2075, catalog.GetOptionProjections()) is null, "Stable custody dropped the full checkpoint guard.");
        string directory = Path.Combine(Path.GetTempPath(), "suggestion-preview-" + Guid.NewGuid().ToString("N"));
        try
        {
            string scope = AndroidLifeModuleSuggestions.Hash(new { before.Binding.WorkspaceId, before.Binding.DecisionId, before.Binding.PromptId });
            string binding = AndroidLifeModuleSuggestions.Hash(before.Binding);
            int requests = 0, reads = 0;
            Task<AndroidLifeModuleSuggestionResult> Send(bool create)
            {
                if (create) requests++; else reads++;
                string status = create || requests > 0 ? "completed" : "not-requested";
                return Task.FromResult(new AndroidLifeModuleSuggestionResult(status, LifeModuleSuggestionTests.Response(before, status)));
            }
            await LifeModuleSuggestionProtocol.RunAsync(new(directory), scope, binding, true, true, true, () => true, Send);
            var cached = await LifeModuleSuggestionProtocol.RunAsync(new(directory), scope,
                AndroidLifeModuleSuggestions.Hash(Project(reopened).Binding), false, false, false, () => true, Send);
            Require(cached.Status == "completed" && requests == 1 && reads == 2, "Reopened preview did not reuse the saved request.");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        Console.WriteLine("PASS real Core Prepare/Restore digest change with stable accepted-turn cache custody and full current-checkpoint refusal.");
    }

    public static void RunSuggestionProjection9694(string contentRoot)
    {
        var catalog = new XmlLifeModulesCatalogService(Path.Combine(contentRoot, "data", "lifemodules.xml"));
        var modules = catalog.GetOptionProjections();
        var prompts = modules.SelectMany(m => m.FollowUps.Concat(m.Versions.SelectMany(v => v.FollowUps))).ToArray();
        var question = prompts.First(p => p.Label == "Anarchist City" && p.InputKind == "text" && p.Options.Count == 0);
        var city = prompts.First(p => p.Label == "City" && p.InputKind == "text" && p.Options.Count == 0);
        var authority = new DecisionAuthority(3);
        authority.Current = authority.Current with { LegalChoices = [authority.Current.LegalChoices.Single() with { FollowUps = [question] }] };
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var initial = interaction.Start("workspace-1").Value!;
        var choice = initial.Projection.CurrentTurn.LegalChoices.Single();
        string factId = "life-module:accepted:answer:" + LifeModuleDecisionAcceptanceIntegrity.ComputeCanonicalDigest(city.PromptId);
        var fact = new OriginCanonicalNarrativeFact(factId, "accepted-life-module-answer", "City: Berlin", "accepted-city", city.SourceAnchorIds, Digest("city"));
        var checkpoint = initial with { Projection = initial.Projection with {
            CanonicalLayer = initial.Projection.CanonicalLayer with { AcceptedDecisionIds = ["accepted-city"], Facts = [fact] },
            AllowedCanonicalFactIds = [factId] } };
        AndroidLifeModuleSuggestionInput? Project(LifeModuleOriginDossierDraftCheckpoint c, LifeModuleFollowUpPromptDto? p = null)
            => OriginLifeModuleSuggestionProjection.Create(c, OriginDossierLifeModuleInteractionProjector.Project(c), choice.ChoiceId, p ?? question, 2075, catalog.GetOptionProjections());
        var known = Project(checkpoint);
        Require(known is not null && known.Context.LocationFactIds.SequenceEqual(new[] { factId })
            && known.Context.Facts.Single().Text == "City: Berlin", "Accepted source-bound city was lost or changed.");
        foreach (string value in new[] { "Unknown", "Unbekannt", "Desconocido", new string('x', 241) })
        {
            var unknown = checkpoint with { Projection = checkpoint.Projection with {
                CanonicalLayer = checkpoint.Projection.CanonicalLayer with { Facts = [fact with { LocalizedSummary = "City: " + value }] } } };
            Require(Project(unknown) is { Context.LocationFactIds.Length: 0 }, "Unknown/oversized location was invented or truncated.");
        }
        var foreign = checkpoint with { Projection = checkpoint.Projection with {
            CanonicalLayer = checkpoint.Projection.CanonicalLayer with { AcceptedDecisionIds = [] } } };
        Require(Project(foreign) is { Context.LocationFactIds.Length: 0 }, "Unaccepted city became history.");
        var wrongSource = checkpoint with { Projection = checkpoint.Projection with {
            CanonicalLayer = checkpoint.Projection.CanonicalLayer with { Facts = [fact with { SourceAnchorIds = ["foreign"] }] } } };
        Require(Project(wrongSource) is { Context.LocationFactIds.Length: 0 }, "Wrong-source city became history.");
        Require(Project(checkpoint, question with { InputKind = "single-select" }) is null
            && Project(checkpoint, question with { PromptId = "foreign" }) is null, "A legal picker or foreign prompt entered the AI path.");
        var nation = modules.First(m => m.StageOrder == LifeModuleJourneyStageOrders.Nationality && m.SourceAnchorIds.Count is > 0 and <= 4);
        var nationality = new OriginCanonicalNarrativeFact("life-module:" + nation.ModuleId, "accepted-life-module", nation.Name,
            "accepted-nationality", nation.SourceAnchorIds.Concat(new[] { "metatype#human", "effect#language", "version#nationality", "effect#quality" }).ToArray(), Digest("nationality"));
        var national = initial with { Projection = initial.Projection with {
            CurrentTurn = initial.Projection.CurrentTurn with { CanonicalFacts = [nationality], AcceptedDecisionIds = [nationality.AcceptedDecisionId] },
            CanonicalLayer = initial.Projection.CanonicalLayer with { Facts = [nationality], AcceptedDecisionIds = [nationality.AcceptedDecisionId] },
            AllowedCanonicalFactIds = [nationality.FactId] } };
        var region = Project(national);
        Require(region is not null && region.Context.LocationFactIds.SequenceEqual(new[] { nationality.FactId })
            && region.Context.Facts.Single().Text == nation.Name
            && region.Context.Facts.Single().SourceAnchorIds.SequenceEqual(nation.SourceAnchorIds),
            "Combined acceptance anchors lost nationality or disclosed unrelated effects.");
        var unknownLater = national with { Projection = national.Projection with {
            CanonicalLayer = national.Projection.CanonicalLayer with { Facts = [nationality, fact with { LocalizedSummary = "City: Unknown" }],
                AcceptedDecisionIds = [nationality.AcceptedDecisionId, fact.AcceptedDecisionId] },
            AllowedCanonicalFactIds = [nationality.FactId, fact.FactId] } };
        Require(Project(unknownLater) is { Context.LocationFactIds.Length: 0 }, "Unknown later city revived an old nationality.");
        var falseNation = national with { Projection = national.Projection with {
            CurrentTurn = national.Projection.CurrentTurn with { AcceptedDecisionIds = [] } } };
        Require(Project(falseNation) is { Context.LocationFactIds.Length: 0 }, "A nationality absent from the accepted turn established geography.");
        var state = OriginDossierLifeModuleInteractionProjector.Project(checkpoint);
        Require(OriginLifeModuleSuggestionProjection.Create(checkpoint, state with { OwnerId = "other" }, choice.ChoiceId, question, 2075, catalog.GetOptionProjections()) is null
            && OriginLifeModuleSuggestionProjection.Create(checkpoint, state with { WorkspaceRevision = state.WorkspaceRevision + 1 }, choice.ChoiceId, question, 2075, catalog.GetOptionProjections()) is null
            && OriginLifeModuleSuggestionProjection.Create(checkpoint, state with { BoundTurnSeedDigest = Digest("other") }, choice.ChoiceId, question, 2075, catalog.GetOptionProjections()) is null,
            "Stale owner/revision/seed entered the projection.");
        // A later-stage source change leaves Nationality identical. Projection
        // must use the exact admitted options even when that older comparison passes.
        var amendedXml = System.Xml.Linq.XDocument.Load(Path.Combine(contentRoot, "data", "lifemodules.xml"));
        var laterModule = amendedXml.Descendants("module").Single(m =>
            m.Descendants("name").Any(n => n.Value == "[Anarchist City]"));
        Require(laterModule.Element("stage")!.Value != "Nationality", "Amended fixture must change a later stage.");
        laterModule.Descendants("name").Single(n => n.Value == "[Anarchist City]").Value = "[Amended Anarchist City]";
        var amendedCatalog = new XmlLifeModulesCatalogService(System.Text.Encoding.UTF8.GetBytes(amendedXml.ToString()));
        var amendedModules = amendedCatalog.GetOptionProjections();
        Require(AndroidLifeModuleSuggestions.Hash(modules.Where(m => m.StageOrder == LifeModuleJourneyStageOrders.Nationality).ToArray())
            == AndroidLifeModuleSuggestions.Hash(amendedModules.Where(m => m.StageOrder == LifeModuleJourneyStageOrders.Nationality).ToArray())
            && catalog.GetAuthority().RawXmlDigest != amendedCatalog.GetAuthority().RawXmlDigest,
            "Later-stage fixture did not preserve nationalities while changing catalog authority.");
        var amendedQuestion = amendedModules.SelectMany(m => m.FollowUps.Concat(m.Versions.SelectMany(v => v.FollowUps)))
            .Single(p => p.Label == "Amended Anarchist City");
        var amendedAuthority = new DecisionAuthority(3);
        amendedAuthority.Current = amendedAuthority.Current with
            { LegalChoices = [amendedAuthority.Current.LegalChoices.Single() with { FollowUps = [amendedQuestion] }] };
        var amendedCheckpoint = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(amendedAuthority))
            .Start("workspace-1").Value!;
        var amendedState = OriginDossierLifeModuleInteractionProjector.Project(amendedCheckpoint);
        string amendedChoice = amendedCheckpoint.Projection.CurrentTurn.LegalChoices.Single().ChoiceId;
        Require(OriginLifeModuleSuggestionProjection.Create(initial, OriginDossierLifeModuleInteractionProjector.Project(initial),
                choice.ChoiceId, question, 2075, modules) is not null
            && OriginLifeModuleSuggestionProjection.Create(amendedCheckpoint, amendedState,
                amendedChoice, amendedQuestion, 2075, amendedModules) is not null,
            "Exact default/amended later-stage options were refused.");
        Require(OriginLifeModuleSuggestionProjection.Create(initial, OriginDossierLifeModuleInteractionProjector.Project(initial),
                choice.ChoiceId, question, 2075, amendedModules) is null
            && OriginLifeModuleSuggestionProjection.Create(amendedCheckpoint, amendedState,
                amendedChoice, amendedQuestion, 2075, modules) is null,
            "Foreign later-stage source passed through equal nationalities or registered stock fallback.");
        Console.WriteLine("PASS real catalog location roles, exact facts, unknown location, mechanical picker, stale owner/revision/seed and later-stage source refusal.");
    }
}

internal static partial class AfterRunAuthorityHarness
{
    // The production foundation authority creates this receipt; no hand-written
    // module-only anchor fixture can satisfy this regression on its own.
    internal static async Task RunSuggestionNationality9714Async(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, lifeModuleInputDrafts: true, linkedOwners: new ControlledLinkedOwner(),
            lifeCompletionDecorator: actual => actual);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Nationality suggestion receipt", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod",
            Chummer.Contracts.Characters.CharacterCreationBuildMethods.LifeModules, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        var id = runtime.Coordinator.State.WorkspaceId!.Value;
        var store = new Chummer.Infrastructure.Workspaces.FileWorkspaceStore(runtime.StateDirectory);
        var foundation = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Chummer.Application.Characters.CharacterCreationFoundationService>(runtime.Services);
        var queries = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Chummer.Application.Characters.ICharacterFileQueries>(runtime.Services);
        var authority = new CharacterCreationFoundationLifeModuleDecisionAuthority(store, foundation, queries);
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var initial = interaction.Start(id.Value).Value!;
        Require(initial is not null, "Real Core nationality start was unavailable.");
        var choice = initial.Projection.CurrentTurn.LegalChoices.First(c => c.IsLegal && c.Blockers.Count == 0
            && c.MechanicsPreview.Items.Any(item => item.Domain == "metatype-choice" && item.AfterValue == "Human")
            && !(c.FollowUps ?? []).Any(p => p.Label.Contains("City", StringComparison.OrdinalIgnoreCase)
                || p.Label.Contains("Country", StringComparison.OrdinalIgnoreCase) || p.Label.Contains("Region", StringComparison.OrdinalIgnoreCase)));
        var answers = (choice.FollowUps ?? []).ToDictionary(p => p.PromptId,
            p => p.Options.FirstOrDefault(option => option.IsEnabled)?.SourceValue ?? "English", StringComparer.Ordinal);
        var prepared = interaction.Prepare(initial, choice.ChoiceId, answers).Value!;
        Require(prepared?.PendingPreview is not null, "Real Core nationality preview did not admit exact source answers.");
        var accepted = interaction.Confirm(prepared, prepared.PendingPreview!.PreviewDigest, "suggestion-nationality9714", true).Value!;
        Require(accepted is not null, "Real Core nationality confirmation failed.");
        var checkpoint = accepted.Checkpoint;
        var catalog = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ILifeModulesCatalogService>(runtime.Services);
        var receiptNationality = accepted.AcceptedDecision.CanonicalFacts.Single(f => f.FactKind == "accepted-life-module");
        // The dossier seals the receipt fact into the narrative digest schema.
        // Suggestions retain that current-turn digest, not the authority receipt
        // digest. The accepted identity and complete provenance must still match.
        var nationality = checkpoint.Projection.CurrentTurn.CanonicalFacts.Single(f => f.FactId == receiptNationality.FactId);
        Require(nationality.FactKind == receiptNationality.FactKind
            && nationality.AcceptedDecisionId == receiptNationality.AcceptedDecisionId
            && nationality.LocalizedSummary == receiptNationality.LocalizedSummary
            && nationality.SourceAnchorIds.SequenceEqual(receiptNationality.SourceAnchorIds),
            "Sealed nationality fact did not preserve the production receipt identity and provenance.");
        var module = catalog.GetOptionProjections().Single(m => nationality.FactId == "life-module:" + m.ModuleId);
        Require(module.StageOrder == LifeModuleJourneyStageOrders.Nationality
            && module.SourceAnchorIds.All(nationality.SourceAnchorIds.Contains)
            && !module.SourceAnchorIds.SequenceEqual(nationality.SourceAnchorIds),
            "Fixture did not produce the real combined metatype/nationality acceptance provenance.");
        var target = checkpoint.Projection.CurrentTurn.LegalChoices.Where(c => c.IsLegal && c.Blockers.Count == 0)
            .SelectMany(c => (c.FollowUps ?? []).Where(OriginLifeModuleSuggestionProjection.IsOpen).Select(p => (Choice: c, Prompt: p))).First();
        var projected = OriginLifeModuleSuggestionProjection.Create(checkpoint,
            OriginDossierLifeModuleInteractionProjector.Project(checkpoint), target.Choice.ChoiceId, target.Prompt, 2075, catalog.GetOptionProjections());
        Require(projected is not null, "Real Core nationality suggestion projection was unavailable.");
        var context = projected!.Context;
        Require(context.LocationFactIds.Contains(nationality.FactId),
            "Real Core nationality suggestion projection omitted the accepted nationality location.");
        var region = context.Facts.Single(f => f.FactId == nationality.FactId);
        Require(region.Kind == "region" && region.Text == nationality.LocalizedSummary
            && region.AcceptedDecisionId == nationality.AcceptedDecisionId && region.FactDigest == nationality.FactDigest
            && region.SourceAnchorIds.SequenceEqual(module.SourceAnchorIds),
            "Real Core nationality receipt did not yield truthful minimal geographic context.");
        Console.WriteLine("PASS production Core nationality acceptance receipt with combined provenance and minimal region disclosure.");
    }
}
