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
                ui.AssertHealthy();
                return Task.CompletedTask;
            });
        using var fixture = new ContinuationAccountFixture();
        await fixture.LinkAsync("subject", "preferences589");
        var owner = fixture.Owner.Capture();
        var original = CompletionOpen(fixture);
        var plain = original.Open!.Intent;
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
        var omitted = wire with
        { NativeLanguageSourceId = null, PreferredTradition = null, PreferredStream = null, StartingLifestyleId = null };
        Require(!Matches(omitted), "Shared advice binding accepted a silently omitted preference.");
        var changed = wire.NativeLanguageSourceId is not null ? wire with { NativeLanguageSourceId = "different" }
            : wire.PreferredTradition is not null ? wire with { PreferredTradition = wire.PreferredTradition with { SourceId = "different" } }
            : wire.PreferredStream is not null ? wire with { PreferredStream = wire.PreferredStream with { SourceId = "different" } }
            : wire with { StartingLifestyleId = Guid.Parse("58900000-0000-0000-0000-000000000002") };
        Require(!Matches(changed), "Shared advice binding accepted a changed explicit preference.");
        var roundtrip = JsonSerializer.Deserialize<CompletionRoundIntent>(JsonSerializer.Serialize(wire, RoundTestJson),
            RoundTestJson)!;
        Require(Matches(roundtrip), "Shared advice binding used reference equality for a typed preference.");
    }
}
