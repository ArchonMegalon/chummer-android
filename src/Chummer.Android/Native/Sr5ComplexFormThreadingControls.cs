using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;
namespace Chummer.Android.Native;

internal sealed class Sr5ComplexFormThreadingInput
{
    internal Guid? FormId;
    internal string[] Values = ["", "", "", "", ""];
    internal bool Ordinary;
    internal void Clear() { FormId = null; Values = ["", "", "", "", ""]; Ordinary = false; }
}

/// <summary>Native roll entry and one explicit confirmation of a Core-reviewed outcome.</summary>
internal sealed class Sr5ComplexFormThreadingControls : VerticalStackLayout
{
    internal Sr5ComplexFormThreadingControls(SessionPlayThreadingProjection catalog, Sr5ComplexFormThreadingInput input,
        Func<bool> isCurrent, Func<SessionPlayThreadingChoice, int[], bool, Task<SessionPlayThreadingReview?>> preview,
        Func<SessionPlayThreadingReview, Task> confirm, Action cancelReview, Func<string>? failureReason = null,
        SessionPlayThreadingCondition? condition = null)
    {
        AutomationId = "sr5-local-play-threading"; Spacing = 8;
        Add(NativeTheme.Eyebrow(Text("Thread an owned complex form")));
        Add(NativeTheme.Body(Text("Ordinary Resonance Spike on a visible device. Enter raw table rolls. Target Matrix damage is a table result; only your Fading is recorded on your local Play tracks.")));
        foreach (var blocker in catalog.Blockers) Add(NativeTheme.Body(Text(blocker), NativeTheme.Muted));
        if (catalog.Choices.Count == 0) return;
        var picker = new Picker { Title = Text("Owned complex form"), AutomationId = "sr5-local-play-threading-choice" };
        foreach (var choice in catalog.Choices) picker.Items.Add($"{choice.DisplayName} · {choice.SourceBook} {choice.SourcePage}");
        picker.SelectedIndex = catalog.Choices.ToList().FindIndex(c => c.FormId == input.FormId);
        string[] ids = ["level", "opposition-pool", "hits", "opposition-hits", "fading-hits"];
        string[] labels = ["Level (1 to three times Resonance)", "Target Willpower + Firewall pool", "Raw threading hits", "Target defense hits", "Fading resistance hits"];
        var entries = ids.Select((id, i) => new Entry { Text = input.Values[i], Placeholder = Text(labels[i]),
            Keyboard = Keyboard.Numeric, MaxLength = 3, AutomationId = "sr5-local-play-threading-" + id }).ToArray();
        var ordinary = new CheckBox { IsChecked = input.Ordinary, AutomationId = "sr5-local-play-threading-ordinary" };
        var setup = NativeTheme.Body(""); setup.AutomationId = "sr5-local-play-threading-setup";
        var result = NativeTheme.Body(""); result.AutomationId = "sr5-local-play-threading-result";
        var review = NativeTheme.SecondaryButton(Text("Review threading result")); review.AutomationId = "sr5-local-play-threading-review";
        var save = NativeTheme.SecondaryButton(Text("Confirm once and record my Fading and table result")); save.AutomationId = "sr5-local-play-threading-confirm"; save.IsEnabled = false;
        var cancel = NativeTheme.SecondaryButton(Text("Cancel threading")); cancel.AutomationId = "sr5-local-play-threading-cancel";
        long generation = 0; bool busy = false, dispatching = false;
        SessionPlayThreadingReview? reviewed = null;
        void Invalidate()
        {
            generation++; reviewed = null; result.Text = ""; save.IsEnabled = false; cancelReview();
        }
        void Describe()
        {
            setup.Text = "";
            if (picker.SelectedIndex < 0 || !int.TryParse(entries[0].Text, NumberStyles.None, CultureInfo.InvariantCulture, out int level)) return;
            var c = catalog.Choices[picker.SelectedIndex];
            var choice = new CharacterComplexFormThreadingChoice(c.FormId, c.SourceId, c.DisplayName, c.SourceDigest,
                c.SourceBook, c.SourcePage, c.Resonance, c.ThreadingPool, c.FadingResistancePool, c.FadingExpression);
            if (CharacterComplexFormThreadingRules.TryPrepare(choice, level, true, out var prepared))
                setup.Text = Sr5LocalPlayPresenter.ThreadingConditionSummary(condition)
                    + $"Software + Resonance {prepared!.Pool} · threading pool {Math.Max(0, prepared.Pool + (condition?.Rules.WoundModifier ?? 0))} · limit {prepared.Limit} · Fading {prepared.FadingValue} · resistance pool {prepared.FadingResistancePool}\n" + prepared.FadingTrackRule;
        }
        picker.SelectedIndexChanged += (_, _) => {
            if (!isCurrent() || dispatching) return;
            input.FormId = picker.SelectedIndex < 0 ? null : catalog.Choices[picker.SelectedIndex].FormId; Invalidate(); Describe(); };
        for (int i = 0; i < entries.Length; i++)
        {
            int index = i;
            entries[i].TextChanged += (_, e) => { if (!isCurrent() || dispatching) return; input.Values[index] = e.NewTextValue ?? ""; Invalidate(); Describe(); };
        }
        ordinary.CheckedChanged += (_, e) => { if (!isCurrent() || dispatching) return; input.Ordinary = e.Value; Invalidate(); };
        review.Clicked += async (_, _) =>
        {
            if (busy) return;
            Invalidate();
            if (!isCurrent()) { result.Text = Text("Runner or source state changed. Reopen Playtime."); return; }
            var numbers = new int[entries.Length];
            if (picker.SelectedIndex < 0 || !ordinary.IsChecked || entries.Where((e, i) => !int.TryParse(e.Text,
                NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])).Any())
            { result.Text = Text("Select your form, enter every rolled value and confirm ordinary conditions without glitches."); return; }
            long version = generation; busy = true; review.IsEnabled = false;
            try
            {
                var outcome = await preview(catalog.Choices[picker.SelectedIndex], numbers, ordinary.IsChecked);
                if (!isCurrent() || version != generation) { cancelReview(); return; }
                reviewed = outcome;
                result.Text = outcome is null ? Text(failureReason?.Invoke() ?? "Core could not review this result. Check the values and current source authority; nothing was saved.")
                    : Sr5LocalPlayPresenter.ThreadingReviewSummary(outcome) + "\n" + Text("Not saved. Confirm to record this one outcome on this runner.");
                save.IsEnabled = outcome is not null;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
            { if (isCurrent() && version == generation) result.Text = Text("Review unavailable. Nothing was saved."); }
            finally { busy = false; review.IsEnabled = true; }
        };
        save.Clicked += async (_, _) =>
        {
            if (busy || !isCurrent() || reviewed is not { } outcome) return;
            busy = dispatching = true; reviewed = null; generation++;
            save.IsEnabled = review.IsEnabled = cancel.IsEnabled = picker.IsEnabled = ordinary.IsEnabled = false;
            foreach (var entry in entries) entry.IsEnabled = false;
            try { await confirm(outcome); }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
            { result.Text = Text("The outcome is uncertain. Recover the saved original request before another action."); }
            // A dispatched review is consumed even if the return is lost. Reopening uses durable recovery.
        };
        cancel.Clicked += (_, _) =>
        {
            if (dispatching || !isCurrent()) return;
            Invalidate(); input.Clear(); picker.SelectedIndex = -1; ordinary.IsChecked = false;
            foreach (var entry in entries) entry.Text = "";
            setup.Text = "";
        };
        Add(picker); Add(entries[0]); Add(setup);
        foreach (var entry in entries.Skip(1)) Add(entry);
        Add(ordinary); Add(NativeTheme.Body(Text("Living persona, wireless, visible device, zero noise; no Edge, assistance, sprites, drugs, specialization, sustained effects, situational modifiers or glitches."), NativeTheme.Muted));
        Add(review); Add(result); Add(save); Add(cancel); Describe();
    }
}
