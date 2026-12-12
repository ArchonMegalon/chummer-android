using System.Globalization;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Synthetic host admission, theme and resource plumbing. Casting controls and
// callbacks, shared result view, scorer and presenter are production sources/DLLs.
internal static class Sr5CareerFlowStrings { }

internal sealed partial class Sr5LocalPlayPanel
{
    internal readonly RunnerSessionCoordinator coordinator = new();
    internal readonly VerticalStackLayout body = new();
    internal Sr5LocalPlayContext? Context;
    internal Sr5LocalPlayFrame Frame = null!;
    internal Sr5LocalPlayPresenter Presenter = null!;
    private long _renderGeneration;
    private readonly long _appearance = 1;
    private long _noticeAppearance;
    internal bool _working;
    internal string? _recoveryBlock, _notice;
    internal int Confirmations;
    private Task<bool> confirm(string title, string detail)
    {
        Confirmations++;
        return Task.FromResult(false); // Exercise prompt admission without persisting an event.
    }
    private Sr5LocalPlayContext? Capture() => Context;
    private static string PlayText(string value) => value;
    private static string PlayFormat(string value, params object?[] args) => string.Format(CultureInfo.InvariantCulture, value, args);
    private static bool Number(string? value, out int number) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    internal void Render()
    {
        _renderGeneration++;
        body.Clear();
        RenderCasting5296(Presenter, Frame);
    }
    private void ButtonAction(string label, string id, Func<Task> action, bool readOnly = false)
    {
        var generation = _renderGeneration;
        var button = new Button { Text = label, AutomationId = id };
        button.Clicked += async (_, _) =>
        {
            if (_working || generation != _renderGeneration || Context != Frame.Context) return;
            _working = true;
            Render();
            try { await action(); }
            finally { _working = false; Render(); }
        };
        body.Add(button);
    }
}
