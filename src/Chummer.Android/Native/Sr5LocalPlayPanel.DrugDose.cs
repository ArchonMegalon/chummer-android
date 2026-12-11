using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private void RenderDrugDoseEntry()
    {
        var entry = coordinator.CaptureCareerSocialEntry();
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Saved doses"));
        button.AutomationId = "sr5-local-play-drug-dose";
        button.IsEnabled = false;
        if (entry is not null && openDrugDoseReview is { } open)
        {
            long appearance = _appearance;
            bool IsCurrent() => _visible && appearance == _appearance && coordinator.IsDrugDoseCurrent(entry);
            button.IsEnabled = !_working && IsCurrent();
            button.Clicked += async (_, _) =>
            {
                if (_working || !body.Contains(button) || !IsCurrent()) return;
                _working = true;
                button.IsEnabled = false;
                try { await open(entry); }
                finally
                {
                    _working = false;
                    if (_visible && appearance == _appearance)
                    {
                        if (body.Contains(button)) button.IsEnabled = IsCurrent();
                        else Render();
                    }
                }
            };
        }
        body.Add(button);
        body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text(coordinator.SupportsDrugDoseMutation
            ? "Review saved doses, confirm supported use and advance campaign time."
            : "Review saved dose status and inspect source stock recipes."), NativeTheme.Muted));
    }

    // Called only for the presenter's current, owner/revision-bound Play frame.
    // The Saved Doses sheet and recipe previews cannot substantiate action totals.
    private void RenderDrugDosePlaySupport(SessionPlayProjection play)
    {
        if (Sr5DrugDosePlayDisplay.Support(play) is not { } support) return;
        var heading = NativeTheme.Eyebrow(Sr5CareerFlowStrings.Text(support.Heading));
        heading.AutomationId = "sr5-local-play-drug-dose-support";
        body.Add(heading);
        body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text(support.Explanation), NativeTheme.Muted));
        if (support.Tolerance is { } tolerance)
        {
            var value = NativeTheme.Body(tolerance, NativeTheme.Muted);
            value.AutomationId = "sr5-local-play-drug-dose-tolerance";
            body.Add(value);
        }
        if (support.SocialLimit is { } limit)
        {
            var value = NativeTheme.Body(limit);
            value.AutomationId = "sr5-local-play-drug-dose-social-limit";
            body.Add(value);
        }
    }
}
