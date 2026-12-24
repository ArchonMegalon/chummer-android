using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // The existing received-runner process owns transport, adoption and cold startup.
    // This helper only exercises issued native lifestyle screens and real Core receipts.
    private static async Task ExerciseReceivedLifestyle6085Async(NativeRewardRuntime runtime,
        IOwnerContextLeaseAccessor owners, OwnerContextStamp owner, CharacterWorkspaceId id,
        string packet, string phase)
    {
        Require(phase is "receive" or "reopen" or "purchase-reopen", "Unknown received lifestyle phase.");
        var coordinator = runtime.Coordinator;
        bool Current() => owners.Capture() == owner && coordinator.State.WorkspaceId == id;
        Require(owner.IsValid && !owner.Owner.IsLocalSingleUser && Current(),
            "Received lifestyle work requires the selected authenticated owner.");
        if (phase != "receive")
            Require(!Directory.Exists(Path.Combine(packet, "amended-sources"))
                && !Directory.Exists(Path.Combine(packet, "sender")),
                "Cold lifestyle work still has original sources or sender custody.");
        await coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        string recordPath = RetainedSavedRunnerPath(runtime.StateDirectory, id);
        string proofPath = Path.Combine(packet, "received-lifestyle-6085-proof.json");
        byte[] beforeRecord = File.ReadAllBytes(recordPath);
        var (before, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json")),
            "Received lifestyle work lost the original ordered source identities.");
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("The received Career runner has no native lifestyle entry.");
        var screen = await coordinator.LoadCareerLifestyleMaintenanceAsync(entry, Current, default)
            ?? throw new InvalidOperationException("The received Career lifestyle screen is unavailable.");
        Require(screen is { Pending: null, Error: null, State.Authority: not null },
            "Retained lifestyle maintenance could not load: " + screen.Error);
        var option = screen.State!.Options.Single(row => row.Name == "Squatter");
        Require(option.BaseCost == 400m,
            "Retained Squatter must cost 400, not stock 500 or reversed-overlay 300.");
        NoWrite(beforeRecord, "Reading the retained lifestyle option wrote the runner.");

        if (phase == "purchase-reopen")
        {
            var proof = JsonSerializer.Deserialize<ReceivedLifestyle6085Proof>(File.ReadAllText(proofPath))
                ?? throw new InvalidDataException("Missing actual received lifestyle receipts.");
            Require(RecordDigest(beforeRecord) == proof.SavedRecordDigest,
                "Cold reopen changed or repeated the received lifestyle payment.");
            await VerifySavedAsync(proof);
            NoWrite(beforeRecord, "Cold lifestyle verification changed the saved runner.");
            return;
        }

        var initialXml = XElement.Parse(before.Document.Content);
        Require(before.ContentRevision == 3 && before.SavedRevision == 3
            && coordinator.State.ContentRevision == 3 && coordinator.State.SavedRevision == 3
            && (decimal?)initialXml.Element("nuyen") == 1000m
            && (before.Document.AuxiliaryState.CharacterCareerLifestyleMaintenanceReceipts?.Count ?? 0) == 0
            && (before.Document.AuxiliaryState.CharacterCareerLifestylePaymentReceipts?.Count ?? 0) == 0,
            "Received lifestyle work must start at saved revision 3 with 1000 nuyen and no lifestyle receipts.");
        if (phase == "receive")
        {
            NoWrite(beforeRecord, "Receive-time lifestyle inspection wrote the runner.");
            return;
        }

        Guid lifestyleId = Guid.NewGuid();
        int expensesBefore = Rows(initialXml, "expenses", "expense").Length;
        int lifestylesBefore = Rows(initialXml, "lifestyles", "lifestyle").Length;
        var draft = new CareerLifestyleMaintenanceDraft(lifestyleId,
            CharacterCareerLifestyleMaintenanceKind.Create, option.OptionId,
            "Received source lifestyle 6085", 100m, 0, false, false);
        var maintenanceReview = await coordinator.PreviewCareerLifestyleMaintenanceAsync(screen, draft, Current, default)
            ?? throw new InvalidOperationException("Native retained lifestyle maintenance review is unavailable.");
        var maintenancePreview = maintenanceReview.Preview
            ?? throw new InvalidOperationException("Native retained lifestyle maintenance preview failed: " + maintenanceReview.Error);
        Require(!maintenancePreview.Command.ExplicitlyConfirmed
            && maintenancePreview.Command.Request.LifestyleId == lifestyleId
            && maintenancePreview.Command.Request.BaseLifestyleOptionId == option.OptionId
            && maintenancePreview.Command.Request.Percentage == 100m
            && maintenancePreview.Quote is { BaseCost: 400m, CostPerInterval: 400m, Increments: 1,
                PreviousCostPerInterval: null, CoveredByTrustFund: false },
            "Native maintenance did not preview the selected retained lifestyle at full cost.");
        NoWrite(beforeRecord, "Maintenance preview wrote the received runner before confirmation.");

        var maintenanceConfirmation = coordinator.ConfirmCareerLifestyleMaintenanceAsync(maintenanceReview, Current, default);
        var maintenanceDuplicate = coordinator.ConfirmCareerLifestyleMaintenanceAsync(maintenanceReview, Current, default);
        var maintenanceResult = await maintenanceConfirmation;
        Require(await maintenanceDuplicate is null, "Duplicate native maintenance confirmation was accepted.");
        Require(maintenanceResult is { Status: CareerLifestyleMaintenanceStatus.Saved, Pending: null, Receipt: not null },
            "Native retained lifestyle creation did not resolve Saved: " + maintenanceResult?.Status);
        var maintenance = maintenanceResult!.Receipt!;
        Require(CharacterCareerLifestyleMaintenanceTransaction.IsCoherent(maintenance)
            && CharacterCareerLifestyleMaintenanceTransaction.Same(maintenance.Command,
                maintenancePreview.Command with { ExplicitlyConfirmed = true })
            && JsonSerializer.Serialize(maintenance.Quote) == JsonSerializer.Serialize(maintenancePreview.Quote)
            && maintenance.CommittedWorkspaceRevision == 4,
            "Native maintenance did not retain the exact confirmed command and revision-4 receipt.");
        await coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        var created = ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved;
        var createdXml = XElement.Parse(created.Document.Content);
        Require(created.ContentRevision == 4 && created.SavedRevision == 4
            && coordinator.State.ContentRevision == 4 && coordinator.State.SavedRevision == 4
            && (decimal?)createdXml.Element("nuyen") == 1000m
            && Rows(createdXml, "expenses", "expense").Length == expensesBefore
            && Rows(createdXml, "lifestyles", "lifestyle").Length == lifestylesBefore + 1
            && (int?)Lifestyle(createdXml, lifestyleId).Element("months") == 1,
            "Maintenance must create one saved lifestyle without spending nuyen or adding an expense.");
        RequirePreserved(initialXml, createdXml, lifestyleId, null);
        byte[] createdRecord = File.ReadAllBytes(recordPath);

        // Maintenance changes the revision; payment needs a newly captured native entry.
        var paymentEntry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("Saved maintenance did not expose a fresh Career entry.");
        var paymentScreen = await coordinator.LoadCareerLifestylePaymentAsync(paymentEntry, Current, default)
            ?? throw new InvalidOperationException("Native retained lifestyle payment screen is unavailable.");
        Require(paymentScreen.Pending is null, "A completed lifestyle creation left a pending payment.");
        var paymentReview = await coordinator.PreviewCareerLifestylePaymentAsync(paymentScreen, lifestyleId, Current, default)
            ?? throw new InvalidOperationException("Native retained lifestyle payment preview is unavailable.");
        var paymentPreview = paymentReview.Preview;
        Require(!paymentPreview.Command.ExplicitlyConfirmed
            && paymentPreview.Command.Request.LifestyleId == lifestyleId
            && paymentPreview.Command.Binding.WorkspaceRevision == 4
            && paymentPreview.Quote.Inputs is { Nuyen: 1000m, NuyenExact: true, TotalIncrementCost: 400m,
                TotalIncrementCostExact: true, Increments: 1, CareerMode: true }
            && paymentPreview.Quote.Increment is { Exact: true, NuyenDelta: -400m, UpdatedIncrements: 2,
                Action: CharacterLifestyleIncrementAction.IncreaseCareer }
            && paymentPreview.Quote.NuyenAfter == 600m,
            "Native payment must quote one retained 400-nuyen interval, leaving 600.");
        NoWrite(createdRecord, "Payment review wrote or debited the runner before confirmation.");

        var paymentConfirmation = coordinator.ConfirmCareerLifestylePaymentAsync(paymentReview, Current, default);
        var paymentDuplicate = coordinator.ConfirmCareerLifestylePaymentAsync(paymentReview, Current, default);
        var paymentResult = await paymentConfirmation;
        Require(await paymentDuplicate is null, "Duplicate native payment confirmation was accepted.");
        Require(paymentResult is { Status: CareerLifestylePaymentStatus.Saved, Pending: null, Receipt: not null },
            "Native retained lifestyle payment did not resolve Saved: " + paymentResult?.Status);
        var payment = paymentResult!.Receipt!;
        Require(payment.Command == (paymentPreview.Command with { ExplicitlyConfirmed = true })
            && payment.Quote == paymentPreview.Quote && payment.CommittedWorkspaceRevision == 5,
            "Native payment lost its exact confirmed command, quote or next revision.");
        await coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        var proofToSave = new ReceivedLifestyle6085Proof(maintenance, payment, expensesBefore, lifestylesBefore,
            RecordDigest(File.ReadAllBytes(recordPath)));
        await VerifySavedAsync(proofToSave);
        var paid = ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved;
        RequirePreserved(initialXml, XElement.Parse(paid.Document.Content), lifestyleId, payment.Quote.ExpenseId);
        // Only synthetic receipts, counts and a saved-record digest cross the process boundary.
        File.WriteAllText(proofPath, JsonSerializer.Serialize(proofToSave));

        async Task VerifySavedAsync(ReceivedLifestyle6085Proof proof)
        {
            var maintenanceReceipt = proof.Maintenance;
            var paymentReceipt = proof.Payment;
            Require(CharacterCareerLifestyleMaintenanceTransaction.IsCoherent(maintenanceReceipt)
                && CharacterCareerLifestylePaymentTransaction.IsCoherent(paymentReceipt)
                && maintenanceReceipt.Command.Binding.OwnerId == owner.Owner.NormalizedValue
                && paymentReceipt.Command.Binding.OwnerId == owner.Owner.NormalizedValue
                && maintenanceReceipt.Command.Request.WorkspaceId == id && paymentReceipt.Command.Request.WorkspaceId == id
                && maintenanceReceipt.Command.Request.Kind == CharacterCareerLifestyleMaintenanceKind.Create
                && maintenanceReceipt.Command.Request.BaseLifestyleOptionId == option.OptionId
                && maintenanceReceipt.Command.Request.Percentage == 100m
                && maintenanceReceipt.Command.Request.LifestyleId == paymentReceipt.Command.Request.LifestyleId
                && maintenanceReceipt.CommittedWorkspaceRevision == 4 && paymentReceipt.CommittedWorkspaceRevision == 5
                && maintenanceReceipt.Quote is { BaseCost: 400m, CostPerInterval: 400m, Increments: 1 }
                && paymentReceipt.Quote.Inputs is { Nuyen: 1000m, TotalIncrementCost: 400m, Increments: 1 }
                && paymentReceipt.Quote.Increment is { Exact: true, NuyenDelta: -400m, UpdatedIncrements: 2 }
                && paymentReceipt.Quote.NuyenAfter == 600m,
                "Saved lifestyle proof lost its exact owner, workspace, selection, costs or receipt revisions.");
            var (saved, retainedSources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
            Require(Current() && saved.ContentRevision == 5 && saved.SavedRevision == 5
                && coordinator.State.ContentRevision == 5 && coordinator.State.SavedRevision == 5
                && retainedSources == sources,
                "Saved lifestyle effects lost revision 5 or the original ordered retained sources.");
            var xml = XElement.Parse(saved.Document.Content);
            Guid savedLifestyleId = paymentReceipt.Command.Request.LifestyleId;
            var lifestyle = Lifestyle(xml, savedLifestyleId);
            var expenses = Rows(xml, "expenses", "expense");
            var expense = expenses.Single(row => (Guid?)row.Element("guid") == paymentReceipt.Quote.ExpenseId);
            Require((decimal?)xml.Element("nuyen") == 600m
                && Rows(xml, "lifestyles", "lifestyle").Length == proof.LifestylesBefore + 1
                && (int?)lifestyle.Element("months") == 2
                && (decimal?)lifestyle.Element("totalmonthlycost") == 400m
                && (decimal?)lifestyle.Element("totalcost") == 800m
                && expenses.Length == proof.ExpensesBefore + 1
                && (decimal?)expense.Element("amount") == -400m && (string?)expense.Element("type") == "Nuyen"
                && (DateTime?)expense.Element("date") == paymentReceipt.Command.Request.ExpenseDateLocal
                && (string?)expense.Element("undo")?.Element("nuyentype") == "IncreaseLifestyle"
                && (Guid?)expense.Element("undo")?.Element("objectid") == savedLifestyleId,
                "The actual saved lifestyle did not increment once with exactly one matching 400-nuyen expense.");
            var auxiliary = saved.Document.AuxiliaryState;
            Require(auxiliary.CharacterCareerLifestyleMaintenanceReceipts is { Count: 1 }
                && auxiliary.CharacterCareerLifestylePaymentReceipts is { Count: 1 }
                && JsonSerializer.Serialize(auxiliary.CharacterCareerLifestyleMaintenanceReceipts[0]) == JsonSerializer.Serialize(maintenanceReceipt)
                && JsonSerializer.Serialize(auxiliary.CharacterCareerLifestylePaymentReceipts[0]) == JsonSerializer.Serialize(paymentReceipt)
                && paymentReceipt.CharacterPayloadDigestAfter == CharacterCareerLifestylePaymentTransaction.Hash(saved.Document.Content),
                "The saved document lost the exact lifestyle receipts or payment payload identity.");

            Require(owners.TryAcquire(owner, out var lease), "Lifestyle receipt lookup lost its live owner lease.");
            using (lease)
            {
                var maintenanceLookup = runtime.Services.GetRequiredService<ICharacterCareerLifestyleMaintenanceService>()
                    .LookupCurrent(owners, owner, lease!, maintenanceReceipt.Command);
                var paymentLookup = runtime.Services.GetRequiredService<ICharacterCareerLifestylePaymentService>()
                    .LookupCurrent(owners, owner, lease!, id, paymentReceipt.Command.Request.OperationId, paymentReceipt.CommandDigest);
                Require(maintenanceLookup.Outcome is CharacterCareerLifestyleMaintenanceOutcome.Applied or CharacterCareerLifestyleMaintenanceOutcome.Replayed
                    && paymentLookup.Outcome is CharacterCareerLifestylePaymentOutcome.Applied or CharacterCareerLifestylePaymentOutcome.Replayed
                    && JsonSerializer.Serialize(maintenanceLookup.Receipt) == JsonSerializer.Serialize(maintenanceReceipt)
                    && JsonSerializer.Serialize(paymentLookup.Receipt) == JsonSerializer.Serialize(paymentReceipt),
                    "Owner-bound Core lookup did not return the exact persisted lifestyle receipts.");
            }
            var fresh = coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("Saved lifestyle verification has no current native entry.");
            var maintenanceScreen = await coordinator.LoadCareerLifestyleMaintenanceAsync(fresh, Current, default)
                ?? throw new InvalidOperationException("Saved lifestyle maintenance could not reload.");
            var savedPaymentScreen = await coordinator.LoadCareerLifestylePaymentAsync(fresh, Current, default)
                ?? throw new InvalidOperationException("Saved lifestyle payments could not reload.");
            Require(maintenanceScreen is { Pending: null, Error: null, State: not null }
                && savedPaymentScreen.Pending is null
                && maintenanceScreen.State.Entries.Single(row => row.LifestyleId == savedLifestyleId)
                    is { CostPerInterval: 400m, UnavailableReason: null, Configuration.Increments: 2 }
                && await coordinator.RecoverCareerLifestyleMaintenanceAsync(maintenanceScreen, Current, default) is null
                && await coordinator.RecoverCareerLifestylePaymentAsync(savedPaymentScreen, Current, default) is null,
                "Saved native lifestyle screens lost the current cost or retained replayable journal work.");
            Require(RecordDigest(File.ReadAllBytes(recordPath)) == proof.SavedRecordDigest,
                "Receipt lookup or reopening resolved lifestyle screens changed the saved record.");
        }

        void NoWrite(byte[] expected, string message)
            => Require(File.ReadAllBytes(recordPath).AsSpan().SequenceEqual(expected), message);

        static string RecordDigest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        static XElement[] Rows(XElement root, string container, string name)
            => root.Element(container)?.Elements(name).ToArray() ?? [];
        static XElement Lifestyle(XElement root, Guid lifestyle)
            => Rows(root, "lifestyles", "lifestyle").Single(row => (Guid?)row.Element("guid") == lifestyle);

        static void RequirePreserved(XElement original, XElement updated, Guid lifestyle, Guid? expense)
        {
            var expected = new XElement(original);
            var remaining = new XElement(updated);
            Lifestyle(remaining, lifestyle).Remove();
            if (original.Element("lifestyles") is null && remaining.Element("lifestyles") is { IsEmpty: true } empty)
                empty.Remove();
            if (expense is { } expenseId)
            {
                // Career initialization writes <expenses></expenses>. Removing its first
                // child would turn it into <expenses />, which DeepEquals distinguishes.
                // Append the verified payment to a copy, preserving all prior rows in order.
                var expenses = expected.Element("expenses");
                if (expenses is null)
                {
                    expenses = new XElement("expenses");
                    expected.Add(expenses);
                }
                var payment = Rows(updated, "expenses", "expense")
                    .Single(row => (Guid?)row.Element("guid") == expenseId);
                expenses.Add(new XElement(payment));
            }
            remaining.SetElementValue("nuyen", original.Element("nuyen")!.Value);
            Require(XNode.DeepEquals(expected, remaining),
                "Lifestyle maintenance/payment changed unrelated runner content or existing expenses.");
        }
    }

    private sealed record ReceivedLifestyle6085Proof(CharacterCareerLifestyleMaintenanceReceipt Maintenance,
        CharacterCareerLifestylePaymentReceipt Payment, int ExpensesBefore, int LifestylesBefore, string SavedRecordDigest);
}
