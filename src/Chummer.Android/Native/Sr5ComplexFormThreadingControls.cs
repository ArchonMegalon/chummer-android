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
    internal readonly Sr5QuickDiceRollResult?[] Rolls = new Sr5QuickDiceRollResult?[2];
    internal readonly bool[] Adopted = new bool[2];
    internal void ClearRolls()
    {
        for (int i = 0; i < Rolls.Length; i++)
        {
            if (Adopted[i]) Values[i == 0 ? 2 : 4] = "";
            if (Rolls[i] is not null || Adopted[i]) Ordinary = false;
            Rolls[i] = null; Adopted[i] = false;
        }
    }
    internal void Clear() { ClearRolls(); FormId = null; Values = ["", "", "", "", ""]; Ordinary = false; }
}

/// <summary>Native roll entry and one explicit confirmation of a Core-reviewed outcome.</summary>
internal sealed class Sr5ComplexFormThreadingControls : VerticalStackLayout
{
    internal Sr5ComplexFormThreadingControls(SessionPlayThreadingProjection catalog, Sr5ComplexFormThreadingInput input,
        Func<bool> isCurrent, Func<SessionPlayThreadingChoice, int[], bool, Task<SessionPlayThreadingReview?>> preview,
        Func<SessionPlayThreadingReview, Task> confirm, Action cancelReview, Func<string>? failureReason = null,
        SessionPlayThreadingCondition? condition = null, Sr5QuickDiceRollSession? diceSession = null)
    {
        // A new visual may belong to a new runner, revision, runtime or authority.
        // Retain manual entries, but never carry a roll (or its adopted hits) across it.
        input.ClearRolls();
        AutomationId = "sr5-local-play-threading"; Spacing = 8;
        Add(NativeTheme.Eyebrow(Text("Thread an owned complex form")));
        Add(NativeTheme.Body(Text("For Resonance Spike against a visible device, roll threading and Fading here or enter hits from the table. Enter the target’s defense hits manually. The app records your Fading. Track the target’s Matrix damage at the table.")));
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
        var progress = new VerticalStackLayout { IsVisible = false };
        void ShowProgress(string message)
        {
            string status = Text(message);
            result.Text = status;
            progress.Clear();
            progress.Add(NativeTheme.LoadingIndicator("sr5-local-play-threading-progress", status));
            progress.IsVisible = true;
        }
        void HideProgress()
        {
            progress.IsVisible = false;
            progress.Clear();
        }
        var review = NativeTheme.SecondaryButton(Text("Review threading result")); review.AutomationId = "sr5-local-play-threading-review";
        var save = NativeTheme.SecondaryButton(Text("Confirm once and record my Fading and table result")); save.AutomationId = "sr5-local-play-threading-confirm"; save.IsEnabled = false;
        var cancel = NativeTheme.SecondaryButton(Text("Cancel threading")); cancel.AutomationId = "sr5-local-play-threading-cancel";
        var diceViews = new[] { new VerticalStackLayout { Spacing = 8 }, new VerticalStackLayout { Spacing = 8 } };
        long generation = 0, diceGeneration = 0; bool busy = false, dispatching = false, changingDice = false;
        SessionPlayThreadingReview? reviewed = null;
        (string Authority, SessionPlayThreadingChoice Choice, int Level, SessionPlayThreadingCondition? Condition)? Authority()
        {
            if (picker.SelectedIndex < 0 || picker.SelectedIndex >= catalog.Choices.Count
                || !int.TryParse(entries[0].Text, NumberStyles.None, CultureInfo.InvariantCulture, out int level)) return null;
            return (catalog.AuthorityDigest, catalog.Choices[picker.SelectedIndex], level, condition);
        }
        var rollAuthority = Authority();
        bool AuthorityCurrent()
        {
            if (rollAuthority == Authority()) return true;
            Invalidate(); ClearDice(); Describe(); RenderDice();
            return false;
        }
        CharacterComplexFormThreadingSetup? Prepare(out string? unavailable)
        {
            unavailable = null;
            if (Authority() is not { } authority) { unavailable = "Choose a form and a valid level to roll, or enter your hits manually."; return null; }
            if (string.IsNullOrWhiteSpace(authority.Authority) || string.IsNullOrWhiteSpace(authority.Choice.SourceDigest))
            { unavailable = "Rules for this form are unavailable. Enter your hits manually."; return null; }
            if (condition is null)
            { unavailable = "Your runner’s current wound modifier is unavailable. Enter your hits manually."; return null; }
            var c = authority.Choice;
            // Mirrors Core SessionPlayThreading preparation: only threading receives
            // the current Core wound modifier. Fading keeps its source resistance pool.
            var choice = new CharacterComplexFormThreadingChoice(c.FormId, c.SourceId, c.DisplayName, c.SourceDigest,
                c.SourceBook, c.SourcePage, c.Resonance, Math.Max(0, checked(c.ThreadingPool + condition.Rules.WoundModifier)),
                c.FadingResistancePool, c.FadingExpression);
            if (condition.PhysicalDamage >= condition.Rules.PhysicalMaximum || condition.StunDamage >= condition.Rules.StunMaximum
                || !CharacterComplexFormThreadingRules.TryPrepare(choice, authority.Level, true, out var prepared))
            { unavailable = "Dice pools are unavailable at this level. Enter your hits manually."; return null; }
            return prepared;
        }
        void Invalidate()
        {
            generation++; reviewed = null; result.Text = ""; save.IsEnabled = false; cancelReview();
        }
        void Describe()
        {
            setup.Text = "";
            var prepared = Prepare(out var unavailable);
            if (prepared is not null)
                setup.Text = Sr5LocalPlayPresenter.ThreadingConditionSummary(condition)
                    + $"Software + Resonance {catalog.Choices[picker.SelectedIndex].ThreadingPool} · threading pool {prepared.Pool} · limit {prepared.Limit} · Fading {prepared.FadingValue} · resistance pool {prepared.FadingResistancePool}\n" + prepared.FadingTrackRule;
            else setup.Text = Text(unavailable!);
        }
        void ClearDice()
        {
            changingDice = true;
            input.ClearRolls(); ordinary.IsChecked = input.Ordinary = false;
            entries[2].Text = input.Values[2]; entries[4].Text = input.Values[4];
            changingDice = false;
        }
        bool Glitched() => input.Rolls.Any(r => r is not null && (r.Summary.Glitch || r.Summary.CriticalGlitch));
        void RenderDice()
        {
            if (rollAuthority != Authority())
            {
                Invalidate(); ClearDice(); rollAuthority = Authority(); Describe();
            }
            long version = ++diceGeneration;
            var authority = Authority();
            var prepared = Prepare(out var unavailable);
            for (int i = 0; i < diceViews.Length; i++)
            {
                int index = i, field = i == 0 ? 2 : 4;
                string id = i == 0 ? "sr5-local-play-threading-dice" : "sr5-local-play-fading-dice";
                var view = diceViews[i]; view.Clear();
                var rolled = input.Rolls[i];
                entries[field].IsEnabled = !dispatching && rolled is null;
                int? pool = i == 0 ? prepared?.Pool : prepared?.FadingResistancePool;
                bool Current()
                {
                    if (!isCurrent() || busy || dispatching || version != diceGeneration) return false;
                    if (authority == Authority()) return true;
                    Invalidate(); ClearDice(); Describe(); RenderDice(); return false;
                }
                void Button(string label, string suffix, Action action, bool enabled = true)
                {
                    var button = NativeTheme.SecondaryButton(Text(label)); button.AutomationId = id + suffix;
                    button.IsEnabled = enabled && !busy && !dispatching;
                    button.Clicked += (_, _) => { if (enabled && Current()) action(); };
                    view.Add(button);
                }
                bool glitch = rolled is not null && (rolled.Summary.Glitch || rolled.Summary.CriticalGlitch);
                bool supported = diceSession is not null && pool is >= 1 and <= Sr5QuickDiceRollSession.MaximumPool;
                Button($"{Text(i == 0 ? "Roll threading dice" : "Roll Fading resistance dice")} ({pool?.ToString(CultureInfo.InvariantCulture) ?? "—"})", "-roll", () =>
                {
                    try
                    {
                        if (!diceSession!.TryBegin(pool!.Value, Current, value =>
                        {
                            Invalidate(); changingDice = true;
                            if (input.Adopted[index]) entries[field].Text = input.Values[field] = "";
                            input.Adopted[index] = false; input.Rolls[index] = value;
                            ordinary.IsChecked = input.Ordinary = false; changingDice = false;
                        }, out var roll)) return;
                        using (roll) RenderDice(); // Retire controls before releasing shared admission.
                    }
                    catch (Sr5QuickDiceEvaluatorUnavailableException)
                    { result.Text = Sr5QuickDiceRollText.Text("The dice roller needs an updated SR5 rules component."); }
                }, supported && !glitch);
                if (!supported)
                    view.Add(NativeTheme.Body(Text(unavailable ?? (diceSession is null
                        ? "The dice roller is unavailable. Enter your hits manually."
                        : "This pool is outside the dice roller’s range of 1–1000. Enter your hits manually.")), NativeTheme.Muted));
                if (rolled is null) continue;
                view.Add(Sr5QuickDiceRollView.CreateInlineResult(rolled, Text(i == 0 ? "Threading roll" : "Fading resistance roll"), id));
                if (glitch)
                    view.Add(NativeTheme.Body(Text("Resolve this glitch at the table. Set the roll aside to enter the agreed hits."), NativeTheme.Muted));
                else Button(i == 0 ? "Use these raw threading hits" : "Use these Fading resistance hits", "-use", () =>
                {
                    Invalidate(); changingDice = true;
                    entries[field].Text = input.Values[field] = rolled.Summary.Hits.ToString(CultureInfo.InvariantCulture);
                    input.Adopted[index] = true; ordinary.IsChecked = input.Ordinary = false; changingDice = false;
                    RenderDice();
                });
                Button("Set this roll aside; use tabletop hits", "-manual", () =>
                {
                    Invalidate(); changingDice = true;
                    input.Rolls[index] = null; input.Adopted[index] = false;
                    entries[field].Text = input.Values[field] = "";
                    ordinary.IsChecked = input.Ordinary = false; changingDice = false; RenderDice();
                });
            }
        }
        picker.SelectedIndexChanged += (_, _) => {
            if (!isCurrent() || dispatching) return;
            input.FormId = picker.SelectedIndex < 0 ? null : catalog.Choices[picker.SelectedIndex].FormId;
            Invalidate(); ClearDice(); Describe(); RenderDice(); };
        for (int i = 0; i < entries.Length; i++)
        {
            int index = i;
            entries[i].TextChanged += (_, e) => {
                if (!isCurrent() || dispatching || changingDice) return;
                input.Values[index] = e.NewTextValue ?? ""; Invalidate();
                if (index == 0) ClearDice();
                if (index == 2 || index == 4) input.Adopted[index == 2 ? 0 : 1] = false;
                Describe(); RenderDice(); };
        }
        ordinary.CheckedChanged += (_, e) => { if (!isCurrent() || dispatching || changingDice) return; input.Ordinary = e.Value; Invalidate(); RenderDice(); };
        review.Clicked += async (_, _) =>
        {
            if (busy) return;
            Invalidate();
            if (!isCurrent()) { result.Text = Text("Runner or source state changed. Reopen Playtime."); return; }
            if (!AuthorityCurrent()) { result.Text = Text("Runner or source state changed. Reopen Playtime."); return; }
            if (Glitched()) { result.Text = Text("Resolve this glitch at the table. Set the roll aside to enter the agreed hits."); return; }
            var numbers = new int[entries.Length];
            if (picker.SelectedIndex < 0 || !ordinary.IsChecked || entries.Where((e, i) => !int.TryParse(e.Text,
                NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])).Any())
            { result.Text = Text("Select your form, enter every rolled value and confirm ordinary conditions without glitches."); return; }
            long version = generation; busy = true; review.IsEnabled = false;
            ShowProgress("Checking your threading result…");
            try
            {
                var outcome = await preview(catalog.Choices[picker.SelectedIndex], numbers, ordinary.IsChecked);
                if (!isCurrent() || version != generation || !AuthorityCurrent()) { cancelReview(); return; }
                reviewed = outcome;
                result.Text = outcome is null ? Text(failureReason?.Invoke() ?? "Core could not review this result. Check the values and current source authority; nothing was saved.")
                    : Sr5LocalPlayPresenter.ThreadingReviewSummary(outcome) + "\n" + Text("Not saved. Confirm to record this one outcome on this runner.");
                save.IsEnabled = outcome is not null;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
            { if (isCurrent() && version == generation) result.Text = Text("Review unavailable. Nothing was saved."); }
            finally { HideProgress(); busy = false; review.IsEnabled = true; }
        };
        save.Clicked += async (_, _) =>
        {
            if (busy || !isCurrent() || !AuthorityCurrent() || reviewed is not { } outcome) return;
            busy = dispatching = true; reviewed = null; generation++;
            save.IsEnabled = review.IsEnabled = cancel.IsEnabled = picker.IsEnabled = ordinary.IsEnabled = false;
            foreach (var entry in entries) entry.IsEnabled = false;
            ShowProgress("Recording Fading and the threading result…");
            try
            {
                await confirm(outcome);
                if (isCurrent()) result.Text = Text("Check the Play journal for this action.");
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
            { result.Text = Text("The outcome is uncertain. Recover the saved original request before another action."); }
            finally { HideProgress(); }
            // A dispatched review is consumed even if the return is lost. Reopening uses durable recovery.
        };
        cancel.Clicked += (_, _) =>
        {
            if (dispatching || !isCurrent()) return;
            Invalidate(); input.Clear(); picker.SelectedIndex = -1; ordinary.IsChecked = false;
            foreach (var entry in entries) entry.Text = "";
            setup.Text = ""; RenderDice();
        };
        Add(picker); Add(entries[0]); Add(setup);
        Add(entries[1]); Add(entries[2]); Add(diceViews[0]); Add(entries[3]); Add(entries[4]); Add(diceViews[1]);
        Add(ordinary); Add(NativeTheme.Body(Text("Living persona, wireless, visible device, zero noise; no Edge, assistance, sprites, drugs, specialization, sustained effects, situational modifiers or glitches."), NativeTheme.Muted));
        Add(review); Add(progress); Add(result); Add(save); Add(cancel); Describe(); RenderDice();
    }
}
