using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

// Small rendering seam: compile and execute the real DrugDose panel partial.
// No MAUI/Android dependency and no implementation of native action behavior.
internal sealed class LabelShape(string text)
{
    internal string Text { get; } = text;
    internal string? AutomationId { get; set; }
    internal bool IsEnabled { get; set; }
    internal event EventHandler? Clicked;
    internal void Click() => Clicked?.Invoke(this, EventArgs.Empty);
}
internal static class NativeTheme
{
    internal static object Muted { get; } = new();
    internal static LabelShape Body(string text, object? color = null) => new(text);
    internal static LabelShape Eyebrow(string text) => new(text);
    internal static LabelShape SecondaryButton(string text) => new(text);
}
internal sealed record CareerSocialEntry(string Runner);
internal sealed class CoordinatorShape
{
    internal CareerSocialEntry? Current { get; set; }
    internal CareerSocialEntry? CaptureCareerSocialEntry() => Current;
    internal bool IsDrugDoseCurrent(CareerSocialEntry entry) => Current == entry;
    internal bool SupportsDrugDoseMutation => false;
}
internal sealed partial class Sr5LocalPlayPanel(CoordinatorShape? owner = null, Func<CareerSocialEntry, Task>? open = null)
{
    private readonly CoordinatorShape coordinator = owner ?? new();
    private readonly List<LabelShape> body = [];
    private readonly Func<CareerSocialEntry, Task>? openDrugDoseReview = open;
    private readonly bool _visible = true;
    private long _appearance => 1;
    private bool _working;
    private void Render()
    {
        body.Clear();
        RenderDrugDoseEntry();
    }
    internal LabelShape RenderEntryForCheck()
    {
        Render();
        return body.Single(view => view.AutomationId == "sr5-local-play-drug-dose");
    }
    internal IReadOnlyList<LabelShape> RenderForCheck(SessionPlayProjection? play)
    {
        body.Clear();
        if (play is not null) RenderDrugDosePlaySupport(play);
        return body.ToArray();
    }
}
