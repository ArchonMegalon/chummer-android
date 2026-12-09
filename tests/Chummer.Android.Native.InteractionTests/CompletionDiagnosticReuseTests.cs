using System.Reflection;
using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyScopedProfileInputs8576(CharacterCreationCompletionReviewInputs inputs)
    {
        Type scopeType = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationProfileInputRead8576", true)!;
        var begin = scopeType.GetMethod("Begin", BindingFlags.Static | BindingFlags.NonPublic)!;
        var matches = scopeType.GetMethod("Matches", BindingFlags.Static | BindingFlags.NonPublic)!;
        IDisposable Begin() => (IDisposable)begin.Invoke(null, null)!;
        bool Match(CharacterCreationCompletionReviewInputs value) => (bool)matches.Invoke(null, [value])!;
        bool Cold(CharacterCreationCompletionReviewInputs value)
            => value.SnapshotDigest == CharacterCreationCompletionReviewRules.ComputeInputsDigest(value);
        var options = inputs.Lifestyles.Qualities.Authority.Options.ToList();
        Require(options.Count > 0, "SETUP actual input quality catalog is empty.");
        var current = inputs with { Lifestyles = inputs.Lifestyles with
        {
            Qualities = inputs.Lifestyles.Qualities with
            { Authority = inputs.Lifestyles.Qualities.Authority with { Options = options } }
        } };
        using var hits = new ProfileInputReadCounter8576();
        Require(Cold(current) && Match(current) && hits.Count == 0,
            "Unscoped input comparison changed the cold contract or retained scope state.");
        using var outer = Begin();
        Require(Match(current) && Match(current) && hits.Count >= 2,
            "Scoped full-input comparison failed to use the real fresh-byte helper.");
        var original = options[0];
        try
        {
            options[0] = original with { Name = original.Name + " changed8576" };
            Require(!Cold(current) && !Match(current),
                "Nested input mutation escaped fresh reads with advertised authority/snapshot digests unchanged.");
        }
        finally { options[0] = original; }
        Require(Cold(current) && Match(current)
            && !Match(current with { SnapshotDigest = CharacterCreationFinalizationDigest.Compute("foreign-snapshot8576") }),
            "Restoration or an altered advertised digest reused an invalid comparison.");
        using (var inner = Begin())
        {
            bool orderRefused = false;
            try { outer.Dispose(); }
            catch (InvalidOperationException) { orderRefused = true; }
            Require(orderRefused && Match(current), "Out-of-order disposal corrupted a nested comparison scope.");
        }
        Require(Match(current), "Nested scope disposal failed to restore the parent scope.");
        int beforeThread = hits.Count;
        int ownerThread = Environment.CurrentManagedThreadId, observedThread = ownerThread;
        bool foreignMatched = false, foreignDisposeRefused = false;
        Exception? threadError = null;
        // Task.Run followed by a blocking wait can inline on the waiting pool
        // thread. Use a real distinct thread for this ThreadStatic boundary.
        var thread = new Thread(() =>
        {
            observedThread = Environment.CurrentManagedThreadId;
            try
            {
                foreignMatched = Match(current);
                try { outer.Dispose(); }
                catch (InvalidOperationException) { foreignDisposeRefused = true; }
            }
            catch (Exception error) { threadError = error; }
        }) { IsBackground = true };
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(10)) && observedThread != ownerThread && threadError is null,
            "SETUP distinct-thread comparison failed: " + threadError?.GetType().Name);
        Require(foreignMatched && hits.Count == beforeThread,
            "The private synchronous comparison scope flowed to a verified distinct thread.");
        Require(foreignDisposeRefused && Match(current), "Cross-thread disposal corrupted the owner scope.");
        outer.Dispose();
        int afterDispose = hits.Count;
        Require(Match(current) && hits.Count == afterDispose,
            "Disposed scope comparisons remained active instead of returning to cold validation.");
        Console.WriteLine("PASS real full-input scoped comparisons match cold hashing; nested catalog mutation with unchanged advertised digests, restoration, foreign snapshot, nesting, thread isolation and disposal verified");
    }

    private sealed class ProfileInputReadCounter8576 : System.Diagnostics.Tracing.EventListener
    {
        private int count;
        internal int Count => Volatile.Read(ref count);
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (args.EventId == 1 && args.Payload is { Count: 1 } && args.Payload[0] is int value && value == 8576)
                Interlocked.Increment(ref count);
        }
    }

    internal static void RunProfileComparison8559()
    {
        VerifyCurrentProfileDigests8544();
        Type executionType = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
        Type validationType = executionType.GetNestedType("ProfileSettingInputValidation1203", BindingFlags.NonPublic)!;
        using var validation = (IDisposable)Activator.CreateInstance(validationType, nonPublic: true)!;
        using var comparisonHits8574 = new ProfileComparisonCounter8574();
        MethodInfo warm = validationType.GetMethod("CanonicallyEquals", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo serialize = validationType.GetMethod("SerializeFresh", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo cold = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationFoundationDraftLedgerIntegrity", true)!
            .GetMethod("CanonicallyEquals", BindingFlags.Public | BindingFlags.Static)!;
        static string Outcome(MethodInfo method, object? instance, Type type, object? left, object? right)
        {
            try { return (bool)method.MakeGenericMethod(type).Invoke(instance, [left, right])! ? "equal" : "different"; }
            catch (TargetInvocationException error) { return "throws:" + error.InnerException!.GetType().FullName; }
        }
        string Compare<T>(T left, T right)
        {
            string expected = Outcome(cold, null, typeof(T), left, right);
            Require(Outcome(warm, validation, typeof(T), left, right) == expected
                && Outcome(warm, validation, typeof(T), left, right) == expected,
                "Fresh and repeated profile comparison differ from the existing validating canonical comparison.");
            return expected;
        }
        void ExactBytes<T>(T value)
        {
            using var destination = new MemoryStream();
            serialize.MakeGenericMethod(typeof(T)).Invoke(validation, [destination, value]);
            Require(destination.ToArray().AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value)),
                "Fresh serializer changed the complete default JSON bytes or lost a committed segment.");
        }

        string text = string.Concat(Enumerable.Repeat("é漢字😀\"\\\n\u0000", 150));
        var numbers = new List<int> { 1, 2, 3 };
        var left = new Dictionary<string, object?> { ["text"] = text, ["numbers"] = numbers, ["null"] = null };
        var right = new Dictionary<string, object?> { ["text"] = text, ["numbers"] = new List<int>(numbers), ["null"] = null };
        Require(Compare(left, right) == "equal", "Equal independent profile graphs differ.");
        numbers.Add(19);
        Require(Compare(left, right) == "different", "Nested left mutation reused equality.");
        ((List<int>)right["numbers"]!).Add(19);
        Require(Compare(left, right) == "equal", "Current matching nested mutations differ.");
        right["text"] = text + "changed";
        Require(Compare(left, right) == "different", "Nested right mutation reused equality.");
        right["text"] = text;
        Require(Compare(left, right) == "equal", "Restored current graph retained a stale unequal result.");
        var reordered = new Dictionary<string, object?> { ["null"] = null, ["numbers"] = new List<int>(numbers), ["text"] = text };
        Require(Compare(left, reordered) == "equal", "Reordered dictionary keys lost canonical equality.");
        numbers.Clear();
        Require(Compare(left, reordered) == "different", "Shorter current graph retained stale suffix bytes.");
        Compare<string?>(null, null);
        Compare(text, new string(text.ToCharArray()));
        Compare<object>(text, text);
        Compare<IEnumerable<char>>(text, text);
        string large = new('z', 4 * 1024 * 1024 + 1);
        Compare(large, large);
        Compare("small after oversized", "small after oversized");
        ExactBytes<string?>(null);
        ExactBytes(text);
        ExactBytes<object>(text);
        ExactBytes<IEnumerable<char>>(text);
        ExactBytes(left);
        ExactBytes(large);
        ExactBytes(Enumerable.Range(0, 512).Select(index => new
            { Index = index, Text = text, Nested = new[] { index, index + 1 } }).ToArray());
        using var orderedJson = JsonDocument.Parse("{\"z\":1,\"a\":2}");
        using var reorderedJson = JsonDocument.Parse("{\"a\":2,\"z\":1}");
        Require(Compare(orderedJson.RootElement, reorderedJson.RootElement) == "equal", "JSON property order changed equality.");
        using var duplicateJson = JsonDocument.Parse("{\"a\":1,\"a\":2}");
        Compare(duplicateJson.RootElement, duplicateJson.RootElement);
        foreach (string malformed in new[] { "\"\\uDEAD\"", "{\"\\uDEAD\":0}" })
        {
            using var invalid = JsonDocument.Parse(malformed);
            Require(Compare(invalid.RootElement, invalid.RootElement).StartsWith("throws:", StringComparison.Ordinal),
                "Repeated matching malformed Unicode bypassed the validating writer.");
        }
        Require(Compare(orderedJson.RootElement, reorderedJson.RootElement) == "equal", "Failed validation poisoned later comparisons.");
        ExactBytes("small after invalid Unicode and segmented output");
        Require(comparisonHits8574.Hits > 0, "Repeated exact validated comparison never used its fresh byte-pair match.");
        var visits8574 = new List<string>();
        var left8574 = new ComparisonVisit8574("left", visits8574, "same");
        var right8574 = new ComparisonVisit8574("right", visits8574, "same");
        foreach (var method in new[] { cold, warm, warm })
        {
            visits8574.Clear();
            Require(Outcome(method, method == cold ? null : validation, typeof(object), left8574, right8574) == "equal"
                && visits8574.SequenceEqual(new[] { "left", "right" }),
                "A current operand was skipped, read twice, or read out of order on a warm comparison.");
        }
        foreach (bool invalidSyntax in new[] { false, true })
        foreach (var method in new[] { cold, warm, warm })
        {
            visits8574.Clear();
            string result = Outcome(method, method == cold ? null : validation, typeof(object),
                new ComparisonRaw8574(invalidSyntax), right8574);
            Require(result.StartsWith("throws:", StringComparison.Ordinal)
                && visits8574.SequenceEqual(invalidSyntax ? Array.Empty<string>() : new[] { "right" }),
                "Malformed left syntax/Unicode changed right-getter ordering or entered the validated comparison cache.");
        }
        visits8574.Clear();
        Require(Outcome(warm, validation, typeof(object), left8574, right8574) == "equal"
            && visits8574.SequenceEqual(new[] { "left", "right" }), "Failed comparison poisoned an earlier valid pair.");
        validation.Dispose();
        Require(Outcome(warm, validation, typeof(string), "a", "a") == "throws:System.ObjectDisposedException",
            "Disposed profile comparison retained usable state.");
        Console.WriteLine("PASS fresh/warm profile comparison matches cold validation across independent graphs, left/right nested mutations, restoration, reordered keys, escaped text, declared types, nulls, large inputs, malformed Unicode and disposal");
        Console.WriteLine("PASS fresh serializer emits exact default JSON for null, escaped text, declared string/object/enumerable types, nested graphs, oversized scalars and segmented collections");
        Console.WriteLine("PASS exact validated comparison pairs still read both current operands once in order; invalid JSON syntax and invalid Unicode preserve cold getter ordering and cannot enter the cache");
    }

    private sealed class ProfileComparisonCounter8574 : System.Diagnostics.Tracing.EventListener
    {
        internal int Hits { get; private set; }
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs value)
        {
            if (value.EventId == 1 && value.Payload is { Count: > 0 } && value.Payload[0] is int phase && phase == 8574) Hits++;
        }
    }

    private sealed class ComparisonVisit8574(string name, List<string> visits, string value)
    {
        public string Value { get { visits.Add(name); return value; } }
    }

    [System.Text.Json.Serialization.JsonConverter(typeof(ComparisonRawConverter8574))]
    private sealed record ComparisonRaw8574(bool InvalidSyntax);

    private sealed class ComparisonRawConverter8574 : System.Text.Json.Serialization.JsonConverter<ComparisonRaw8574>
    {
        public override ComparisonRaw8574 Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, ComparisonRaw8574 value, JsonSerializerOptions options)
            => writer.WriteRawValue(value.InvalidSyntax ? "{" : "\"\\uDEAD\"", skipInputValidation: true);
    }

    // Uses the same real Complete inputs and private captured sources as the
    // native journey. Reflection reaches the internal diagnostic seam only;
    // it creates no host authority, review permission or save capability.
    private static void VerifyCompletionDiagnosticReuse8541(CompletionOodaPreparedContext prepared)
    {
        VerifyCurrentProfileDigests8544();
        VerifyIdentityComparison8546(prepared);
        Require(prepared.RuleSources is not null && prepared.BaselineReview.Value is not null,
            "SETUP diagnostic regression requires the real prepared Core context.");
        var pristine = JsonSerializer.Deserialize<CharacterCreationCompletionReviewInputs>(
            JsonSerializer.Serialize(prepared.Inputs))!;
        var inputs = JsonSerializer.Deserialize<CharacterCreationCompletionReviewInputs>(
            JsonSerializer.Serialize(pristine))!;
        var request = prepared.BaselineReview.Value!.Request;
        var resolve = typeof(CharacterCreationRuleSourceExecutionContext).GetMethod("Resolve",
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(CharacterCreationCompletionReviewInputs), typeof(CharacterCreationCompletionReviewRequest), typeof(CancellationToken)], null)!;
        var assess = typeof(CharacterCreationCompleteAssessmentService).GetMethod("FromFullAuthority",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        using var validation = CharacterCreationCompletionDraftTransaction.EnterValidationOperation();

        object FreshExecution()
        {
            var value = resolve.Invoke(prepared.RuleSources, [pristine, request, CancellationToken.None]);
            Require(value is not null, "SETUP private diagnostic source reconstruction failed.");
            return value!;
        }
        CharacterCreationCompleteAssessment Evaluate(object execution,
            CharacterCreationCompletionReviewInputs current, CharacterCreationCompletionReviewRequest proposed)
            => (CharacterCreationCompleteAssessment)assess.Invoke(null, [current, proposed, execution])!;
        static string Bytes(CharacterCreationCompleteAssessment result) => JsonSerializer.Serialize(result);

        var execution = FreshExecution();
        var first = Evaluate(execution, inputs, request);
        string baseline = Bytes(first);
        var second = Evaluate(execution, inputs, request);
        Require(Bytes(second) == baseline && !ReferenceEquals(first, second)
            && !ReferenceEquals(first.Obligations, second.Obligations),
            "Repeated diagnostic changed bytes or shared a mutable result graph.");
        Require(Bytes(Evaluate(FreshExecution(), inputs, request)) == baseline,
            "Repeated diagnostic differs from a newly reconstructed private execution.");

        var firstRows = first.Obligations as IList<CharacterCreationCompleteObligation>;
        var secondRows = second.Obligations as IList<CharacterCreationCompleteObligation>;
        Require(firstRows is { Count: > 0 } && secondRows is { Count: > 0 }, "SETUP diagnostic rows cannot be mutated.");
        firstRows![0] = firstRows[0] with { Id = "changed-first-result" };
        secondRows![0] = secondRows[0] with { Id = "changed-restored-result" };
        Require(Bytes(Evaluate(execution, inputs, request)) == baseline,
            "Caller mutation poisoned the retained diagnostic.");
        Console.WriteLine("PASS diagnostic reuse matches cold evaluation and detaches original/restored obligation lists");

        var changedRequest = request with { InputsSnapshotDigest = new string('e', 64) };
        string changed = Bytes(Evaluate(execution, inputs, changedRequest));
        Require(changed != baseline && changed == Bytes(Evaluate(FreshExecution(), inputs, changedRequest)),
            "Changed request reused the old diagnostic or differs from cold evaluation.");
        Require(Bytes(Evaluate(execution, inputs, request)) == baseline,
            "Restored request retained an unrelated diagnostic.");

        var settings = inputs.EffectivePolicy!.SettingObservations!.Settings as IList<CharacterCreationSettingObservation>;
        Require(settings is { Count: > 0 }, "SETUP nested setting inventory cannot be mutated.");
        var original = settings![0];
        try
        {
            // Deliberately keep all top-level objects and advertised digests.
            // A nested in-place edit must still invalidate diagnostic reuse.
            settings[0] = original with { SourceValueDigest = new string('d', 64) };
            changed = Bytes(Evaluate(execution, inputs, request));
            Require(changed != baseline && changed == Bytes(Evaluate(FreshExecution(), inputs, request)),
                "In-place nested policy edit reused the old diagnostic or differs from cold evaluation.");
        }
        finally { settings[0] = original; }
        Require(Bytes(Evaluate(execution, inputs, request)) == baseline,
            "Restored input graph retained a changed-input diagnostic.");
        Console.WriteLine("PASS changed request and in-place nested policy edit match cold evaluation; restoration remains exact");

        // Exercise the shared pure authority seam used by selected replay too.
        // Its projection is rebuilt independently; equal DTO instances must not
        // force another expensive diagnostic or share mutable result lists.
        var assembly = typeof(CharacterCreationCompleteAssessmentService).Assembly;
        var originalSelections = assembly.GetType("Chummer.Application.Characters.CharacterCreationCompletionPreservationRules")!
            .GetMethod("SnapshotOriginal", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [inputs]);
        var selected = (CharacterCreationSelectedPolicyInputs)assembly
            .GetType("Chummer.Application.Characters.CharacterCreationSelectedPolicyProjection")!
            .GetMethod("FromFull", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [inputs, originalSelections])!;
        var shared = typeof(CharacterCreationCompleteAssessmentService).GetMethod("Authority",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var cold = typeof(CharacterCreationCompleteAssessmentService).GetMethod("EvaluateAuthority",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        execution = FreshExecution();
        CharacterCreationCompleteAssessment Project(MethodInfo method, CharacterCreationSelectedPolicyInputs value)
            => (CharacterCreationCompleteAssessment)method.Invoke(null,
                [inputs.EffectivePolicy!, inputs.SnapshotDigest, inputs.Skills.Binding.RawCharacterXmlDigest,
                    value, request, inputs.Magic.Authority.MysticAdeptPowerPointPolicy, execution])!;
        using var count = new AuthorityDiagnosticCounter8544();
        var sharedFirst = Project(shared, selected);
        string sharedBaseline = Bytes(sharedFirst);
        int evaluated = count.Count;
        Require(evaluated == 1, "Shared diagnostic did not perform its first cold evaluation.");
        var equalProjection = JsonSerializer.Deserialize<CharacterCreationSelectedPolicyInputs>(JsonSerializer.Serialize(selected))!;
        var sharedSecond = Project(shared, equalProjection);
        Require(count.Count == evaluated && Bytes(sharedSecond) == sharedBaseline
            && !ReferenceEquals(sharedFirst.Obligations, sharedSecond.Obligations),
            "Content-identical selected projection repeated calculation or shared mutable rows.");
        Require(Bytes(Evaluate(execution, inputs, request)) == sharedBaseline && count.Count == evaluated,
            "Full and independently projected diagnostics failed to share the exact argument binding.");
        ((IList<CharacterCreationCompleteObligation>)sharedSecond.Obligations)[0] =
            sharedSecond.Obligations[0] with { Id = "modified-selected-result" };
        Require(Bytes(Project(shared, selected)) == sharedBaseline && count.Count == evaluated,
            "Mutating a selected-route result poisoned the private diagnostic.");

        var changedProjection = selected with { Policy = selected.Policy with
        { Qualities = selected.Policy.Qualities with { QualityKarmaLimit = selected.Policy.Qualities.QualityKarmaLimit + 1 } } };
        string changedProjectionBytes = Bytes(Project(shared, changedProjection));
        Require(count.Count == evaluated + 1 && changedProjectionBytes == Bytes(Project(cold, changedProjection)),
            "Changed nested selected policy reused an old diagnostic or differs from cold evaluation.");

        var executionInputs = (CharacterCreationCompletionReviewInputs)execution.GetType()
            .GetProperty("Inputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(execution)!;
        var privateSettings = (IList<CharacterCreationSettingObservation>)executionInputs.EffectivePolicy!.SettingObservations!.Settings;
        var privateOriginal = privateSettings[0];
        try
        {
            // Keep the supplied argument graphs unchanged; private execution
            // contents are independently part of the reuse boundary.
            Project(shared, selected);
            evaluated = count.Count;
            privateSettings[0] = privateOriginal with { SourceValueDigest = new string('b', 64) };
            string altered = Bytes(Project(shared, selected));
            Require(count.Count == evaluated + 1 && altered == Bytes(Project(cold, selected)),
                "A nested edit to private source inputs reused a prior diagnostic.");
        }
        finally { privateSettings[0] = privateOriginal; }
        Require(Bytes(Project(shared, selected)) == sharedBaseline,
            "Restoring private source inputs did not restore the exact diagnostic.");
        Console.WriteLine("PASS shared full/selected diagnostic calculates once for equal content, detaches results, and invalidates nested selected/private-source edits");
        VerifyOriginalReviewAdmission8545(prepared);
    }

    private static void VerifyOriginalReviewAdmission8545(CompletionOodaPreparedContext prepared)
    {
        var admission = prepared.OriginalReviewAdmission;
        Require(admission is not null && prepared.RuleSources is not null,
            "SETUP actual Core original review did not issue local planning admission.");
        Require(typeof(CharacterCreationCompletionPlanner.ReviewedOriginalState).GetConstructors().Length == 0
            && !JsonSerializer.Serialize(prepared).Contains("OriginalReviewAdmission", StringComparison.Ordinal),
            "Original-review admission became publicly constructible or entered the wire payload.");
        var binding = prepared.AuthorizedBaseline.CampaignAuthority!;
        int liveReads = 0;
        CharacterCreationCampaignExecutionContext Live(bool allowed)
            => CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(binding,
                CharacterCreationCampaignPhase.Preparation, () => { liveReads++; return allowed; }),
                CharacterCreationCampaignPhase.Preparation, CancellationToken.None)!;
        var cold = CharacterCreationCompletionPlanner.PlanWithExecution(prepared.Inputs, prepared.AuthorizedBaseline,
            prepared.RuleSources, CancellationToken.None, Live(true));
        Require(cold.Value is not null, "SETUP cold original planning failed: " + string.Join(",", cold.Blockers));
        var current = admission!.PlanWithFreshExecution(prepared.Inputs, prepared.AuthorizedBaseline,
            prepared.RuleSources, CancellationToken.None, Live(true));
        Require(current.Value is not null && current.Outcome == cold.Outcome
            && CharacterCreationFinalizationDigest.Compute(current) == CharacterCreationFinalizationDigest.Compute(cold)
            && liveReads > 1, "Reusing the original review changed the exact cold plan or omitted live observations.");
        VerifyIdentityCoverage8546(prepared.Inputs, current.Value!);

        var exposed = admission.OriginalReview;
        string retained = CharacterCreationFinalizationDigest.Compute(exposed);
        if (exposed.Value!.CompleteAssessment!.Obligations is IList<CharacterCreationCompleteObligation> obligations)
            obligations.Clear();
        Require(CharacterCreationFinalizationDigest.Compute(admission.OriginalReview) == retained,
            "Mutating displayed original-review diagnostics changed private planning admission.");

        var changed = JsonSerializer.Deserialize<CharacterCreationCompletionReviewInputs>(JsonSerializer.Serialize(prepared.Inputs))!;
        var settings = (IList<CharacterCreationSettingObservation>)changed.EffectivePolicy!.SettingObservations!.Settings;
        settings[0] = settings[0] with { SourceValueDigest = CharacterCreationFinalizationDigest.Compute("changed-original-input") };
        var stale = admission.PlanWithFreshExecution(changed, prepared.AuthorizedBaseline, prepared.RuleSources,
            CancellationToken.None, Live(true));
        Require(stale.Value is null && stale.Blockers.Contains(CharacterCreationCompletionReviewSchemas.SnapshotConflict),
            "A nested current-input mutation reused historical original admission.");

        var denied = admission.PlanWithFreshExecution(prepared.Inputs, prepared.AuthorizedBaseline,
            prepared.RuleSources, CancellationToken.None, Live(false));
        Require(denied.Value is null, "Historical admission bypassed currently denied campaign authority.");
        var noSources = admission.PlanWithFreshExecution(prepared.Inputs, prepared.AuthorizedBaseline,
            null, CancellationToken.None, Live(true));
        Require(noSources.Value is null, "Historical admission substituted for fresh source execution.");
        var wrongBinding = admission.PlanWithFreshExecution(prepared.Inputs, prepared.AuthorizedBaseline with
            { RuleSourceCaptureDigest = CharacterCreationFinalizationDigest.Compute("changed-request-capture") },
            prepared.RuleSources, CancellationToken.None, Live(true));
        Require(wrongBinding.Value is null && wrongBinding.Blockers.Contains(CharacterCreationCompletionPlanBlockers.PolicyConflict),
            "Historical admission broadened the request's original source binding.");

        var originalRequest = admission.OriginalReview.Value!.Request;
        var proposedOriginal = originalRequest with { Selections = originalRequest.Selections with
            { TotalKarmaInvestment = originalRequest.Selections.TotalKarmaInvestment + 1 } };
        var fabricated = CharacterCreationCompletionPlanner.ReviewOriginalForPlanning(prepared.Inputs, proposedOriginal,
            CancellationToken.None, prepared.RuleSources,
            CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(binding,
                CharacterCreationCampaignPhase.Review, () => true), CharacterCreationCampaignPhase.Review, CancellationToken.None));
        Require(fabricated.Value is null, "Proposed selections were admitted as the actual original state.");
        Console.WriteLine("PASS original review admission matches the full cold plan, stays off wire, detaches display data, and rejects nested mutations, denied campaign, absent sources, changed bindings and non-original selections");
    }

    private static void VerifyActualProfileFingerprints8564(CharacterCreationCompletionReview completed)
    {
        Type executionType = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
        Type validationType = executionType.GetNestedType("ProfileSettingInputValidation1203", BindingFlags.NonPublic)!;
        using var validation = (IDisposable)Activator.CreateInstance(validationType, nonPublic: true)!;
        var digestMethod = validationType.GetMethod("CanonicalDigest8544", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string Current<T>(T value) => (string)digestMethod.MakeGenericMethod(typeof(T)).Invoke(validation, [value])!;
        void MatchesCold<T>(T value)
            => Require(Current(value) == CharacterCreationFinalizationDigest.Compute(value),
                "Actual profile request/assessment fingerprint differs from cold canonical hashing.");
        var request = JsonSerializer.Deserialize<CharacterCreationCompletionReviewRequest>(JsonSerializer.Serialize(completed.Request))!;
        var qualityIds = request.Selections.QualityOptionIds.ToList();
        request = request with { Selections = request.Selections with { QualityOptionIds = qualityIds } };
        var assessment = JsonSerializer.Deserialize<CharacterCreationCompleteAssessment>(JsonSerializer.Serialize(completed.CompleteAssessment))!;
        Require(assessment?.Obligations is IList<CharacterCreationCompleteObligation> { Count: > 0 },
            "SETUP actual Complete review has no mutable detached assessment rows.");
        var rows = (IList<CharacterCreationCompleteObligation>)assessment!.Obligations;
        string originalRequest = Current(request);
        string originalAssessment = Current(assessment);
        MatchesCold(request); MatchesCold(request); MatchesCold(assessment); MatchesCold(assessment);
        var saved = rows[0];
        // Keep each actual typed graph and its advertised digests unchanged while
        // editing nested selections/obligations, then restore the original bytes.
        qualityIds.Add("mutated-quality8564");
        rows[0] = saved with { Id = saved.Id + "-mutated8564" };
        Require(Current(request) != originalRequest && Current(assessment) != originalAssessment,
            "Nested actual request/assessment mutation retained an old fingerprint.");
        MatchesCold(request); MatchesCold(assessment);
        qualityIds.RemoveAt(qualityIds.Count - 1);
        rows[0] = saved;
        Require(Current(request) == originalRequest && Current(assessment) == originalAssessment,
            "Restored actual request/assessment fingerprint differs from its original bytes.");
        MatchesCold(request); MatchesCold(assessment);
        Console.WriteLine("PASS actual typed request/assessment fingerprints match cold hashing; nested edits with retained advertised digests and restoration stay exact");
    }

    private static void VerifyCurrentProfileDigests8544()
    {
        Type executionType = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
        Type validationType = executionType.GetNestedType("ProfileSettingInputValidation1203", BindingFlags.NonPublic)!;
        using var validation = (IDisposable)Activator.CreateInstance(validationType, nonPublic: true)!;
        var digestMethod = validationType.GetMethod("CanonicalDigest8544", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string Current<T>(T value) => (string)digestMethod.MakeGenericMethod(typeof(T)).Invoke(validation, [value])!;
        void MatchesCold<T>(T value, string reason)
            => Require(Current(value) == CharacterCreationFinalizationDigest.Compute(value), reason);

        string text = string.Concat(Enumerable.Repeat("é漢字😀\"\\\n\u0000", 150));
        var numbers = new List<int> { 1, 2, 3 };
        var graph = new Dictionary<string, object?> { ["text"] = text, ["numbers"] = numbers, ["null"] = null };
        string baseline = Current(graph);
        MatchesCold(graph, "Cold private profile digest differs from the existing canonical digest.");
        MatchesCold(graph, "Repeated actual profile bytes changed the canonical digest.");
        var reordered = new Dictionary<string, object?> { ["null"] = null, ["numbers"] = new List<int>(numbers), ["text"] = text };
        Require(Current(reordered) == baseline, "Dictionary order changed canonical profile equality.");
        numbers.Add(19);
        Require(Current(graph) != baseline, "Nested mutable profile input reused its old digest.");
        MatchesCold(graph, "Nested profile mutation differs from cold hashing.");
        numbers.RemoveRange(1, numbers.Count - 1);
        MatchesCold(graph, "A shorter current profile serialization retained stale suffix bytes.");
        MatchesCold(text, "Declared string escaping differs from cold hashing.");
        MatchesCold<object>(text, "Declared object string contract differs from cold hashing.");
        MatchesCold<IEnumerable<char>>(text, "Declared character enumeration contract was conflated with string.");
        string large = new('z', 4 * 1024 * 1024 + 1);
        MatchesCold(large, "Large profile input changed canonical digest semantics.");
        MatchesCold(large, "Repeated large profile input changed canonical digest semantics.");
        MatchesCold("small after oversized", "Oversized profile input corrupted a subsequent comparison.");

        // Exercise the actual private fingerprint, including diagnostics excluded
        // from public report JSON. This pure-function fixture grants no source
        // capability; the full native journey separately exercises real capture.
        string canonical = CharacterCreationFinalizationDigest.Compute("profile-test");
        var invocation = (CharacterCreationRuleSourceScopeInvocation)Activator.CreateInstance(
            typeof(CharacterCreationRuleSourceScopeInvocation), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [canonical, canonical, canonical, canonical,
                new Dictionary<string, string> { ["profile"] = canonical },
                Array.Empty<CharacterCreationCompiledSourceEffect>()], null)!;
        var operations = new List<CharacterCreationSourceOperation>
        {
            new(0, "/profile", canonical, CharacterCreationSourceOperationDisposition.Structural, canonical),
            new(1, "/profile/value", canonical, CharacterCreationSourceOperationDisposition.Compiled, canonical)
            { ConsumedValue718 = text, OperationResult718 = "original" }
        };
        var report = new CharacterCreationRuleSourceScopeResult("profile-test", "profile", canonical, canonical, operations);
        Type accounting = typeof(Chummer.Infrastructure.Xml.FileSystemCharacterSourceDataResolver)
            .GetNestedType("RuleSourceAccounting", BindingFlags.NonPublic)!;
        var fingerprint = accounting.GetMethod("ProfileSettingExecutionDigest1203", BindingFlags.NonPublic | BindingFlags.Static)!;
        string Fingerprint(bool reuse) => (string)fingerprint.Invoke(null, [invocation, report, reuse ? validation : null])!;
        string original = Fingerprint(false);
        Require(Fingerprint(true) == original && Fingerprint(true) == original,
            "The private profile fingerprint changed with byte comparison enabled.");
        operations[1] = operations[1] with { OperationResult718 = "changed private diagnostic" };
        Require(Fingerprint(true) != original && Fingerprint(true) == Fingerprint(false),
            "A private operation diagnostic mutation escaped the current profile fingerprint.");
        operations[1] = operations[1] with { Path = "/profile/changed" };
        Require(Fingerprint(true) == Fingerprint(false), "A public report mutation differs from cold fingerprinting.");

        validation.Dispose();
        bool disposed = false;
        try { Current(graph); }
        catch (TargetInvocationException exception) when (exception.InnerException is ObjectDisposedException) { disposed = true; }
        Require(disposed, "Disposed private profile comparisons retained usable state.");
        Console.WriteLine("PASS current profile fingerprints match cold hashing across nested/private mutations, reordered keys, escaped text, declared types, large graphs, and disposal");
    }

    private static void VerifyIdentityComparison8546(CompletionOodaPreparedContext prepared)
    {
        Require(prepared.BaselineReview.Value?.Identity is { IsPreserved: true },
            "Actual original Core review did not evaluate identity preservation.");
        VerifyIdentityComparison8546(prepared.BaselineReview.Value!.CompleteAssessment!);
    }

    internal static void RunIdentityPreservation8546()
    {
        // Pure XML comparison regression only. These synthetic bindings do not
        // represent an admitted review, source execution or Apply capability.
        string digest = CharacterCreationFinalizationDigest.Compute("identity-comparison-fixture");
        VerifyIdentityComparison8546(new CharacterCreationCompleteAssessment(
            CharacterCreationCompleteAssessment.SchemaV4, CharacterCreationCompletePhase.Coverage,
            digest, digest, digest, digest, digest, digest, digest, null, null, []));
    }

    private static void VerifyIdentityComparison8546(CharacterCreationCompleteAssessment authority)
    {
        var evaluator = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationIdentityEvaluator", true)!
            .GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic)!;
        var original = new System.Xml.Linq.XElement("character",
            new System.Xml.Linq.XElement("name", new System.Xml.Linq.XCData("Ω private runner & <name>")),
            new System.Xml.Linq.XElement("alias", "街の影"),
            new System.Xml.Linq.XElement("notes", new System.Xml.Linq.XElement("b", "private notes")),
            new System.Xml.Linq.XElement("gamenotes", "private game notes\r\nsecond line"),
            new System.Xml.Linq.XElement("groupnotes", new System.Xml.Linq.XCData("private group notes & <text>")),
            new System.Xml.Linq.XElement("mugshots", new System.Xml.Linq.XElement("mugshot", "cHJpdmF0ZQ==")),
            new System.Xml.Linq.XElement("karma", 10));
        CharacterCreationIdentityEvaluation Evaluate(System.Xml.Linq.XElement graph)
            => (CharacterCreationIdentityEvaluation)evaluator.Invoke(null,
                [authority, original, graph, CharacterCreationFinalizationDigest.Compute("test-compilation")])!;
        var identical = Evaluate(new(original));
        Require(identical.IsPreserved && !JsonSerializer.Serialize(identical).Contains("private runner", StringComparison.Ordinal)
            && !JsonSerializer.Serialize(identical).Contains("private notes", StringComparison.Ordinal)
            && !JsonSerializer.Serialize(identical).Contains("private game notes", StringComparison.Ordinal)
            && !JsonSerializer.Serialize(identical).Contains("private group notes", StringComparison.Ordinal),
            "Identity comparison changed supplied XML metadata or exposed its values in evidence.");
        var mechanical = new System.Xml.Linq.XElement(original);
        mechanical.SetElementValue("karma", 20);
        Require(Evaluate(mechanical).IsPreserved, "Identity-only evaluation claimed mechanical work as an identity edit.");
        var changed = new System.Xml.Linq.XElement(original);
        changed.SetElementValue("alias", "changed");
        Require(!Evaluate(changed).IsPreserved, "Changed alias was declared preserved.");
        changed = new(original);
        changed.Element("name")!.Remove();
        Require(!Evaluate(changed).IsPreserved, "Removed identity metadata was declared preserved.");
        changed = new(original);
        changed.Add(new System.Xml.Linq.XElement(System.Xml.Linq.XName.Get("alias", "urn:test"), "injected"));
        Require(!Evaluate(changed).IsPreserved, "Injected namespaced identity metadata was omitted from comparison.");
        changed = new(original);
        changed.Element("mugshots")!.Element("mugshot")!.Value = "changed-image";
        Require(!Evaluate(changed).IsPreserved, "Changed portrait metadata was declared preserved.");
        // These are the exact independent fields read by CharacterSectionService
        // and written by CharacterFileService.ApplyMetadataUpdate.
        foreach (string field in new[] { "gamenotes", "groupnotes" })
        {
            changed = new(original);
            changed.SetElementValue(field, "changed notes");
            Require(!Evaluate(changed).IsPreserved, $"Changed {field} was declared preserved.");
            changed = new(original);
            changed.Element(field)!.Remove();
            Require(!Evaluate(changed).IsPreserved, $"Removed {field} was declared preserved.");
        }
        changed = new(original);
        changed.Name = "not-character";
        Require(Evaluate(changed).Blockers.Contains(CharacterCreationIdentityEvaluation.InvalidGraph),
            "An invalid root was accepted as evaluated character identity.");
        Console.WriteLine("PASS Core identity comparison preserves exact Unicode/CDATA/markup and game/group notes, detects edits/removal/injection/portraits/invalid roots, and emits no identity values");
    }

    private static void VerifyIdentityCoverage8546(CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionPlan plan)
    {
        var mapper = typeof(CompletionOodaReview).GetMethod("IdentityCoverage", BindingFlags.NonPublic | BindingFlags.Static)!;
        CompletionCategoryCoverage Map(CharacterCreationCompletionPlan value)
            => (CompletionCategoryCoverage)mapper.Invoke(null, [inputs, value])!;
        Require(plan.Review.Identity is { IsPreserved: true }
            && Map(plan).State == CompletionCoverageState.CoreValidated,
            "Actual freshly evaluated Core identity did not become evaluated coverage.");
        Require(Map(plan with { Review = plan.Review with { Identity = null } }).State == CompletionCoverageState.Unsupported,
            "Whole-plan legality substituted for absent identity evaluation.");
        var identity = plan.Review.Identity!;
        Require(Map(plan with { Review = plan.Review with { Identity = identity with
            { RequestDigest = CharacterCreationFinalizationDigest.Compute("other-request") } } }).State == CompletionCoverageState.Unsupported,
            "Identity evidence from another request was accepted.");
        Require(Map(plan with { Review = plan.Review with { Identity = identity with
            { EvaluatedIdentityDigest = CharacterCreationFinalizationDigest.Compute("changed-identity"), Blockers = [] } } })
            .State == CompletionCoverageState.Unsupported, "Cleared diagnostics hid an identity digest mismatch.");
        Require(Map(plan with { Review = plan.Review with { Request = plan.Review.Request with
            { LifecycleResultSchema = null } } }).State == CompletionCoverageState.Unsupported,
            "An unopted historical request acquired identity coverage.");
        Console.WriteLine("PASS actual Core identity coverage is bound to the current request and native execution; absent, mismatched and unopted evidence remains unsupported");
    }

    private sealed class AuthorityDiagnosticCounter8544 : System.Diagnostics.Tracing.EventListener
    {
        private int count;
        internal int Count => Volatile.Read(ref count);
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (args.EventId == 1 && args.Payload is { Count: 1 } && args.Payload[0] is int value && value == 30)
                Interlocked.Increment(ref count);
        }
    }
}
