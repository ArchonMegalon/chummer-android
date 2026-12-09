using Chummer.Android.Native;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Rulesets;
using Chummer.Infrastructure.Owners;
using Chummer.Infrastructure.Workspaces;
using System.Text.Json;

internal static class DisplayDenial10780Tests
{
    public static async Task RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "display-denial10780-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RecoveryPhaseMeasurement.SetEnabled(false);
            RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.DisplayOwner);
            Require(RecoveryPhaseMeasurement.Drain().Length == 0, "Collection must default off.");
            RecoveryPhaseMeasurement.SetEnabled(true);
            RecoveryPhaseMeasurement.RecordDenial((RecoveryPhase)9999);
            RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.CareerLoad);
            Require(RecoveryPhaseMeasurement.Drain().Length == 0, "Unknown/non-denial codes accepted.");
            CheckCoreRefusals(Path.Combine(root, "store"));
            RecoveryPhaseMeasurement.SetEnabled(false);

            string diagnostics = Path.Combine(root, "diagnostics");
            var outbox = new NativeProblemOutbox(diagnostics, internalTestBuild: true);
            using (var log = new NativeProblemLog(diagnostics, "0.1.352-display10780+352"))
            {
                NativeProblemReporter.InitializeEarlyMeasurements(log, outbox);
                RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.ContentExceptionManifest);
                log.CollectRecoveryPhases();
                string path = Path.Combine(diagnostics, "technical-recovery-phases.json");
                using (var rows = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    Require(rows.RootElement.GetArrayLength() == 1, "First failure must produce exactly one row.");
                    var row = rows.RootElement[0];
                    Require(row.GetProperty("Phase").GetInt32() == 271 && row.GetProperty("State").GetInt32() == 4,
                        "Stable numeric diagnostic code changed.");
                    Require(row.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Number),
                        "Text or identity entered the numeric sidecar.");
                }
                Require(await log.ExportAsync() == "[]", "Denial entered the export/outbox event stream.");
                int sent = 0;
                using var reporter = new NativeProblemReporter(log, outbox, (_, _) =>
                {
                    sent++;
                    return Task.FromResult(NativeProblemDeliveryResult.Accepted);
                });
                await reporter.RunOnceAsync();
                Require(sent == 0, "Local denial was uploaded.");
                for (int i = 0; i < 200; i++) RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.DisplayOwner);
                log.CollectRecoveryPhases();
                using (var rows = JsonDocument.Parse(File.ReadAllText(path)))
                    Require(rows.RootElement.GetArrayLength() == 128, "Sidecar cap changed.");
                Require(await reporter.SetEnabledAsync(false), "Opt-out was not saved.");
                Require(!File.Exists(path), "Opt-out did not immediately clear the sidecar.");
                RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.DisplayOwner);
                Require(RecoveryPhaseMeasurement.Drain().Length == 0, "Opt-out retained a pending denial.");
            }
            using (var restarted = new NativeProblemLog(diagnostics, "0.1.352-display10780+352"))
            {
                NativeProblemReporter.InitializeEarlyMeasurements(restarted,
                    new NativeProblemOutbox(diagnostics, internalTestBuild: true));
                RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.ContentExceptionCopy);
                Require(RecoveryPhaseMeasurement.Drain().Length == 0, "Early startup overrode saved opt-out.");
            }
            File.WriteAllText(Path.Combine(diagnostics, "technical-delivery.json"), "invalid private data");
            using (var invalid = new NativeProblemLog(diagnostics, "0.1.352-display10780+352"))
            {
                NativeProblemReporter.InitializeEarlyMeasurements(invalid, new NativeProblemOutbox(diagnostics, internalTestBuild: true));
                RecoveryPhaseMeasurement.RecordDenial(RecoveryPhase.DisplayOwner);
                Require(RecoveryPhaseMeasurement.Drain().Length == 0, "Malformed preference enabled diagnostics.");
            }
            Console.WriteLine("PASS display denial codes, real Core refusals, cancellation, bounded local sink, privacy and early opt-out");
        }
        finally { RecoveryPhaseMeasurement.SetEnabled(false); Directory.Delete(root, true); }
    }

    private static void CheckCoreRefusals(string root)
    {
        var owners = new LocalOwnerContextAccessor();
        var expected = owners.Capture();
        Require(owners.TryAcquire(expected, out var lease), "Synthetic lease unavailable.");
        using (lease)
        {
            var store = new FileWorkspaceStore(root);
            var id = new CharacterWorkspaceId("synthetic10780");
            // The owner guard must win even when the path is also inadmissible.
            var refused = store.GetCurrentDisplayWorkspace(owners, default, lease!, new CharacterWorkspaceId("../private"));
            CheckRefused(refused, RecoveryPhase.DisplayOwner);
            var service = new WorkspaceService(null!, null!, null!);
            CheckRefused(service.GetCurrentDisplayWorkspace(owners, expected, lease!, id), RecoveryPhase.DisplayWorkspaceCapability);
            CheckRefused(service.GetCurrentDisplayOverview(owners, expected, lease!, id), RecoveryPhase.DisplayOverviewCapability);
            CheckRefused(service.ListCurrentDisplayWorkspaces(owners, expected, lease!), RecoveryPhase.DisplayRosterCapability);
            CheckRefused(service.GetCurrentDisplayConditionMonitor(owners, expected, lease!, id), RecoveryPhase.DisplayConditionCapability);
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            bool cancellationPropagated = false;
            try { store.GetCurrentDisplayWorkspace(owners, expected, lease!, id, canceled.Token); }
            catch (OperationCanceledException) { cancellationPropagated = true; }
            Require(cancellationPropagated && RecoveryPhaseMeasurement.Drain().Length == 0, "Cancellation became denial.");
            // Existing writer creates only a synthetic fixture. No retained/native record is used.
            var created = store.CreateWorkspaceDocument(new WorkspaceDocument(new WorkspacePayloadEnvelope("sr5", 1,
                "sr5/chum5-xml", "<character><name>Synthetic</name></character>")));
            Require(created.Success, "Fixture creation failed.");
            string record = Directory.EnumerateFiles(root, created.Entry!.Value.Id.Value + ".json", SearchOption.AllDirectories).Single();
            File.WriteAllText(record, "{\"private-canary\":");
            byte[] before = File.ReadAllBytes(record);
            var corrupt = store.GetCurrentDisplayWorkspace(owners, expected, lease!, created.Entry.Value.Id);
            Require(!corrupt.Success && corrupt.Value is null, "Corrupt data became readable.");
            var rows = RecoveryPhaseMeasurement.Drain();
            Require(rows.Length == 1 && rows[0].Phase is RecoveryPhase.DisplayMaterializeRecord or RecoveryPhase.DisplayExceptionRecord,
                "First record refusal stage missing/duplicated.");
            Require(before.SequenceEqual(File.ReadAllBytes(record)), "Diagnostic changed corrupt record bytes.");
        }
        // The original exception is contained by the existing display catch; only its stage is recorded.
        CheckRefused(new FileWorkspaceStore(root).GetCurrentDisplayWorkspace(owners, expected, lease!,
            new CharacterWorkspaceId("synthetic10780")), RecoveryPhase.DisplayExceptionOwner);
    }

    private static void CheckRefused<T>(CommandResult<T> result, RecoveryPhase phase) where T : class
    {
        Require(!result.Success && result.Value is null && result.Outcome == WorkspaceOperationOutcome.Unavailable,
            "Diagnostic changed fail-closed result.");
        var rows = RecoveryPhaseMeasurement.Drain();
        Require(rows.Length == 1 && rows[0].Phase == phase && rows[0].State == RecoveryPhaseState.Denied,
            "Incorrect first-denial code or duplicate observation.");
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
