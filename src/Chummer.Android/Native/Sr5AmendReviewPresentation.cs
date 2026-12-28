using System.Globalization;
using System.Text.RegularExpressions;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// A display guard, never write authority. A confirmation belongs to one page
// and one uninterrupted complete-branch selection, including across modal close.
internal sealed class Sr5AmendReviewScope(string? ruleset)
{
    private readonly bool _sr5 = Sr5AmendReviewPresentation.Supports(ruleset);
    private int _comparison;
    private object _selection = new();

    internal bool IsAmendOnly => _sr5 && _comparison == 1;
    internal bool CanConfirm => !_sr5 || _comparison == 0;

    internal void SelectComparison(int comparison)
    {
        if (!_sr5 || _comparison == comparison) return;
        _comparison = comparison;
        _selection = new();
    }

    internal object? CaptureConfirmation() => CanConfirm ? _selection : null;
    internal bool IsConfirmationCurrent(object? selection)
        => selection is not null && CanConfirm && ReferenceEquals(selection, _selection);
}

// Display only. The same-runner observation never replaces the complete-branch
// comparison, the issued review, or Core's authority to preserve and adopt.
internal static class Sr5AmendReviewPresentation
{
    internal static bool Supports(string? ruleset) => string.Equals(ruleset, "sr5", StringComparison.Ordinal);

    internal static string Text(string key, string fallback) => PhoneStrings.Get("Sr5AmendReview" + key, fallback);
    internal static string Format(string key, string fallback, params object[] args)
        => PhoneStrings.Format("Sr5AmendReview" + key, fallback, args);

    internal static string Section(CharacterRuleEffectSection section)
        => Text("Section" + section, Text("SectionOther", "Other effects"));

    private static CharacterRuleEffectComparisonDisplay? Comparison(WorkspaceRuleUpdatePreview preview, bool amendOnly)
        => amendOnly ? preview.AmendOnly : preview.Calculated;

    internal static string Revisions(WorkspaceRuleUpdatePreview preview)
    {
        string text = Format("Revisions", "Phone copy: content revision {0}; saved revision {1}.\nChosen copy: content revision {2}; saved revision {3}.",
            preview.Current.ContentRevision, preview.Current.SavedRevision, preview.Incoming.ContentRevision, preview.Incoming.SavedRevision);
        if (preview.Calculated is { } calculated)
            text += "\n" + Format("CalculatedRevisions", "Complete-branch calculation inputs: phone content {0}, saved {1}; chosen content {2}, saved {3}.",
                calculated.Before.Binding.ContentRevision, calculated.Before.Binding.SavedRevision,
                calculated.After.Binding.ContentRevision, calculated.After.Binding.SavedRevision);
        if (preview.NewLocalRevision is { } revision)
            text += "\n" + Format("ProposedRevision", "Proposed local revision after confirmation: {0}. The chosen source revision stays preserved separately.", revision);
        return text;
    }

    private static string Unavailable(WorkspaceRuleUpdatePreview preview, bool amendOnly)
        => amendOnly ? UnavailableReason(preview.AmendOnlyUnavailableReason)
            : Text("BranchUnavailable", "The complete-branch calculation was not supplied. Retained source information is available. This display does not change permission to apply the review.");

    internal static string Summary(WorkspaceRuleUpdatePreview preview, bool amendOnly = true)
    {
        if (Comparison(preview, amendOnly) is not { } comparison) return Unavailable(preview, amendOnly);
        string changes = comparison.Changes.Count == 0
            ? amendOnly ? Text("NoChanges", "No changed values were supplied for the same runner. Unavailable effects may still differ.")
                : Text("BranchNoChanges", "No changed values were supplied for the complete copies. Unavailable effects may still differ.")
            : amendOnly ? Format("Changes", "{0} changed values supplied for the same runner. Review both rule sets below.", comparison.Changes.Count)
                : Format("BranchChanges", "{0} changed values supplied for the complete copies. Review the phone and chosen copies below.", comparison.Changes.Count);
        return changes + "\n" + (comparison.IsComplete
            ? Text("Complete", "Both calculations report complete coverage for their declared sections.")
            : Text("Incomplete", "Coverage is incomplete. Unknown or uncalculated effects may differ, even in sections with no changed values."));
    }

    // Reason strings can contain diagnostics. Only recognized reasons become copy;
    // an unknown reason must never reveal an exception, identity, path or source bytes.
    internal static string UnavailableReason(string? reason) => reason switch
    {
        "amend-only-not-calculated" => Text("NotCalculated", "A same-runner calculation was not supplied. Review the complete branch and retained sources separately."),
        _ => Text("Unavailable", "The same runner could not be compared under both rule sets. This does not mean its effects are unchanged.")
    };

    internal static string Coverage(CharacterRuleEffectCoverage coverage) => coverage switch
    {
        CharacterRuleEffectCoverage.Calculated => Text("Calculated", "Calculated values available"),
        CharacterRuleEffectCoverage.Partial => Text("Partial", "Some effects are unknown"),
        CharacterRuleEffectCoverage.NotSelected => Text("NotSelected", "Not selected"),
        CharacterRuleEffectCoverage.NotApplicable => Text("NotApplicable", "Not applicable"),
        _ => Text("Unknown", "Unavailable; effects are unknown")
    };

    internal static string SectionCoverage(WorkspaceRuleUpdatePreview preview, CharacterRuleEffectSection section, bool amendOnly = true)
    {
        if (Comparison(preview, amendOnly) is not { } comparison) return Unavailable(preview, amendOnly);
        var before = comparison.Before.Sections.Single(row => row.Section == section);
        var after = comparison.After.Sections.Single(row => row.Section == section);
        return Sides(CoverageDetail(before), CoverageDetail(after), amendOnly);
    }

    internal static string Value(CharacterRuleEffectValue? value, CharacterRuleEffectCoverage coverage)
    {
        if (value is null)
            return coverage switch
            {
                CharacterRuleEffectCoverage.Calculated => Text("Absent", "Not present in this calculation"),
                CharacterRuleEffectCoverage.NotSelected => Text("NotSelected", "Not selected"),
                CharacterRuleEffectCoverage.NotApplicable => Text("NotApplicable", "Not applicable"),
                _ => Text("Unknown", "Unavailable; effects are unknown")
            };
        if (value.State != CharacterRuleEffectValueState.Known) return Text("ValueUnavailable", "This value could not be calculated.");
        if (value.Number is { } number) return number.ToString("0.############################", CultureInfo.CurrentCulture);
        if (value.Flag is { } flag) return flag ? Text("Yes", "Yes") : Text("No", "No");
        return value.Text is { } text ? DisplayName(text) : Text("ValueUnavailable", "This value could not be calculated.");
    }

    internal static IEnumerable<RuleUpdateReviewRow> Rows(WorkspaceRuleUpdatePreview preview, int view, CharacterRuleEffectSection section, bool amendOnly = true)
    {
        if (view == 3) return SourceRows(preview, amendOnly);
        if (Comparison(preview, amendOnly) is not { } comparison)
            return [new(amendOnly ? Text("SameRunner", "Same phone runner, incoming rules") : Text("CompleteBranch", "Compare both copies"), () => Unavailable(preview, amendOnly))];
        if (view == 2) return CoverageRows(comparison, amendOnly);
        if (view == 1) return amendOnly ? ValueRows(comparison, section) : CompleteValueRows(comparison, section);
        // Consume the canonical typed differences; do not infer mechanics or pair
        // duplicate occurrences by ordinal, label or position on the phone.
        return comparison.Changes.Where(row => row.Section == section).Select(row => ChangeRow(row, amendOnly));
    }

    private static RuleUpdateReviewRow ChangeRow(CharacterRuleEffectChange change, bool amendOnly)
        => ComparisonRow(change.Before, change.After, change.BeforeCoverage, change.AfterCoverage, change.AmbiguousIdentity, amendOnly);

    private static RuleUpdateReviewRow ComparisonRow(CharacterRuleEffectValue? beforeValue, CharacterRuleEffectValue? afterValue,
        CharacterRuleEffectCoverage beforeCoverage, CharacterRuleEffectCoverage afterCoverage, bool ambiguousIdentity, bool amendOnly)
        => new(ValueTitle(afterValue ?? beforeValue), () =>
        {
            string before = ValueDetail(beforeValue, beforeCoverage);
            string after = ValueDetail(afterValue, afterCoverage);
            if (beforeValue is not null && afterValue is not null && beforeValue.Label != afterValue.Label)
            {
                before += "\n" + Format("ValueLabel", "Label: {0}", DisplayName(beforeValue.Label));
                after += "\n" + Format("ValueLabel", "Label: {0}", DisplayName(afterValue.Label));
            }
            if (ambiguousIdentity)
                return Text("Unpaired", "These duplicate entries have no proven one-to-one match.")
                    + (beforeValue is null ? string.Empty : "\n" + SideValue(before, true, amendOnly))
                    + (afterValue is null ? string.Empty : "\n" + SideValue(after, false, amendOnly));
            return Sides(before, after, amendOnly);
        });

    private static string ValueTitle(CharacterRuleEffectValue? value)
        => value is null ? Text("ValueOther", "Value") : DisplayName(value.Label) + " · "
            + Text("Metric" + value.Metric, Text("ValueOther", "Value"));

    private static string ValueDetail(CharacterRuleEffectValue? value, CharacterRuleEffectCoverage coverage)
        => Value(value, coverage) + (value is null ? string.Empty
            : "\n" + Format("Occurrence", "Entry {0} within this calculation", value.Occurrence)
                + (string.IsNullOrWhiteSpace(value.Qualifier) ? string.Empty
                    : "\n" + Format("Context", "Context: {0}", DisplayName(value.Qualifier))));

    private static string Sides(string before, string after, bool amendOnly)
        => amendOnly ? Format("Sides", "Phone rules: {0}\nIncoming rules: {1}", before, after)
            : Format("BranchSides", "Phone copy: {0}\nChosen copy: {1}", before, after);

    private static string SideValue(string value, bool before, bool amendOnly)
        => amendOnly ? Format(before ? "PhoneValue" : "IncomingValue", before ? "Phone rules: {0}" : "Incoming rules: {0}", value)
            : Format(before ? "PhoneCopyValue" : "ChosenCopyValue", before ? "Phone copy: {0}" : "Chosen copy: {0}", value);

    private static IEnumerable<RuleUpdateReviewRow> ValueRows(CharacterRuleEffectComparisonDisplay comparison, CharacterRuleEffectSection section)
    {
        // List each projection independently. Only Changes carries Core's pairing.
        foreach (var (projection, before) in new[] { (comparison.Before, true), (comparison.After, false) })
        {
            var supplied = projection.Sections.Single(row => row.Section == section);
            foreach (var value in supplied.Values)
                yield return new(ValueTitle(value), () => Format(before ? "PhoneValue" : "IncomingValue",
                    before ? "Phone rules: {0}" : "Incoming rules: {0}", ValueDetail(value, supplied.Coverage)));
        }
    }

    private static IEnumerable<RuleUpdateReviewRow> CompleteValueRows(CharacterRuleEffectComparisonDisplay comparison, CharacterRuleEffectSection section)
    {
        // Preserve the complete-branch inventory's existing identity/metric/context
        // pairing. Occurrences distinguish duplicates only within a projection.
        var before = comparison.Before.Sections.Single(row => row.Section == section);
        var after = comparison.After.Sections.Single(row => row.Section == section);
        var oldValues = before.Values.ToLookup(Key);
        var newValues = after.Values.ToLookup(Key);
        var duplicateEntities = before.Values.GroupBy(value => value.Entity)
            .Concat(after.Values.GroupBy(value => value.Entity))
            .Where(group => group.Select(value => value.Occurrence).Distinct().Skip(1).Any())
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var key in oldValues.Select(group => group.Key).Concat(newValues.Select(group => group.Key)).Distinct())
        {
            var oldRows = oldValues[key].ToArray();
            var newRows = newValues[key].ToArray();
            if (!duplicateEntities.Contains(key.Item1) && oldRows.Length <= 1 && newRows.Length <= 1)
                yield return ComparisonRow(oldRows.SingleOrDefault(), newRows.SingleOrDefault(), before.Coverage, after.Coverage, false, false);
            else
            {
                foreach (var row in oldRows)
                    yield return ComparisonRow(row, null, before.Coverage, after.Coverage, true, false);
                foreach (var row in newRows)
                    yield return ComparisonRow(null, row, before.Coverage, after.Coverage, true, false);
            }
        }
        static (string, CharacterRuleEffectMetric, string) Key(CharacterRuleEffectValue value)
            => (value.Entity, value.Metric, value.Qualifier);
    }

    private static IEnumerable<RuleUpdateReviewRow> CoverageRows(CharacterRuleEffectComparisonDisplay comparison, bool amendOnly)
    {
        foreach (var before in comparison.Before.Sections)
        {
            var after = comparison.After.Sections.Single(row => row.Section == before.Section);
            yield return new(Section(before.Section), () => Sides(CoverageDetail(before), CoverageDetail(after), amendOnly));
            // Keep every supplied reason row without rendering diagnostic strings.
            foreach (var (projection, phone) in new[] { (before, true), (after, false) })
                for (int index = 0; index < projection.Reasons.Count; index++)
                    yield return new(Section(before.Section) + " · " + SideValue(
                        Format("LimitationNumber", "Calculation limitation {0}", index + 1), phone, amendOnly),
                        () => Text("LimitationDetail", "This calculation reported a limitation. Unavailable effects remain unknown."));
        }
    }

    private static string CoverageDetail(CharacterRuleEffectSectionProjection section)
        => Coverage(section.Coverage) + (section.Reasons.Count == 0 ? string.Empty
            : "\n" + Format("CoverageReasons", "{0} calculation limitations reported. Unavailable values remain unknown.", section.Reasons.Count));

    internal static IEnumerable<RuleUpdateReviewRow> SourceRows(WorkspaceRuleUpdatePreview preview, bool amendOnly = true)
    {
        yield return new(Text("Sources", "Retained sources"), () => amendOnly ? Text("SourceScope",
            "The same saved phone runner is calculated with each retained rule set. Incoming custom sources keep their supplied order. This preview saves nothing.")
            : Text("BranchSourceScope", "Each complete copy uses its retained rule set. Custom sources keep their supplied order. Confirmation uses the complete chosen copy."));
        foreach (var row in BindingRows(amendOnly ? Text("PhoneRules", "Phone rules") : Text("PhoneCopy", "Phone copy"), preview.Current)) yield return row;
        foreach (var row in BindingRows(amendOnly ? Text("IncomingRules", "Incoming rules") : Text("ChosenCopy", "Chosen copy"), preview.Incoming)) yield return row;
        if (!amendOnly)
            foreach (string effect in preview.Effects)
                yield return new(Text("SourceComparison", "Source / catalog comparison"), () => DisplayName(effect));
        if (Comparison(preview, amendOnly) is { } comparison)
            foreach (string source in comparison.SourceChanges)
                yield return new(Text("ProjectionSource", "Calculation source / catalog information"), () => DisplayName(source));
    }

    private static IEnumerable<RuleUpdateReviewRow> BindingRows(string title, WorkspaceCurrentRuleEnvironmentBinding binding)
    {
        yield return new(title, () => Format("Profile", "Rule profile: {0}", DisplayName(binding.ChosenRuleProfileId))
            + "\n" + Format("BindingProvenance", "Content revision {0}; saved revision {1}\nSource order policy: {2}\nCapture fingerprint: recorded in the saved binding.\nPackage set fingerprint: recorded in the saved binding.",
                binding.ContentRevision, binding.SavedRevision, DisplayName(binding.SourceOrder.ToString())));
        for (int index = 0; index < binding.RequiredRulePacks.Count; index++)
        {
            var pack = binding.RequiredRulePacks[index];
            yield return new(title + " · " + Format("PackageNumber", "Package {0}", index + 1),
                () => Format("Package", "Package: {0}\nVersion: {1}", DisplayName(pack.Id), DisplayName(pack.Version)));
        }
        if (binding.RequiredRulePacks.Count == 0)
            yield return new(title, () => Text("NoPackages", "No named package versions were recorded. Saved fingerprints identify the inputs."));
        for (int index = 0; index < binding.RequiredAssets.Count; index++)
        {
            var source = binding.RequiredAssets[index];
            yield return new(title + " · " + Text("RequiredSource", "Required source") + " " + (index + 1).ToString(CultureInfo.CurrentCulture),
                () => SourceDetail(source.RelativePath, source.Mode));
        }
        for (int index = 0; index < binding.OrderedCustomSources.Count; index++)
        {
            var source = binding.OrderedCustomSources[index];
            yield return new(title + " · " + Format("SourceOrder", "Custom source {0}", index + 1), () => SourceDetail(source.RelativePath, source.Mode));
        }
        if (binding.RequiredRulePacks.Count == 0 && binding.RequiredAssets.Count == 0 && binding.OrderedCustomSources.Count == 0)
            yield return new(title, () => Text("NoSources", "No named sources were supplied. This does not establish that the rule sets are identical."));
    }

    private static string SourceDetail(string relativePath, string mode)
        => SourceName(relativePath) + "\n" + Format("SourceMode", "Use: {0}", mode switch
        {
            "amend" => Text("ModeAmend", "Amend existing rules"),
            "override" => Text("ModeOverride", "Replace matching rules"),
            _ => Text("ModeRecorded", "As recorded in the retained rules") + " · " + DisplayName(mode)
        });

    private static string SourceName(string relativePath)
    {
        // Only a display filename, never a private directory or an absolute path.
        if (relativePath.StartsWith('/') || relativePath.Contains('\\') || relativePath.Contains(':')
            || relativePath.Split('/').Any(part => part is ".." or ".")) return Text("HiddenDetail", "Detail unavailable");
        return DisplayName(relativePath.Split('/').Last());
    }

    internal static string DisplayName(string? value)
    {
        string text = value?.Trim() ?? string.Empty;
        if (text.Length is 0 or > 160 || text.Any(char.IsControl)
            || text.IndexOfAny(['{', '}', '[', ']', '<', '>', '/', '\\', ':', '@', '=']) >= 0
            || Regex.IsMatch(text, @"\b[0-9a-fA-F]{32,}\b|\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b")
            || Regex.IsMatch(text, @"\b(?:\w*exception|stacktrace|bearer|token|password|secret)\b", RegexOptions.IgnoreCase))
            return Text("HiddenDetail", "Detail unavailable");
        return text;
    }
}
