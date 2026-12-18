using System.Globalization;
using Chummer.Application.Session;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private ConditionReceiptForm5412? _conditionReceiptForm5412;

    // Private table evidence is an in-memory draft belonging to one admitted frame.
    private sealed class ConditionReceiptForm5412(Sr5LocalPlayContext context, Sr5LocalPlayFrame frame)
    {
        internal readonly Sr5LocalPlayContext Context = context;
        internal readonly Sr5LocalPlayFrame Frame = frame;
        internal readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        internal int Kind = -1, Stable = -1;
    }

    private bool ConditionReceiptFormCurrent5412(Sr5LocalPlayPresenter presenter, ConditionReceiptForm5412 form)
        => ReferenceEquals(_conditionReceiptForm5412, form) && Capture() == form.Context
            && presenter.IsCurrent(form.Frame);

    private void ReconcileConditionReceiptForm5412()
    {
        if (_conditionReceiptForm5412 is { } form
            && (_presenter is not { } presenter || !ConditionReceiptFormCurrent5412(presenter, form)))
            _conditionReceiptForm5412 = null;
    }

    // Root hook candidate. No incident, passenger, collision or Composure result is manufactured.
    private void RenderCondition5412(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (frame.Snapshot.Play?.Condition5412 is not { } before) return;
        var current = before.Current;
        string Describe(SessionPlayConditionState5412 c) => PlayFormat(
            "Physical {0}/{1}; Stun {2}/{3}; overflow {4}/{5}; retained excess Stun {6}/1; {7}",
            c.Physical, c.PhysicalMaximum, c.Stun, c.StunMaximum, c.Overflow, c.OverflowLimit,
            c.ExcessStunRemainder, PlayText(c.Health?.ToString() ?? "incapacitated, stabilization unknown"))
            + (c.Overflow > 0 ? PlayFormat("; stabilization: {0}",
                PlayText(c.Stabilized is null ? "not recorded" : c.Stabilized.Value ? "stable" : "unstable")) : "");
        body.Add(NativeTheme.Eyebrow(PlayText("Condition and table recovery")));
        var status = NativeTheme.Body(Describe(current)); status.AutomationId = "sr5-condition5412-status"; body.Add(status);
        if (current.Health == SessionPlayCrashHealth.Dead)
        { body.Add(NativeTheme.Body(PlayText("The retained condition is dead. Treatment cannot reverse this state."), NativeTheme.Danger)); return; }
        body.Add(NativeTheme.Body(PlayText("Record an actual table result. This form does not roll medical tests or change the canonical character. "
            + "Imported overflow does not establish stabilization. Record that fact first, with its adjudicator and evidence."), NativeTheme.Muted));
        var form = _conditionReceiptForm5412 ??= new(Capture()!, frame);
        long generation = _renderGeneration;
        bool ContextCurrent() => ConditionReceiptFormCurrent5412(presenter, form);
        bool InputCurrent() => generation == _renderGeneration && ContextCurrent() && !_working && !presenter.IsBusy;
        var inputError = NativeTheme.Body("", NativeTheme.Danger);
        inputError.AutomationId = "sr5-condition5412-input-error";
        inputError.IsVisible = false;
        var kind = new Picker { Title = PlayText("Receipt kind"), AutomationId = "sr5-condition5412-kind" };
        foreach (var value in new[] { "Actual stabilization fact", "Stabilization treatment", "Healing result", "Unattended interval" }) kind.Items.Add(PlayText(value));
        var stable = new Picker { Title = PlayText("Actual stabilization after this receipt"), AutomationId = "sr5-condition5412-stable" };
        stable.Items.Add(PlayText("Stable")); stable.Items.Add(PlayText("Not stable"));
        kind.SelectedIndex = form.Kind;
        stable.SelectedIndex = form.Stable;
        stable.SelectedIndexChanged += (_, _) =>
        {
            if (!InputCurrent()) return;
            form.Stable = stable.SelectedIndex;
            inputError.IsVisible = false;
        };
        body.Add(kind); body.Add(stable);
        Entry Input(string label, string id, bool number = false)
        {
            var input = new Entry { Placeholder = PlayText(label), AutomationId = "sr5-condition5412-" + id,
                MaxLength = number ? int.MaxValue : 512, Keyboard = number ? Keyboard.Numeric : Keyboard.Default };
            input.Text = form.Values.GetValueOrDefault(id, id == "excess-stun"
                ? current.ExcessStunRemainder.ToString(CultureInfo.InvariantCulture) : "");
            input.TextChanged += (_, e) =>
            {
                if (!InputCurrent()) return;
                form.Values[id] = e.NewTextValue ?? "";
                inputError.IsVisible = false;
            };
            body.Add(input); return input;
        }
        var physical = Input("Physical boxes after treatment (within monitor)", "physical", true);
        var stun = Input("Stun boxes after treatment", "stun", true);
        var overflow = Input("Overflow damage boxes after treatment", "overflow", true);
        var carry = Input("Retained excess Stun after treatment (0 or 1)", "excess-stun", true);
        var minutes = Input("Elapsed unattended minutes", "minutes", true);
        void UpdateTreatmentFields()
        {
            bool isTreatment = kind.SelectedIndex is 1 or 2 or 3;
            physical.IsVisible = stun.IsVisible = overflow.IsVisible = carry.IsVisible = isTreatment;
            minutes.IsVisible = kind.SelectedIndex == 3;
        }
        UpdateTreatmentFields();
        kind.SelectedIndexChanged += (_, _) =>
        {
            if (!InputCurrent()) return;
            form.Kind = kind.SelectedIndex;
            inputError.IsVisible = false;
            UpdateTreatmentFields();
        };
        var table = Input("Unique table action reference", "table-action");
        var adjudicator = Input("Adjudicator", "adjudicator");
        var evidence = Input("Actual result evidence", "evidence");
        body.Add(inputError);

        // A bad form is local to this frame. Keep the saved injuries and draft in place.
        static bool TryNumber(Entry field, out int value) =>
            int.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        bool ValidateInputs()
        {
            if (!InputCurrent()) return false;
            string? missing = kind.SelectedIndex < 0 ? kind.Title : stable.SelectedIndex < 0 ? stable.Title : null;
            if (missing is null && kind.SelectedIndex != 0)
            {
                foreach (var field in new[] { physical, stun, overflow, carry, minutes })
                {
                    if (field == minutes && kind.SelectedIndex != 3) continue;
                    if (TryNumber(field, out _)) continue;
                    missing = field.Placeholder;
                    break;
                }
            }
            missing ??= new[] { table, adjudicator, evidence }.FirstOrDefault(field =>
                string.IsNullOrWhiteSpace(field.Text))?.Placeholder;
            if (missing is null) return true;
            inputError.Text = missing + "\n" + PlayText("Choose all required inputs and enter actual numeric results before review.");
            inputError.IsVisible = true;
            return false;
        }

        ButtonAction("Review condition receipt", "sr5-condition5412-review", async () =>
        {
            if (!ContextCurrent()) return;
            try
            {
                if (kind.SelectedIndex < 0 || stable.SelectedIndex < 0)
                    throw new InvalidOperationException("Choose the receipt kind and actual stabilization explicitly.");
                int Number(Entry entry)
                {
                    if (!TryNumber(entry, out int value))
                        throw new InvalidOperationException("Enter each actual numeric treatment result.");
                    return value;
                }
                bool stabilized = stable.SelectedIndex == 0;
                SessionPlayCrashRecoveryInput? treatment = kind.SelectedIndex == 0 ? null : new(
                    kind.SelectedIndex == 1 ? SessionPlayCrashRecoveryKind.Stabilization
                        : kind.SelectedIndex == 2 ? SessionPlayCrashRecoveryKind.Healing : SessionPlayCrashRecoveryKind.UnattendedInterval,
                    new(current.PhysicalMaximum, current.StunMaximum, Number(physical), Number(stun)),
                    Number(overflow), stabilized, adjudicator.Text ?? "", evidence.Text ?? "", kind.SelectedIndex == 3 ? Number(minutes) : 0,
                    true, current.Physical, current.Stun, current.Overflow) { ExcessStunRemainder = Number(carry) };
                var command = new SessionPlayConditionCommand5412(before.InitialDigest, before.Revision,
                    frame.Snapshot.Play!.ReplicaCursor, table.Text ?? "", adjudicator.Text ?? "", evidence.Text ?? "",
                    true, treatment is null ? stabilized : null, treatment);
                var after = SessionPlayConditionRecovery5412.Preview(before, command);
                string review = kind.Items[kind.SelectedIndex] + "\n" + PlayText("Unique table action reference") + ": " + command.TableActionId
                    + (treatment?.Kind == SessionPlayCrashRecoveryKind.UnattendedInterval
                        ? "\n" + PlayText("Elapsed unattended minutes") + ": " + treatment.ElapsedMinutes.ToString(CultureInfo.CurrentCulture)
                        : "")
                    + "\n" + Describe(current) + "\n→ " + Describe(after) + "\n" + command.Adjudicator + ": " + command.Evidence;
                if (await confirm(PlayText("Apply owned condition receipt once"), review) && ContextCurrent())
                    await presenter.RecordCondition5412Async(frame, command, true, CancellationToken.None);
            }
            catch (SessionPlayException) { _notice = PlayText("The receipt does not match the current condition or treatment rules. Review the actual results."); }
            catch (InvalidOperationException) { _notice = PlayText("Choose all required inputs and enter actual numeric results before review."); }
        }, validateInputs: ValidateInputs);
    }
}
