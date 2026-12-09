// Frozen Version 1 writer, current durable codec, and invalid-wire regression cases.
// These synthetic plans exercise serialization/admission, not canonical rule execution.
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    // Baseline acceptance: both plan families, including the real trusted-local value.
    internal static void RunCareerJournal729CodecCases()
    {
        foreach (var scope in new[] { OwnerScope.LocalSingleUser, new OwnerScope("  Linked-729  ") })
        foreach (bool initiation in new[] { false, true })
        {
            var owner = new OwnerContextStamp(scope, "career-journal-729", 17);
            var legacy = LegacyFixture729(owner, initiation);
            Require(legacy.IsValid, "729 fixture is invalid.");
            RequireLegacyOwnerShape729(owner);
            byte[] pendingBytes = JsonSerializer.SerializeToUtf8Bytes(legacy);
            byte[] envelopeBytes = LegacyEnvelope729(legacy);
            string directory = Directory.CreateTempSubdirectory("career-journal-729-").FullName;
            string createdDirectory = Directory.CreateTempSubdirectory("career-journal-729-write-").FullName;
            try
            {
                var workspace = new CharacterWorkspaceId(legacy.WorkspaceId);
                string path = JournalPath729(directory, owner, workspace);
                // Use the frozen pre-change DTO, never the production replacement, as writer.
                File.WriteAllBytes(path, envelopeBytes);
                var retained = new CareerMagicPendingStore(directory).Read(owner, workspace);
                Require(retained is not null && retained.IsValid && retained.Operation == legacy.Operation
                    && retained.TargetRevision == legacy.TargetRevision, "729 legacy operation lost.");
                Require(JsonSerializer.SerializeToUtf8Bytes(retained).SequenceEqual(pendingBytes),
                    "729 Version=1 pending bytes/order changed.");
                Require(File.ReadAllBytes(path).SequenceEqual(envelopeBytes), "729 read rewrote legacy bytes.");
                var reopened = new CareerMagicPendingStore(directory).Read(owner, workspace);
                Require(JsonSerializer.SerializeToUtf8Bytes(reopened).SequenceEqual(pendingBytes),
                    "729 fresh store lost exact legacy intent.");
                Require(File.ReadAllBytes(path).SequenceEqual(envelopeBytes), "729 reopen rewrote legacy bytes.");

                var captured = new CareerMagicPending(owner, legacy.Power, legacy.Initiation);
                Require(JsonSerializer.SerializeToUtf8Bytes(captured).SequenceEqual(pendingBytes),
                    "729 live capture does not reproduce Version=1 pending bytes.");
                new CareerMagicPendingStore(createdDirectory).Create(captured);
                Require(File.ReadAllBytes(JournalPath729(createdDirectory, owner, workspace))
                    .SequenceEqual(envelopeBytes), "729 new writer changed Version=1 envelope/digest bytes.");
                RequireNoRecordedCapability729();

                // Different path partitions legitimately return absence. Also move a real foreign
                // record INTO the requested path, so mismatch tests cannot pass by missing the file.
                var foreignOwner = new OwnerContextStamp(new OwnerScope("foreign-729"), "foreign", 1);
                RejectJournal729(directory, owner, workspace,
                    LegacyEnvelope729(LegacyFixture729(foreignOwner, initiation)), "foreign owner");
                RejectJournal729(directory, owner, workspace,
                    LegacyEnvelope729(LegacyFixture729(owner, initiation, "foreign-workspace-729")), "foreign workspace");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes,
                    root => root["Digest"] = new string('0', 64)), "wrong digest");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes, root =>
                {
                    var p = root["Pending"]!;
                    if (initiation) p["Initiation"]!["TransactionId"] = Guid.NewGuid().ToString("D");
                    else p["Power"]!["Command"]!["TransactionId"] = Guid.NewGuid().ToString("D");
                }), "changed operation without digest update");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes, root =>
                {
                    var p = root["Pending"]!;
                    if (initiation) p["Initiation"]!["Quote"]!["KarmaCost"] = -1;
                    else p["Power"]!["Command"]!["PaidRating"] = 0;
                    Reseal729(root);
                }), "invalid plan even with recomputed checksum");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes, root =>
                {
                    root["Pending"]!["IssuedOwner"]!["Owner"]!["Value"] = "foreign-729";
                    Reseal729(root);
                }), "recorded owner disagrees with plan");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes,
                    root => root["Pending"] = null), "null pending");
                RejectJournal729(directory, owner, workspace, Mutate729(envelopeBytes,
                    root => root["Pending"]!["IssuedOwner"] = null), "null recorded owner");
                var other = LegacyFixture729(owner, !initiation);
                RejectJournal729(directory, owner, workspace,
                    LegacyEnvelope729(new(owner, legacy.Power ?? other.Power,
                        legacy.Initiation ?? other.Initiation)), "both plan families");
                RejectJournal729(directory, owner, workspace,
                    LegacyEnvelope729(new(owner, null, null)), "neither plan family");

                File.WriteAllBytes(path, envelopeBytes);
                Require(new CareerMagicPendingStore(directory).Read(foreignOwner, workspace) is null,
                    "729 foreign partition returned this owner's pending intent.");
                Require(new CareerMagicPendingStore(directory).Read(owner, new("absent-729")) is null,
                    "729 other workspace returned this pending intent.");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
                Directory.Delete(createdDirectory, recursive: true);
            }
        }
        RequireCoreTrustStillEphemeral729();
    }

    private static void RequireLegacyOwnerShape729(OwnerContextStamp owner)
    {
        // Exact public-property order and names; private trusted-local state is not a JSON field.
        string scope = owner.Owner.IsLocalSingleUser
            ? """{"Value":"local-single-user","NormalizedValue":"local-single-user","UsesLocalSingleUserValue":true,"IsLocalSingleUser":true}"""
            : """{"Value":"  Linked-729  ","NormalizedValue":"linked-729","UsesLocalSingleUserValue":false,"IsLocalSingleUser":false}""";
        string expected = "{\"Owner\":" + scope
            + ",\"AuthorityInstanceId\":\"career-journal-729\",\"TransitionRevision\":17,\"IsValid\":true}";
        Require(JsonSerializer.Serialize(owner) == expected, "729 Core owner wire shape drifted.");
    }

    private static void RequireCoreTrustStillEphemeral729()
    {
        var authority = new ControlledLinkedOwner(); // Must start with real trusted-local identity.
        var live = authority.Capture();
        Require(live.Owner.IsLocalSingleUser, "729 trusted-local fixture was replaced.");
        var detached = JsonSerializer.Deserialize<OwnerContextStamp>(JsonSerializer.Serialize(live));
        Require(detached.Owner.UsesLocalSingleUserValue && !detached.Owner.IsLocalSingleUser
            && detached.IsValid && detached != live, "729 JSON reconstructed trusted authority.");
        Require(!CharacterCareerQualityTransaction.IsValidOwner(detached.Owner),
            "729 Core accepted the untrusted local-name alias as transaction owner.");
        Require(CharacterCareerInitiationRules.Digest(detached) != CharacterCareerInitiationRules.Digest(live),
            "729 legacy trust-loss digest mechanism was not demonstrated.");
        bool admitted = authority.TryAcquire(detached, out var deniedLease);
        deniedLease?.Dispose();
        Require(!admitted, "729 deserialized owner acquired trusted-local lease.");
        Require(authority.TryAcquire(live, out var lease), "729 fixture cannot admit its live stamp.");
        lease!.Dispose();
        Require(authority.ActiveLeases == 0, "729 leaked owner lease.");
    }

    private static void RequireNoRecordedCapability729()
    {
        Type stamp = typeof(CareerMagicPending).GetProperty("IssuedOwner")!.PropertyType;
        Type scope = stamp.GetProperty("Owner")!.PropertyType;
        foreach (Type type in new[] { stamp, scope })
        {
            Require(type != typeof(OwnerContextStamp) && type != typeof(OwnerScope),
                "729 durable record contains live ownership type.");
            Require(!type.GetProperties().Any(p =>
                p.PropertyType == typeof(OwnerScope) || p.PropertyType == typeof(OwnerContextStamp)),
                "729 recorded data exposes a live owner property.");
            Require(!type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Any(m => m.ReturnType == typeof(OwnerScope) || m.ReturnType == typeof(OwnerContextStamp)),
                "729 recorded data converts back into owner authority.");
        }
    }

    // Separate strict-wire acceptance. The controller added MatchesWireShape during
    // review; these remain unexecuted regressions for that newly inspected guard.
    internal static void RunCareerJournal729StrictWireCases()
    {
        var owner = new OwnerContextStamp(OwnerScope.LocalSingleUser, "career-journal-729", 17);
        var legacy = LegacyFixture729(owner, initiation: false);
        var workspace = new CharacterWorkspaceId(legacy.WorkspaceId);
        byte[] bytes = LegacyEnvelope729(legacy);
        string json = Encoding.UTF8.GetString(bytes);
        string directory = Directory.CreateTempSubdirectory("career-journal-729-strict-").FullName;
        try
        {
            RejectJournal729(directory, owner, workspace,
                Encoding.UTF8.GetBytes("{\"Version\":99," + json[1..]), "duplicate version before valid");
            RejectJournal729(directory, owner, workspace,
                Encoding.UTF8.GetBytes(json[..^1] + ",\"Version\":99}"), "duplicate version after valid");
            RejectJournal729(directory, owner, workspace, Encoding.UTF8.GetBytes(
                "{\"Digest\":\"" + new string('0', 64) + "\"," + json[1..]), "duplicate digest");
            RejectJournal729(directory, owner, workspace, Encoding.UTF8.GetBytes(
                json.Replace("\"IsLocalSingleUser\":true",
                    "\"IsLocalSingleUser\":false,\"IsLocalSingleUser\":true", StringComparison.Ordinal)),
                "duplicate trust data");
            RejectJournal729(directory, owner, workspace, Encoding.UTF8.GetBytes(
                json.Replace("\"Version\":1", "\"Vers\\u0069on\":99,\"Version\":1", StringComparison.Ordinal)),
                "escaped duplicate property name");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["Pending"]!["OwnerId"] = "foreign-729"), "contradictory derived owner alias");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["Pending"]!["WorkspaceId"] = "foreign-729"), "contradictory derived workspace alias");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["Pending"]!["Operation"] = Guid.NewGuid().ToString("D")), "contradictory operation alias");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["Pending"]!["IssuedOwner"]!["Owner"]!["NormalizedValue"] = "foreign-729"),
                "contradictory normalized owner alias");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["Pending"]!["IssuedOwner"]!["Owner"]!["WasTrustedLocalSingleUser"] = false),
                "CLR-name alias alongside wire-name trust marker");
            RejectJournal729(directory, owner, workspace, Mutate729(bytes,
                root => root["version"] = 99), "case alias");
            var linked = new OwnerContextStamp(new OwnerScope("  Linked-729  "), "career-journal-729", 17);
            RejectJournal729(directory, linked, workspace, Mutate729(
                LegacyEnvelope729(LegacyFixture729(linked, false)),
                root => root["Pending"]!["IssuedOwner"]!["Owner"]!.AsObject().Remove("IsLocalSingleUser")),
                "missing linked false marker cannot silently default");

            // Lexical formatting/order are not authority. Reordered, indented legacy
            // input must remain readable and must remain byte-for-byte unchanged on disk.
            var parsed = JsonNode.Parse(bytes)!.AsObject();
            var reordered = new JsonObject
            {
                ["Digest"] = parsed["Digest"]!.DeepClone(),
                ["Pending"] = parsed["Pending"]!.DeepClone(),
                ["Version"] = parsed["Version"]!.DeepClone()
            };
            byte[] formatted = Encoding.UTF8.GetBytes(reordered.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            string path = JournalPath729(directory, owner, workspace);
            File.WriteAllBytes(path, formatted);
            Require(new CareerMagicPendingStore(directory).Read(owner, workspace)?.Operation == legacy.Operation,
                "729 treated harmless JSON member order/formatting as authority.");
            Require(File.ReadAllBytes(path).SequenceEqual(formatted), "729 normalized bytes during read.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    // Frozen pre-change writer. Do not replace IssuedOwner with the new recorded DTO:
    // doing so would let the compatibility test manufacture its own expected answer.
    private sealed record LegacyPending729(OwnerContextStamp IssuedOwner,
        CharacterCareerPowerPlan? Power, CharacterCareerInitiationPlan? Initiation)
    {
        public string OwnerId => Power?.OwnerId ?? Initiation?.OwnerId ?? "";
        public string WorkspaceId => Power?.WorkspaceId ?? Initiation?.WorkspaceId ?? "";
        public Guid Operation => Power?.Command.TransactionId ?? Initiation?.TransactionId ?? Guid.Empty;
        public long TargetRevision => Power?.TargetWorkspaceRevision ?? Initiation?.TargetWorkspaceRevision ?? 0;
        public bool IsValid => IssuedOwner.IsValid && IssuedOwner.Owner.NormalizedValue == OwnerId
            && ((Power is not null && Initiation is null && CharacterCareerPowerTransaction.IsValidPlan(Power))
                || (Power is null && Initiation is not null && CharacterCareerInitiationRules.IsValid(Initiation)));
    }

    private static LegacyPending729 LegacyFixture729(OwnerContextStamp owner, bool initiation,
        string workspace = "workspace-729")
    {
        string digest = new('a', 64);
        Guid operation = Guid.Parse("72900000-0000-4000-8000-000000000001");
        Guid source = Guid.Parse("72900000-0000-4000-8000-000000000002");
        if (!initiation)
        {
            var binding = new CharacterCareerMagicBinding(owner.Owner.NormalizedValue, workspace,
                owner.AuthorityInstanceId, owner.TransitionRevision, 1, 1, digest, digest);
            var command = new CharacterCareerPowerCommand(operation,
                new(Guid.Parse("72900000-0000-4000-8000-000000000003"), source, ""), 2, false)
                { ReadBinding = binding };
            var quote = new CharacterAdeptPowerPointIncreaseQuote(new(1, 0, 1, 0, 0.5m),
                new(2, 0, 2, 0, 1m), 2m, 0m, 0.5m, 1.5m, 1m, true);
            return new(owner, new(owner.Owner.NormalizedValue, workspace, 1, 1,
                digest, digest, digest, digest, command, quote, digest), null);
        }
        var q = new CharacterCareerInitiationQuote(
            new(owner.Owner.NormalizedValue, workspace, owner.AuthorityInstanceId, owner.TransitionRevision,
                1, 1, digest, digest, digest),
            new(source, AcceptObligations: true), 0, 1, 6, null, false, 30, 1000m, 13, 0m, digest,
            [new("group", false, 0m, 0m, "", []), new("ordeal", false, 0m, 0m, "", []),
                new("schooling", false, 0m, 0m, "", [])],
            [new(source, "Fixture benefit", "SR5", "325", "<metamagic/>",
                CharacterCareerInitiationBenefitKind.PowerPoint, 1m, [])],
            ["Fixture obligation."], []);
        return new(owner, null, new(operation, q, new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Unspecified)));
    }

    private static byte[] LegacyEnvelope729(LegacyPending729 legacy) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1, Pending = legacy,
            Digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(legacy)))
        });
    private static string JournalPath729(string directory, OwnerContextStamp owner, CharacterWorkspaceId workspace) =>
        Path.Combine(directory, CharacterCareerInitiationRules.Hash(owner.Owner.NormalizedValue + "\0" + workspace.Value) + ".json");
    private static byte[] Mutate729(byte[] bytes, Action<JsonObject> action)
    {
        var root = JsonNode.Parse(bytes)!.AsObject();
        action(root);
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }
    private static void Reseal729(JsonObject root) =>
        root["Digest"] = CharacterCareerInitiationRules.Hash(root["Pending"]!.ToJsonString());
    private static void RejectJournal729(string directory, OwnerContextStamp owner, CharacterWorkspaceId workspace,
        byte[] bytes, string scenario)
    {
        string path = JournalPath729(directory, owner, workspace);
        File.WriteAllBytes(path, bytes);
        bool rejected = false;
        try { _ = new CareerMagicPendingStore(directory).Read(owner, workspace); }
        catch (InvalidDataException) { rejected = true; }
        catch (JsonException) { rejected = true; }
        Require(rejected, "729 admitted " + scenario);
        Require(File.ReadAllBytes(path).SequenceEqual(bytes), "729 rejection changed evidence: " + scenario);
    }
}
