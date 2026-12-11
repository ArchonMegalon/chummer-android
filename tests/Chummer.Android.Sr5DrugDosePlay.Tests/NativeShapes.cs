using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

// Small rendering seam: compile and execute the real DrugDose panel partial.
// No MAUI/Android dependency and no implementation of native action behavior.
internal sealed class LabelShape(string text)
{
    internal string Text { get; } = text;
    internal string? AutomationId { get; set; }
    internal bool IsEnabled { get; set; }
    internal event EventHandler? Clicked { add { } remove { } }
}
internal static class NativeTheme
{
    internal static object Muted { get; } = new();
    internal static LabelShape Body(string text, object? color = null) => new(text);
    internal static LabelShape Eyebrow(string text) => new(text);
    internal static LabelShape SecondaryButton(string text) => new(text);
}
internal sealed class CoordinatorShape
{
    internal object? CaptureCareerSocialEntry() => null;
    internal bool IsDrugDoseCurrent(object entry) => false;
    internal bool SupportsDrugDoseMutation => false;
}
internal sealed partial class Sr5LocalPlayPanel
{
    private readonly CoordinatorShape coordinator = new();
    private readonly List<LabelShape> body = [];
    private readonly Func<Task>? openDrugDoseReview = null;
    private readonly bool _visible = false;
    private bool _working;
    internal IReadOnlyList<LabelShape> RenderForCheck(SessionPlayProjection? play)
    {
        body.Clear();
        if (play is not null) RenderDrugDosePlaySupport(play);
        return body.ToArray();
    }
}
