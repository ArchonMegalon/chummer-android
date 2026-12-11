namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private void RenderDrugDoseEntry()
    {
        var entry = coordinator.CaptureCareerSocialEntry();
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Review a saved dose"));
        button.Clicked += async (_, _) =>
        {
            if (!_visible || _working || entry is null || !coordinator.IsDrugDoseCurrent(entry)
                || openDrugDoseReview is null) return;
            button.IsEnabled = false;
            _working = true;
            try { await openDrugDoseReview(); }
            finally { _working = false; }
        };
        button.AutomationId = "sr5-local-play-drug-dose";
        button.IsEnabled = _visible && !_working && entry is not null
            && coordinator.IsDrugDoseCurrent(entry) && openDrugDoseReview is not null;
        body.Add(button);
        body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("View the ingredients and effects recorded for a saved dose. Private annotations do not consume doses or change rules."), NativeTheme.Muted));
    }
}
