using System.Globalization;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private string? _sustainingChoice;
    private string _sustainingForce = "";
    private string _sustainingHits = "";

    private void RenderSustaining5262(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        body.Add(NativeTheme.Eyebrow(PlayText("Mechanical sustaining")));
        body.Add(NativeTheme.Body(PlayText(SessionPlaySustainingProjection.Coverage), NativeTheme.Muted));
        if (frame.Snapshot.Play?.MechanicalEffects is not { } mechanical)
        {
            body.Add(NativeTheme.Body(PlayText("This run has no captured sustaining authority. Existing histories keep their original capabilities. Unsupported spells and required effects still need Core rules support; annotations do not apply them."), NativeTheme.Muted));
            return;
        }
        body.Add(NativeTheme.Body(PlayFormat("Sustaining penalty: {0} · penalized objects: {1}", mechanical.DicePoolPenalty, mechanical.PenalizedObjectCount)));
        if (presenter.Screen.SustainingReview is { } review)
        {
            var reviewedEvent = review.Request.Events.Single();
            var reviewedInstance = review.After.Instances.Single(i => i.InstanceId == reviewedEvent.Payload["instance"].StringValue);
            string consequence = (reviewedEvent.EventType == SessionPlayEventTypes.SustainingApply ? PlayText("Start sustaining ") : PlayText("End sustaining "))
                + PlayFormat("{0} · Force {1} · Net Hits {2} · ", reviewedInstance.DisplayName, reviewedInstance.Force, reviewedInstance.NetHits)
                + (reviewedInstance.BaselineIdentity is { } saved ? PlayFormat("saved occurrence {0}", saved.Occurrence + 1) : PlayText("local instance ") + reviewedInstance.InstanceId[6..14]);
            body.Add(NativeTheme.Body(consequence));
            body.Add(NativeTheme.Body(PlayFormat("Sustaining penalty: {0} → {1}", review.Before.DicePoolPenalty, review.After.DicePoolPenalty)));
            foreach (var change in review.PoolChanges)
                body.Add(NativeTheme.Body(PlayFormat("{0}: {1} → {2}", change.Label, change.Before?.ToString() ?? PlayText("unavailable"), change.After?.ToString() ?? PlayText("unavailable"))));
            body.Add(NativeTheme.Body(PlayText("Initiative and recovery values stay unchanged. No casting, drain or spell benefit is resolved."), NativeTheme.Muted));
            ButtonAction("Cancel sustaining review", "sr5-local-play-sustaining-cancel", () => {
                presenter.CancelSustainingReview(frame); return Task.CompletedTask;
            });
            ButtonAction("Confirm sustaining change", "sr5-local-play-sustaining-confirm", async () => {
                if (presenter.IsCurrent(frame) && await confirm(PlayText("Confirm sustaining change"), consequence + ". " + PlayText(SessionPlaySustainingProjection.Coverage))
                    && presenter.IsCurrent(frame))
                    await presenter.ConfirmSustainingAsync(frame, review, true, CancellationToken.None);
            });
            return;
        }
        var choices = mechanical.Choices.ToArray();
        if (choices.Length > 0)
        {
            var picker = new Picker { Title = PlayText("Already resolved learned spell"), AutomationId = "sr5-local-play-sustaining-choice" };
            foreach (var choice in choices) picker.Items.Add($"{choice.DisplayName} · {choice.SourceBook} {choice.SourcePage} [{choice.SpellId.ToString("N")[..8]}]");
            picker.SelectedIndex = Array.FindIndex(choices, c => c.CapabilityId == _sustainingChoice);
            // Preserve the full numeric text for parsing and Core registration bounds.
            var force = new Entry { Text = _sustainingForce, Keyboard = Keyboard.Numeric,
                Placeholder = PlayText("Force of resolved spell"), AutomationId = "sr5-local-play-sustaining-force" };
            var hits = new Entry { Text = _sustainingHits, Keyboard = Keyboard.Numeric,
                Placeholder = PlayText("Net Hits of resolved spell"), AutomationId = "sr5-local-play-sustaining-hits" };
            var bounds = NativeTheme.Body(PlayText("Choose a learned spell and enter its resolved Force and Net Hits."));
            void Describe()
            {
                if (picker.SelectedIndex < 0) return;
                var choice = choices[picker.SelectedIndex];
                bounds.Text = PlayFormat("Registration bounds: Force {0}–{1}; Net Hits {2}–{3}.", choice.MinimumForce, choice.MaximumForce, choice.MinimumNetHits, choice.MaximumNetHits);
            }
            var generation = _renderGeneration;
            picker.SelectedIndexChanged += (_, _) => {
                if (generation != _renderGeneration || !presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
                _sustainingChoice = choices[picker.SelectedIndex].CapabilityId; Describe();
            };
            force.TextChanged += (_, e) => { if (generation == _renderGeneration && presenter.IsCurrent(frame)) _sustainingForce = e.NewTextValue ?? ""; };
            hits.TextChanged += (_, e) => { if (generation == _renderGeneration && presenter.IsCurrent(frame)) _sustainingHits = e.NewTextValue ?? ""; };
            Describe(); body.Add(picker); body.Add(force); body.Add(hits); body.Add(bounds);
            ButtonAction("Review start sustaining", "sr5-local-play-sustaining-preview", async () => {
                if (!presenter.IsCurrent(frame) || picker.SelectedIndex < 0) return;
                if (!int.TryParse(force.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int f)
                    || !int.TryParse(hits.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int h))
                { _notice = PlayText("Enter whole numbers for Force and Net Hits."); return; }
                await presenter.PreviewSustainingApplyAsync(frame, choices[picker.SelectedIndex], f, h, CancellationToken.None);
            });
        }
        else body.Add(NativeTheme.Body(PlayText("No supported learned sustained spell can be started. Missing spell rules remain unavailable."), NativeTheme.Muted));
        foreach (var instance in mechanical.Instances)
        {
            string identity = instance.BaselineIdentity is { } baseline ? PlayFormat("saved occurrence {0}", baseline.Occurrence + 1) : PlayText("local instance ") + instance.InstanceId[6..14];
            body.Add(NativeTheme.Body(PlayFormat("{0} · {1} · Force {2} · Net Hits {3} · {4}", instance.DisplayName, identity, instance.Force, instance.NetHits, (instance.Active ? "active" : "ended"))));
            if (instance.Active && instance.SelfSustained)
                ButtonAction(PlayFormat("Review end sustaining: {0} · {1}", instance.DisplayName, identity), "sr5-local-play-sustaining-end-" + instance.InstanceId,
                    () => presenter.PreviewSustainingEndAsync(frame, instance, CancellationToken.None));
        }
    }

    private static string? MechanicalHistory5262(SessionEventEnvelope e, SessionPlaySustainingProjection? state)
    {
        if (e.EventType is not (SessionPlayEventTypes.SustainingApply or SessionPlayEventTypes.SustainingEnd)) return null;
        string? id = e.Payload.GetValueOrDefault("instance")?.StringValue;
        var instance = state?.Instances.SingleOrDefault(i => i.InstanceId == id);
        return (e.EventType == SessionPlayEventTypes.SustainingApply ? PlayText("Started sustaining: ") : PlayText("Ended sustaining: "))
            + (instance is null ? PlayText("original instance") : PlayFormat("{0} · Force {1} · Net Hits {2} · ", instance.DisplayName, instance.Force, instance.NetHits)
                + (instance.BaselineIdentity is { } saved ? PlayFormat("saved occurrence {0}", saved.Occurrence + 1) : PlayText("local instance ") + instance.InstanceId[6..14]));
    }
}
