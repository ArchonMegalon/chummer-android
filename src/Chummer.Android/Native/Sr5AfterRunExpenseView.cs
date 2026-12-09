using Chummer.Contracts.Characters;
using Microsoft.Maui.Controls;

namespace Chummer.Android.Native;

internal sealed class Sr5AfterRunExpenseView : VerticalStackLayout
{
    internal Sr5AfterRunExpenseView(CharacterAfterRunSettlementReceipt receipt)
    {
        AutomationId = "sr5-after-run-receipt-expense";
        Spacing = 7;
        var summary = Sr5AfterRunExpenseSummary.FromReceipt(receipt);
        Add("total", summary.Total);
        Add("accounting", summary.Accounting);
        Add("reason", summary.Reason);
    }

    private void Add(string field, string? text)
    {
        if (text is null) return;
        var label = NativeTheme.Body(text);
        label.AutomationId = "sr5-after-run-receipt-expense-" + field;
        Children.Add(label);
    }
}
