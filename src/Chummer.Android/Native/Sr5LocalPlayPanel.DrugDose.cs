namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private void RenderDrugDoseEntry()
    {
        var entry = coordinator.CaptureCareerSocialEntry();
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Saved doses"));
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
        body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text(coordinator.SupportsDrugDoseMutation
            ? "Review saved doses, confirm supported use and advance campaign time."
            : "Review saved dose status and inspect source stock recipes."), NativeTheme.Muted));
    }
}
