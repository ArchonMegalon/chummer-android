using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Diagnostics.Tracing;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

internal static partial class AfterRunAuthorityHarness
{
    // Observe a real, newly admitted producer invocation during the existing
    // equipment plan. Reflection reads its private witness; it never registers
    // a fabricated receipt or changes source/save authority.
    private sealed class ProfileLoadoutProbe8572 : EventListener
    {
        private readonly object table;
        private readonly HashSet<object> existing = new(ReferenceEqualityComparer.Instance);
        private readonly string rawDigest;
        private CharacterCreationRuleSourceScopeInvocation? invocation;
        private object? bound;
        private Exception? observationError;

        internal ProfileLoadoutProbe8572(string rawDigest)
        {
            this.rawDigest = rawDigest;
            Type execution = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
                "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
            table = execution.GetField("loadoutInvocations1215", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            foreach (object row in (IEnumerable)table)
                existing.Add(row.GetType().GetProperty("Key")!.GetValue(row)!);
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340") EnableEvents(source, EventLevel.Informational);
        }

        protected override void OnEventWritten(EventWrittenEventArgs value)
        {
            if (table is null || bound is not null || observationError is not null
                || value.EventId != 1 || value.Payload is not { Count: > 0 }
                || value.Payload[0] is not int phase || phase != 80) return;
            try
            {
                foreach (object row in (IEnumerable)table)
                {
                    var key = (CharacterCreationRuleSourceScopeInvocation)row.GetType().GetProperty("Key")!.GetValue(row)!;
                    object candidate = row.GetType().GetProperty("Value")!.GetValue(row)!;
                    if (existing.Contains(key) || (string)Get(candidate, "RawCharacterDigest") != rawDigest
                        || ((IReadOnlyDictionary<string, string>)Get(candidate, "Results")).Count == 0) continue;
                    invocation = key;
                    bound = candidate;
                    break;
                }
            }
            catch (Exception error) { observationError = error; }
        }

        private static object Get(object owner, string property)
            => owner.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(owner)!;

        internal void VerifySourceScope8575(CharacterCreationRuleSourceExecutionContext sources)
        {
            Require(invocation is not null, "SETUP actual source-scope invocation unavailable.");
            var current = invocation!;
            var capture = typeof(CharacterCreationRuleSourceExecutionContext)
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Select(field => field.GetValue(sources)).OfType<CharacterCreationRuleSourceCapture>().Single();
            CharacterCreationRuleSourceResolution Resolution()
            {
                var value = capture.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)!;
                Require(value.EnablePurchaseSourceExecution() && value.EnableCompleteSkillCapSourceExecution()
                    && value.EnableCandidateSourcebookSelection(), "SETUP source-scope capabilities unavailable.");
                return value;
            }
            var resolution = Resolution();
            // Real retained traversal with the actual compiler invocation. No
            // fabricated report is ever inserted into the private receipt table.
            var reports = resolution.ExecuteRemainingSourceScopes(current);
            var profile = reports.Single(row => row.Scope == "profile");
            int leaf = profile.Operations.First(row => row.Order > 0
                && row.Disposition is CharacterCreationSourceOperationDisposition.Compiled
                    or CharacterCreationSourceOperationDisposition.NotSelected).Order;
            bool Read() => resolution.HasExecutedProfileSetting1203(current, profile, leaf);
            Require(Read() && Read(), "Real immutable profile report lost its fresh execution receipt.");

            Type accounting = resolution.GetType();
            var coldScope = accounting.GetMethod("SourceScopeExecutionDigest955", BindingFlags.Static | BindingFlags.NonPublic)!;
            var coldProfile = accounting.GetMethod("ProfileSettingExecutionDigest1203", BindingFlags.Static | BindingFlags.NonPublic)!;
            object table = accounting.GetField("executedScopes955", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(resolution)!;
            object?[] lookup = [current, null];
            Require((bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, lookup)!,
                "Actual source traversal did not register its private invocation.");
            var receipts = (IDictionary)lookup[1]!;
            int complete = 0;
            foreach (var report in reports)
            {
                var rows = report.Operations as IList<CharacterCreationSourceOperation>;
                Require(rows is { IsReadOnly: true, Count: > 0 }, "Producer report operations were not frozen.");
                bool refused = false;
                try { rows![0] = rows[0] with { Path = rows[0].Path + "/changed" }; }
                catch (NotSupportedException) { refused = true; }
                Require(refused, "Published source operation collection allowed mutation.");
                Require(resolution.HasExecutedSourceScope955(current, report) == report.IsComplete,
                    "Private receipt completeness differs from the independent report evaluation.");
                if (report.IsComplete) complete++;
                if (receipts.Contains(report))
                {
                    object receipt = receipts[report]!;
                    Require((string)Get(receipt, "ScopeDigest") == (string)coldScope.Invoke(null, [current, report, null])!,
                        "Frozen scope digest differs from independent cold canonical hashing.");
                    if (report.Scope == "profile")
                        Require((string)Get(receipt, "ProfileDigest") == (string)coldProfile.Invoke(null, [current, report, null])!,
                            "Producer profile digest differs from independent cold canonical hashing.");
                }
                var copied = report with { Operations = report.Operations.ToList() };
                Require(!resolution.HasExecutedSourceScope955(current, copied)
                    && !resolution.HasExecutedProfileSetting1203(current, copied, leaf),
                    "An identical report copy inherited private source authority.");
            }
            Require(complete > 0 && !Resolution().HasExecutedProfileSetting1203(current, profile, leaf),
                "SETUP complete scope absent or foreign resolution inherited the receipt.");
            var mutable = profile.Operations.ToList();
            mutable[leaf] = mutable[leaf] with { OperationResult718 = "changed private diagnostic" };
            Require(!resolution.HasExecutedProfileSetting1203(current, profile with { Operations = mutable }, leaf)
                && !resolution.HasExecutedProfileSetting1203(current, profile, -1)
                && !resolution.HasExecutedProfileSetting1203(current, profile, profile.Operations.Count),
                "Copied diagnostics or invalid operation order inherited a profile receipt.");

            // The cached scope is deliberately limited to immutable report/header
            // data. Mutable invocation projections must still be captured afresh.
            var attributes = typeof(CharacterCreationRuleSourceScopeInvocation).GetProperty("Attributes718")!;
            object? original = attributes.GetValue(current);
            Require(original is not null, "SETUP actual source invocation has no attributes.");
            try
            {
                attributes.SetValue(current, null);
                Require(!Read(), "Changed invocation projection reused a frozen scope as whole-profile authority.");
            }
            finally { attributes.SetValue(current, original); }
            Require(Read() && Task.Run(Read).GetAwaiter().GetResult(),
                "Restoration or a serialized independent profile read lost exact receipt semantics.");
            Console.WriteLine("PASS actual source producer freezes report operations; scope/profile digests match independent cold hashing; copied/altered reports, foreign resolution and bad orders refuse authority; mutable invocation edits remain freshly checked");
        }

        internal void Verify(CharacterCreationLoadoutAuthority sourceAuthority, ICharacterSourceDataContext context)
        {
            Require(observationError is null && invocation is not null && bound is not null,
                "SETUP real profile-loadout producer witness was not observed: " + observationError?.GetType().Name);
            Require(context.TryResolveCreationLoadoutLegalityPolicy(out var sourceLegality) && sourceLegality is not null,
                "SETUP real loadout legality source unavailable.");
            var current = invocation!;
            object receipt = bound!;
            var authority = JsonSerializer.Deserialize<CharacterCreationLoadoutAuthority>(JsonSerializer.Serialize(sourceAuthority))!;
            var legality = JsonSerializer.Deserialize<CharacterCreationLoadoutLegalityPolicy>(JsonSerializer.Serialize(sourceLegality))!;
            var entry = ((IReadOnlyDictionary<string, string>)Get(receipt, "Results")).First();
            using var diagnostic = JsonDocument.Parse(entry.Value);
            string leaf = diagnostic.RootElement.GetProperty("XmlDigest").GetString()!;
            string profile = (string)Get(receipt, "ProfileXmlDigest");
            bool Read(CharacterCreationLoadoutAuthority? catalog = null, CharacterCreationLoadoutLegalityPolicy? policy = null,
                string? raw = null, string? profileDigest = null, string? path = null, string? leafDigest = null)
                => current.TryGetExecutedProfileLoadout1215(catalog ?? authority, policy ?? legality,
                    raw ?? rawDigest, profileDigest ?? profile, path ?? entry.Key, leafDigest ?? leaf, out var result)
                    && result == entry.Value;

            Type execution = typeof(CharacterCreationCompleteAssessmentService).Assembly.GetType(
                "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
            var cold = execution.GetMethod("LoadoutInvocationDigest1215", BindingFlags.Static | BindingFlags.NonPublic)!;
            Require((string)cold.Invoke(null, [current, null])! == (string)Get(receipt, "InvocationDigest"),
                "Real private invocation no longer matches its original cold canonical digest.");
            Require((string)Get(receipt, "AuthorityDigest") == CharacterCreationFinalizationDigest.Compute(authority)
                && (string)Get(receipt, "LegalityDigest") == CharacterCreationFinalizationDigest.Compute(legality),
                "Private immutable catalog/policy bindings differ from fresh source canonical digests.");
            object digests = Get(receipt, "Digests");
            FieldInfo hits = digests.GetType().GetField("digestHits8544", BindingFlags.Instance | BindingFlags.NonPublic)!;
            int before = (int)hits.GetValue(digests)!;
            Require(Read() && Read() && (int)hits.GetValue(digests)! > before,
                "Actual profile-loadout reads did not retain exact results through freshly checked digest reuse.");

            var options = authority.Options as IList<CharacterCreationLoadoutCatalogOption>;
            Require(options is { Count: > 0 } && !options.IsReadOnly, "SETUP copied catalog is not mutable.");
            var original = options![0];
            try
            {
                options[0] = original with { SourceNodeXml = original.SourceNodeXml + " " };
                Require(!Read(), "Nested current catalog edit retained an admitted result with unchanged advertised digests.");
            }
            finally { options[0] = original; }
            Require(Read(), "Restored current catalog retained a stale rejection.");
            Require(!Read(policy: legality with { MultiplyRestrictedCost = !legality.MultiplyRestrictedCost })
                && !Read(raw: rawDigest + "changed") && !Read(profileDigest: profile + "changed")
                && !Read(path: entry.Key + "/missing") && !Read(leafDigest: leaf + "changed"),
                "Changed legality, original character, profile, path or leaf reused a private loadout result.");

            PropertyInfo attributes = typeof(CharacterCreationRuleSourceScopeInvocation).GetProperty("Attributes718")!;
            object? originalAttributes = attributes.GetValue(current);
            Require(originalAttributes is not null, "SETUP actual invocation has no evaluated attributes.");
            try
            {
                attributes.SetValue(current, null);
                Require(!Read(), "Changed current invocation retained its original digest authority.");
            }
            finally { attributes.SetValue(current, originalAttributes); }
            Require(Read() && Task.Run(() => Read()).GetAwaiter().GetResult(),
                "Restored invocation or independent fresh read differs from the admitted result.");
            Console.WriteLine("PASS real profile-loadout private admission matches cold canonical bindings; repeated fresh digest reuse, nested catalog and invocation mutation, altered legality/source/leaf, restoration and cross-thread reads verified");
        }
    }
}
