using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    private static T ObserveVerifiedArchiveApply4807<T>(Func<T> apply, out int successfulReads)
    {
        var type = typeof(CharacterCreationCompletionTransaction).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompletionCost3340", true)!;
        var begin = type.GetMethod("BeginVerifiedArchiveReads4807", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("SETUP verified archive read scope unavailable.");
        using var reads = (IDisposable)begin.Invoke(null, null)!;
        var count = reads.GetType().GetProperty("SuccessfulReads", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("SETUP verified archive read count unavailable.");
        Require(count.PropertyType == typeof(int) && (int)count.GetValue(reads)! == 0,
            "Confirmed Apply inherited verified archive reads from outside its scope.");
        // This scope is thread-local. Invoke only the confirmed synchronous Apply;
        // Review, rejected commands and later saved reads must remain outside it.
        var result = apply();
        successfulReads = (int)count.GetValue(reads)!;
        return result;
    }

    // Numeric phases and elapsed time only: no input, owner, source, path,
    // receipt, or character content is included in the diagnostic output.
    private sealed class EquipmentApplyStages8577 : System.Diagnostics.Tracing.EventListener
    {
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly System.Diagnostics.ActivityListener activities;
        private readonly int observingThread = Environment.CurrentManagedThreadId;
        private bool disposed;
        internal int SelectedReplays { get; private set; }

        internal EquipmentApplyStages8577()
        {
            activities = new System.Diagnostics.ActivityListener
            {
                ShouldListenTo = source => source.Name == "Chummer.Application.CharacterCreation.Completion",
                Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                    System.Diagnostics.ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref System.Diagnostics.ActivityCreationOptions<string> _) =>
                    System.Diagnostics.ActivitySamplingResult.AllData,
                ActivityStarted = activity => Span(activity, false),
                ActivityStopped = activity => Span(activity, true)
            };
            System.Diagnostics.ActivitySource.AddActivityListener(activities);
        }

        private void Span(System.Diagnostics.Activity activity, bool ended)
        {
            if (Environment.CurrentManagedThreadId != observingThread ||
                activity.OperationName is not ("Review" or "SelectedReplay")) return;
            if (!ended && activity.OperationName == "SelectedReplay") SelectedReplays++;
            Console.WriteLine("INFO equipment span=" + activity.OperationName
                + " event=" + (ended ? "end" : "start") + " elapsed_ms=" + clock.ElapsedMilliseconds
                + (ended ? " duration_ms=" + (long)activity.Duration.TotalMilliseconds : string.Empty));
        }

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs args)
        {
            if (args.EventId != 1 || args.Payload is not { Count: 1 } || args.Payload[0] is not int value) return;
            string? stage = value switch
            {
                857701 => "first-build-start",
                857702 => "first-build-returned",
                857703 => "record-build-start",
                857704 => "record-built",
                857705 => "record-ready",
                857706 => "atomic-recheck-start",
                857707 => "atomic-recheck-passed",
                857708 => "atomic-write-returned",
                857709 => "reconcile-start",
                _ => null
            };
            if (stage is not null)
                Console.WriteLine("INFO equipment Apply stage=" + stage + " elapsed_ms=" + clock.ElapsedMilliseconds);
        }

        public override void Dispose()
        {
            if (disposed) return;
            activities.Dispose();
            clock.Stop();
            base.Dispose();
            disposed = true;
        }
    }

    internal static async Task RunCompletionAmmunition8547Async(string contentRoot, bool verifyCareer = false, bool verifyApply = false)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true, retainedRuleSources: verifyApply);
        await RunCompletionAmmunition8547Async(contentRoot, runtime, owners, verifyCareer, verifyApply);
    }

    // The armed Play entry supplies its actual Android account/runtime and observes
    // this same committed stock transaction. It neither imports the result nor
    // repeats finalization or the separate-process reopen regression.
    private static async Task RunCompletionAmmunition8547Async(string contentRoot, NativeRewardRuntime runtime,
        IOwnerContextLeaseAccessor owners, bool verifyCareer, bool verifyApply,
        Func<CharacterWeaponFireState, Task>? verifyPlay = null, bool useReviewedApply = false)
    {
        Require(verifyPlay is null || verifyApply, "Armed Play requires an actual saved completion transaction.");
        Require(!useReviewedApply || verifyApply && verifyPlay is not null,
            "Reviewed armed Play requires the complete saved-stock and Play journey.");
        VerifyArchiveCancellation8567();
        Console.WriteLine("START actual Complete Core ammunition preview; synthetic campaign, no provider or mutation");
        VerifyAmmunitionDiagnosticClassification8549();
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true);
        if (verifyApply && owners is ControlledLinkedOwner controlled)
        {
            CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
            controlled.Set(ContactsOwnerA);
        }
        await HydrateEquipmentCompletion8552Async(runtime, owners, before);
        var owner = owners.Capture();
        var files = CompletionFiles(runtime);
        var exporter = new WorkspaceContinuationExportService(new FileWorkspaceStore(runtime.StateDirectory), owners);
        var exported = exporter.Export(owner, runtime.Id);
        Require(exported.Success && exported.Value is not null, "SETUP real retained character unavailable.");
        byte[] bytes = WorkspaceContinuationCodec.Encode(exported.Value!, 512 * 1024);
        EquipmentCareerApply8552? accepted = null;
        try
        {
            var reader = ActivatorUtilities.CreateInstance<WorkspaceContinuationCompletionReader>(runtime.Services);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
            reader.EvaluateCompletionInputs(owner, bytes, 512 * 1024,
                CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4, (fresh, sources) =>
                {
                    Require(fresh.Success && fresh.Inputs is not null && fresh.Identity is not null && sources is not null,
                        "SETUP actual Complete source capture unavailable: " + string.Join(",", fresh.AuthorityBlockers));
                    var inputs = fresh.Inputs!;
                    VerifyScopedProfileInputs8576(inputs);
                    VerifyCompiledGraphRead8548(sources!, inputs.OriginalCharacter!.RawCharacterXml);
                    VerifyLoadoutValidation8553(inputs.Loadout!.Authority);
                    VerifyCreationPrioritySource8565(sources!, before, inputs.OriginalCharacter.RawCharacterXml);
                    var binding = new CharacterCreationCampaignBinding(CharacterCreationCampaignBinding.SchemaV1,
                        fresh.Identity!, CharacterCreationFinalizationDigest.Compute("synthetic-ammunition-test-transition"));
                    var campaign = new CompletionOodaCampaignExecution(binding, (phase, ct) =>
                        CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(
                            binding, phase, () => owners.Capture() == owner), phase, ct));
                    var intent = new CompletionAssistantIntent(owner, inputs.SnapshotDigest,
                        CompletionAssistantRules.GeneralSurvivor, new([], []), new())
                        { MaximumAdditionalPurchaseSpend = 5000m, MaximumAdditionalPowerPointKarmaSpend = 0 };
                    var setup = CompletionOodaPreparation.PrepareMissingOnlyWithResultExecution(
                        inputs, intent, sources!, timeout.Token, campaign);
                    Require(setup.Value is not null, "SETUP actual Complete preparation refused: " + string.Join(",", setup.Blockers));
                    var prepared = setup.Value!;
                    var weapon = inputs.Loadout!.Authority.Options.Where(row => row.Kind == CharacterCreationLoadoutKinds.Weapon
                            && row.IsSelectable && CharacterCreationLoadoutRules.IsValidOption(row)
                            && row.Category == "Light Pistols" && !XElement.Parse(row.SourceNodeXml).Elements("accessories").Any())
                        .OrderBy(row => row.UnitCost).First();
                    var ammunition = inputs.Lifestyles.Gear.State.Authority.Options.Single(row => row.Name == "Ammo: Regular Ammo");
                    var armor = inputs.Loadout.Authority.Options.Where(row => row.Kind == CharacterCreationLoadoutKinds.Armor
                            && row.IsSelectable && CharacterCreationLoadoutRules.IsValidOption(row)
                            && int.TryParse(XElement.Parse(row.SourceNodeXml).Element("armor")?.Value, out int rating) && rating >= 6)
                        .OrderBy(row => row.UnitCost).First();
                    var resolver = runtime.Services.GetRequiredService<ICharacterSourceDataResolver>();
                    var sourceContext = resolver.TryCreateContext(inputs.OriginalCharacter!.RawCharacterXml);
                    var context = sourceContext as ICharacterSheetOwnerSourceContext;
                    Require(context is not null && context.TryResolveSheetOwnerSource("Weapon", weapon.SourceId, out _),
                        "SETUP exact source context unavailable.");
                    context!.TryResolveSheetOwnerSource("Weapon", weapon.SourceId, out var weaponSource);
                    context.TryResolveSheetNamedSource("Gear", "Ammo: Regular Ammo", out var ammoSource);
                    Require(weaponSource is not null && ammoSource is not null && ammoSource.SourceId == ammunition.SourceId,
                        "SETUP catalog and owner sources differ.");
                    VerifyOrdinaryAmmunitionSource8547(ammoSource!);
                    var request = BindEquipmentAdvice8554(inputs, prepared.AuthorizedBaseline, weapon, armor, ammunition);
                    Require(request.InitialAmmunitionLoads3847 is [var load]
                        && load == new CharacterCreationInitialAmmunitionLoad3847(weapon.SourceId,
                            CharacterCreationFinalizationDigest.ComputeUtf8(weaponSource!.SourceXml), ammunition.SourceId,
                            CharacterCreationFinalizationDigest.ComputeUtf8(ammoSource!.SourceXml)),
                        "Shared advice source expectations differ from the actual Core source context.");
                    using var profileLoadoutProbe8572 = new ProfileLoadoutProbe8572(inputs.Skills.Binding.RawCharacterXmlDigest);
                    var result = CompletionOodaPlannerExecution.Plan(inputs, request, sources, timeout.Token,
                        campaign, prepared.OriginalReviewAdmission);
                    if (useReviewedApply)
                        Console.WriteLine("INFO armed-play stage=reviewed-plan; complete-v4="
                            + (result.Value?.Review.Request is { PolicyRequirement: CharacterCreationPolicyRequirement.Complete,
                                RuleSourceExecutionSchema: CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4 })
                            + " unresolved=" + (result.Value?.Review.CompleteAssessment?.Obligations.Count(row => row.Coverage is not
                                (CharacterCreationCompleteCoverage.Evaluated or CharacterCreationCompleteCoverage.ProvenInactive)) ?? -1)
                            + " codes=[" + string.Join(",", result.Blockers.Concat(result.Value?.Blockers ?? [])
                                .Select(ArmedPlayDiagnosticCode).Distinct().Order().Take(12)) + "]");
                    Require(result.Value is not null, "Actual Complete equipment plan unavailable: " + string.Join(",", result.Blockers));
                    var plan = result.Value!;
                    profileLoadoutProbe8572.Verify(inputs.Loadout.Authority, sourceContext!);
                    profileLoadoutProbe8572.VerifySourceScope8575(sources!);
                    var evaluated = plan.Review.Ammunition;
                    if (verifyPlay is null && (evaluated is not { IsReady: true } || plan.Blockers.Count != 0))
                        Console.WriteLine("DIAG ammunition8547 " + System.Text.Json.JsonSerializer.Serialize(new
                        {
                            purchases = plan.Purchases?.Targets.Select(row => new { row.TargetIndex, row.Outcome, row.Blockers }),
                            loadoutLines = plan.Review.Loadout?.Lines.Count,
                            gearLines = plan.Review.Lifestyles?.Gear.Lines.Count,
                            unresolved = plan.Review.CompleteAssessment?.Obligations.Where(row => row.Coverage is not
                                    (CharacterCreationCompleteCoverage.Evaluated or CharacterCreationCompleteCoverage.ProvenInactive))
                                .Take(32).Select(row => new { row.Kind, row.Id, row.Operation, row.Reason })
                        }));
                    Require(evaluated is { IsReady: true }, "Actual Core ammunition evaluation not ready: "
                        + string.Join(",", evaluated?.Blockers ?? ["missing-evaluation"]) + "; plan=" + string.Join(",", plan.Blockers));
                    Require(evaluated!.Weapons.Count == 1 && evaluated.Weapons[0].LoadedRounds == 1
                        && evaluated.Ammunition.Count == 1 && evaluated.Ammunition[0].TotalRounds == 30
                        && evaluated.Ammunition[0].AvailableRounds == 29
                        && evaluated.Ammunition[0].DamageModifier == 0 && evaluated.Ammunition[0].ArmorPenetrationModifier == 0,
                        "Real preview lost round custody or source-defined regular-round effects.");
                    var mapper = typeof(CompletionOodaReview).GetMethod("AmmunitionCoverage", BindingFlags.Static | BindingFlags.NonPublic)!;
                    CompletionCategoryCoverage Map(CharacterCreationCompletionPlan p)
                        => (CompletionCategoryCoverage)mapper.Invoke(null, [inputs, p])!;
                    Require(Map(plan).State == CompletionCoverageState.CoreValidated,
                        "Actual evaluated ammunition failed coverage projection.");
                    Require(plan.Review.Loadout?.Lines.Any(line => line.Kind == CharacterCreationLoadoutKinds.Armor
                        && line.SourceId == armor.SourceId) == true, "Selected armor was omitted from the actual Core preview.");
                    VerifyCompiledLoadoutClosure8550(inputs, plan.Review, sources!, timeout.Token);
                    Require(plan.Blockers.Count == 0, "Actual weapon/armor/ammunition plan remains blocked: "
                        + string.Join(",", plan.Blockers));
                    foreach (var other in new CharacterCreationAmmunitionEvaluation?[] { null,
                        evaluated with { RequestDigest = new string('a', 64) },
                        evaluated with { SourcesDigest = "" },
                        evaluated with { Weapons = [] } })
                        Require(Map(plan with { Review = plan.Review with { Ammunition = other } }).State
                            == CompletionCoverageState.Unsupported, "Missing or mismatched ammunition evidence passed coverage.");
                    Console.WriteLine("PASS actual Complete purchase/load preview preserves 30 owned rounds, allocates one, evaluates regular-round effects and binds coverage to current Core evidence");
                    Console.WriteLine("DIAG complete-plan-blockers " + string.Join(",", plan.Blockers));
                    VerifyReputationReview8562(inputs, plan.Review.Request, sources!,
                        runtime.Services.GetRequiredService<ICharacterFileQueries>(), binding, timeout.Token);
                    if (verifyCareer || verifyApply)
                    {
                        Console.WriteLine(verifyApply ? "START preparing actual equipment transaction; no save"
                            : "START actual Core equipment Creation-to-Career finalization; no save");
                        // Use the same admitted continuation document as the real
                        // reader. A nested live-store read is a separate operation
                        // and is not this callback's original observation.
                        Require(WorkspaceContinuationCodec.TryDecodeCandidate(bytes, 512 * 1024, out var retained)
                            && retained.Snapshot.OwnerId == owner.Owner.NormalizedValue
                            && retained.SnapshotDigest == fresh.Identity!.ContinuationDigest,
                            "Exact admitted continuation unavailable for finalization.");
                        var snapshot = retained.Snapshot.Workspace;
                        var stored = new WorkspaceStoredDocument(snapshot.Id, snapshot.Document,
                            snapshot.ContentRevision, snapshot.SavedRevision, snapshot.LastUpdatedUtc);
                        Require(stored.Document.Content == inputs.OriginalCharacter.RawCharacterXml,
                            "Finalization original differs from the admitted Core observation.");
                        AssertCompletionFilesUnchanged(runtime, files);
                        Require(CharacterCreationCompletionBootstrapSnapshot.TryCapture(sourceContext!,
                            stored.Document.Content, out var bootstrap), "Actual bootstrap source capture unavailable.");
                        var lifestyles = plan.Review.Lifestyles!;
                        Guid? sourceId = lifestyles.StartingLifestyleId is { } selected
                            ? lifestyles.Authority.LifestyleOptions.Single(option => option.OptionId == lifestyles.Lifestyles
                                .Single(row => row.Configuration.LifestyleId == selected).Configuration.BaseLifestyleOptionId).SourceId
                            : null;
                        CharacterCreationStartingNuyenSource? cash;
                        bool hasCash = sourceId is { } selectedSource
                            ? sourceContext!.TryResolveCreationPriorityStartingNuyen(selectedSource, out cash)
                            : sourceContext!.TryResolveCreationDefaultStartingNuyen(out cash);
                        Require(hasCash && cash is not null && CharacterCreationFinalizationStartingCashRules.SourcesMatch(cash, lifestyles.Authority),
                            "Actual starting-cash source unavailable.");
                        if (verifyApply)
                        {
                            VerifyActualProfileFingerprints8564(plan.Review);
                            accepted = new(plan.Review.Request, new(cash!.AuthorityDigest, cash.Dice * 3), binding, sources!);
                            return true;
                        }
                        var finalized = CharacterCreationCompletionFinalizationProjector.Project(stored, bootstrap, inputs,
                            plan.Review, cash!, new(cash!.AuthorityDigest, cash.Dice * 3), timeout.Token,
                            sources, campaign.Capture(CharacterCreationCampaignPhase.Preparation, timeout.Token));
                        Require(finalized.Value is not null && finalized.Blockers.Count == 0,
                            "Actual equipment Career projection unavailable: " + string.Join(",", finalized.Blockers));
                        var finalRoot = XElement.Parse(finalized.Value!.CharacterXml);
                        Require(bool.TryParse(finalRoot.Element("created")?.Value, out bool created) && created
                            && finalRoot.Element("weapons")?.Elements("weapon").Count() == 1
                            && finalRoot.Element("armors")?.Elements("armor").Count() == 1
                            && finalized.Value.NativeLoadout1432 is { Created: true,
                                StockLoadout3478: { WeaponOwners: 1, ArmorOwners: 1, CapacityComplete: true } },
                            "Final Career graph lost lifecycle, actual equipment or source-backed loadout projection.");
                        Console.WriteLine("PASS actual Core Career transition preserves equipment and source-backed final loadout; no saved mutation");
                    }
                    return true;
                }, timeout.Token, sourcebookSelection: true);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        if (verifyPlay is not null) Console.WriteLine("INFO armed-play stage=observation-returned");
        AssertCompletionFilesUnchanged(runtime, files);
        if (verifyApply)
        {
            Require(accepted is not null && (owners is not ControlledLinkedOwner controlledOwner || controlledOwner.ActiveLeases == 0),
                "Planning observation or owner lease escaped its callback.");
            await ApplyEquipmentCareer8552Async(contentRoot, runtime, owners, owner, before, accepted!, verifyPlay, useReviewedApply);
            return;
        }
        Console.WriteLine("PASS Core ammunition preview does not mutate the character or perform a provider request; full native Apply remains untested");
    }

    private static void AssertCanceledCompletionWorkspaceUnchanged8570(NativeRewardRuntime runtime,
        FileWorkspaceStore store, OwnerContextStamp owner, WorkspaceStoredDocument original,
        IReadOnlyDictionary<string, string> expected, string captureDigest)
    {
        var actual = CompletionFiles(runtime);
        var changed = expected.Keys.Where(path => !actual.TryGetValue(path, out var hash)
            || hash != expected[path]).ToArray();
        var added = actual.Keys.Except(expected.Keys, StringComparer.Ordinal).ToArray();
        Console.WriteLine("INFO canceled Apply files: existing_changed=" + changed.Length
            + " added=" + added.Length);
        Require(changed.Length == 0,
            "Canceled completion changed or removed existing saved files: " + string.Join(",", changed));

        // The store deliberately retains new immutable source custody even if
        // the later workspace write is canceled. This is not a character save,
        // receipt or authority to replay. Admit only this request's exact blob
        // under its actual owner/workspace/incarnation, never arbitrary additions.
        Require(original.LocalHistory is not null && CharacterCreationFinalizationDigest.IsCanonical(captureDigest),
            "Canceled completion has no exact private source-custody identity.");
        var getPath = typeof(FileWorkspaceStore).GetMethod("TryGetPath", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string workspacePath = (string)getPath.Invoke(store, [owner.Owner, runtime.Id])!;
        string artifactPath = Path.Combine(Path.GetDirectoryName(workspacePath)!, ".retained-rule-sources",
            runtime.Id.Value, original.LocalHistory!.IncarnationId, captureDigest[7..] + ".bin");
        string allowed = Path.GetRelativePath(runtime.StateDirectory, artifactPath);
        Require(added.Length <= 1 && added.All(path => path == allowed),
            "Canceled completion added files outside its exact immutable source custody: " + string.Join(",", added));
        if (added.Length == 1)
        {
            var info = new FileInfo(artifactPath);
            Require(info.Length is > 0 and <= 160 * 1024 * 1024
                && !info.Attributes.HasFlag(FileAttributes.ReparsePoint),
                "Canceled completion added an invalid private source artifact.");
            byte[] bytes = File.ReadAllBytes(artifactPath);
            Require("sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant() == captureDigest
                && Chummer.Infrastructure.Xml.FileSystemCharacterSourceDataResolver.TryRestoreRuleSourceCapture(
                    bytes, captureDigest, out var restored) && restored is not null
                && restored.IntegrityDigest == captureDigest && restored.ExportPrivateInputs().AsSpan().SequenceEqual(bytes),
                "Canceled completion source custody did not restore to the exact admitted capture.");
        }
        Console.WriteLine("PASS canceled Apply preserves every existing character/receipt file; new immutable source custody verified="
            + added.Length);
    }

    private sealed record EquipmentCareerApply8552(CharacterCreationCompletionReviewRequest Proposal,
        CharacterCreationStartingCashChoice Cash, CharacterCreationCampaignBinding Binding,
        CharacterCreationRuleSourceExecutionContext Sources);
    private const string EquipmentCareerKey8552 = "equipment-career8552";

    // Each synthetic admission has the same owner predicate as the existing
    // fixture, plus a bounded lifetime. Like the production coordinator, retire
    // Prepare's Review admission before obtaining Complete's fresh admission,
    // then obtain a separate Apply admission. No owner lease crosses these calls.
    private sealed class EquipmentCareerCampaignAdmission : IDisposable
    {
        private bool active = true;
        internal CharacterCreationCampaignExecutionContext Context { get; }

        internal EquipmentCareerCampaignAdmission(IOwnerContextLeaseAccessor owners, OwnerContextStamp owner,
            CharacterCreationCampaignBinding binding, CharacterCreationCampaignPhase phase, CancellationToken token)
        {
            Context = CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(
                binding, phase, () => active && owners.Capture() == owner), phase, token);
        }

        public void Dispose() => active = false;
    }

    private static bool IsReviewedEquipmentProposal(CharacterCreationCompletionReviewRequest proposal,
        CharacterCreationCampaignBinding binding)
        => proposal.PolicyRequirement == CharacterCreationPolicyRequirement.Complete
            && proposal.RuleSourceExecutionSchema == CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4
            && proposal.CampaignAuthority == binding;

    private static void VerifyReviewedEquipmentRoute(EquipmentCareerApply8552 accepted)
    {
        // Detached eligibility cases never enter Core or register a review.
        Require(IsReviewedEquipmentProposal(accepted.Proposal, accepted.Binding)
            && !IsReviewedEquipmentProposal(accepted.Proposal with { PolicyRequirement = CharacterCreationPolicyRequirement.None }, accepted.Binding)
            && !IsReviewedEquipmentProposal(accepted.Proposal with
                { RuleSourceExecutionSchema = CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV1 }, accepted.Binding)
            && !IsReviewedEquipmentProposal(accepted.Proposal with { CampaignAuthority = null }, accepted.Binding),
            "Reviewed Apply must require the actual Complete/V4 campaign proposal; no promotion or fallback.");
        foreach (var phase in new[] { CharacterCreationCampaignPhase.Review, CharacterCreationCampaignPhase.Apply })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            var owner = owners.Capture();
            using var retired = new EquipmentCareerCampaignAdmission(owners, owner, accepted.Binding, phase, default);
            Require(retired.Context.Revalidate(accepted.Binding).State == CharacterCreationCampaignState.AuthenticatedAbsence,
                "A fresh synthetic campaign admission must observe its current owner.");
            retired.Dispose();
            Require(retired.Context.Revalidate(accepted.Binding).State == CharacterCreationCampaignState.Denied,
                "An expired synthetic campaign admission must not authorize Review or Apply.");
            using var fresh = new EquipmentCareerCampaignAdmission(owners, owner, accepted.Binding, phase, default);
            Require(!ReferenceEquals(retired.Context, fresh.Context) && fresh.Context.Phase == phase
                && fresh.Context.Revalidate(accepted.Binding).State == CharacterCreationCampaignState.AuthenticatedAbsence,
                "Fresh admission must create a distinct live context for its exact phase.");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            bool refused = false;
            try { fresh.Context.Revalidate(accepted.Binding, canceled.Token); }
            catch (OperationCanceledException error) when (error.CancellationToken == canceled.Token) { refused = true; }
            Require(refused, "Canceled campaign revalidation must not retain Review or Apply authority.");
            owners.Set(ContactsOwnerB);
            Require(fresh.Context.Revalidate(accepted.Binding).State == CharacterCreationCampaignState.Denied
                && owners.ActiveLeases == 0,
                "Review and Apply admissions must reobserve their owner and refuse an owner transition.");
        }
        Console.WriteLine("PASS reviewed equipment route eligibility, fresh admission, retirement, owner transition and cancellation; detached regressions only");
    }

    private static CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> ReviewEquipmentCareerWithFreshAdmission(
        NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners, OwnerContextStamp owner, EquipmentCareerApply8552 accepted,
        IOwnerBoundCharacterCreationCompletionService service, IReadOnlyDictionary<string, string> files, CancellationToken token)
    {
        if (!IsReviewedEquipmentProposal(accepted.Proposal, accepted.Binding))
        {
            Console.WriteLine("INFO armed-play stage=reviewed-route; code=complete-v4-campaign-required");
            throw new InvalidOperationException("SETUP: actual planner proposal is not eligible for reviewed Complete/V4 Apply.");
        }
        if (service is not ICharacterCreationCampaignReviewCalculation split || service is not ICharacterCreationCampaignReviewedApply)
        {
            Console.WriteLine("INFO armed-play stage=reviewed-route; code=split-reviewed-service-required");
            throw new InvalidOperationException("SETUP: split Review and reviewed Apply services are required.");
        }
        VerifyReviewedEquipmentRoute(accepted);
        CharacterCreationFoundationResult<CharacterCreationCompletionReviewComputation> prepared;
        using (var admission = new EquipmentCareerCampaignAdmission(owners, owner, accepted.Binding,
            CharacterCreationCampaignPhase.Review, token))
            prepared = split.PrepareCompletionReviewWithCampaign(owner, runtime.Id, accepted.Proposal, accepted.Cash,
                admission.Context, token);
        Console.WriteLine("INFO armed-play stage=split-review-prepared; codes=["
            + string.Join(",", prepared.Blockers.Select(ArmedPlayDiagnosticCode).Distinct().Order().Take(12)) + "]");
        AssertCompletionFilesUnchanged(runtime, files);
        token.ThrowIfCancellationRequested();
        Require(owners.Capture() == owner, "SETUP: equipment owner changed between split Review calls.");
        if (prepared.Outcome != CharacterCreationFoundationOutcomes.Success || prepared.Value is null || prepared.Blockers.Count != 0)
            return new(prepared.Outcome, null, prepared.Blockers);

        CharacterCreationFoundationResult<CharacterCreationCompletionApplyReview> completed;
        using (var admission = new EquipmentCareerCampaignAdmission(owners, owner, accepted.Binding,
            CharacterCreationCampaignPhase.Review, token))
            completed = split.CompleteCompletionReviewWithCampaign(owner, runtime.Id, accepted.Proposal, accepted.Cash,
                prepared.Value, admission.Context, token);
        Console.WriteLine("INFO armed-play stage=split-review-completed; codes=["
            + string.Join(",", completed.Blockers.Select(ArmedPlayDiagnosticCode).Distinct().Order().Take(12)) + "]");
        AssertCompletionFilesUnchanged(runtime, files);
        if (completed.Value is { } review)
            Require(completed.Outcome == CharacterCreationFoundationOutcomes.Success && completed.Blockers.Count == 0
                && IsReviewedEquipmentProposal(review.Proposal, accepted.Binding)
                && CharacterCreationFinalizationDigest.Compute(review.Proposal) == CharacterCreationFinalizationDigest.Compute(accepted.Proposal)
                && review.Projection.Binding.WorkspaceId == runtime.Id
                && review.Projection.Binding.ContentRevision == accepted.Binding.RetainedIdentity.ContentRevision
                && review.Projection.Binding.SavedRevision == accepted.Binding.RetainedIdentity.SavedRevision
                && review.Projection.InputsSnapshotDigest == accepted.Proposal.InputsSnapshotDigest
                && review.Projection.StartingCash.Choice == accepted.Cash
                && review.Projection.ProjectionDigest == CharacterCreationCompletionFinalizationRules.ComputeProjectionDigest(review.Projection),
                "Split Review must publish the exact full V4 proposal and approved cash with its real projection.");
        // Preserve the actual registered object; a copy cannot carry Core's
        // private one-use reviewed Apply capability.
        return completed;
    }

    private sealed class ReputationReviewCounter8562 : System.Diagnostics.Tracing.EventListener
    {
        internal int Hits { get; private set; }
        internal int ArchiveHits8568 { get; private set; }
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Chummer-Completion-Cost3340")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Informational);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs value)
        {
            if (value.EventId == 1 && value.Payload is { Count: > 0 } && value.Payload[0] is int phase && phase == 8562)
            {
                Hits++;
                for (var activity = System.Diagnostics.Activity.Current; activity is not null; activity = activity.Parent)
                    if (activity.OperationName == "CandidateArchiveReputation")
                    { ArchiveHits8568++; break; }
            }
        }
    }

    private static void VerifyReputationReview8562(CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionReviewRequest request, CharacterCreationRuleSourceExecutionContext sources,
        ICharacterFileQueries queries, CharacterCreationCampaignBinding binding, CancellationToken token)
    {
        bool current = true;
        Action? onObserve = null;
        var campaign = CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(
            binding, CharacterCreationCampaignPhase.Review, () => { onObserve?.Invoke(); return current; }),
            CharacterCreationCampaignPhase.Review, token);
        Type type = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationSelectedCompletionEvaluator", true)!
            .GetNestedType("ReviewedCompletion", BindingFlags.NonPublic)!;
        var evaluated = type.GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [inputs, request, token, sources, campaign])!;
        var proof = evaluated.GetType().GetProperty("Value")!.GetValue(evaluated);
        Require(proof is not null, "SETUP actual full reputation review unavailable.");
        var capture = typeof(CharacterCreationRuleSourceExecutionContext).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(CharacterCreationRuleSourceCapture)).GetValue(sources);
        var copyMethod = type.GetMethod("CopyReputationReview8562", BindingFlags.Instance | BindingFlags.NonPublic)!;
        CharacterCreationCompletionReview? Copy(CharacterCreationCompletionReviewInputs observed,
            CharacterCreationCompletionReviewRequest proposed, CharacterCreationCampaignExecutionContext? live,
            object? selectedCapture, CancellationToken cancellationToken)
            => (CharacterCreationCompletionReview?)copyMethod.Invoke(proof,
                [selectedCapture, queries, observed, proposed, live, cancellationToken]);
        var first = Copy(inputs, request, campaign, capture, token);
        var second = Copy(inputs, request, campaign, capture, token);
        var snapshot = (CharacterCreationCompletionReview)type.GetProperty("ReviewSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(proof)!;
        Require(first is not null && second is not null && !ReferenceEquals(first, second)
            && !ReferenceEquals(first.CompleteAssessment!.Obligations, second.CompleteAssessment!.Obligations)
            && CharacterCreationFinalizationDigest.Compute(first) == CharacterCreationFinalizationDigest.Compute(snapshot),
            "Private reputation read changed actual full review or exposed mutable rows.");
        var returnedRows = (IList<CharacterCreationCompleteObligation>)first!.CompleteAssessment!.Obligations;
        returnedRows[0] = returnedRows[0] with { Id = "changed-returned-reputation-row" };
        Require(CharacterCreationFinalizationDigest.Compute(Copy(inputs, request, campaign, capture, token))
            == CharacterCreationFinalizationDigest.Compute(snapshot), "Returned reputation review poisoned private evaluation.");
        var changed = System.Text.Json.JsonSerializer.Deserialize<CharacterCreationCompletionReviewInputs>(
            System.Text.Json.JsonSerializer.Serialize(inputs))!;
        var settings = (IList<CharacterCreationSettingObservation>)changed.EffectivePolicy!.SettingObservations!.Settings;
        var original = settings[0];
        settings[0] = original with { SourceValueDigest = CharacterCreationFinalizationDigest.Compute("changed-reputation-input") };
        Require(Copy(changed, request, campaign, capture, token) is null,
            "Nested mutation with unchanged advertised input digest reused a full review.");
        settings[0] = original;
        Require(Copy(changed, request with { InputsSnapshotDigest = CharacterCreationFinalizationDigest.Compute("foreign-request") },
                campaign, capture, token) is null
            && Copy(changed, request, campaign, null, token) is null,
            "Foreign request or absent private capture reused a reputation review.");
        var otherCampaign = CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(
            binding, CharacterCreationCampaignPhase.Review, () => true), CharacterCreationCampaignPhase.Review, token);
        Require(Copy(changed, request, otherCampaign, capture, token) is null,
            "A different campaign instance borrowed another operation's full review.");
        current = false;
        Require(Copy(changed, request, campaign, capture, token) is null, "Fresh campaign denial reused a full review.");
        current = true;
        int observations = 0;
        onObserve = () => { if (++observations == 3) settings[0] = original with
            { SourceValueDigest = CharacterCreationFinalizationDigest.Compute("callback-mutated-input") }; };
        Require(Copy(changed, request, campaign, capture, token) is null,
            "Campaign callback input mutation escaped post-observation validation.");
        onObserve = null; settings[0] = original;
        CharacterCreationCompletionReview? foreignThreadResult = snapshot;
        Exception? foreignThreadError = null;
        var thread = new Thread(() =>
        {
            try { foreignThreadResult = Copy(changed, request, campaign, capture, token); }
            catch (Exception error) { foreignThreadError = error; }
        }) { IsBackground = true };
        thread.Start();
        Require(thread.Join(TimeSpan.FromSeconds(5)) && foreignThreadError is null && foreignThreadResult is null,
            "Private reputation review escaped its synchronous evaluation thread.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        bool refused = false;
        try { Copy(changed, request, campaign, capture, canceled.Token); }
        catch (TargetInvocationException error) when (error.InnerException is OperationCanceledException) { refused = true; }
        Require(refused, "Canceled reputation read retained usable evaluation.");
        Console.WriteLine("PASS exact private reputation review matches real full evaluation; nested edits, foreign request/capture/campaign, live denial, callback mutation, cross-thread access and cancellation refused; returned rows detached");
    }

    private static async Task HydrateEquipmentCompletion8552Async(NativeRewardRuntime runtime,
        IOwnerContextLeaseAccessor owners, WorkspaceStoredDocument expected, bool expectedCreated = false)
    {
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(expected.Id, default);
        var state = runtime.Coordinator.State;
        var owner = owners.Capture();
        Require(state.WorkspaceId == expected.Id && state.Session.ActiveWorkspaceId == expected.Id
            && state.Profile?.Created == expectedCreated && state.Error is null && !state.IsBusy
            && state.DisplayOwnerContext == owner && state.Session.OwnerContext == owner
            && runtime.Shell.State.OwnerContext == owner
            && state.ContentRevision == expected.ContentRevision && state.SavedRevision == expected.SavedRevision,
            "stage=equipment-reopen; code=owner-session-revisions-or-profile-not-current");
    }

    private static async Task ApplyEquipmentCareer8552Async(string contentRoot, NativeRewardRuntime runtime,
        IOwnerContextLeaseAccessor owners, OwnerContextStamp owner, WorkspaceStoredDocument original, EquipmentCareerApply8552 accepted,
        Func<CharacterWeaponFireState, Task>? verifyPlay = null, bool useReviewedApply = false)
    {
        // The prior callback has ended. These services must independently acquire
        // their own fresh owner/source admission, not borrow the planner's lease.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var transactionClock = System.Diagnostics.Stopwatch.StartNew();
        using var archiveActivities8568 = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == "Chummer.Application.CharacterCreation.Completion",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> options)
                => System.Diagnostics.ActivitySamplingResult.AllData
        };
        System.Diagnostics.ActivitySource.AddActivityListener(archiveActivities8568);
        using var reputationReads = new ReputationReviewCounter8562();
        using var priorityReads = new PrioritySourceCounter8565();
        using var sheetReads8573 = new InventorySheetCounter8573();
        using var comparisons8574 = new ProfileComparisonCounter8574();
        using var inputs8576 = new ProfileInputReadCounter8576();
        var queries = runtime.Services.GetRequiredService<ICharacterFileQueries>();
        var store = FileWorkspaceStore.CreateWithRetainedRuleSources(runtime.StateDirectory, queries);
        // A guest is an explicit local workspace. The account-scoped overload
        // rejects that sentinel. Never fall back to local after a scoped failure.
        WorkspaceStoreReadResult ReadOriginalOwner()
        {
            Require(owners.Capture() == owner, "SETUP equipment owner changed before the file read.");
            return owner.Owner.IsLocalSingleUser ? store.Get(runtime.Id) : store.Get(owner.Owner, runtime.Id);
        }
        var current = ReadOriginalOwner();
        Require(current.Success && current.Value is not null
            && FinalizationDocumentDigest(current.Value) == FinalizationDocumentDigest(original),
            "Fresh live original read outside planning failed: " + current.Outcome);
        Console.WriteLine("INFO equipment fresh read elapsed_ms=" + transactionClock.ElapsedMilliseconds);
        var files = CompletionFiles(runtime);
        var service = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationCompletionService>();
        CharacterCreationCampaignExecutionContext Campaign(CharacterCreationCampaignPhase phase)
            => CharacterCreationCampaignExecutionContext.Capture(new NativeQualityPeerCampaign8539(
                accepted.Binding, phase, () => owners.Capture() == owner), phase, timeout.Token);
        Console.WriteLine(useReviewedApply ? "START actual owner-bound equipment Career split Review"
            : "START actual owner-bound equipment Career Review");
        long reviewStarted = transactionClock.ElapsedMilliseconds;
        var review = useReviewedApply
            ? ReviewEquipmentCareerWithFreshAdmission(runtime, owners, owner, accepted, service, files, timeout.Token)
            : service.ReviewWithCampaign(owner, runtime.Id, accepted.Proposal, accepted.Cash,
                Campaign(CharacterCreationCampaignPhase.Review), timeout.Token);
        if (verifyPlay is not null)
            Console.WriteLine("INFO armed-play stage=stock-review; codes=["
                + string.Join(",", review.Blockers.Select(ArmedPlayDiagnosticCode).Distinct().Order().Take(12)) + "]");
        Console.WriteLine("INFO equipment Review elapsed_ms=" + transactionClock.ElapsedMilliseconds
            + " review_only_ms=" + (transactionClock.ElapsedMilliseconds - reviewStarted)
            + " canceled=" + timeout.IsCancellationRequested + " outcome=" + review.Outcome);
        Require(review.Value is not null && review.Blockers.Count == 0,
            "Owner-bound equipment Career review unavailable: " + string.Join(",", review.Blockers));
        Require(reputationReads.Hits >= 2,
            "Actual full and selected projections did not both use the same freshly matched private reputation review.");
        Require(priorityReads.Hits > 0, "Actual equipment Review never reused its freshly matched private priority source.");
        Require(priorityReads.InitialSeeds8566 > 0, "Actual equipment Review never initialized its priority observation from the completed compiler evaluation.");
        Require(sheetReads8573.Hits > 0, "Actual equipment Review never reused its privately scoped inventory sheet calculation.");
        Console.WriteLine("INFO equipment Review inventory_sheet_reuse=" + sheetReads8573.Hits);
        Require(comparisons8574.Hits > 0, "Actual equipment Review never reused a freshly matched validated comparison pair.");
        Console.WriteLine("INFO equipment Review current_comparison_pair_reuse=" + comparisons8574.Hits);
        Require(inputs8576.Count > 0, "Actual equipment Review never used its private fresh-input comparison scope.");
        Console.WriteLine("INFO equipment Review current_input_scope_reads=" + inputs8576.Count);
        var projected = review.Value!.Projection;
        Require(projected.NativeLoadout1432 is { Created: true,
            StockLoadout3478: { WeaponOwners: 1, ArmorOwners: 1, CapacityComplete: true } },
            "Owner-bound review lost final source-backed equipment.");
        VerifyInventorySheetRead8573(accepted.Sources, original, projected.CharacterXml);
        AssertCompletionFilesUnchanged(runtime, files);
        var command = new CharacterCreationCompletionApplyRequest(projected.Binding, review.Value.Proposal,
            projected.ReviewDigest, accepted.Cash, projected.ProjectionDigest, EquipmentCareerKey8552, true);
        // These existing early cold-path refusals do not consume the private
        // one-use published review. Dispatch that exact object only once below.
        var unconfirmed = service.ApplyWithCampaign(owner, command with { ExplicitlyConfirmed = false },
            Campaign(CharacterCreationCampaignPhase.Apply), timeout.Token);
        Require(unconfirmed.Value is null && unconfirmed.Blockers.Contains(CharacterCreationFinalizationBlockers.ExplicitConfirmationRequired),
            "Unconfirmed equipment completion reached a commit.");
        var staleOwner = owner with { TransitionRevision = checked(owner.TransitionRevision + 1) };
        var stale = service.ApplyWithCampaign(staleOwner, command, Campaign(CharacterCreationCampaignPhase.Apply), timeout.Token);
        Require(stale.Value is null && stale.Blockers.Contains(CharacterCreationCompletionReviewSchemas.SnapshotConflict),
            "Stale owner completion reached a commit.");
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS actual owner-bound Review is read-only; unconfirmed and stale-owner Apply refused without mutation");
        Console.WriteLine(useReviewedApply ? "START actual owner-bound equipment Career reviewed Apply"
            : "START actual owner-bound equipment Career Apply");
        int verifiedArchiveReads4807 = 0;
        CharacterCreationFoundationResult<CharacterCreationFinalizationReceipt> ApplyConfirmed()
        {
            if (useReviewedApply)
            {
                using var admission = new EquipmentCareerCampaignAdmission(owners, owner, accepted.Binding,
                    CharacterCreationCampaignPhase.Apply, timeout.Token);
                return ObserveVerifiedArchiveApply4807(() => ((ICharacterCreationCampaignReviewedApply)service)
                    .ApplyReviewedWithCampaign(owner, review.Value!, command, admission.Context, timeout.Token),
                    out verifiedArchiveReads4807);
            }
            var campaign = Campaign(CharacterCreationCampaignPhase.Apply);
            return ObserveVerifiedArchiveApply4807(() => service.ApplyWithCampaign(owner, command, campaign, timeout.Token),
                out verifiedArchiveReads4807);
        }
        int reputationReuseBeforeApply8562 = reputationReads.Hits;
        int archiveReuseBeforeApply8568 = reputationReads.ArchiveHits8568;
        // Observe the entire synchronous confirmation, including the stages before
        // rename. The following independent cold read proves the listener is live.
        using var applyStages = new EquipmentApplyStages8577();
        long applyStarted = transactionClock.ElapsedMilliseconds;
        var applied = ApplyConfirmed();
        if (verifyPlay is not null)
            Console.WriteLine("INFO armed-play stage=stock-apply; codes=["
                + string.Join(",", applied.Blockers.Select(ArmedPlayDiagnosticCode).Distinct().Order().Take(12)) + "]");
        Console.WriteLine("INFO equipment Apply returned elapsed_ms=" + transactionClock.ElapsedMilliseconds
            + " canceled=" + timeout.IsCancellationRequested + " outcome=" + applied.Outcome
            + " apply_only_ms=" + (transactionClock.ElapsedMilliseconds - applyStarted)
            + " selected_replays=" + applyStages.SelectedReplays
            + " archive_reputation_reuse=" + reputationReads.ArchiveHits8568
            + " reviewed_apply=" + useReviewedApply
            + " verified_archive_projection_reads=" + verifiedArchiveReads4807
            + " apply_reputation_reuse=" + (reputationReads.Hits - reputationReuseBeforeApply8562)
            + " apply_archive_reputation_reuse=" + (reputationReads.ArchiveHits8568 - archiveReuseBeforeApply8568));
        if (applied.Value is null && timeout.IsCancellationRequested)
        {
            AssertCanceledCompletionWorkspaceUnchanged8570(runtime, store, owner, original, files,
                accepted.Proposal.RuleSourceCaptureDigest!);
        }
        Require(applied.Value is { CharacterCreated: true } && applied.Blockers.Count == 0,
            "Owner-bound equipment Career Apply failed: " + string.Join(",", applied.Blockers));
        int archiveReuseAtCommit8568 = reputationReads.ArchiveHits8568;
        if (useReviewedApply)
        {
            Require(applyStages.SelectedReplays == 0,
                "The confirmed reviewed Apply repeated its selected calculation.");
            Require(verifiedArchiveReads4807 > 0,
                "Successful reviewed Apply never read a verified candidate archive projection.");
            Require(reputationReads.Hits == reputationReuseBeforeApply8562
                && archiveReuseAtCommit8568 == archiveReuseBeforeApply8568,
                "Successful reviewed Apply unexpectedly reused reputation instead of its verified projection.");
        }
        else
        {
            Require(archiveReuseAtCommit8568 > 0,
                "Successful Apply never exercised guarded reputation reuse inside its new candidate archive replay.");
        }
        var receipt = applied.Value!;
        Require(receipt.PreviousContentRevision == original.ContentRevision
            && receipt.ContentRevision == original.ContentRevision + 1 && receipt.SavedRevision == receipt.ContentRevision
            && receipt.RawCharacterXmlDigest == projected.ExpectedResultRawCharacterXmlDigest,
            "Completion was not one exact atomic saved revision.");
        var saved = ReadOriginalOwner();
        Console.WriteLine("INFO equipment cold read elapsed_ms=" + transactionClock.ElapsedMilliseconds
            + " selected_replays=" + applyStages.SelectedReplays);
        if (useReviewedApply)
            Require(applyStages.SelectedReplays > 0, "Cold read did not independently verify the selected calculation.");
        applyStages.Dispose();
        Require(saved.Success && saved.Value is not null, "Applied equipment character could not be read back: " + saved.Outcome);
        var savedWeapon = VerifySavedEquipment8552(saved.Value!, runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(), receipt.RawCharacterXmlDigest);
        var savedFiles = CompletionFiles(runtime);
        var finalization = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>();
        var recovered = finalization.LookupReceipt(owner, new(runtime.Id, EquipmentCareerKey8552));
        Console.WriteLine("INFO equipment receipt lookup elapsed_ms=" + transactionClock.ElapsedMilliseconds);
        Require(recovered.Value?.ReceiptDigest == receipt.ReceiptDigest, "Exact completion receipt could not be recovered read-only.");
        Require(reputationReads.ArchiveHits8568 == archiveReuseAtCommit8568,
            "Ordinary saved read/receipt recovery borrowed a live candidate archive review.");
        AssertCompletionFilesUnchanged(runtime, savedFiles);
        await HydrateEquipmentCompletion8552Async(runtime, owners, saved.Value!, expectedCreated: true);
        Console.WriteLine("INFO equipment coordinator reopen elapsed_ms=" + transactionClock.ElapsedMilliseconds);
        Console.WriteLine("PASS atomic equipment Apply, exact saved stock/rounds, read-only receipt recovery and native coordinator reopen");
        if (verifyPlay is not null)
        {
            AssertCompletionFilesUnchanged(runtime, savedFiles);
            await verifyPlay(savedWeapon);
            return;
        }
        await RunEquipmentReopenProcess8552Async(contentRoot, runtime.StateDirectory, runtime.Id.Value,
            owner.Owner.Value, receipt.RawCharacterXmlDigest, receipt.ReceiptDigest, owner.AuthorityInstanceId);
        AssertCompletionFilesUnchanged(runtime, savedFiles);
        Console.WriteLine("PASS separate-process equipment Career reopen preserves the exact saved character and receipt without mutation; synthetic campaign, no provider or physical-device claim");
    }

    private static CharacterWeaponFireState VerifySavedEquipment8552(WorkspaceStoredDocument stored, ICharacterSourceDataResolver resolver, string expectedRaw,
        object? priorityGrants = null)
    {
        string xml = stored.Document.Content;
        var root = XElement.Parse(xml);
        Require(CharacterCreationFinalizationProjector.ComputeRawCharacterXmlDigest(xml) == expectedRaw
            && bool.TryParse(root.Element("created")?.Value, out bool created) && created
            && root.Element("weapons")?.Elements("weapon").Count() == 1
            && root.Element("armors")?.Elements("armor").Count() == 1,
            "Saved equipment graph differs from the exact committed Career result.");
        var diagnostics = new List<SessionPlayDiagnostic>();
        object?[] arguments = [root, xml, resolver, diagnostics, null, priorityGrants];
        var method = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Session.SessionPlayWeaponAuthority", true)!
            .GetMethod("ResolveForPhysicalRoutine3828", BindingFlags.Static | BindingFlags.NonPublic)!;
        var weapons = (IReadOnlyList<CharacterWeaponFireState>)method.Invoke(null, arguments)!;
        var custody = arguments[4] as SessionPlayAmmunition;
        Require(custody is not null && weapons.Count == 1 && custody.Weapons.Count == 1
            && custody.Weapons[0].LoadedRounds == 1 && custody.Inventory.Count == 1
            && custody.Inventory[0].TotalRounds == 30 && custody.Inventory[0].AvailableRounds == 29
            && diagnostics.All(row => row.Code == "ammunition-local-custody" && row.Capability == "ammo-reload" && !row.AuthorizesMutation),
            "Saved Career stock failed actual physical-sheet/round custody: " + string.Join(",", diagnostics.Select(row => row.Code)));
        Require(weapons[0].AmmoRemaining == custody!.Weapons[0].LoadedRounds && weapons[0].AmmoRemaining > 0,
            "Saved Core weapon total must match its positive authoritative load.");
        return weapons[0];
    }

    private static async Task RunEquipmentReopenProcess8552Async(string contentRoot, string directory, string workspace,
        string owner, string rawDigest, string receiptDigest, string previousAuthority)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath
            ?? throw new InvalidOperationException("Current managed process host unavailable."))
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        foreach (string argument in new[] { "--completion-equipment-reopen", contentRoot, directory, workspace,
                     owner, rawDigest, receiptDigest, previousAuthority }) start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Reopen child did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        string stdout = await output, stderr = await error;
        Require(process.ExitCode == 0 && stdout.Contains("PASS fresh-process equipment reopen", StringComparison.Ordinal),
            "Fresh-process equipment reopen failed: exit=" + process.ExitCode + "; "
            + (stderr.Length > 1800 ? stderr[^1800..] : stderr));
        Console.Write(stdout);
    }

    internal static async Task ReopenEquipmentCareer8552Async(string contentRoot, string directory, string workspace,
        string ownerId, string rawDigest, string receiptDigest, string previousAuthority)
    {
        var owners = new ControlledLinkedOwner();
        var owner = new OwnerScope(ownerId);
        Require(!owner.UsesLocalSingleUserValue && !string.IsNullOrWhiteSpace(owner.NormalizedValue)
            && Path.IsPathFullyQualified(directory) && Directory.Exists(directory), "Invalid private account reopen fixture.");
        owners.Set(owner);
        Require(owners.Capture().AuthorityInstanceId != previousAuthority, "Child retained its parent's owner authority instance.");
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, retainedStateDirectory: directory,
            creationCompletion: true, creationFinalization: true, productionCreationOverview: true, retainedRuleSources: true);
        runtime.Id = new(workspace);
        var files = CompletionFiles(runtime);
        var store = FileWorkspaceStore.CreateWithRetainedRuleSources(directory, runtime.Services.GetRequiredService<ICharacterFileQueries>());
        var saved = store.Get(owner, runtime.Id);
        Require(saved.Success && saved.Value is not null, "Fresh process cannot reopen the saved equipment character: " + saved.Outcome);
        VerifySavedEquipment8552(saved.Value!, runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(), rawDigest);
        var finalization = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>();
        var recovered = finalization.LookupReceipt(owners.Capture(), new(runtime.Id, EquipmentCareerKey8552));
        Require(recovered.Value?.ReceiptDigest == receiptDigest, "Fresh process cannot recover the exact completion receipt.");
        await HydrateFinalizationOwnerAsync(runtime, owners, saved.Value!, expectedCreated: true);
        AssertCompletionFilesUnchanged(runtime, files);
        Console.WriteLine("PASS fresh-process equipment reopen: exact character, full round custody, receipt and native Career state");
    }

    private static CharacterCreationCompletionPlanRequest BindEquipmentAdvice8554(
        CharacterCreationCompletionReviewInputs inputs, CharacterCreationCompletionPlanRequest baseline,
        CharacterCreationLoadoutCatalogOption weapon, CharacterCreationLoadoutCatalogOption armor,
        CharacterCreationGearCatalogOption ammunition)
    {
        string digest = CharacterCreationFinalizationDigest.Compute("synthetic-equipment-advice8554");
        var scope = Enum.GetValues<CompletionOodaAspect>()
            .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
        var observation = new CompletionOodaObservation(digest, 1, inputs.SnapshotDigest,
            CompletionAssistantRules.GeneralSurvivor, null, null, null, scope, [])
            { Inputs = inputs, AuthorizedBaseline = baseline };
        var body = System.Text.Json.Nodes.JsonNode.Parse(Native577Decision(digest, inputs))!;
        var choices = body["choices"]!;
        choices["purchaseTargets"] = new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject { ["weapon"] = new System.Text.Json.Nodes.JsonObject { ["optionId"] = weapon.OptionId } },
            new System.Text.Json.Nodes.JsonObject { ["armor"] = new System.Text.Json.Nodes.JsonObject { ["optionId"] = armor.OptionId } },
            new System.Text.Json.Nodes.JsonObject { ["ammunition"] = new System.Text.Json.Nodes.JsonObject
                { ["optionId"] = ammunition.OptionId, ["cartridges"] = 30 } });
        choices["initialAmmunitionLoads"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
            { ["weaponOptionId"] = weapon.OptionId, ["ammunitionOptionId"] = ammunition.OptionId });
        bool Read(System.Text.Json.Nodes.JsonNode decision, CompletionOodaObservation observed, out CompletionOodaCandidate? candidate)
            => CompletionOodaDecisionReader.TryReadCandidateAdvice(System.Text.Encoding.UTF8.GetBytes(decision.ToJsonString()),
                observed, "candidate-a", out candidate, out _);
        Require(Read(body, observation, out var selected), "Shared observed equipment/loading advice was rejected.");
        void Refuse(Action<System.Text.Json.Nodes.JsonNode> change, string label)
        {
            var changed = body.DeepClone(); change(changed);
            Require(!Read(changed, observation, out _), "Untrusted initial-load advice escaped binding: " + label);
        }
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]![0]!["weaponOptionId"] = "unknown", "unknown weapon");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]![0]!["ammunitionOptionId"] = "unknown", "unknown ammunition");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]![0]!["weaponOptionId"] = armor.OptionId, "armor as weapon");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]![0]!["weaponSourceDigest"] = new string('a', 64), "provider source digest");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]![0]!["weaponId"] = Guid.NewGuid().ToString("D"), "provider owner GUID");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"]!.AsArray().Add(
            value["choices"]!["initialAmmunitionLoads"]![0]!.DeepClone()), "duplicate weapon");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonNode?[] { null }), "null load");
        Refuse(value => value["choices"]!["initialAmmunitionLoads"] = new System.Text.Json.Nodes.JsonArray(
            Enumerable.Range(0, 17).Select(_ => body["choices"]!["initialAmmunitionLoads"]![0]!.DeepClone()).ToArray()), "load bound");
        var legacy = body.DeepClone(); legacy["choices"]!.AsObject().Remove("initialAmmunitionLoads");
        Require(Read(legacy, observation, out var historical) && historical!.Request.InitialAmmunitionLoads3847 is null,
            "Omitted legacy loading advice acquired new loading semantics.");
        var manual = observation with { AuthorizedBaseline = baseline with
            { InitialAmmunitionLoads3847 = selected!.Request.InitialAmmunitionLoads3847 } };
        Require(Read(legacy, manual, out var retained)
            && retained!.Request.InitialAmmunitionLoads3847!.SequenceEqual(manual.AuthorizedBaseline.InitialAmmunitionLoads3847!),
            "Omitted loading advice discarded existing player choices.");
        Console.WriteLine("PASS shared provider advice binds only observed equipment/source expectations; injected authority, unknown options, malformed/duplicate/excessive loads refused and existing choices preserved");
        return selected!.Request;
    }

    private static void VerifyLoadoutValidation8553(CharacterCreationLoadoutAuthority authority)
    {
        var type = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationOriginalInventory3475", true)!
            .GetNestedType("LoadoutValidation8553", BindingFlags.NonPublic)!;
        var read = type.GetMethod("TryRead", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object NewProof() => Activator.CreateInstance(type, nonPublic: true)!;
        bool Accept(object proof, CharacterCreationLoadoutAuthority? candidate)
            => (bool)read.Invoke(proof, [candidate, null, null])!;
        var options = authority.Options.ToArray();
        var mutable = authority with { Options = options, SourceAnchorIds = authority.SourceAnchorIds.ToArray(),
            Blockers = authority.Blockers.ToArray() };
        var proof = NewProof();
        Require(Accept(proof, mutable) && Accept(proof, authority with { Options = authority.Options.ToArray() }),
            "Exact detached catalog failed cold/warm inventory validation.");
        options[0] = options[0] with { Name = options[0].Name + " changed" };
        Require(!Accept(proof, mutable) && !Accept(proof, authority),
            "Changed nested catalog with retained advertised digests passed, or drift was silently re-admitted.");
        Require(!Accept(NewProof(), mutable), "Invalid cold catalog issued a reusable validation proof.");
        var missing = NewProof();
        Require(!Accept(missing, null) && !Accept(missing, authority),
            "Unavailable current catalog was silently replaced by a later valid catalog.");
        Require(CharacterCreationLoadoutRules.IsValidAuthority(authority), "Validation mutated the original catalog.");
        Console.WriteLine("PASS exact cold/warm catalog validation; nested mutation, advertised-digest reuse, unavailable source and drift recovery refused");
    }

    private static void VerifyCompiledLoadoutClosure8550(CharacterCreationCompletionReviewInputs inputs,
        CharacterCreationCompletionReview review, CharacterCreationRuleSourceExecutionContext sources,
        CancellationToken token)
    {
        string seed = CharacterCreationFinalizationDigest.Compute("loadout-closure-boundary-test");
        var assembly = typeof(CharacterCreationCompletionPlanner).Assembly;
        var executionType = assembly.GetType("Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!;
        var effectsType = assembly.GetType("Chummer.Application.Characters.CharacterCreationSelectedEffectsConsumer", true)!;
        var execution = typeof(CharacterCreationRuleSourceExecutionContext)
            .GetMethod("Resolve", BindingFlags.Instance | BindingFlags.NonPublic, null,
                [typeof(CharacterCreationCompletionReviewInputs), typeof(CharacterCreationCompletionReviewRequest),
                    typeof(CancellationToken)], null)!
            .Invoke(sources, [inputs, review.Request, token]);
        Require(execution is not null, "SETUP exact retained loadout source execution unavailable.");
        var authority = (CharacterCreationCompleteAssessment)typeof(CharacterCreationCompleteAssessmentService)
            .GetMethod("FromFullAuthority", BindingFlags.Static | BindingFlags.NonPublic, null,
                [typeof(CharacterCreationCompletionReviewInputs), typeof(CharacterCreationCompletionReviewRequest), executionType], null)!
            .Invoke(null, [inputs, review.Request, execution])!;
        // Loaded stock requires the actual selected compiler's transfer proof,
        // assessment and whole graph. An isolated purchase trace cannot supply it.
        var consumer = effectsType.GetMethod("FromFull", BindingFlags.Static | BindingFlags.NonPublic, null,
                [typeof(CharacterCreationCompletionReviewInputs), typeof(CharacterCreationCompletionReview),
                    typeof(CharacterCreationCompleteAssessment), typeof(CancellationToken), executionType], null)!
            .Invoke(null, [inputs, review, authority, token, execution]);
        Require(consumer is not null,
            "Actual selected equipment could not be replayed by the canonical compiler.");
        var observed = ((IReadOnlyList<CharacterCreationCompiledSourceEffect>)effectsType
            .GetMethod("CopySourceConsumptions", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(consumer, null)!).Reverse().ToArray();
        var graph = (XElement)effectsType.GetMethod("CopyCompiledGraph", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(consumer, null)!;
        var method = executionType.GetMethod("TryCompiledLoadoutConsumer", BindingFlags.Static | BindingFlags.NonPublic,
            null, [typeof(string), typeof(XElement), typeof(IReadOnlyList<CharacterCreationCompiledSourceEffect>),
                typeof(string), typeof(CharacterCreationCompleteAssessment), effectsType, typeof(string).MakeByRefType()], null)!;
        bool Accept(string scope, XElement candidate, IReadOnlyList<CharacterCreationCompiledSourceEffect>? effects = null,
            string? funding = null, CharacterCreationCompleteAssessment? assessment = null)
            => (bool)method.Invoke(null, [scope, candidate, effects ?? observed, funding ?? seed,
                assessment ?? authority, consumer, null])!;
        Require(Accept("weapons", graph) && Accept("armor", graph),
            "Actual weapon/armor compilation did not prove the complete emitted owner set.");
        Require(typeof(CharacterCreationCompiledSourceEffect).GetConstructors().Length == 0,
            "Copied source/effect values became publicly constructible compilation evidence.");
        Require(!Accept("weapons", graph, []) && !Accept("weapons", graph, funding: "") && !Accept("unknown", graph),
            "Missing compiler/funding evidence or an unknown source scope passed coverage.");
        var foreignAuthority = authority with { RequestDigest = CharacterCreationFinalizationDigest.Compute("foreign-loadout-request8550") };
        var foreignGraph = new XElement(graph);
        foreignGraph.SetElementValue("alias", "foreign-loadout-root8550");
        Require(!Accept("weapons", graph, assessment: foreignAuthority) && !Accept("armor", graph, assessment: foreignAuthority)
            && !Accept("weapons", foreignGraph) && !Accept("armor", foreignGraph),
            "A foreign assessment or whole graph borrowed the selected compiler's loadout proof.");
        foreach (var scope in new[] { "weapons", "armor" })
        {
            string container = scope == "weapons" ? "weapons" : "armors";
            var extra = new XElement(graph);
            extra.Element(container)!.Add(new XElement(extra.Element(container)!.Elements().First()));
            var changed = new XElement(graph);
            changed.Element(container)!.Elements().First().SetElementValue("sourceid", Guid.NewGuid());
            var omitted = new XElement(graph);
            omitted.Element(container)!.RemoveNodes();
            Require(!Accept(scope, extra) && !Accept(scope, changed) && !Accept(scope, omitted),
                "Extra, changed, or omitted equipment escaped complete source coverage: " + scope);
        }
        Console.WriteLine("PASS actual weapon/armor source replay and whole-owner closure; missing evidence, foreign scope and extra/changed/omitted owners rejected");
    }

    private static void VerifyOrdinaryAmmunitionSource8547(CharacterSheetOwnerSource source)
    {
        var method = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!
            .GetMethod("IsOrdinaryAmmunitionSource", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Evaluate(CharacterSheetOwnerSource value) => (bool)method.Invoke(null, [value])!;
        Require(Evaluate(source), "Actual canonical regular-round source was rejected.");
        var effects = XElement.Parse(source.SourceXml);
        effects.Add(new XElement("weaponbonus", new XElement("damage", 1)));
        Require(!Evaluate(source with { SourceXml = effects.ToString(SaveOptions.DisableFormatting) }),
            "An amended ammunition effect was silently replaced with zero modifiers.");
        var duplicate = XElement.Parse(source.SourceXml);
        duplicate.Add(new XElement("rating", 0));
        Require(!Evaluate(source with { SourceXml = duplicate.ToString(SaveOptions.DisableFormatting) }),
            "Ambiguous source fields were accepted.");
        Require(!Evaluate(source with { Name = "Ammo: Tracer" })
            && !Evaluate(source with { SourceId = Guid.NewGuid() }), "Foreign ammunition semantics/identity were accepted.");
        Console.WriteLine("PASS current ordinary-round source accepted; effect overlays, duplicate fields and foreign identities rejected");
    }

    private static void VerifyCompiledGraphRead8548(CharacterCreationRuleSourceExecutionContext sources, string originalXml)
    {
        // Boundary tests intentionally issue requests via reflection. Production
        // consumers have no constructor; the positive plan below uses the actual
        // private compiler/finalizer rather than this test-issued capability.
        var capture = typeof(CharacterCreationRuleSourceExecutionContext)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(field => field.GetValue(sources)).OfType<CharacterCreationRuleSourceCapture>().Single();
        CharacterCreationRuleSourceResolution Resolution()
        {
            var result = capture.CreateExecutionResolution(CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4)!;
            Require(result.EnablePurchaseSourceExecution() && result.EnableCompleteSkillCapSourceExecution()
                && result.EnableCandidateSourcebookSelection(), "SETUP compiled-view source capabilities unavailable.");
            return result;
        }
        var resolution = Resolution();
        var root = XElement.Parse(originalXml);
        root.SetElementValue("alias", "compiled-view-boundary-test");
        string xml = root.ToString(SaveOptions.DisableFormatting);
        var ctor = typeof(CharacterCreationCompiledGraphRead).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        Require(typeof(CharacterCreationCompiledGraphRead).GetConstructors().Length == 0,
            "Compiled graph read capability became publicly constructible.");
        CharacterCreationCompiledGraphRead Issue(string candidate, string? original = null, string? digest = null)
            => (CharacterCreationCompiledGraphRead)ctor.Invoke([resolution, digest ?? capture.IntegrityDigest,
                original ?? originalXml, candidate, CharacterCreationFinalizationDigest.Compute("boundary-test-only")]);
        var invocation = Issue(xml);
        var view = resolution.CreateCompiledGraphRead(invocation);
        Require(view is not null && view is not ICharacterCreationRuleSourceCapture
            && view.TryCreateContext(xml) is ICharacterSheetOwnerSourceContext,
            "Exact compiled candidate did not obtain a retained read-only source context.");
        Require(view!.TryCreateContext(originalXml) is null && view.TryCreateContext(xml + " ") is null
            && resolution.Resolver.TryCreateContext(xml) is null && resolution.Resolver.TryCreateContext(originalXml) is not null,
            "Compiled read view broadened its exact graph or the original resolver's admission.");
        Require(Resolution().CreateCompiledGraphRead(invocation) is null
            && resolution.CreateCompiledGraphRead(Issue(xml, originalXml + " ")) is null
            && resolution.CreateCompiledGraphRead(Issue(xml, digest: CharacterCreationFinalizationDigest.Compute("foreign-capture"))) is null,
            "A foreign execution, original or capture was admitted.");
        foreach (string selector in new[] { "settings", "customdatadirectorynames", "gameedition", "buildmethod" })
        {
            var changed = new XElement(root);
            changed.SetElementValue(selector, "different-selection");
            Require(resolution.CreateCompiledGraphRead(Issue(changed.ToString(SaveOptions.DisableFormatting))) is null,
                "Changed source selector was admitted: " + selector);
        }
        var operation = ((ICharacterSourceDataResolverOperationScopeFactory)view).CreateOperationScope();
        Require(operation is not ICharacterCreationRuleSourceCapture && operation.TryCreateContext(xml) is not null,
            "Candidate operation lost source access or acquired capture authority.");
        operation.Dispose();
        bool refused = false;
        try { _ = operation.TryCreateContext(xml); }
        catch (ObjectDisposedException) { refused = true; }
        Require(refused, "Disposed candidate operation retained read access.");
        Console.WriteLine("PASS compiled read view exact graph/source selection, original resolver isolation, foreign capture/execution refusal, no recapture and operation disposal");
    }

    private static void VerifyAmmunitionDiagnosticClassification8549()
    {
        var method = typeof(CharacterCreationCompletionPlanner).Assembly.GetType(
            "Chummer.Application.Characters.CharacterCreationCompleteRuleSourceExecution", true)!
            .GetMethod("HasBlockingAmmunitionDiagnostics", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Blocked(params SessionPlayDiagnostic[] values) => (bool)method.Invoke(null, [values])!;
        var notice = new SessionPlayDiagnostic("ammunition-local-custody", "ammo-reload", "Informational only.");
        Require(!Blocked(notice), "Successful Play-ledger notice blocked an actual Core preview.");
        foreach (string code in new[] { "ammunition-reserved", "ammunition-source-unavailable",
                     "weapon-ammunition-unavailable", "ammunition-authority-unavailable", "new-unknown-diagnostic" })
            Require(Blocked(notice, new(code, "ammo-reload", "Unavailable.")),
                "A failed or incomplete custody diagnostic was ignored: " + code);
        Require(Blocked(notice with { Capability = "other" }) && Blocked(notice with { AuthorizesMutation = true }),
            "Informational classification granted unrelated or mutation authority.");
        Console.WriteLine("PASS informational custody notice distinguished; reserved/unsupported/unknown diagnostics and mutation authority still rejected");
    }
}
