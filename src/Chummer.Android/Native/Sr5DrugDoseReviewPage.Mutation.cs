using System.Globalization;
using Chummer.Contracts.Workspaces;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DrugDoseReviewPage
{
    private Sr5DrugDoseMutationReview? _mutation;
    private bool _canRetry;
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
    private string _clockId = "", _seconds = "", _duration = "", _delivery = "", _reference = "", _advanceTo = "";
    private bool _confirmedRuling, _acknowledgedAftermath;
#endif

    private void ClearMutationReview()
    {
        Coordinator.CancelDrugDoseReview(_mutation);
        _mutation = null;
        _canRetry = false;
    }

    private void ResetDoseChoices()
    {
        ClearMutationReview();
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        _clockId = _frame?.Clock?.ClockId ?? "";
        _seconds = _frame?.Clock?.Seconds.ToString(CultureInfo.InvariantCulture) ?? "";
        _duration = _delivery = _reference = "";
        _confirmedRuling = _acknowledgedAftermath = false;
#endif
    }

    private bool RenderPending(Sr5DrugDoseFrame frame)
    {
        if (frame.Pending is not { } pending) return false;
        var note = NativeTheme.Body(Text("A dose or game-time change needs recovery. Check its saved receipt before another change."));
        note.AutomationId = "sr5-play-drug-dose-recovery-unknown";
        _body.Add(note);
        _body.Add(NativeTheme.Body(Format("Original operation: {0}", pending.Command.Request.OperationId)));
        AddButton("Check original change", "sr5-play-drug-dose-recover", async (token, current) =>
            await ResolveAsync(await Coordinator.RecoverDrugDoseAsync(frame, false, current, token), token, frame));
        if (_canRetry)
            AddButton("Retry original change", "sr5-play-drug-dose-retry", async (token, current) =>
            {
                if (!await DisplayAlertAsync(Text("Retry original change?"),
                    Text("Core found no saved receipt. Retry the same reviewed command without creating another operation?"),
                    Text("Retry original change"), Text("Cancel")) || !current()) return;
                await ResolveAsync(await Coordinator.RecoverDrugDoseAsync(frame, true, current, token), token);
            });
        AddReloadButton();
        return true;
    }

    private async Task ResolveAsync(Sr5DrugDoseResolution result, CancellationToken token,
        Sr5DrugDoseFrame? checkedFrame = null)
    {
        token.ThrowIfCancellationRequested();
        ClearMutationReview();
        await LoadAsync(token);
        token.ThrowIfCancellationRequested();
        if (!Current(false)) return;
        _canRetry = result.CanRetry && Sr5DrugDoseReviewContract.CanRetryOriginal(checkedFrame, _frame);
        _notice = result.Message;
    }

    private bool RenderMutationReview()
    {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        if (_mutation is not { } mutation) return false;
        var request = mutation.Command.Request;
        if (mutation.Dose is { } review && Sr5DrugDoseReviewContract.MatchesApply(review))
        {
            var dose = review.Result.DrugDose!;
            var plan = dose.Plan!;
            _body.Add(NativeTheme.Eyebrow($"{review.Stack.Name} · {review.Stack.GradeName}"));
            var quantity = NativeTheme.Body(Format("Use {0} dose(s). Stock: {1} → {2}. No Nuyen purchase.",
                plan.Doses, dose.StockQuantity, dose.StockQuantity - plan.Doses));
            quantity.AutomationId = "sr5-play-drug-dose-quantity-preview";
            _body.Add(quantity);
            var timing = NativeTheme.Body(Format("Game clock {0}: use at {1}s · starts at {2}s · expires at {3}s",
                plan.ConsumedAt.ClockId, plan.ConsumedAt.Seconds, plan.StartsAtSeconds, plan.ExpiresAtSeconds));
            timing.AutomationId = "sr5-play-drug-dose-time-preview";
            _body.Add(timing);
            _body.Add(NativeTheme.Body(Format("Delivery: {0} · Campaign ruling: {1}", plan.Delivery, plan.TableEvidence?.Ruling.RulingReference ?? "")));
            var scope = NativeTheme.Body(Text("Confirm to use this dose. When it becomes active, open Local play to check your dice pools and limits."), NativeTheme.Muted);
            scope.AutomationId = "sr5-play-drug-dose-preview-scope";
            _body.Add(scope);
            foreach (var effect in plan.Contributions)
                _body.Add(NativeTheme.Body($"{effect.Target}: {effect.Delta.ToString("+0.############################;-0.############################;0", CultureInfo.CurrentCulture)}"));
            foreach (var line in Sr5DrugDoseReviewContract.Evidence(review)) _body.Add(NativeTheme.Body(line));
            if (plan.TableEvidence is { } evidence)
            {
                _body.Add(NativeTheme.Body(Format("Recipe addiction rating: {0} · threshold: {1} · additional crash damage: {2}",
                    evidence.AddictionRating, evidence.AddictionThreshold, evidence.AdditionalCrashDamage)));
                foreach (var obligation in evidence.OutstandingObligations) _body.Add(NativeTheme.Body(Text(obligation), NativeTheme.Muted));
                foreach (var source in evidence.SourceReferences) _body.Add(NativeTheme.Body(source, NativeTheme.Muted));
            }
        }
        else if (request.Action is WorkspaceDrugDoseAdvanceTime time)
        {
            var preview = NativeTheme.Body(Format("Game clock {0}: {1}s → {2}s. Core will update saved dose phases.",
                time.ExpectedTime.ClockId, time.ExpectedTime.Seconds, time.Time.Seconds));
            preview.AutomationId = "sr5-play-drug-dose-time-preview";
            _body.Add(preview);
            _body.Add(NativeTheme.Body(Text("Only the confirmed campaign time advances. Phone time never advances saved effects. Outstanding aftermath stays unresolved."), NativeTheme.Muted));
        }
        else return false;
        bool clock = request.Action is WorkspaceDrugDoseAdvanceTime;
        AddButton(clock ? "Confirm game time" : "Confirm dose use", clock ? "sr5-play-drug-dose-time-confirm" : "sr5-play-drug-dose-confirm",
            async (token, current) =>
            {
                if (!await DisplayAlertAsync(Text(clock ? "Advance game time?" : "Confirm dose use?"),
                    Text(clock ? "Save this reviewed game time for this runner?" : "Consume the reviewed dose and save this campaign ruling with outstanding aftermath?"),
                    Text("Confirm"), Text("Cancel")) || !current()) return;
                await ResolveAsync(await Coordinator.ConfirmDrugDoseAsync(mutation, current, token), token);
            });
        AddButton("Cancel", "sr5-play-drug-dose-cancel", (_, _) =>
        {
            ClearMutationReview();
            return Task.CompletedTask;
        });
        return true;
#else
        return false;
#endif
    }

    private void RenderDoseChoices(Sr5DrugDoseReview review)
    {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        if (!Coordinator.SupportsDrugDoseMutation || !Sr5DrugDoseReviewContract.ChoiceRequired(review)) return;
        _body.Add(NativeTheme.Eyebrow(Text("Explicit campaign ruling")));
        _body.Add(NativeTheme.Body(Text("Automatic duration, delivery and aftermath rules are unavailable. Enter an agreed campaign ruling for Core to review. Crash and addiction remain outstanding; stacking and re-dose are unsupported."), NativeTheme.Muted));
        if (review.Frame.ClockBlocker is not null)
        {
            _body.Add(NativeTheme.Body(Text(review.Frame.ClockBlocker), NativeTheme.Muted));
            AddReloadButton();
            return;
        }
        if (review.Frame.Clock is { } savedClock)
            _body.Add(NativeTheme.Body(Format("Saved game clock: {0} · {1}s", savedClock.ClockId, savedClock.Seconds)));
        else
        {
            AddInput("Campaign clock name", "sr5-play-drug-dose-clock", _clockId, v => _clockId = v);
            AddInput("Current campaign time (seconds)", "sr5-play-drug-dose-seconds", _seconds, v => _seconds = v, numeric: true);
        }
        AddInput("Agreed active duration (seconds)", "sr5-play-drug-dose-duration", _duration, v => _duration = v, numeric: true);
        AddDeliveryChoice();
        AddInput("Campaign ruling reference", "sr5-play-drug-dose-ruling-reference", _reference, v => _reference = v);
        AddChoice("I confirm this explicit campaign ruling.", "sr5-play-drug-dose-ruling-confirmed", _confirmedRuling, v => _confirmedRuling = v);
        AddChoice("I acknowledge that crash and addiction still require table resolution.", "sr5-play-drug-dose-aftermath-acknowledged", _acknowledgedAftermath, v => _acknowledgedAftermath = v);
        AddButton("Preview dose use", "sr5-play-drug-dose-preview", async (token, current) =>
        {
            if (!long.TryParse(_duration, NumberStyles.None, CultureInfo.InvariantCulture, out long duration)
                || duration <= 0 || !long.TryParse(_seconds, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
                || seconds < 0 || string.IsNullOrWhiteSpace(_clockId) || string.IsNullOrWhiteSpace(_reference) || string.IsNullOrWhiteSpace(_delivery)
                || !_confirmedRuling || !_acknowledgedAftermath)
            { _notice = "Complete the campaign time, positive duration, delivery, ruling reference and both acknowledgements."; return; }
            var prepared = await Coordinator.PreviewDrugDoseApplyAsync(review.Frame, review.Stack, new(_clockId, seconds),
                new(duration, _delivery, _reference, _confirmedRuling, _acknowledgedAftermath), token);
            if (current()) _mutation = prepared;
            else Coordinator.CancelDrugDoseReview(prepared);
        });
#endif
    }

    private void RenderGameTime(Sr5DrugDoseFrame frame)
    {
#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
        if (!Coordinator.SupportsDrugDoseMutation) return;
        if (frame.ClockBlocker is not null)
        { _body.Add(NativeTheme.Body(Text(frame.ClockBlocker), NativeTheme.Muted)); return; }
        if (frame.Clock is not { } clock) return;
        var status = NativeTheme.Body(Format("Saved game clock: {0} · {1}s", clock.ClockId, clock.Seconds));
        status.AutomationId = "sr5-play-drug-dose-clock-status";
        _body.Add(status);
        AddInput("New campaign time (seconds)", "sr5-play-drug-dose-time-seconds", _advanceTo, v => _advanceTo = v, numeric: true);
        AddButton("Review game time", "sr5-play-drug-dose-time-preview-button", async (token, current) =>
        {
            if (!long.TryParse(_advanceTo, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) || seconds <= clock.Seconds)
            { _notice = "Enter a campaign time later than the saved game clock."; return; }
            var prepared = await Coordinator.PreviewDrugDoseTimeAsync(frame, seconds, token);
            if (current()) _mutation = prepared;
            else Coordinator.CancelDrugDoseReview(prepared);
        });
#endif
    }

#if CHUMMER_CORE_DRUG_DOSE_TABLE_RULING
    private void AddDeliveryChoice()
    {
        long render = _render;
        _body.Add(NativeTheme.Body(Text("Agreed delivery")));
        var input = new Picker { Title = Text("Choose agreed delivery"), AutomationId = "sr5-play-drug-dose-delivery" };
        input.Items.Add(Text("Injection"));
        input.SelectedIndex = _delivery == "Injection" ? 0 : -1;
        SemanticProperties.SetDescription(input, Text("Agreed delivery"));
        input.SelectedIndexChanged += (_, _) =>
        {
            if (!_busy && render == _render && Current()) _delivery = input.SelectedIndex == 0 ? "Injection" : "";
        };
        _body.Add(input);
    }

    private void AddInput(string label, string id, string value, Action<string> change, bool numeric = false)
    {
        long render = _render;
        _body.Add(NativeTheme.Body(Text(label)));
        var input = new Entry { Text = value, AutomationId = id, Placeholder = Text(label),
            Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default };
        SemanticProperties.SetDescription(input, Text(label));
        input.TextChanged += (_, e) => { if (!_busy && render == _render && Current()) change(e.NewTextValue ?? ""); };
        _body.Add(input);
    }

    private void AddChoice(string label, string id, bool value, Action<bool> change)
    {
        long render = _render;
        var input = new CheckBox { IsChecked = value, AutomationId = id };
        SemanticProperties.SetDescription(input, Text(label));
        input.CheckedChanged += (_, e) => { if (!_busy && render == _render && Current()) change(e.Value); };
        _body.Add(NativeTheme.Body(Text(label)));
        _body.Add(input);
    }
#endif
}
