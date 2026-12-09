using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Projects only a coherent Core receipt; never prices contacts or reads another ledger.</summary>
internal sealed record Sr5AfterRunExpenseSummary(string Total, string? Accounting = null,
    string? Reason = null)
{
    internal static Sr5AfterRunExpenseSummary FromReceipt(CharacterAfterRunSettlementReceipt? receipt)
    {
        // Missing legacy fields are unknown, even when deserialization defaulted the amount to zero.
        if (receipt is null || receipt.ExpenseReason is null
            || !CharacterAfterRunSettlementRules.IsCoherent(receipt))
            return new(Text("Contact costs are unavailable for this settlement."));

        string total = Format("Contact costs: {0} Karma", receipt.ExpenseAmount);
        if (receipt.ExpenseAmount == 0)
            return new(total, Text("No Karma was spent on contacts."));

        return new(total,
            Format("Karma balance before and after contact costs: {0} → {1}",
                receipt.KarmaBefore, receipt.KarmaAfter),
            Format("Expense reason: {0}", receipt.ExpenseReason));
    }
}
