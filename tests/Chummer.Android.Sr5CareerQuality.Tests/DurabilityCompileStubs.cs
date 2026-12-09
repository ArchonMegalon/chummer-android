// Managed host seams only; actual controls and production Quality pages are compiled.
// Appearance and dialog responses are modeled, not Android device evidence.
global using Microsoft.Maui;
global using Microsoft.Maui.Controls;
global using Microsoft.Maui.Graphics;
namespace Chummer.Android.Native
{
    public abstract class NativePageBase : ContentPage
    {
        protected NativePageBase(RunnerSessionCoordinator coordinator)
        {
            Coordinator = coordinator;
        }

        protected RunnerSessionCoordinator Coordinator { get; }

        protected virtual void Refresh()
        {
        }

        // Signature-only seam for the current native page. This lightweight
        // authority harness does not simulate or qualify the MAUI lifecycle.
        protected virtual Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
            => Task.CompletedTask;

        // Modeled appearance only. This is not a native lifecycle assertion.
        private long _appearance = 1;
        public void ModelDeparture() { _appearance++; OnDisappearing(); }
        public async Task ModelAppearance() { await PrepareForAppearanceRefreshAsync(CancellationToken.None); Refresh(); }
        protected long CaptureAppearanceGeneration() => _appearance;
        protected bool IsCurrentAppearanceGeneration(long appearance) => appearance == _appearance;
        public Task LastAction { get; private set; } = Task.CompletedTask;
        public int Alerts { get; private set; }
        protected Task RunAsync(Func<Task> action) => LastAction = action();

        protected new Task DisplayAlertAsync(string title, string message, string cancel)
            { Alerts++; return Task.CompletedTask; }

        public bool Confirm { get; set; }
        public string? Prompt { get; set; }
        protected Task<string> DisplayPromptAsync(string title, string message, string accept, string cancel,
            string initialValue, int maxLength) => Task.FromResult(Prompt!);
        protected new Task<bool> DisplayAlertAsync(
            string title,
            string message,
            string accept,
            string cancel)
            => Task.FromResult(Confirm);
    }

    public static class NativeTheme
    {
        public static Color Surface { get; } = Colors.Black;
        public static Color Text { get; } = Colors.White;
        public static Color Danger { get; } = Colors.Red;
        public static Color Muted { get; } = Colors.Gray;

        public static T WithColors<T>(T view, params BindableProperty[] properties) where T : BindableObject => view;

        public static View TechnicalDetails(View content, string automationId)
            => new ContentView { Content = content, AutomationId = automationId };
        public static void BindColor(BindableObject view, BindableProperty property, Color color)
            => view.SetValue(property, color);

        public static Label Eyebrow(string text) => new() { Text = text };
        public static Label Title(string text) => new() { Text = text };
        public static Label FieldLabel(string text) => new() { Text = text };
        public static Label Body(string text, Color color) => new() { Text = text, TextColor = color };
        public static Label Metric(string label, string value) => new() { Text = $"{label}: {value}" };
        public static ContentView Card(View content) => new() { Content = content };
        public static Entry TextField(string automationId, string? value, string placeholder = "") => new() { AutomationId = automationId, Text = value, Placeholder = placeholder };
        public static Button PrimaryButton(string text) => new() { Text = text };
        public static Button SecondaryButton(string text) => new() { Text = text };
    }
}
