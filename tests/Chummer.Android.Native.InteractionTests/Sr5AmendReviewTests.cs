using System.Globalization;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Content;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native.InteractionTests;

internal static class Sr5AmendReviewTests
{
    internal static void Run()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            ScopeAndNullAreNotAuthority();
            SameRunnerCannotConfirmCompleteBranch();
            SwitchingComparisonRejectsPendingConfirmation();
            ConfirmationStaysWithItsReviewPage();
            CommittedRuleUpdatesMatchTheLocalProposal();
            Sr6ConfirmationScopeIsUnchanged();
            TypedValuesAndUnknownsStayDistinct();
            DuplicatesAndCoverageRemainVisible();
            SourcesKeepOrderAndPrivateDetailsStayHidden();
            BothComparisonPathsSanitizeEverySurfaceWithoutChangingData();
            CompleteInventoryPreservesPairingAndEveryOccurrence();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    private static void CommittedRuleUpdatesMatchTheLocalProposal()
    {
        const string decision = "preserve-local-and-adopt-incoming/v1";
        var binding = new WorkspacePrivateRuleSourceClosureBinding(WorkspacePrivateRuleSourceClosureBinding.SchemaV2,
            "owner", new("runner"), 9, 8, new string('a', 64), "sha256:" + new string('b', 64), 1, 1024, 0)
            { CurrentEnvironmentDigest = "sha256:" + new string('c', 64) };
        var proposal = new WorkspaceRuleEnvironmentTransfer(WorkspaceRuleEnvironmentTransfer.SchemaV1, binding, 4096);
        var pending = new AndroidRuleEnvironmentTransferJournal.PendingRestore(binding.OwnerId, binding.WorkspaceId.Value,
            binding.ClosureDigest, Guid.NewGuid(), new string('d', 64)) { Decision = decision };
        var receipt = new WorkspaceContinuationRestoreReceipt(pending.OperationId, pending.AdmissionDigest,
            binding.ContinuationDigest, binding.ClosureDigest, Guid.NewGuid().ToString("N"), 9, 8, DateTimeOffset.UtcNow);
        var applied = new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Applied, receipt)
        {
            RuleUpdate = new(pending.OperationId, pending.AdmissionDigest, decision, WorkspaceRuleUpdateState.CommittedUpdate)
        };
        var recovered = applied with { Outcome = WorkspaceContinuationRestoreOutcome.Recovered };
        void Check(WorkspaceContinuationRestoreResult reply, WorkspaceRuleEnvironmentTransfer? reviewed, bool recovering, bool accept)
        {
            var actual = RunnerSessionCoordinator.ReconcileRuleUpdateResult(reply, pending, reviewed, recovering);
            Require(accept ? ReferenceEquals(actual, reply)
                : actual.Outcome == WorkspaceContinuationRestoreOutcome.Unavailable && actual.Receipt is null
                    && actual.RuleUpdate == new WorkspaceRuleUpdateProgress(pending.OperationId, pending.AdmissionDigest,
                        decision, WorkspaceRuleUpdateState.Unknown),
                "Only the reviewed local rules and revisions may settle an amendment.");
        }
        Check(applied, proposal, false, true);
        Check(recovered, proposal, true, true);
        Check(recovered, null, true, true); // Legacy journal retains only the original closure digest.
        Check(applied, null, false, false);
        Check(applied, proposal, true, false);
        var wrongSource = receipt with { SourceDigest = "sha256:" + new string('f', 64) };
        Check(recovered with { Receipt = wrongSource }, null, true, false);
        foreach (var other in new[]
        {
            wrongSource, receipt with { SnapshotDigest = new string('1', 64) },
            receipt with { SavedRevision = 7 }, receipt with { ContentRevision = 10 },
            receipt with { OperationId = Guid.NewGuid() }, receipt with { AdmissionDigest = new string('2', 64) }
        })
        {
            Check(applied with { Receipt = other }, proposal, false, false);
            Check(recovered with { Receipt = other }, proposal, true, false);
        }
        foreach (var state in new[] { WorkspaceRuleUpdateState.NoMutation, WorkspaceRuleUpdateState.PreservedBranchOnly })
            Check(new(WorkspaceContinuationRestoreOutcome.Conflict)
                { RuleUpdate = new(pending.OperationId, pending.AdmissionDigest, decision, state) }, null, true, true);
        Console.WriteLine("PASS amendment receipts match the proposed local rule data and revisions");
    }

    private static void ScopeAndNullAreNotAuthority()
    {
        Require(Sr5AmendReviewPresentation.Supports("sr5") && !Sr5AmendReviewPresentation.Supports("sr6")
            && !Sr5AmendReviewPresentation.Supports(null) && !Sr5AmendReviewPresentation.Supports("SR5"), "SR5 scope leaked.");
        var branch = Comparison(4);
        var amend = Comparison(8);
        var preview = Preview() with { Calculated = branch, AmendOnly = amend };
        var row = Sr5AmendReviewPresentation.Rows(preview, 0, CharacterRuleEffectSection.Attributes).Single();
        Require(row.Detail.Contains("Incoming rules: 8") && !row.Detail.Contains("Incoming rules: 4"), "Complete branch substituted for same runner.");
        var completeRow = Sr5AmendReviewPresentation.Rows(preview, 0, CharacterRuleEffectSection.Attributes, false).Single();
        Require(completeRow.Detail.Contains("Chosen copy: 4") && !completeRow.Detail.Contains("Chosen copy: 8"), "Same runner substituted for complete branch.");
        Require(ReferenceEquals(preview.Calculated, branch) && ReferenceEquals(preview.AmendOnly, amend), "Display replaced a comparison.");
        var unavailable = preview with { AmendOnly = null, AmendOnlyUnavailableReason = "amend-only-not-calculated" };
        Require(Sr5AmendReviewPresentation.Summary(unavailable).Contains("not supplied"), "Null interpreted as unchanged.");
        Require(!Sr5AmendReviewPresentation.Rows(unavailable, 0, CharacterRuleEffectSection.Attributes).Single().Detail.Contains("Incoming rules: 4"), "Null fell back to branch values.");
        var missingBranch = preview with { Calculated = null };
        Require(Sr5AmendReviewPresentation.Summary(missingBranch, false).Contains("complete-branch calculation was not supplied"), "Missing complete branch used the same runner.");
        Require(!Sr5AmendReviewPresentation.Rows(missingBranch, 0, CharacterRuleEffectSection.Attributes, false).Single().Detail.Contains("Chosen copy: 8"), "Missing branch fell back to amend values.");
        Require(Sr5AmendReviewPresentation.Summary(preview with { AmendOnly = Comparison(3, changes: false) }).Contains("Unavailable effects may still differ"), "Zero rows overstated completeness.");
    }

    private static void SameRunnerCannotConfirmCompleteBranch()
    {
        var scope = new Sr5AmendReviewScope("sr5");
        Require(scope.CanConfirm && !scope.IsAmendOnly, "The initial complete-branch review cannot confirm.");
        scope.SelectComparison(1);
        Require(scope.IsAmendOnly && !scope.CanConfirm, "The same-runner preview permits adopting a complete branch.");
        Require(scope.CaptureConfirmation() is null && !scope.IsConfirmationCurrent(null), "Preview-only confirmation was accepted.");
        // A cleared or unrecognized picker selection must not act as the full branch.
        foreach (int selection in new[] { -1, 2 })
        {
            scope.SelectComparison(selection);
            Require(!scope.CanConfirm && scope.CaptureConfirmation() is null, "An unknown comparison permits adoption.");
        }
        scope.SelectComparison(0);
        Require(scope.CanConfirm && !scope.IsAmendOnly && scope.IsConfirmationCurrent(scope.CaptureConfirmation()),
            "Returning to the complete branch does not allow a fresh explicit confirmation.");
    }

    private static void SwitchingComparisonRejectsPendingConfirmation()
    {
        var scope = new Sr5AmendReviewScope("sr5");
        object? pending = scope.CaptureConfirmation();
        scope.SelectComparison(0);
        Require(scope.IsConfirmationCurrent(pending), "An unchanged full comparison lost its confirmation.");
        scope.SelectComparison(1);
        Require(!scope.IsConfirmationCurrent(pending), "A late complete-branch decision survived a switch to preview.");
        scope.SelectComparison(0);
        Require(!scope.IsConfirmationCurrent(pending), "Returning to the complete branch revived an earlier decision.");
        object? fresh = scope.CaptureConfirmation();
        Require(scope.IsConfirmationCurrent(fresh), "A fresh complete-branch decision was rejected.");
        scope.SelectComparison(-1);
        scope.SelectComparison(0);
        Require(!scope.IsConfirmationCurrent(fresh), "Clearing and restoring the scope revived a pending decision.");
    }

    private static void ConfirmationStaysWithItsReviewPage()
    {
        var firstReview = new Sr5AmendReviewScope("sr5");
        var nextReview = new Sr5AmendReviewScope("sr5");
        object? firstDecision = firstReview.CaptureConfirmation();
        object? nextDecision = nextReview.CaptureConfirmation();
        Require(!nextReview.IsConfirmationCurrent(firstDecision) && !firstReview.IsConfirmationCurrent(nextDecision),
            "A late decision can confirm a different review page.");
        Require(firstReview.IsConfirmationCurrent(firstDecision) && nextReview.IsConfirmationCurrent(nextDecision),
            "The two issued display decisions were not independent.");
    }

    private static void Sr6ConfirmationScopeIsUnchanged()
    {
        var scope = new Sr5AmendReviewScope("sr6");
        object? pending = scope.CaptureConfirmation();
        foreach (int selection in new[] { 1, -1, 2, 0 })
        {
            scope.SelectComparison(selection);
            Require(scope.CanConfirm && !scope.IsAmendOnly && scope.IsConfirmationCurrent(pending),
                "SR5 comparison selection changed the SR6 confirmation path.");
        }
    }

    private static void TypedValuesAndUnknownsStayDistinct()
    {
        Require(Sr5AmendReviewPresentation.Value(Number(0), CharacterRuleEffectCoverage.Calculated) == "0", "Known zero lost.");
        Require(Sr5AmendReviewPresentation.Value(Number(-1.25m), CharacterRuleEffectCoverage.Partial) == "-1.25", "Typed decimal altered.");
        var flag = new CharacterRuleEffectValue("flag", "Selected", CharacterRuleEffectMetric.Selected, "", CharacterRuleEffectValueState.Known, Flag: true);
        Require(Sr5AmendReviewPresentation.Value(flag, CharacterRuleEffectCoverage.Calculated) == "Yes", "Typed flag lost.");
        var text = new CharacterRuleEffectValue("damage", "Damage", CharacterRuleEffectMetric.Damage, "", CharacterRuleEffectValueState.Known, Text: "12P");
        Require(Sr5AmendReviewPresentation.Value(text, CharacterRuleEffectCoverage.Calculated) == "12P", "Typed text lost.");
        foreach (var coverage in new[] { CharacterRuleEffectCoverage.Partial, CharacterRuleEffectCoverage.Unavailable })
            Require(Sr5AmendReviewPresentation.Value(null, coverage).Contains("unknown"), "Unknown absence became zero or removal.");
        Require(Sr5AmendReviewPresentation.Value(null, CharacterRuleEffectCoverage.Calculated).Contains("Not present"), "Calculated absence lost.");
        Require(Sr5AmendReviewPresentation.Value(null, CharacterRuleEffectCoverage.NotSelected) == "Not selected", "Unselected treated as unknown value.");
        Require(Sr5AmendReviewPresentation.Value(null, CharacterRuleEffectCoverage.NotApplicable) == "Not applicable", "Inapplicable treated as unknown value.");
        var unknown = new CharacterRuleEffectValue("private", "Value", CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Unavailable,
            UnavailableReason: "Exception token=private-value /private/runner");
        Require(Sr5AmendReviewPresentation.Value(unknown, CharacterRuleEffectCoverage.Partial) == "This value could not be calculated.", "Technical error reached display.");
    }

    private static void DuplicatesAndCoverageRemainVisible()
    {
        var comparison = Comparison(8, ambiguous: true);
        var preview = Preview() with { AmendOnly = comparison };
        Require(Sr5AmendReviewPresentation.Rows(preview, 0, CharacterRuleEffectSection.Attributes).Single().Detail.Contains("no proven one-to-one match"), "Duplicate match invented.");
        var unpaired = new CharacterRuleEffectComparisonDisplay(comparison.Before, comparison.After,
            [new(CharacterRuleEffectSection.Attributes, Number(3), null, CharacterRuleEffectCoverage.Calculated, CharacterRuleEffectCoverage.Calculated, true)], []);
        string unpairedDetail = Sr5AmendReviewPresentation.Rows(preview with { AmendOnly = unpaired }, 0, CharacterRuleEffectSection.Attributes).Single().Detail;
        Require(unpairedDetail.Contains("Phone rules: 3") && !unpairedDetail.Contains("Incoming rules:") && !unpairedDetail.Contains("Not present"), "An unpaired occurrence implied removal.");
        Require(Sr5AmendReviewPresentation.Rows(preview, 1, CharacterRuleEffectSection.Attributes).Count() == 2, "Supplied projections collapsed into an inferred pair.");
        var shared = comparison.Before;
        preview = preview with { AmendOnly = new(shared, shared, [], []) };
        var values = Sr5AmendReviewPresentation.Rows(preview, 1, CharacterRuleEffectSection.Attributes).ToArray();
        Require(values[0].Detail.StartsWith("Phone rules:") && values[1].Detail.StartsWith("Incoming rules:"), "Identical projections lost their side labels.");
        int sectionCount = Enum.GetValues<CharacterRuleEffectSection>().Length;
        Require(Sr5AmendReviewPresentation.Rows(preview, 2, CharacterRuleEffectSection.Attributes).Count() == sectionCount + 2 * (sectionCount - 1),
            "Coverage omitted equal or uncalculated sections.");
        Require(Sr5AmendReviewPresentation.Summary(preview).Contains("Coverage is incomplete"), "Incomplete inventory reported as complete.");
    }

    private static void SourcesKeepOrderAndPrivateDetailsStayHidden()
    {
        var preview = Preview() with
        {
            Incoming = Binding() with
            {
                OrderedCustomSources = [new("rules", "amend", "sources/z-first.xml", "private-checksum"),
                    new("rules", "override", "sources/a-second.xml", "private-checksum")]
            }
        };
        var sources = Sr5AmendReviewPresentation.Rows(preview, 3, CharacterRuleEffectSection.Attributes).ToArray();
        int first = Array.FindIndex(sources, row => row.Detail.Contains("z-first.xml"));
        int second = Array.FindIndex(sources, row => row.Detail.Contains("a-second.xml"));
        Require(first >= 0 && second > first && sources[first].Title.EndsWith("Custom source 1"), "Incoming source order sorted or lost.");
        Require(sources[first].Detail.Contains("Amend existing rules") && sources[second].Detail.Contains("Replace matching rules"), "Source modes lost.");
        string rendered = string.Join("\n", sources.Select(row => row.Title + row.Detail));
        Require(!rendered.Contains("private-owner") && !rendered.Contains("private-checksum") && !rendered.Contains("sources/"), "Private binding details exposed.");
        foreach (string value in new[] { "Exception token=private-value", "System.InvalidOperationException", "/private/runner", "C:\\private\\runner", "person@example.invalid", new string('a', 64), "{\"private\":true}" })
        {
            Require(Sr5AmendReviewPresentation.DisplayName(value) == "Detail unavailable", "Private display detail exposed.");
            Require(!Sr5AmendReviewPresentation.UnavailableReason(value).Contains(value), "Unknown reason exposed.");
        }
    }

    private static void BothComparisonPathsSanitizeEverySurfaceWithoutChangingData()
    {
        // Synthetic only: private markers exercise both comparisons, never a runner.
        var branch = PrivateComparison(400.25m, "branch-private-marker");
        var amend = PrivateComparison(800.75m, "amend-private-marker");
        WorkspaceCurrentRuleEnvironmentBinding Sources(string profile, int content, int saved) => Binding() with
        {
            ChosenRuleProfileId = profile,
            ContentRevision = content,
            SavedRevision = saved,
            RequiredRulePacks = [new("Fixture package", "1.2.3")],
            RequiredAssets = [new("rules", "amend", "sources/required.xml", "source-private-marker"),
                new("rules", "append", "/private/source-private-marker/required.xml", "source-private-marker")],
            OrderedCustomSources = [new("rules", "amend", "sources/z-first.xml", "source-private-marker"),
                new("rules", "override", "sources/a-second.xml", "source-private-marker")]
        };
        var preview = new WorkspaceRuleUpdatePreview(Sources("Phone profile", 11, 12), Sources("Chosen profile", 21, 22),
            ["Named catalog change", "Exception token=effect-private-marker /private/source"], "Exception token=explanation-private-marker")
        { Calculated = branch, AmendOnly = amend, NewLocalRevision = 99 };
        byte[] retained = JsonSerializer.SerializeToUtf8Bytes(preview);
        foreach (string language in new[] { "en", "de", "es" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            foreach (bool amendOnly in new[] { false, true })
            {
                var comparison = amendOnly ? amend : branch;
                var changes = Sr5AmendReviewPresentation.Rows(preview, 0, CharacterRuleEffectSection.Attributes, amendOnly).ToArray();
                var values = Sr5AmendReviewPresentation.Rows(preview, 1, CharacterRuleEffectSection.Attributes, amendOnly).ToArray();
                var coverage = Sr5AmendReviewPresentation.Rows(preview, 2, CharacterRuleEffectSection.Attributes, amendOnly).ToArray();
                var sources = Sr5AmendReviewPresentation.Rows(preview, 3, CharacterRuleEffectSection.Attributes, amendOnly).ToArray();
                Require(changes.Length == comparison.Changes.Count && changes.Length > 24, "Changed rows were omitted or truncated before paging.");
                for (int index = 0; index < 32; index++)
                    Require(changes[index + 5].Title.StartsWith("Entry " + index + " · ", StringComparison.Ordinal)
                        && changes[index + 5].Detail.Contains((index + 1).ToString(CultureInfo.CurrentCulture)), "A supplied changed row lost its identity or numeric value.");
                int supplied = comparison.Before.Sections.Single(row => row.Section == CharacterRuleEffectSection.Attributes).Values.Count;
                Require(values.Length == (amendOnly ? supplied * 2 : supplied), "Supplied values or complete-branch pairing changed.");
                Require(coverage.Length == comparison.Before.Sections.Count * 3, "Coverage or individual limitation rows were omitted.");
                Require(sources.Length == (amendOnly ? 15 : 17), "Required provenance, sources or catalog rows were omitted.");
                string display = Sr5AmendReviewPresentation.Revisions(preview) + "\n"
                    + Sr5AmendReviewPresentation.Summary(preview, amendOnly) + "\n"
                    + Sr5AmendReviewPresentation.SectionCoverage(preview, CharacterRuleEffectSection.Attributes, amendOnly) + "\n"
                    + string.Join("\n", changes.Concat(values).Concat(coverage).Concat(sources).Select(row => row.Title + "\n" + row.Detail));
                foreach (string marker in new[] { "branch-private-marker", "amend-private-marker", "source-private-marker", "effect-private-marker", "explanation-private-marker", "private-owner", "private-character", "private-capture", "private-packages", "/private/", "C:\\private\\", "sources/" })
                    Require(!display.Contains(marker, StringComparison.Ordinal), "Private material reached a comparison display.");
                decimal chosen = amendOnly ? 800.75m : 400.25m;
                decimal other = amendOnly ? 400.25m : 800.75m;
                Require(changes[0].Detail.Contains(chosen.ToString(CultureInfo.CurrentCulture))
                    && !changes[0].Detail.Contains(other.ToString(CultureInfo.CurrentCulture)), "The selected comparison's numeric value was changed or substituted.");
                Require(display.Contains("12P") && display.Contains("14P"), "Safe scalar text was suppressed.");
                Require(display.Contains("Before Body") && display.Contains("After Body"), "Distinct supplied labels were lost.");
                Require(display.Contains("Phone profile") && display.Contains("Chosen profile") && display.Contains("Fixture package")
                    && display.Contains("1.2.3") && display.Contains("required.xml") && display.Contains("append"), "Available source provenance was suppressed.");
                string revisions = Sr5AmendReviewPresentation.Revisions(preview);
                Require(new[] { "11", "12", "21", "22", "99" }.All(revisions.Contains), "Input or proposed revision provenance was omitted.");
                Require(display.Contains(amendOnly ? "Same runner source change" : "Complete copy source change"), "Selected projection source information was lost.");
                Require(display.Contains("Named catalog change") == !amendOnly, "Complete-copy catalog information crossed comparison scopes.");
                int first = Array.FindIndex(sources, row => row.Detail.Contains("z-first.xml"));
                int second = Array.FindIndex(sources, row => row.Detail.Contains("a-second.xml"));
                Require(first >= 0 && second > first, "Source order changed.");
                Require(JsonSerializer.SerializeToUtf8Bytes(preview).AsSpan().SequenceEqual(retained), "Rendering changed an original preview property or retained source value.");
                Require(ReferenceEquals(preview.Calculated, branch) && ReferenceEquals(preview.AmendOnly, amend), "Rendering replaced comparison data.");
            }
        }
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    private static CharacterRuleEffectComparisonDisplay PrivateComparison(decimal chosen, string marker)
    {
        CharacterRuleEffectValue Numeric(decimal number, string label) => new(marker + "-entity", label, CharacterRuleEffectMetric.Total,
            "/private/" + marker + "/context", CharacterRuleEffectValueState.Known, Number: number, Occurrence: 1);
        var before = new List<CharacterRuleEffectValue>
        {
            Numeric(3, "Before Body"),
            new("text", "C:\\private\\" + marker, CharacterRuleEffectMetric.Damage, "", CharacterRuleEffectValueState.Known, Text: "/private/" + marker + "/scalar"),
            new("unknown", "Unknown value", CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Unavailable, UnavailableReason: "Exception token=" + marker),
            new("safe-text", "Damage", CharacterRuleEffectMetric.Damage, "", CharacterRuleEffectValueState.Known, Text: "12P"),
            new("flag", "Selected", CharacterRuleEffectMetric.Selected, "", CharacterRuleEffectValueState.Known, Flag: false)
        };
        var after = new List<CharacterRuleEffectValue>
        {
            Numeric(chosen, "After Body"),
            new("text", "C:\\private\\" + marker, CharacterRuleEffectMetric.Damage, "", CharacterRuleEffectValueState.Known, Text: "Exception token=" + marker),
            new("unknown", "Unknown value", CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Unavailable, UnavailableReason: "Exception token=" + marker),
            new("safe-text", "Damage", CharacterRuleEffectMetric.Damage, "", CharacterRuleEffectValueState.Known, Text: "14P"),
            new("flag", "Selected", CharacterRuleEffectMetric.Selected, "", CharacterRuleEffectValueState.Known, Flag: true)
        };
        for (int index = 0; index < 32; index++)
        {
            before.Add(new("entry-" + index, "Entry " + index, CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Known, Number: index));
            after.Add(new("entry-" + index, "Entry " + index, CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Known, Number: index + 1));
        }
        CharacterRuleEffectProjection Projection(IReadOnlyList<CharacterRuleEffectValue> values) => new(
            new("synthetic", 1, 2, marker, marker, marker, marker, marker, marker, marker, marker),
            Enum.GetValues<CharacterRuleEffectSection>().Select(section => new CharacterRuleEffectSectionProjection(section,
                section == CharacterRuleEffectSection.Attributes ? CharacterRuleEffectCoverage.Partial : CharacterRuleEffectCoverage.Unavailable,
                section == CharacterRuleEffectSection.Attributes ? values : [], ["Exception token=" + marker + " /private/diagnostic"])).ToArray());
        return new(Projection(before), Projection(after), before.Select((value, index) => new CharacterRuleEffectChange(
                CharacterRuleEffectSection.Attributes, value, after[index], CharacterRuleEffectCoverage.Partial, CharacterRuleEffectCoverage.Partial, false)).ToArray(),
            [marker.StartsWith("branch") ? "Complete copy source change" : "Same runner source change", "/private/" + marker + "/catalog"]);
    }

    private static void CompleteInventoryPreservesPairingAndEveryOccurrence()
    {
        CharacterRuleEffectValue Entry(string entity, int occurrence, decimal number, CharacterRuleEffectMetric metric = CharacterRuleEffectMetric.Total)
            => new(entity, entity, metric, "", CharacterRuleEffectValueState.Known, Number: number, Occurrence: occurrence);
        CharacterRuleEffectValue[] before = [Entry("unique", 1, 1), Entry("duplicate", 1, 2), Entry("duplicate", 2, 3, CharacterRuleEffectMetric.Rating), Entry("removed", 1, 4)];
        CharacterRuleEffectValue[] after = [Entry("unique", 1, 11), Entry("duplicate", 1, 12), Entry("duplicate", 2, 13, CharacterRuleEffectMetric.DicePool), Entry("added", 1, 14)];
        CharacterRuleEffectProjection Projection(CharacterRuleEffectValue[] values) => new(
            Comparison(1).Before.Binding, Enum.GetValues<CharacterRuleEffectSection>().Select(section => new CharacterRuleEffectSectionProjection(
                section, CharacterRuleEffectCoverage.Calculated, section == CharacterRuleEffectSection.Attributes ? values : [], [])).ToArray());
        var comparison = new CharacterRuleEffectComparisonDisplay(Projection(before), Projection(after), [], []);
        var preview = Preview() with { Calculated = comparison, AmendOnly = comparison };
        var complete = Sr5AmendReviewPresentation.Rows(preview, 1, CharacterRuleEffectSection.Attributes, false).ToArray();
        Require(complete.Length == 7, "The complete inventory's row count or identity pairing changed.");
        // Core orders each projection by entity, then occurrence, metric and qualifier.
        var unique = complete.Single(row => row.Title.StartsWith("unique", StringComparison.Ordinal));
        var lines = unique.Detail.Split('\n');
        Require(lines.Contains("Phone copy: 1") && lines.Contains("Chosen copy: 11"), "A unique identity lost its pairing.");
        var duplicates = complete.Where(row => row.Title.StartsWith("duplicate")).ToArray();
        Require(duplicates.Length == 4 && duplicates.All(row => row.Detail.Contains("no proven one-to-one match")
            && !row.Detail.Contains("Not present") && !(row.Detail.Contains("Phone copy:") && row.Detail.Contains("Chosen copy:"))),
            "Duplicate occurrences acquired a fabricated match or removal.");
        Require(complete.Single(row => row.Title.StartsWith("removed")).Detail.Contains("Chosen copy: Not present")
            && complete.Single(row => row.Title.StartsWith("added")).Detail.Contains("Phone copy: Not present"), "Known additions or removals lost their coverage semantics.");
        Require(Sr5AmendReviewPresentation.Rows(preview, 1, CharacterRuleEffectSection.Attributes).Count() == 8, "Same-runner projections were paired as complete copies.");
    }

    private static CharacterRuleEffectValue Number(decimal value) => new("body", "Body", CharacterRuleEffectMetric.Total, "", CharacterRuleEffectValueState.Known, Number: value);

    private static CharacterRuleEffectComparisonDisplay Comparison(decimal after, bool changes = true, bool ambiguous = false)
    {
        var beforeValue = Number(3);
        var afterValue = Number(after);
        CharacterRuleEffectProjection Projection(CharacterRuleEffectValue value) => new(
            new("synthetic", 1, 1, "binding", "character", "auxiliary", "capture", "packages", "profile", "fingerprint", "outcome"),
            Enum.GetValues<CharacterRuleEffectSection>().Select(section => section == CharacterRuleEffectSection.Attributes
                ? new CharacterRuleEffectSectionProjection(section, CharacterRuleEffectCoverage.Calculated, [value], [])
                : new CharacterRuleEffectSectionProjection(section, CharacterRuleEffectCoverage.Unavailable, [], ["synthetic-private-diagnostic"])).ToArray());
        return new(Projection(beforeValue), Projection(afterValue), changes
            ? [new(CharacterRuleEffectSection.Attributes, beforeValue, afterValue, CharacterRuleEffectCoverage.Calculated, CharacterRuleEffectCoverage.Calculated, ambiguous)] : [], []);
    }

    private static WorkspaceRuleUpdatePreview Preview() => new(Binding(), Binding(), [], "synthetic-private-diagnostic");
    private static WorkspaceCurrentRuleEnvironmentBinding Binding() => new(
        "synthetic", "private-owner", new("synthetic"), 1, 1, "private-character", "private-capture", "private-policy", "Test profile",
        "compatibility", "resolver", "ordered", "private-packages", Array.Empty<ArtifactVersionReference>(), [], []);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
