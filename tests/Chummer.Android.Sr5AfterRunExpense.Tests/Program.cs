using System.Globalization;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

var paid = Receipt(purchased: true);
var zero = Receipt(purchased: false);
foreach (string locale in new[] { "en-GB", "de-AT", "es-MX" })
{
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
    var debit = Sr5AfterRunExpenseSummary.FromReceipt(paid);
    Require(debit.Total.Contains("-5 Karma"), "The recorded signed debit must be shown.");
    Require(debit.Reason!.EndsWith(paid.ExpenseReason, StringComparison.Ordinal), "Core's reason must be preserved verbatim.");
    Require(debit.Accounting!.Contains("38 → 33"), "The already-accounted-for explanation must use this receipt's balances.");
    var noExpense = Sr5AfterRunExpenseSummary.FromReceipt(zero);
    Require(noExpense.Total.Contains("0 Karma") && noExpense.Accounting is not null
        && noExpense.Reason is null, "A validated zero must not invent an expense entry or reason.");
    foreach (var unavailable in new CharacterAfterRunSettlementReceipt?[]
        { null, paid with { ExpenseAmount = 0 }, zero with { ExpenseReason = null! } })
    {
        var unknown = Sr5AfterRunExpenseSummary.FromReceipt(unavailable);
        Require(!unknown.Total.Contains("0 Karma") && unknown != noExpense
            && unknown.Accounting is null && unknown.Reason is null, "Absent, inconsistent or legacy information must stay unknown.");
    }
    string expectedTotal = locale switch {
        "de-AT" => "Kontaktkosten: -5 Karma",
        "es-MX" => "Costes de contactos: -5 Karma",
        _ => "Contact costs: -5 Karma"
    };
    Require(debit.Total == expectedTotal, "The signed cost must use the requested language.");
    Console.WriteLine($"PASS pure Core receipt expense projection: {locale}, debit/zero/absent/legacy/tampered");
}

static CharacterAfterRunSettlementReceipt Receipt(bool purchased)
{
    var input = new CharacterAfterRunSettlementInput(
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), true, "sr5", true, true, true, false,
        "gm", "owner", 0, 0, 0, 0, 38, 0, 0, 0, 0,
        new(100, 100, 6, 6, 1, true, true, false),
        [new(Guid.NewGuid(), "Receipt contact", "Fixer", "Seattle", 3, 2,
            purchased ? CharacterAfterRunContactProposalKind.KarmaPurchase : CharacterAfterRunContactProposalKind.RunReward)],
        new(Guid.NewGuid(), CharacterAfterRunReviewRole.GameMaster, "gm", CharacterAfterRunReviewDecision.Approved, "Reviewed"),
        new(Guid.NewGuid(), CharacterAfterRunReviewRole.CharacterOwner, "owner", CharacterAfterRunReviewDecision.Approved, "Reviewed"),
        "source", "custom", "policy", "runtime");
    Require(CharacterAfterRunSettlementRules.TryCreateQuote(input, out var quote) && quote.CanSettle, "Core quote setup failed.");
    Guid transaction = Guid.NewGuid();
    Require(CharacterAfterRunSettlementRules.TryCreatePlan(quote, quote.SourceDigest, quote.CustomDataDigest,
        quote.GmPolicyDigest, quote.RuntimeDigest, quote.LogicalDigest, true, false, transaction, out var plan), "Core plan setup failed.");
    var expense = new CharacterAfterRunExpenseObservation(purchased ? 1 : 0, plan.ExpenseId,
        plan.ExpenseAmount, plan.ExpenseReason, purchased ? "Karma" : "", false);
    var observed = new CharacterAfterRunSettlementObservation(1, plan.TargetHeat, plan.TargetStreetCred,
        plan.TargetNotoriety, plan.TargetPublicAwareness, plan.TargetKarma, plan.ContactsToAdd, expense,
        plan.ExpectedSourceDigest, plan.ExpectedCustomDataDigest, plan.ExpectedGmPolicyDigest, plan.ExpectedRuntimeDigest);
    Require(!CharacterAfterRunSettlementRules.TryCreateReceipt(transaction, quote, plan,
        observed with { Expense = expense with { ExpenseType = "Nuyen" } }, out _), "An unvalidated observation must be refused.");
    Require(CharacterAfterRunSettlementRules.TryCreateReceipt(transaction, quote, plan, observed, out var receipt), "Core receipt setup failed.");
    return receipt;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
