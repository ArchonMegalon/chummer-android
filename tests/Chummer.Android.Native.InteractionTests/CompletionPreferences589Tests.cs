using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Called by the existing HTTP interaction runner. All HTTP is synthetic;
    // signatures, request validation, shared review binding and serialization are real.
    private static async Task CompletionPreferences589Async()
    {
        using (var ui = new IssuedPageUiContext())
            await ui.RunAsync(() =>
            {
                NativePrimarySkillRetention589();
                NativePlayStylePreferences589();
                NativeCompletionRestoredArchetypeChoices();
                NativeMagicIdentityPreferences589();
                ui.AssertHealthy();
                return Task.CompletedTask;
            });
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "preferences589");
        var owner = fixture.Owner.Capture();
        var original = CompletionOpen(fixture);
        var plain = original.Open!.Intent;
        // Pure serialization and the production review comparison gate. Do not
        // send a new operation to exercise either play-style value.
        foreach (string? style in new string?[] { null, "min-max" })
        {
            var request = original with { Open = original.Open with { Intent = plain with { PlayStyle = style } } };
            string bytes = JsonSerializer.Serialize(request, RoundTestJson);
            var retained = JsonSerializer.Deserialize<CompletionRoundRequest>(bytes, RoundTestJson)!;
            Require(retained.Open!.Intent.PlayStyle == style && JsonSerializer.Serialize(retained, RoundTestJson) == bytes,
                "Serializing a retained request changed the original play-style scope or bytes.");
            PreferenceAdviceEquality589(retained, owner);
            Require(JsonSerializer.Serialize(request, RoundTestJson) == bytes,
                "Reviewing a retained request rewrote the original play-style scope.");
        }
        CompletionRoundIntent[] preferences =
        [
            plain with { NativeLanguageSourceId = "Language-589" },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, "Tradition-589") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, "Stream-589") },
            plain with { StartingLifestyleId = Guid.Parse("58900000-0000-0000-0000-000000000001") }
        ];
        foreach (var preference in preferences)
        {
            var request = original with { Open = original.Open with { Intent = preference } };
            string originalBytes = JsonSerializer.Serialize(request, RoundTestJson);
            fixture.CompletionResponse = (path, body) =>
            {
                var received = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
                if (path.EndsWith("/open", StringComparison.Ordinal))
                    Require(received == request, "An explicit preference changed on the signed Android wire.");
                else
                {
                    Require(path == CompletionOperationPath(request)
                        && received == (request with { Open = null, Round = null, ExpectedVersion = null }),
                        "Status changed the original uncertain operation identity.");
                    return CompletedOperationReply(request, CompletionObservation(request));
                }
                return CompletionReply(CompletionObservation(request));
            };
            Require((await fixture.Account.OpenCompletionRoundAsync(owner, request, true)).Outcome
                == AndroidCompletionRoundOutcome.Response, "Explicit typed preference was rejected before HTTP.");
            Require((await fixture.Account.ReadCompletionRoundStatusAsync(owner, request)).Outcome
                == AndroidCompletionRoundOutcome.Response, "Preference-bearing status reconciliation failed.");
            Require(originalBytes == JsonSerializer.Serialize(request, RoundTestJson),
                "Reconciliation rewrote the retained request.");
            PreferenceAdviceEquality589(request, owner);
        }
        int sent = fixture.CompletionRequests;
        CompletionRoundIntent[] malformed =
        [
            plain with { NativeLanguageSourceId = "" },
            plain with { NativeLanguageSourceId = " " },
            plain with { NativeLanguageSourceId = "a\nb" },
            plain with { NativeLanguageSourceId = new string('x', 257) },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Stream, "a") },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, null!) },
            plain with { PreferredTradition = new(CharacterCreationMagicResonanceKinds.Tradition, new string('x', 257)) },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Tradition, "a") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, "a\rb") },
            plain with { PreferredStream = new(CharacterCreationMagicResonanceKinds.Stream, new string('x', 257)) },
            plain with { StartingLifestyleId = Guid.Empty }
        ];
        foreach (var preference in malformed)
        {
            var request = original with { Open = original.Open with { Intent = preference } };
            Require((await fixture.Account.OpenCompletionRoundAsync(owner, request, true)).Outcome
                == AndroidCompletionRoundOutcome.InvalidRequest, "Malformed preference reached HTTP.");
        }
        Require(fixture.CompletionRequests == sent, "Malformed preferences dispatched HTTP.");
        Require(sent == preferences.Length * 2, "Preference reconciliation retried or dispatched a paid round.");
    }

    private static void NativePlayStylePreferences589()
    {
        // Detached managed controls and synthetic custody only. No account,
        // coordinator, Core proposal, live runner or network is available here.
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var type = typeof(CreationCompletionPage);
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (language, title, none, strengths, scope) in new[]
            {
                ("en-GB", "Play style (optional)", "No preference", "Focus on strengths (min-max)", "Play style for this request: {0}"),
                ("de-AT", "Spielstil (optional)", "Keine Präferenz", "Stärken ausbauen (Min-Max)", "Spielstil für diese Anfrage: {0}"),
                ("es-ES", "Estilo de juego (opcional)", "Sin preferencia", "Potenciar fortalezas (min-max)", "Estilo de juego para esta solicitud: {0}")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var page = new CreationCompletionPage(null!);
                var display = CharacterOverviewState.Empty with { WorkspaceId = new("style-589") };
                object? Field(string name) => type.GetField(name, instance)!.GetValue(page);
                void Set(string name, object? value) => type.GetField(name, instance)!.SetValue(page, value);
                Picker Draw() => (Picker)type.GetMethod("CreatePlayStylePicker", instance)!.Invoke(page, [0L, 0L])!;
                bool Current() => (bool)type.GetMethod("PlayStylePreferenceCurrent", instance)!.Invoke(page, null)!;
                void Reset() => type.GetMethod("ResetPlayStylePreference", instance)!.Invoke(page, null);
                Label Summary(string? style) => (Label)type.GetMethod("PlayStyleSummary", statics)!.Invoke(null, [style])!;
                void Remember()
                {
                    Set("_playStyle", "min-max");
                    Set("_playStyleDisplay", display);
                    Set("_playStyleSelectionGeneration", 7L);
                }
                void Cleared(Picker picker) => Require(picker.SelectedIndex == 0 && Field("_playStyle") is null
                    && Field("_playStyleDisplay") is null, "A stale style preference was restored.");
                Set("_display", display);
                Set("_completionSelectionGeneration", 7L);
                var body = (VerticalStackLayout)Field("_body")!;
                var initial = Draw();
                Require(initial.Title == title && SemanticProperties.GetDescription(initial) == title
                    && initial.AutomationId == "creation-completion-play-style" && initial.SelectedIndex == 0
                    && initial.ItemsSource.Cast<string>().SequenceEqual(new[] { none, strengths }) && Current(),
                    "The optional style choice was not localized or silently asserted a preference.");
                foreach (var (wire, label) in new (string?, string)[] { (null, none), ("min-max", strengths), (" min-max ", " min-max ") })
                {
                    var summary = Summary(wire);
                    Require(summary.AutomationId == "creation-completion-play-style-scope"
                        && summary.Text == string.Format(CultureInfo.CurrentUICulture, scope, label),
                        "The displayed scope omitted, translated or normalized the captured wire preference.");
                }
                Remember();
                Require(Draw().SelectedIndex == 1 && Draw().SelectedIndex == 1 && Current(),
                    "A redraw lost the current player's explicit style.");
                var detached = Draw();
                detached.SelectedIndex = 0;
                Require(Equals(Field("_playStyle"), "min-max"), "A detached control changed the next request.");
                body.Add(detached);
                Set("_render", 1L);
                detached.SelectedIndex = 1;
                detached.SelectedIndex = 0;
                Require(Equals(Field("_playStyle"), "min-max"), "A replaced render changed the next request.");
                body.Clear();
                Set("_render", 0L);
                var oldInput = Draw();
                body.Add(oldInput);
                Set("_inputVersion", 1L);
                oldInput.SelectedIndex = 0;
                Require(Equals(Field("_playStyle"), "min-max"), "A stale input changed the next request.");
                body.Clear();
                Set("_inputVersion", 0L);
                var retained = new CompletionSuggestionSession.Observation(display, 0,
                    RunnerSessionCoordinator.CompletionAiCustodyState.Retained, false);
                Require(page.Suggestions.Publish(page.Suggestions.BeginRead(), retained), "Synthetic retained scope was not published.");
                var original = Draw();
                body.Add(original);
                original.SelectedIndex = 0;
                Require(Equals(Field("_playStyle"), "min-max"), "A retained-scope control changed the next request.");
                Reset();
                Require(ReferenceEquals(page.Suggestions.Observed, retained) && page.Suggestions.HasOriginal
                    && !page.Suggestions.CanSend, "Editing/resetting a preference hid or replaced retained custody.");
                body.Clear();
                Require(page.Suggestions.Publish(page.Suggestions.BeginRead(), new(display, 0,
                    RunnerSessionCoordinator.CompletionAiCustodyState.Empty, false)), "Synthetic empty scope was not published.");
                var send = page.Suggestions.StartSend(CancellationToken.None)
                    ?? throw new InvalidOperationException("Synthetic send was not admitted.");
                try
                {
                    Remember();
                    var pending = Draw();
                    body.Add(pending);
                    pending.SelectedIndex = 0;
                    Require(Equals(Field("_playStyle"), "min-max"), "A pending-scope control changed the next request.");
                    Reset();
                    Require(ReferenceEquals(page.Suggestions.Pending, send) && !send.Token.IsCancellationRequested
                        && !page.Suggestions.CanSend, "A preference edit/reset changed or canceled the pending request.");
                }
                finally { page.Suggestions.EndSend(send); }
                body.Clear();
                Remember();
                var unknown = Draw();
                body.Add(unknown);
                unknown.SelectedIndex = 0;
                Require(Equals(Field("_playStyle"), "min-max") && page.Suggestions.Observed is null
                    && !page.Suggestions.CanSend, "An unknown-scope control changed a choice or authorized a new request.");
                body.Clear();
                Remember();
                Set("_display", display with { WorkspaceId = new("other-style-589") });
                Require(!Current(), "A different runner inherited a style preference.");
                Cleared(Draw());
                Set("_display", display);
                Cleared(Draw());
                Remember();
                Set("_completionSelectionGeneration", 8L);
                Require(!Current(), "A runner round trip reused an earlier selection's preference.");
                Cleared(Draw());
                Set("_completionSelectionGeneration", 7L);
                Remember();
                Reset();
                Cleared(Draw());
                Require(Field("_proposal") is null && Field("_review") is null && Field("_draftReview") is null
                    && Field("_completion") is null && Field("_draftCompletion") is null && !page.Suggestions.CanSend,
                    "Style controls created a proposal, save authority or request permission.");
            }
        }
        finally { CultureInfo.CurrentUICulture = culture; }
    }

    private static void NativeCompletionRestoredArchetypeChoices()
    {
        // Display-only synthetic recovery choices. No coordinator is available:
        // rendering and departed picker callbacks cannot read an account, send a
        // request or acquire Core authority. The Quality journey checks adoption.
        (string Id, string Label)[] styles =
        [
            (CompletionAssistantRules.GeneralSurvivor, "General survivor"),
            (CompletionAssistantRules.StreetSamurai, "Street samurai"),
            (CompletionAssistantRules.Face, "Face"),
            (CompletionAssistantRules.Mage, "Mage"),
            (CompletionAssistantRules.Decker, "Decker"),
            (CompletionAssistantRules.Rigger, "Rigger"),
            (CharacterCreationMagicResonanceKinds.Adept, "Adept"),
            (CharacterCreationMagicResonanceKinds.MysticAdept, "Mystic adept"),
            (CharacterCreationMagicResonanceKinds.Technomancer, "Technomancer"),
            (CharacterCreationMagicResonanceKinds.ArtificialIntelligence, "Artificial intelligence")
        ];
        var culture = CultureInfo.CurrentUICulture;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(CreationCompletionPage);
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            foreach (var (id, label) in styles)
            {
                var page = new CreationCompletionPage(null!);
                var selected = type.GetField("_archetypeId", flags)!;
                selected.SetValue(page, id);
                var body = (VerticalStackLayout)type.GetField("_body", flags)!.GetValue(page)!;
                for (int redraw = 0; redraw < 2; redraw++)
                {
                    body.Clear();
                    type.GetMethod("RenderArchetypeChoice", flags)!.Invoke(page, [0L, 0L]);
                    var picker = body.Children.OfType<Picker>().Single();
                    var labels = picker.ItemsSource.Cast<string>().ToArray();
                    Require(picker.AutomationId == "creation-completion-archetype" && picker.IsVisible
                        && picker.IsEnabled && Equals(picker.SelectedItem, label)
                        && labels.Length == (styles.Take(6).Any(style => style.Id == id) ? 6 : 7)
                        && labels.Distinct(StringComparer.Ordinal).Count() == labels.Length
                        && styles.Take(6).All(style => labels.Contains(style.Label, StringComparer.Ordinal))
                        && !labels.Contains("Other suggestion style", StringComparer.Ordinal)
                        && Equals(selected.GetValue(page), id),
                        "A restored style must remain selected across redraws alongside every ordinary archetype.");
                    // This page has no current appearance. Both attached and
                    // detached native selection events must leave its state alone.
                    picker.SelectedIndex = (picker.SelectedIndex + 1) % labels.Length;
                    body.Remove(picker);
                    picker.SelectedIndex = (picker.SelectedIndex + 1) % labels.Length;
                    Require(Equals(selected.GetValue(page), id)
                        && (long)type.GetField("_inputVersion", flags)!.GetValue(page)! == 0
                        && !page.Suggestions.CanSend && page.Suggestions.Pending is null,
                        "A departed archetype picker changed the restored intent or authorized a request.");
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = culture; }
    }

    private static void NativeMagicIdentityPreferences589()
    {
        // Display-only identities and synthetic page lifetimes. No lifecycle,
        // coordinator, Core authority, request or real runner is activated.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(CreationCompletionPage);
        var baseType = type.BaseType!;
        foreach (var (kind, title, field, automationId) in new[]
        {
            (CharacterCreationMagicResonanceKinds.Tradition, "Tradition", "_preferredTradition", "creation-completion-tradition"),
            (CharacterCreationMagicResonanceKinds.Stream, "Stream", "_preferredStream", "creation-completion-stream")
        })
        {
            var first = new CharacterCreationMagicResonanceOptionIdentity(kind, "first-589");
            var second = new CharacterCreationMagicResonanceOptionIdentity(kind, "second-589");
            (CharacterCreationMagicResonanceOptionIdentity Identity, string Label)[] choices =
                [(first, "First choice"), (second, "Second choice")];
            var page = new CreationCompletionPage(null!);
            var navigation = new NavigationPage(page);
            using var reads = new CancellationTokenSource();
            object? Field(string name) => type.GetField(name, flags)!.GetValue(page);
            void Set(string name, object? value) => type.GetField(name, flags)!.SetValue(page, value);
            int edits = 0;
            Action<CharacterCreationMagicResonanceOptionIdentity> select = value => { Set(field, value); edits++; };
            Picker Draw(CharacterCreationMagicResonanceOptionIdentity preferred, bool reversed = false)
                => (Picker)type.GetMethod("CreateMagicIdentityPicker", flags)!.Invoke(page,
                    [title, automationId, reversed ? choices.Reverse().ToArray() : choices, preferred, select, 1L, 0L])!;
            Set("_reads", reads);
            Set("_visible", true);
            var display = CharacterOverviewState.Empty with { WorkspaceId = new("magic-preference-589") };
            Set("_display", display);
            Set(field, second);
            baseType.GetField("_appearanceGeneration", flags)!.SetValue(page, 1L);
            baseType.GetField("_subscribed", flags)!.SetValue(page, 1);
            Require(ReferenceEquals(navigation.RootPage, page)
                && (bool)type.GetMethod("IsCurrentPage", flags)!.Invoke(page, [1L])!,
                "SETUP: synthetic magic controls must reach the current-page gate without activating the page.");
            var body = (VerticalStackLayout)Field("_body")!;
            var retained = new CompletionSuggestionSession.Observation(display, 1,
                RunnerSessionCoordinator.CompletionAiCustodyState.Retained, false);
            Require(page.Suggestions.Publish(page.Suggestions.BeginRead(), retained), "Synthetic magic custody was not published.");
            void Unchanged() => Require(edits == 0 && Equals(Field(field), second)
                && (long)Field("_inputVersion")! == 0 && ReferenceEquals(page.Suggestions.Observed, retained)
                && page.Suggestions.HasOriginal && !page.Suggestions.CanSend && page.Suggestions.Pending is null,
                "A retired magic control changed a preference, input version or retained request custody.");

            var detached = Draw(second);
            Require(detached.Title == title && detached.AutomationId == automationId
                && detached.SelectedIndex == 1 && detached.ItemsSource.Cast<string>().SequenceEqual(choices.Select(row => row.Label))
                && Draw(second, reversed: true).SelectedIndex == 0
                && Draw(new(kind, "unavailable-589")).SelectedIndex == -1,
                "Magic redraw substituted an identity, lost its exact selection or exposed a source ID as its label.");
            body.Add(detached);
            body.Remove(detached);
            detached.SelectedIndex = 0;
            Unchanged();
            Set(field, null);
            detached.SelectedIndex = 1;
            Require(Field(field) is null && edits == 0, "A removed magic control restored a reset preference.");
            Set(field, second);

            foreach (string guard in new[] { "_busy", "_leaving", "_confirming", "_discarding", "_applyStarted" })
            {
                var held = Draw(second);
                body.Add(held);
                Set(guard, true);
                held.SelectedIndex = 0;
                Unchanged();
                Set(guard, false);
                body.Clear();
            }
            var staleRender = Draw(second);
            body.Add(staleRender);
            Set("_render", 1L);
            staleRender.SelectedIndex = 0;
            Unchanged();
            Set("_render", 0L);
            body.Clear();
            var disabled = Draw(second);
            body.Add(disabled);
            disabled.IsEnabled = false;
            disabled.SelectedIndex = 0;
            Unchanged();
            body.Clear();
            var uncertain = Draw(second);
            body.Add(uncertain);
            Set("_blockers", new[] { "completion-ui-load-failed" });
            uncertain.SelectedIndex = 0;
            Unchanged();
            Set("_blockers", Array.Empty<string>());
            body.Clear();
            var canceled = Draw(second);
            body.Add(canceled);
            reads.Cancel();
            canceled.SelectedIndex = 0;
            Unchanged();
            Require(Field("_proposal") is null && Field("_review") is null && Field("_draftReview") is null
                && Field("_completion") is null && Field("_draftCompletion") is null,
                "Magic preference controls created proposal, review or save authority.");
            baseType.GetField("_subscribed", flags)!.SetValue(page, 0);
        }
    }

    private static void NativePrimarySkillRetention589()
    {
        const string bladesId = "48763fa5-4b89-48c7-80ff-d0a2761de4c0";
        const string pistolsId = "adf31a50-b228-4e09-a09c-46ab9f5e59a1";
        var blades = new CharacterCreationSkillCatalogEntry(bladesId, CharacterCreationSkillKinds.Active,
            "Blades", "Combat Active", "AGI", "Close Combat", false, "picker-blades", [], []);
        var pistols = blades with { SourceSkillId = pistolsId, Name = "Pistols", SkillGroup = "Firearms" };
        var running = blades with { SourceSkillId = "1531b2d8-6116-4be4-87b0-232dba1fc447",
            Name = "Running", Category = "Physical Active", DefaultAttribute = "STR", SkillGroup = "Athletics",
            RequiresGroundMovement = true };
        // Deliberately detached option observations, with no saved Attributes or Skills
        // draft. They never enter Core, a coordinator, or a request/recovery path.
        var partial = new CharacterCreationCompletionReviewInputs("picker-only-589",
            new(CharacterCreationSkillsCompletionSchemas.InputsV1,
                new(new("primary-589"), 1, 1, "original", "auxiliary", 0, "", "prerequisite",
                    0, "", "skills", "runtime", "contributions"),
                null!, CharacterCreationSkillsAuthority.Unavailable with { ActiveSkills = [pistols, blades, running] },
                null!, [], [], [], 0, 0, new(true, true, false), "partial-skills"),
            null!, null!, null!, "partial-completion");
        // No coordinator/account dependency is available: projecting and restoring
        // this control must neither read credentials nor dispatch work or mutations.
        var page = new CreationCompletionPage(null!);
        var display = CharacterOverviewState.Empty with { WorkspaceId = new("primary-589") };
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var type = typeof(CreationCompletionPage);
        object? Field(string name) => type.GetField(name, instance)!.GetValue(page);
        void Set(string name, object? value) => type.GetField(name, instance)!.SetValue(page, value);
        void Remember()
        {
            Set("_primarySkillSourceId", bladesId);
            Set("_primarySkillDisplay", display);
        }
        CharacterCreationSkillCatalogEntry[] Options(CharacterCreationCompletionReviewInputs observation, bool role = true)
            => (CharacterCreationSkillCatalogEntry[])type.GetMethod(role ? "RolePrimarySkillOptions" : "PrimarySkillOptions", statics)!
                .Invoke(null, role ? [observation, CompletionAssistantRules.StreetSamurai] : [observation])!;
        Picker Draw(CharacterCreationSkillCatalogEntry[] options)
            => (Picker)type.GetMethod("CreatePrimarySkillPicker", instance)!.Invoke(page, [options, "Primary skill"])!;
        bool Current(CharacterCreationCompletionReviewInputs observation)
            => (bool)type.GetMethod("PrimarySkillPreferenceCurrent", instance)!.Invoke(page, [observation])!;
        void Selected(CharacterCreationCompletionReviewInputs observation)
        {
            string before = JsonSerializer.Serialize(observation, RoundTestJson);
            var options = Options(observation);
            var picker = Draw(options);
            Require(picker.SelectedIndex > 0 && options[picker.SelectedIndex - 1].SourceSkillId == bladesId
                && Equals(Field("_primarySkillSourceId"), bladesId) && Current(observation),
                "A redraw changed the retained Blades source ID or made an available preference stale.");
            Require(JsonSerializer.Serialize(observation, RoundTestJson) == before,
                "Restoring the primary skill changed the partial draft or its catalog.");
        }
        void Cleared(Picker picker)
            => Require(picker.SelectedIndex == 0 && Field("_primarySkillSourceId") is null
                && Field("_primarySkillDisplay") is null, "An unavailable or unrelated primary skill was restored.");
        Set("_display", display);
        Set("_archetypeId", CompletionAssistantRules.StreetSamurai);
        Require(partial.Skills.SavedSkillsState is null && partial.Skills.Binding.AttributesDraftRevision == 0
            && Options(partial).Any(row => row.SourceSkillId == bladesId),
            "Blades must be offered on a partial draft before any skill has been allocated.");
        Remember();
        Selected(partial);
        Selected(partial); // Repeated native redraw, without another player selection.
        var changed = partial with { Skills = partial.Skills with
        {
            Allocations = [new(pistolsId, CharacterCreationSkillKinds.Active, 1, null, false)],
            Authority = partial.Skills.Authority with { ActiveSkills = [blades with { Name = "Changed label" }, pistols] }
        } };
        Selected(changed); // Reordered, renamed and filtered options; Blades is still unallocated.
        Selected(partial);

        // A visible row with the same label cannot substitute for a hidden source ID.
        var sameName = blades with { SourceSkillId = "58900000-0000-0000-0000-000000000001" };
        var hidden = partial with { Skills = partial.Skills with
            { Authority = partial.Skills.Authority with { ActiveSkills = [pistols, sameName] } } };
        Require(!Current(hidden), "A hidden primary skill was accepted for a new request.");
        Cleared(Draw(Options(hidden, role: false)));
        Cleared(Draw(Options(partial))); // Reappearing options do not resurrect a cleared preference.

        Remember();
        var unavailable = partial with { Skills = partial.Skills with { Authority = partial.Skills.Authority with
        {
            TalentAccess = new(CharacterCreationSkillsSchemas.TalentAccessV1, "prerequisite", "talent", null!,
                [], [pistolsId], [], "access")
        } } };
        Require(!Options(unavailable, role: false).Any(row => row.SourceSkillId == bladesId) && !Current(unavailable),
            "The primary skill picker ignored Core's available-skill source IDs.");
        Cleared(Draw(Options(unavailable)));
        Remember();
        Cleared(Draw([]));
        var noGround = partial with { Skills = partial.Skills with { MovementCapability = new(false, true, false) } };
        Require(Options(partial, role: false).Any(row => row.SourceSkillId == running.SourceSkillId)
            && !Options(noGround, role: false).Any(row => row.SourceSkillId == running.SourceSkillId),
            "The primary skill options ignored unavailable movement.");

        Remember();
        Set("_display", display with { WorkspaceId = new("unrelated-589") });
        Require(!Current(partial), "An unrelated runner inherited a primary skill preference.");
        Cleared(Draw(Options(partial)));
        Set("_display", display);
        Cleared(Draw(Options(partial))); // Returning to the original runner cannot restore the cleared choice.
        Require(Field("_proposal") is null && Field("_review") is null && Field("_draftReview") is null
            && Field("_draftCompletion") is null && Field("_completion") is null,
            "Projecting a primary skill created a proposal, review or completion authority.");
    }

    private static void PreferenceAdviceEquality589(CompletionRoundRequest request,
        Chummer.Application.Owners.OwnerContextStamp owner)
    {
        var wire = request.Open!.Intent;
        var intent = new CompletionAssistantIntent(owner, "scope-unit-test", wire.ArchetypeId, new([], []),
            new(Karma: wire.KarmaReserve, Nuyen: wire.NuyenReserve))
        {
            Concept = wire.Concept, SecondaryRole = wire.SecondaryRole, PlayStyle = wire.PlayStyle,
            MaximumAdditionalPurchaseSpend = wire.MaximumAdditionalPurchaseSpend,
            MaximumAdditionalPowerPointKarmaSpend = wire.MaximumAdditionalPowerPointKarmaSpend,
            NativeLanguageSourceId = wire.NativeLanguageSourceId, PreferredTradition = wire.PreferredTradition,
            PreferredStream = wire.PreferredStream, StartingLifestyleId = wire.StartingLifestyleId
        };
        // Isolate ValidOpen's comparison gate; this intentionally incomplete DTO
        // never enters Core or creates a review/Apply authority.
        var baseline = new CharacterCreationCompletionPlanRequest("scope-unit-test", null!, null!, null!, [], [], 0, [])
        { PolicyRequirement = CharacterCreationPolicyRequirement.Complete };
        var gate = typeof(CompletionOodaAdviceReview).GetMethod("ValidOpen", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Shared advice binding gate was not found.");
        bool Matches(CompletionRoundIntent proposed) => (bool)gate.Invoke(null,
            [request with { Open = request.Open with { Intent = proposed } }, intent, baseline])!;
        Require(Matches(wire), "Shared advice binding rejected an equal explicit preference.");
        Require(RunnerSessionCoordinator.CreateHostedCompletionWireIntent(intent) == wire,
            "The production outgoing wire converter changed a captured preference.");
        Require(!Matches(wire with { PlayStyle = wire.PlayStyle is null ? "min-max" : null }),
            "Shared advice binding accepted a changed or silently defaulted play style.");
        var omitted = wire with
        { PlayStyle = null, NativeLanguageSourceId = null, PreferredTradition = null, PreferredStream = null, StartingLifestyleId = null };
        Require(Matches(omitted) == (omitted == wire), "Shared advice binding changed the meaning of omitted preferences.");
        var changed = wire.NativeLanguageSourceId is not null ? wire with { NativeLanguageSourceId = "different" }
            : wire.PreferredTradition is not null ? wire with { PreferredTradition = wire.PreferredTradition with { SourceId = "different" } }
            : wire.PreferredStream is not null ? wire with { PreferredStream = wire.PreferredStream with { SourceId = "different" } }
            : wire.StartingLifestyleId is not null ? wire with { StartingLifestyleId = Guid.Parse("58900000-0000-0000-0000-000000000002") }
            : wire with { PlayStyle = wire.PlayStyle is null ? "min-max" : null };
        Require(!Matches(changed), "Shared advice binding accepted a changed explicit preference.");
        var roundtrip = JsonSerializer.Deserialize<CompletionRoundIntent>(JsonSerializer.Serialize(wire, RoundTestJson),
            RoundTestJson)!;
        Require(Matches(roundtrip), "Shared advice binding used reference equality for a typed preference.");
    }
}
