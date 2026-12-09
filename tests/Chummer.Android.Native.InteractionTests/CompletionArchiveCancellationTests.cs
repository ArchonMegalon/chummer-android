using System.Reflection;
using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyArchiveCancellation8567()
    {
        // Structural ordinary-Priority history only. These canonical DTOs prove
        // neither source execution nor permission to mutate/save a character.
        var id = new CharacterWorkspaceId("archive-cancellation8567");
        var original = new WorkspaceDocumentAuxiliaryState();
        string digest = CharacterCreationFinalizationDigest.Compute("archive-cancellation-shape8567");
        var receipt = new CharacterCreationFinalizationReceipt(CharacterCreationFinalizationSchemas.ReceiptV1,
            digest, id, digest, digest, 1, 2, 1, 2, digest, digest, WorkspaceDocumentAuxiliaryStateDigest.Compute(original),
            digest, digest, digest, CharacterCreationBuildMethods.Priority, true, true,
            CharacterCreationFinalizationDigest.ReceiptLedgerRootDigest, string.Empty);
        receipt = receipt with { ReceiptDigest = CharacterCreationFinalizationDigest.ComputeReceiptDigest(receipt) };
        var archive = new CharacterCreationFinalizationArchive(original);
        IReadOnlyList<CharacterCreationFinalizationReceiptLedgerEntry> entries = [new(digest, digest, receipt)];
        var state = new WorkspaceDocumentAuxiliaryState(CharacterCreationFinalizationReceipts: entries,
            CharacterCreationFinalizationArchive: archive);
        string before = JsonSerializer.Serialize(state);
        var shape = typeof(WorkspaceAuxiliaryStateIntegrity).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(method => method.Name == "IsValidShape" && method.GetParameters().Length == 5);
        var ledger = typeof(CharacterCreationFinalizationReceiptLedgerIntegrity).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "IsValidArchive" && method.GetParameters().Length == 6);
        var completion = typeof(CharacterCreationCompletionTransaction).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "IsValidArchive" && method.GetParameters().Length == 6);

        var ordinary = new ArchiveCancellationRecovery8567();
        Require(WorkspaceAuxiliaryStateIntegrity.IsValidShape(id, 2, state, ordinary)
            && (bool)shape.Invoke(null, [id, 2L, state, new ArchiveCancellationRecovery8567(), CancellationToken.None])!
            && CharacterCreationFinalizationReceiptLedgerIntegrity.IsValidArchive(id, 2, archive, entries)
            && CharacterCreationCompletionTransaction.IsValidArchive(id, archive, receipt),
            "Noncanceled archive validation changed the existing ordinary history semantics.");
        var invalidReceipt = receipt with { PlanDigest = "not-a-canonical-plan" };
        invalidReceipt = invalidReceipt with { ReceiptDigest = CharacterCreationFinalizationDigest.ComputeReceiptDigest(invalidReceipt) };
        var invalid = state with { CharacterCreationFinalizationReceipts = [new(digest, digest, invalidReceipt)] };
        Require(!WorkspaceAuxiliaryStateIntegrity.IsValidShape(id, 2, invalid)
            && !(bool)shape.Invoke(null, [id, 2L, invalid, null, CancellationToken.None])!,
            "Cancellation-aware archive validation accepted malformed history.");

        using var alreadyCanceled = new CancellationTokenSource();
        alreadyCanceled.Cancel();
        var untouched = new ArchiveCancellationRecovery8567();
        Canceled(shape, [id, 2L, state, untouched, alreadyCanceled.Token], alreadyCanceled.Token);
        Canceled(ledger, [id, 2L, archive, entries, untouched, alreadyCanceled.Token], alreadyCanceled.Token);
        Canceled(completion, [id, archive, receipt, untouched, null, alreadyCanceled.Token], alreadyCanceled.Token);
        Require(untouched.Validations == 0 && untouched.SourceRecoveries == 0,
            "Canceled archive validation still invoked source recovery.");

        // Cancellation can arrive after entry, including while descending into
        // the archived original state. It must stop after the callback observes it.
        foreach (int cancelAt in new[] { 1, 2, 3 })
        {
            using var canceledDuringRead = new CancellationTokenSource();
            var recovery = new ArchiveCancellationRecovery8567(canceledDuringRead, cancelAt);
            Canceled(shape, [id, 2L, state, recovery, canceledDuringRead.Token], canceledDuringRead.Token);
            Require(recovery.Validations == cancelAt && recovery.SourceRecoveries == 0,
                "Archive traversal continued after source-observation cancellation.");
        }
        Require(JsonSerializer.Serialize(state) == before,
            "Canceled or malformed archive validation mutated the supplied history.");
        Console.WriteLine("PASS archive cancellation propagates through internal validation and recursive source observations; public cold semantics, malformed-history refusal and input immutability preserved");

        static void Canceled(MethodInfo method, object?[] args, CancellationToken token)
        {
            bool refused = false;
            try { method.Invoke(null, args); }
            catch (TargetInvocationException error) when (error.InnerException is OperationCanceledException canceled
                && canceled.CancellationToken == token) { refused = true; }
            Require(refused, "Archive validation did not propagate the exact operation cancellation.");
        }
    }

    private sealed class ArchiveCancellationRecovery8567(CancellationTokenSource? cancellation = null, int cancelAt = 0)
        : ICharacterCreationRuleSourceRecovery
    {
        internal int Validations { get; private set; }
        internal int SourceRecoveries { get; private set; }
        public bool ValidateRetainedRuleSources()
        {
            Validations++;
            if (cancelAt != 0 && Validations == cancelAt) cancellation!.Cancel();
            return true;
        }
        public bool TryRecoverRuleSources(string captureDigest, out CharacterCreationRuleSourceExecutionContext? execution)
        {
            SourceRecoveries++;
            execution = null;
            return false;
        }
    }
}
