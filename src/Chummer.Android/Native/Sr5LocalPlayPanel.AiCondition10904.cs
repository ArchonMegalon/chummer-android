using System.Globalization;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private void RenderAiCondition10904(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (frame.Snapshot.Play?.Derived.AiCondition is not { } ai) return;
        body.Add(NativeTheme.Eyebrow(Text("AI Core and Home Matrix")));
        var core = NativeTheme.Body($"Core: {ai.Core.Filled}/{ai.Core.Maximum} · {frame.Context.CharacterId}");
        core.AutomationId = "sr5-ai-condition-core";
        body.Add(core);
        var home = NativeTheme.Body(ai.HomeMatrix is { } h
            ? $"Home Matrix: {h.Condition.Filled}/{h.Condition.Maximum} · {h.Name}\nHome instance: {h.OwnerId:D}\nSource: {h.SourceId:D} · Device Rating {h.DeviceRating}"
            : Text("No Home selected. No Home Matrix monitor or Home damage action is available."));
        home.AutomationId = "sr5-ai-condition-home";
        body.Add(home);
        body.Add(NativeTheme.Body($"{Text("Core wound modifier")}: {ai.WoundModifier}. {Text("Home Matrix damage does not add a wound penalty.")}"));
        if (ai.SavedHomeDamageDisagrees)
            body.Add(NativeTheme.Body(Text("The saved Stun backing value differs from Home damage. This monitor uses the selected Home instance."), NativeTheme.Muted));
        body.Add(NativeTheme.Body(Text("Damage receipts are saved in this runner's local run journal. Use Review or recover saved Play changes to check and confirm whether Core and the selected Home can be saved to this character. AI recovery, reboot, migration and terminal damage are unavailable."), NativeTheme.Muted));
        if (frame.Snapshot.Play.AiCondition10904 is not { } before)
        {
            body.Add(NativeTheme.Body(Text("AI damage actions require a clean saved, source-admitted runner and current journal authority."), NativeTheme.Muted));
            return;
        }
        var boxes = new Entry { Text = "1", Keyboard = Keyboard.Numeric,
            Placeholder = Text("Resolved damage boxes"), AutomationId = "sr5-ai-condition-boxes" };
        body.Add(boxes);
        body.Add(NativeTheme.Body(Text("Enter actual damage after the table has resolved resistance. Review identifies the exact target; Cancel records nothing."), NativeTheme.Muted));
        AddDamage(SessionPlayAiConditionTarget.Core, "Core", ai.Core, null);
        if (ai.HomeMatrix is { } selectedHome)
            AddDamage(SessionPlayAiConditionTarget.HomeMatrix, "Home Matrix", selectedHome.Condition, selectedHome.OwnerId);

        void AddDamage(SessionPlayAiConditionTarget target, string label, CharacterSheetAiConditionTrack track, Guid? homeId)
        {
            if (track.Filled >= track.Maximum - 1)
            {
                body.Add(NativeTheme.Body($"{label}: {Text("Further damage needs terminal-effect rule authority, which is unavailable.")}", NativeTheme.Muted));
                return;
            }
            ButtonAction("Review " + label + " damage", "sr5-ai-condition-" + target.ToString().ToLowerInvariant() + "-review", async () =>
            {
                if (!presenter.IsCurrent(frame)) return;
                if (!int.TryParse(boxes.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
                { _notice = Text("Enter a positive whole number of resolved damage boxes."); return; }
                var command = new SessionPlayAiDamageCommand(before.InitialDigest, before.Revision,
                    frame.Snapshot.Play.ReplicaCursor, Guid.NewGuid().ToString("D"), target, homeId, amount,
                    "Player confirmed resolved damage after table resistance.", true);
                try
                {
                    var after = SessionPlayAiCondition10904.Preview(before, command);
                    int filled = target == SessionPlayAiConditionTarget.Core ? after.Core.Filled : after.HomeMatrix!.Condition.Filled;
                    string review = $"{frame.Context.CharacterId}\n{label}: {track.Filled}/{track.Maximum} → {filled}/{track.Maximum}"
                        + (homeId is { } id ? $"\n{ai.HomeMatrix!.Name} · {id:D}" : "")
                        + "\n" + Text("Confirm this is actual resolved damage. This records one local journal receipt; it does not calculate resistance or update the character file.");
                    if (await confirm(Text("Record AI damage once"), review) && presenter.IsCurrent(frame))
                        await presenter.RecordAiDamage10904Async(frame, command, true, CancellationToken.None);
                }
                catch (SessionPlayException)
                { _notice = Text("Damage was not recorded. Review current values; recovery and damage reaching the track maximum require unavailable AI rule authority."); }
                catch (InvalidOperationException)
                { _notice = Text("The runner or condition changed. Reopen Play and review the current target before recording damage."); }
            });
        }
    }
}
