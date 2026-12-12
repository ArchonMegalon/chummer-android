using System.Globalization;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private string? _castingChoice;
    private string _castingForce = "";
    private CastingResultForm? _castingResultForm;

    // One unsaved result form, owned by the immutable original review and frame.
    // Their identity includes the spell, Force, rules, targets and resolved rolls;
    // Capture also fences runner, owner, revision and page appearance changes.
    private sealed class CastingResultForm(Sr5LocalPlayContext context, Sr5LocalPlayFrame frame, SessionPlayCastingReview review)
    {
        internal readonly Sr5LocalPlayContext Context = context;
        internal readonly Sr5LocalPlayFrame Frame = frame;
        internal readonly SessionPlayCastingReview Review = review;
        internal readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        internal bool Ordinary, Declared, TargetsInitialized;
        internal Sr5QuickDiceRollResult? CastingRoll, DrainRoll;
        internal readonly List<CastingTargetForm> Targets = [];
        internal int NextTarget;
    }
    private sealed class CastingTargetForm(int id)
    {
        internal readonly int Id = id;
        internal readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        internal bool Complete, ItemsInitialized;
        internal int Smoke = -1, NextItem;
        internal readonly List<CastingItemForm> Items = [];
    }
    private sealed class CastingItemForm(int id)
    {
        internal readonly int Id = id;
        internal readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        internal int Outcome = -1;
    }
    private bool CastingFormCurrent(Sr5LocalPlayPresenter presenter, CastingResultForm form)
        => ReferenceEquals(_castingResultForm, form) && Capture() == form.Context
            && presenter.IsCurrent(form.Frame) && ReferenceEquals(presenter.Screen.CastingReview, form.Review);

    private static void RetainCastingEntry(Entry entry, Dictionary<string, string> values, Func<bool> current)
    {
        string id = entry.AutomationId;
        if (values.TryGetValue(id, out var value)) entry.Text = value;
        entry.TextChanged += (_, e) => { if (current()) values[id] = e.NewTextValue ?? ""; };
    }

    private static void RetainCastingCheck(CheckBox check, bool value, Action<bool> changed, Func<bool> current)
    {
        check.IsChecked = value;
        check.CheckedChanged += (_, e) => { if (current()) changed(e.Value); };
    }

    private void RenderCasting5296(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (_castingResultForm is { } previous && !CastingFormCurrent(presenter, previous)) _castingResultForm = null;
        body.Add(NativeTheme.Eyebrow(PlayText("Cast a spell and resist drain")));
        body.Add(NativeTheme.Body(PlayText(SessionPlayCastingProjection.Coverage), NativeTheme.Muted));
        if (frame.MagicUpgrade is { } offer)
        {
            var changes = new List<string>();
            if (offer.Threading is { } threading)
                changes.AddRange(threading.Choices.Select(c => PlayFormat("{0}: ordinary threading and own Fading", c.DisplayName)));
            if (offer.Casting is { } addedCasting)
            {
                changes.Add(PlayText("Add source-reviewed casting and drain for: ") + string.Join(", ", addedCasting.Choices.Select(c =>
                    PlayFormat("{0} · {1} {2} · pool {3} before current penalties · drain {4}", c.DisplayName, c.SourceBook, c.SourcePage, c.RawCastingPool, c.DrainExpression))));
                changes.AddRange(addedCasting.Blockers);
            }
            if (offer.Sustaining is { } addedSustaining)
                changes.Add(PlayFormat("Add sustaining penalty tracking: {0} saved baseline instances; choices: ", addedSustaining.Baseline.Count)
                    + string.Join(", ", addedSustaining.Choices.Select(c => $"{c.DisplayName} · {c.SourceBook} {c.SourcePage}")));
            string detail = string.Join("\n", changes) + "\n" + PlayText(Sr5LocalPlayActions.MagicUpgradeConsequence);
            body.Add(NativeTheme.Body(PlayText("This older history has new source capabilities available for explicit review.")));
            body.Add(NativeTheme.Body(detail));
            ButtonAction(offer.Threading is not null && offer.Casting is null && offer.Sustaining is null
                ? "Review threading capabilities" : "Review Play capabilities", "sr5-local-play-magic-upgrade", async () => {
                if (presenter.IsCurrent(frame) && await confirm(PlayText("Enable reviewed Play capabilities?"), detail)
                    && presenter.IsCurrent(frame))
                    await presenter.AdoptMagicCapabilitiesAsync(frame, true, CancellationToken.None);
            });
        }
        if (frame.IndirectUpgrade is { } indirectOffer)
        {
            string detail = PlayText("Enable reviewed indirect and elemental casts for: ")
                + string.Join(", ", indirectOffer.Capability.Choices.Concat(indirectOffer.Capability.Elemental?.Choices ?? []).Select(c => c.DisplayName + (c.Element is null ? "" : " · " + PlayText(c.Element))))
                + PlayText(". Existing direct results stay unchanged. ") + PlayText(Sr5LocalPlayActions.MagicUpgradeConsequence);
            body.Add(NativeTheme.Body(detail));
            ButtonAction("Review indirect casting capability", "sr5-local-play-indirect-upgrade", async () => {
                if (presenter.IsCurrent(frame) && await confirm(PlayText("Enable indirect casting?"), detail) && presenter.IsCurrent(frame))
                    await presenter.AdoptIndirectCastingAsync(frame, true, CancellationToken.None);
            });
        }
        if (frame.Snapshot.Play?.Casting is not { } casting)
        {
            body.Add(NativeTheme.Body(PlayText("No casting authority has been adopted for this history. Review any offered source capabilities above. Unsupported casting rules remain unavailable."), NativeTheme.Muted));
            return;
        }
        foreach (var blocker in casting.Blockers)
        {
            if (!string.IsNullOrWhiteSpace(blocker))
                body.Add(NativeTheme.Body(PlayText(blocker), NativeTheme.Muted));
        }
        var review = presenter.Screen.CastingReview;
        if (review is not null)
        {
            var setup = review.Setup;
            body.Add(NativeTheme.Body(PlayFormat("{0} · Force {1} · Magic {2}", setup.DisplayName, setup.Force, setup.Magic)));
            body.Add(NativeTheme.Body(PlayFormat("Casting pool {0} · limit {1} · drain {2} · drain resistance {3}", setup.CastingPool, setup.Limit, setup.DrainValue, setup.DrainResistancePool)));
            body.Add(NativeTheme.Body(setup.IndirectKind is null
                ? PlayFormat("Living target resists with {0}. Enter the declared target pool and raw roll hits. Casting hits are capped by Core; do not enter net hits.", PlayText(setup.DefenseAttribute))
                : PlayFormat("Indirect Combat · {0}. Core calculates damage, AP, resistance and drain from your declared inputs. Target condition tracks are not changed.", PlayText(setup.DefenseAttribute))));
            ButtonAction("Cancel casting review", "sr5-local-play-casting-cancel", () => {
                _castingResultForm = null;
                presenter.CancelCastingReview(frame); return Task.CompletedTask;
            }, readOnly: true);
            if (review.Outcome is { } outcome)
            {
                _castingResultForm = null;
                string detail = CastingSummary5296(outcome);
                body.Add(NativeTheme.Body(detail));
                body.Add(NativeTheme.Body(PlayText("Player-entered results. Target damage is not applied. Confirm records this cast and the displayed caster drain once."), NativeTheme.Muted));
                ButtonAction("Confirm cast and drain", "sr5-local-play-casting-confirm", async () => {
                    if (presenter.IsCurrent(frame) && await confirm(PlayText("Confirm cast and drain"), detail) && presenter.IsCurrent(frame))
                        await presenter.ConfirmCastingAsync(frame, review, true, CancellationToken.None);
                });
                return;
            }
            var form = _castingResultForm ??= new(Capture()!, frame, review);
            var resultGeneration = _renderGeneration;
            bool Current() => resultGeneration == _renderGeneration && CastingFormCurrent(presenter, form) && !presenter.IsBusy;
            if (setup.IndirectKind is not null)
            {
                RenderIndirectInputs5338(presenter, frame, casting, setup, form);
                return;
            }
            body.Add(NativeTheme.Body(PlayText("Optional rolls only show dice. Choose which hits to use, or enter tabletop hits. Review and confirmation still follow."), NativeTheme.Muted));
            Entry Input(string label, string id)
            {
                body.Add(NativeTheme.Body(PlayText(label)));
                // Preserve the full numeric text for validation; clipping a pasted suffix can change its meaning.
                var entry = new Entry { Placeholder = PlayText(label), Keyboard = Keyboard.Numeric, AutomationId = id };
                RetainCastingEntry(entry, form.Values, Current);
                body.Add(entry); return entry;
            }
            var target = Input("Declared target resistance pool", "sr5-local-play-casting-target-pool");
            var hits = Input("Raw casting hits", "sr5-local-play-casting-hits");
            RenderCastingDice(form, setup.CastingPool, false, hits.AutomationId, Current);
            var opposed = Input("Target resistance hits", "sr5-local-play-casting-target-hits");
            var drain = Input("Drain resistance hits", "sr5-local-play-casting-drain-hits");
            RenderCastingDice(form, setup.DrainResistancePool, true, drain.AutomationId, Current);
            var ordinary = new CheckBox { AutomationId = "sr5-local-play-casting-ordinary" };
            RetainCastingCheck(ordinary, form.Ordinary, value => form.Ordinary = value, Current);
            body.Add(ordinary);
            body.Add(NativeTheme.Body(PlayText("I used the displayed pools for one ordinary cast: no Edge, reagents, reckless/multiple casting, counterspelling or situational modifiers, and no roll glitched.")));
            ButtonAction("Review cast results and drain", "sr5-local-play-casting-result-preview", async () => {
                if (!CastingFormCurrent(presenter, form)) return;
                if (CastingRollGlitched(form.CastingRoll) || CastingRollGlitched(form.DrainRoll))
                { _notice = PlayText("Resolve the rolled glitch at the table. This ordinary cast review cannot use it."); return; }
                if (!Number(target.Text, out int p) || !Number(hits.Text, out int h)
                    || !Number(opposed.Text, out int o) || !Number(drain.Text, out int d))
                { _notice = PlayText("Enter whole numbers for the target pool and each roll's raw hits."); return; }
                var option = casting.Choices.Single(c => c.Choice.CapabilityId == setup.CapabilityId);
                await presenter.PreviewCastingAsync(frame, option, setup.Force, p, h, o, d, ordinary.IsChecked, CancellationToken.None);
            });
            return;
        }
        _castingResultForm = null;
        var choices = casting.Choices.ToArray();
        if (choices.Length == 0)
        {
            body.Add(NativeTheme.Body(PlayText("No learned spell is supported by this casting route. Required unsupported spells remain open."), NativeTheme.Muted)); return;
        }
        var picker = new Picker { Title = PlayText("Learned Combat spell"), AutomationId = "sr5-local-play-casting-choice" };
        foreach (var option in choices) picker.Items.Add(PlayFormat("{0} · {1}{2} · {3} {4}", option.Choice.DisplayName, PlayText(option.Choice.IndirectKind ?? "direct"), (option.Choice.Element is null ? "" : " · " + PlayText(option.Choice.Element)), option.Choice.SourceBook, option.Choice.SourcePage));
        picker.SelectedIndex = Array.FindIndex(choices, c => c.Choice.CapabilityId == _castingChoice);
        var force = new Entry { Text = _castingForce, Placeholder = PlayText("Force"), Keyboard = Keyboard.Numeric,
            AutomationId = "sr5-local-play-casting-force" };
        var generation = _renderGeneration;
        picker.SelectedIndexChanged += (_, _) => {
            if (generation == _renderGeneration && presenter.IsCurrent(frame) && picker.SelectedIndex >= 0)
                _castingChoice = choices[picker.SelectedIndex].Choice.CapabilityId;
        };
        force.TextChanged += (_, e) => { if (generation == _renderGeneration && presenter.IsCurrent(frame)) _castingForce = e.NewTextValue ?? ""; };
        body.Add(picker); body.Add(force);
        ButtonAction("Preview casting pools and drain", "sr5-local-play-casting-setup", async () => {
            if (!presenter.IsCurrent(frame)) return;
            _castingResultForm = null;
            if (picker.SelectedIndex < 0) { _notice = PlayText("Choose a learned spell."); return; }
            if (!Number(force.Text, out int f)) { _notice = PlayText("Enter a whole number for Force."); return; }
            // Core inspects the retained authority and current history with no rolls.
            // Setup has no outcome: it cannot be confirmed, journaled or dispatched.
            // Keep result review and cast confirmation behind the mutation guard.
            await presenter.PreviewCastingAsync(frame, choices[picker.SelectedIndex], f, 0, 0, 0, 0, true,
                CancellationToken.None, setupOnly: true);
        }, readOnly: true);
        static bool Number(string? value, out int number) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static bool CastingRollGlitched(Sr5QuickDiceRollResult? result)
        => result is not null && (result.Summary.Glitch || result.Summary.CriticalGlitch);

    private void RenderCastingDice(CastingResultForm form, int pool, bool drain, string field, Func<bool> current)
    {
        string id = drain ? "sr5-local-play-drain-dice" : "sr5-local-play-casting-dice";
        var result = drain ? form.DrainRoll : form.CastingRoll;
        // These are form-only actions. RunPanelActionAsync would redraw before
        // admission and enter the resource mutation gate, neither of which fits a roll.
        void ActionButton(string label, string suffix, Action action, bool enabled = true)
        {
            var button = NativeTheme.SecondaryButton(label);
            button.AutomationId = id + suffix;
            button.IsEnabled = enabled && _recoveryBlock is null;
            button.Clicked += (_, _) =>
            {
                if (!enabled || _recoveryBlock is not null || _working || !current()) return;
                _notice = null;
                _noticeAppearance = _appearance;
                action();
            };
            body.Add(button);
        }

        bool supportedPool = pool is >= 1 and <= Sr5QuickDiceRollSession.MaximumPool;
        ActionButton(PlayFormat(drain ? "Roll drain resistance dice ({0})" : "Roll casting dice ({0})", pool), "-roll", () =>
        {
            try
            {
                if (!coordinator.QuickDiceSession.TryBegin(pool, current, rolled =>
                {
                    if (drain) form.DrainRoll = rolled;
                    else form.CastingRoll = rolled;
                    form.Ordinary = false;
                }, out var roll)) return;
                using (roll) Render(); // Retire the tapped control before releasing the roll gate.
            }
            catch (Sr5QuickDiceEvaluatorUnavailableException)
            {
                if (!current()) return;
                _notice = Sr5QuickDiceRollText.Text("The dice roller needs an updated SR5 rules component.");
                Render();
            }
        }, supportedPool && !CastingRollGlitched(result));
        if (!supportedPool)
            body.Add(NativeTheme.Body(PlayText("This pool cannot be rolled here. Enter tabletop hits manually."), NativeTheme.Muted));
        if (result is null) return;

        body.Add(Sr5QuickDiceRollView.CreateInlineResult(result,
            PlayText(drain ? "Drain resistance roll" : "Casting roll"), id));
        if (CastingRollGlitched(result))
            body.Add(NativeTheme.Body(PlayText("Resolve the rolled glitch at the table. This ordinary cast review cannot use it."), NativeTheme.Muted));
        else
            ActionButton(PlayText(drain ? "Use these drain resistance hits" : "Use these raw casting hits"), "-use", () =>
            {
                form.Values[field] = result.Summary.Hits.ToString(CultureInfo.InvariantCulture);
                form.Ordinary = false;
                Render();
            });
        ActionButton(PlayText("Set this roll aside; use tabletop hits"), "-manual", () =>
        {
            if (drain) form.DrainRoll = null;
            else form.CastingRoll = null;
            form.Values[field] = "";
            form.Ordinary = false;
            Render();
        });
    }

    private static string CastingSummary5296(SessionPlayCastOutcome c)
        => c.Indirect is not null ? IndirectSummary5338(c) : PlayFormat("{0} · Force {1} · raw hits {2}/{3} → limited {4} · ", c.DisplayName, c.Force, c.CastingHits, c.CastingPool, c.LimitedHits)
            + PlayFormat("target hits {0}/{1} → {2} net hits ({3}, target not changed) · ", c.OppositionHits, c.OppositionPool, c.NetHits, PlayText(c.TargetDamageType))
            + PlayFormat("drain {0}, resisted {1}/{2} → {3} {4} boxes · ", c.DrainValue, c.DrainHits, c.DrainResistancePool, c.DrainBoxes, PlayText(c.DrainTrack))
            + PlayFormat("condition {0} → {1}. Hits confirmed. No glitches declared.", c.ConditionBefore, c.ConditionAfter);
    private static string? CastingHistory5296(SessionEventEnvelope e, SessionPlayCastingProjection? casting)
        => e.EventType is SessionPlayEventTypes.SpellCast or SessionPlayEventTypes.IndirectSpellCast
            ? casting?.History.SingleOrDefault(c => c.EventId == e.EventId) is { } result ? CastingSummary5296(result) : PlayText("Original casting result unavailable")
            : null;

    private void RenderIndirectInputs5338(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame,
        SessionPlayCastingProjection casting, SessionPlayCastingSetup setup, CastingResultForm form)
    {
        bool area = setup.IndirectKind == "indirect-area";
        var generation = _renderGeneration;
        bool Current() => generation == _renderGeneration && CastingFormCurrent(presenter, form) && !presenter.IsBusy;
        Entry Field(VerticalStackLayout host, string label, string id, bool numeric = true, CastingTargetForm? target = null)
        {
            host.Add(NativeTheme.Body(PlayText(label)));
            var entry = new Entry { Placeholder = PlayText(label), Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default,
                MaxLength = numeric ? int.MaxValue : 120, AutomationId = "sr5-local-play-indirect-" + id };
            RetainCastingEntry(entry, target?.Values ?? form.Values, () => Current() && (target is null || form.Targets.Contains(target)));
            host.Add(entry); return entry;
        }
        body.Add(NativeTheme.Body(PlayText("Optional rolls only show dice. Choose which hits to use, or enter tabletop hits. Review and confirmation still follow."), NativeTheme.Muted));
        var aim = Field(body, area ? "Intended detonation point and direction of launch" : "Intended living target", "aim", false);
        // Core supplies one caster pool and one drain pool for either indirect mode.
        // Target defense/soak, scatter and elemental tests remain table declarations.
        var hits = Field(body, "Raw casting hits", "hits");
        RenderCastingDice(form, setup.CastingPool, false, hits.AutomationId, Current);
        var drain = Field(body, "Drain resistance hits", "drain-hits");
        RenderCastingDice(form, setup.DrainResistancePool, true, drain.AutomationId, Current);
        Entry[] scatter = [];
        if (area)
        {
            body.Add(NativeTheme.Body(PlayText("Area threshold is 3 limited hits. Below it, enter two distance dice and two direction dice (faces 1–6, SR5 p.182). Otherwise leave all four empty. Core shows radius, scatter and damage in review. Declare targets after resolving the final area at the table.")));
            scatter = [Field(body, "Scatter distance die 1", "distance-1"), Field(body, "Scatter distance die 2", "distance-2"),
                Field(body, "Scatter direction die 1", "direction-1"), Field(body, "Scatter direction die 2", "direction-2")];
        }
        body.Add(NativeTheme.Body(PlayText("Targets: enter current ordinary attributes, ordinary Armor and raw resistance hits supplied by the table. Core applies AP. For a missed single target enter 0 soak hits. Area targets have no opposed defense test. These declarations do not authenticate or update another character.")));
        var targetHost = new VerticalStackLayout(); body.Add(targetHost);
        var rows = new List<(VerticalStackLayout Host, Entry Label, Entry? Reaction, Entry? Intuition, Entry? Defense, Entry Body, Entry Armor, Entry Soak, ElementalFields5361? Elemental)>();
        void AddTarget(CastingTargetForm target)
        {
            int id = target.Id;
            var host = new VerticalStackLayout(); targetHost.Add(host);
            var label = Field(host, "Target label", $"target-{id}-label", false, target);
            Entry? reaction = area ? null : Field(host, "Target Reaction", $"target-{id}-reaction", target: target);
            Entry? intuition = area ? null : Field(host, "Target Intuition", $"target-{id}-intuition", target: target);
            Entry? defense = area ? null : Field(host, "Target defense hits", $"target-{id}-defense", target: target);
            var bod = Field(host, "Target Body", $"target-{id}-body", target: target);
            var armor = Field(host, "Target Armor before AP", $"target-{id}-armor", target: target);
            var soak = Field(host, "Target soak hits", $"target-{id}-soak", target: target);
            var elemental = setup.Element is null ? null : RenderElementalFields5361(host, setup.Element, target, () => Current() && form.Targets.Contains(target));
            rows.Add((host, label, reaction, intuition, defense, bod, armor, soak, elemental));
            if (area)
            {
                var remove = new Button { Text = PlayText("Remove this target"), AutomationId = $"sr5-local-play-indirect-target-{id}-remove" };
                remove.Clicked += (_, _) => {
                    if (!Current()) return;
                    form.Targets.Remove(target);
                    rows.RemoveAll(r => ReferenceEquals(r.Host, host)); targetHost.Children.Remove(host);
                };
                host.Add(remove);
            }
        }
        if (area)
        {
            var add = new Button { Text = PlayText("Add affected target (up to 12)"), AutomationId = "sr5-local-play-indirect-add-target" };
            add.Clicked += (_, _) => {
                if (!Current() || form.Targets.Count >= 12) return;
                var target = new CastingTargetForm(form.NextTarget++);
                form.Targets.Add(target); AddTarget(target);
            }; body.Add(add);
            body.Add(NativeTheme.Body(PlayText("An empty final area may have zero targets. Include every affected ordinary living target; scenes with more than 12 targets, objects, special defenses or the caster in the final area remain unsupported.")));
        }
        if (!form.TargetsInitialized)
        {
            if (!area) form.Targets.Add(new(form.NextTarget++));
            form.TargetsInitialized = true;
        }
        foreach (var target in form.Targets) AddTarget(target);
        var declared = new CheckBox { AutomationId = "sr5-local-play-indirect-declared" }; body.Add(declared);
        RetainCastingCheck(declared, form.Declared, value => form.Declared = value, Current);
        body.Add(NativeTheme.Body(PlayText("The table confirms clear physical line of fire, the final area and ALL affected targets. The caster is outside the affected area. All targets are ordinary living targets with no cover, barriers, counterspelling, hardened armor, movement defense or other modifiers. Only the explicitly entered elemental armor protection is included. No target condition track is updated.")));
        var ordinary = new CheckBox { AutomationId = "sr5-local-play-casting-ordinary" }; body.Add(ordinary);
        RetainCastingCheck(ordinary, form.Ordinary, value => form.Ordinary = value, Current);
        body.Add(NativeTheme.Body(setup.Element == "cold"
            ? PlayText("Casting, defense, soak and drain used the displayed ordinary pools without glitches, Edge, reagents, reckless/multiple casting, assistance or situational modifiers. Cold equipment-test glitches are entered separately.")
            : PlayText("I used the displayed pools for one ordinary cast: no Edge, reagents, reckless/multiple casting, assistance, situational modifiers or glitches.")));
        ButtonAction("Review cast results and drain", "sr5-local-play-casting-result-preview", async () => {
            if (!CastingFormCurrent(presenter, form)) return;
            if (CastingRollGlitched(form.CastingRoll) || CastingRollGlitched(form.DrainRoll))
            { _notice = PlayText("Resolve the rolled glitch at the table. This ordinary cast review cannot use it."); return; }
            bool Number(Entry? e, out int value) { value = 0; return e is null || int.TryParse(e.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value); }
            if (!Number(hits, out int h) || !Number(drain, out int d)) { _notice = PlayText("Enter whole numbers for casting and drain hits."); return; }
            var dice = new List<int>();
            if (scatter.Any(e => !string.IsNullOrEmpty(e.Text)))
                foreach (var entry in scatter)
                {
                    if (!Number(entry, out int face)) { _notice = PlayText("Complete all four scatter dice, or leave all four empty."); return; }
                    dice.Add(face);
                }
            var targets = new List<SessionPlayIndirectTargetInput>();
            foreach (var row in rows)
            {
                if (!Number(row.Reaction, out int r) || !Number(row.Intuition, out int i) || !Number(row.Defense, out int defense)
                    || !Number(row.Body, out int b) || !Number(row.Armor, out int a) || !Number(row.Soak, out int soak))
                { _notice = PlayText("Complete every target's attributes, Armor and raw resistance hits with whole numbers."); return; }
                SessionPlayElementalTargetInput? elemental = null;
                if (row.Elemental is { } fields && !ReadElementalFields5361(fields, out elemental))
                { _notice = PlayText("Complete each elemental protection, equipment, roll and effect input explicitly; select the acid smoke decision where shown."); return; }
                targets.Add(new(row.Label.Text ?? "", r, i, defense, b, a, soak) { Elemental = elemental });
            }
            var option = casting.Choices.Single(c => c.Choice.CapabilityId == setup.CapabilityId);
            await presenter.PreviewCastingAsync(frame, option, setup.Force, 0, h, 0, d, ordinary.IsChecked, CancellationToken.None,
                indirect: new(aim.Text ?? "", declared.IsChecked, dice, targets));
        });
    }

    private sealed class ElementalFields5361(string element)
    {
        internal string Element = element;
        internal Entry? Protection, Turns, Initiative;
        internal Picker? Smoke;
        internal CheckBox Complete = new();
        internal List<(Entry Label, Entry Armor, Entry? Resistance, Entry? Hits, Entry? Burning)> Items = [];
        internal List<(Entry Label, Entry Armor, Entry Hits, Picker Outcome)>? ColdItems;
    }
    private ElementalFields5361 RenderElementalFields5361(VerticalStackLayout host, string element, CastingTargetForm target, Func<bool> current)
    {
        var fields = new ElementalFields5361(element);
        string prefix = $"sr5-local-play-elemental-{target.Id}-";
        Entry Field(VerticalStackLayout into, string label, string id, bool numeric = true, CastingItemForm? item = null, bool signed = false)
        {
            into.Add(NativeTheme.Body(PlayText(label)));
            var e = new Entry { Placeholder = PlayText(label), Keyboard = numeric && !signed ? Keyboard.Numeric : Keyboard.Default,
                MaxLength = numeric ? int.MaxValue : 120, AutomationId = prefix + id };
            RetainCastingEntry(e, item?.Values ?? target.Values, () => current() && (item is null || target.Items.Contains(item)));
            into.Add(e); return e;
        }
        host.Add(NativeTheme.Body(PlayFormat("{0}: enter actual target and equipment declarations. Core calculates the results; none are applied to that actor.", PlayText(element))));
        if (element != "acid")
            fields.Protection = Field(host, element == "fire" ? "Target Fire Resistance rating (0 if none)" : element == "cold" ? "Target Insulation rating (0 if none)" : "Target Nonconductivity rating (0 if none)", "protection");
        if (element == "electricity")
        {
            fields.Turns = Field(host, "Electricity penalty turns already remaining (0 if none)", "turns");
            fields.Initiative = Field(host, "Target current initiative score (including zero/negative)", "initiative", signed: true);
        }
        else if (element == "cold")
        {
            host.Add(NativeTheme.Body(PlayText("Declare every directly hit item's Armor test, including worn Armor. Select its actual ordinary/glitch/critical-glitch result. Core reports brittleness or destruction even if the wearer soaked the spell. Other unusual protection or hazardous breakage still needs the GM's item context.")));
            fields.ColdItems = [];
            var itemHost = new VerticalStackLayout(); host.Add(itemHost);
            void AddCold(CastingItemForm item)
            {
                int id = item.Id; var row = new VerticalStackLayout(); itemHost.Add(row);
                var label = Field(row, "Cold-hit item label", $"cold-{id}-label", false, item);
                var armor = Field(row, "Item Armor for cold test", $"cold-{id}-armor", item: item);
                var hits = Field(row, "Cold Armor test hits", $"cold-{id}-hits", item: item);
                var outcome = new Picker { Title = PlayText("Cold Armor test outcome"), AutomationId = prefix + $"cold-{id}-outcome" };
                foreach (var value in new[] { "Ordinary", "Glitch", "Critical glitch" }) outcome.Items.Add(PlayText(value));
                outcome.SelectedIndex = item.Outcome;
                outcome.SelectedIndexChanged += (_, _) => { if (current() && target.Items.Contains(item)) item.Outcome = outcome.SelectedIndex; };
                row.Add(outcome); fields.ColdItems!.Add((label, armor, hits, outcome));
                var remove = new Button { Text = PlayText("Remove cold-hit item"), AutomationId = prefix + $"cold-{id}-remove" };
                remove.Clicked += (_, _) => { if (!current()) return; target.Items.Remove(item); fields.ColdItems!.RemoveAll(i => ReferenceEquals(i.Label, label)); itemHost.Children.Remove(row); };
                row.Add(remove);
            }
            var add = new Button { Text = PlayText("Add cold-hit item"), AutomationId = prefix + "add-cold" };
            add.Clicked += (_, _) => {
                if (!current() || target.Items.Count >= 12) return;
                var item = new CastingItemForm(target.NextItem++); target.Items.Add(item); AddCold(item);
            }; host.Add(add);
            if (!target.ItemsInitialized) { target.Items.Add(new(target.NextItem++)); target.ItemsInitialized = true; }
            foreach (var item in target.Items) AddCold(item);
        }
        else
        {
            if (element == "acid")
            {
                host.Add(NativeTheme.Body(PlayText("Declare the worn-first Armor item hit by acid. Remove the item only for an unarmored target; accessory corrosion needs the GM's choice. Chemical Protection is not a Core acid soak bonus.")));
                fields.Smoke = new Picker { Title = PlayText("GM acid smoke decision"), AutomationId = prefix + "smoke" };
                fields.Smoke.Items.Add(PlayText("No Light Smoke")); fields.Smoke.Items.Add(PlayText("Light Smoke")); host.Add(fields.Smoke);
                fields.Smoke.SelectedIndex = target.Smoke;
                fields.Smoke.SelectedIndexChanged += (_, _) => { if (current()) target.Smoke = fields.Smoke.SelectedIndex; };
            }
            else host.Add(NativeTheme.Body(PlayText("List the worn armor or exposed clothing/body and every separately tested ignition subject declared by the GM. Each item uses its own Armor and Fire Resistance; exclude accessories from the worn item's Armor. Enter raw ignition hits, and existing fire DV (0 if not burning). No roll is needed for an already-burning item or a missed target: enter 0 hits.")));
            var itemHost = new VerticalStackLayout(); host.Add(itemHost);
            void Add(CastingItemForm item)
            {
                int id = item.Id;
                var row = new VerticalStackLayout(); itemHost.Add(row);
                var label = Field(row, "Item label", $"item-{id}-label", false, item);
                var armor = Field(row, "This item's Armor (before AP)", $"item-{id}-armor", item: item);
                var resistance = element == "fire" ? Field(row, "This item's Fire Resistance (0 if none)", $"item-{id}-resistance", item: item) : null;
                var hits = element == "fire" ? Field(row, "Ignition resistance hits", $"item-{id}-hits", item: item) : null;
                var burning = element == "fire" ? Field(row, "Existing fire DV (0 if not burning)", $"item-{id}-burning", item: item) : null;
                fields.Items.Add((label, armor, resistance, hits, burning));
                var remove = new Button { Text = PlayText("Remove item"), AutomationId = prefix + $"item-{id}-remove" };
                remove.Clicked += (_, _) => { if (!current()) return; target.Items.Remove(item); fields.Items.RemoveAll(i => ReferenceEquals(i.Label, label)); itemHost.Children.Remove(row); };
                row.Add(remove);
            }
            var add = new Button { Text = PlayText("Add affected item"), AutomationId = prefix + "add-item" };
            add.Clicked += (_, _) => {
                if (!current() || target.Items.Count >= (element == "acid" ? 1 : 12)) return;
                var item = new CastingItemForm(target.NextItem++); target.Items.Add(item); Add(item);
            }; host.Add(add);
            if (!target.ItemsInitialized) { target.Items.Add(new(target.NextItem++)); target.ItemsInitialized = true; }
            foreach (var item in target.Items) Add(item);
        }
        fields.Complete.AutomationId = prefix + "complete"; host.Add(fields.Complete);
        RetainCastingCheck(fields.Complete, target.Complete, value => target.Complete = value, current);
        host.Add(NativeTheme.Body(element == "electricity"
            ? PlayText("The table supplied the target's electricity state and confirms ordinary conductivity and no separate electronic, drone or vehicle target. Any separately hit equipment needs its own target inputs; this living-target review grants no equipment immunity.")
            : PlayText("The table confirms the complete affected-item list and ratings, and the declared smoke decision where applicable. Future spread, extinguishing and turn damage still require table follow-up.")));
        return fields;
    }
    private static bool ReadElementalFields5361(ElementalFields5361 fields, out SessionPlayElementalTargetInput? input)
    {
        input = null;
        bool Number(Entry? entry, out int value, bool signed = false)
        {
            value = 0;
            return entry is null || int.TryParse(entry.Text, signed ? NumberStyles.AllowLeadingSign : NumberStyles.None,
                CultureInfo.InvariantCulture, out value);
        }
        if (!Number(fields.Protection, out int protection) || !Number(fields.Turns, out int turns)
            || !Number(fields.Initiative, out int initiative, true) || fields.Smoke is { SelectedIndex: < 0 }) return false;
        var items = new List<SessionPlayElementalItemInput>();
        foreach (var row in fields.Items)
        {
            if (!Number(row.Armor, out int armor) || !Number(row.Resistance, out int resistance)
                || !Number(row.Hits, out int hits) || !Number(row.Burning, out int burning)) return false;
            items.Add(new(row.Label.Text ?? "", armor, resistance, hits, burning));
        }
        List<SessionPlayColdItemInput>? cold = fields.ColdItems is null ? null : [];
        if (fields.ColdItems is { } coldRows)
            foreach (var row in coldRows)
            {
                if (!Number(row.Armor, out int armor) || !Number(row.Hits, out int hits) || row.Outcome.SelectedIndex is < 0 or > 2) return false;
                cold!.Add(new(row.Label.Text ?? "", armor, hits, new[] { "ordinary", "glitch", "critical-glitch" }[row.Outcome.SelectedIndex]));
            }
        input = new(protection, fields.Complete.IsChecked, items, fields.Turns is null ? null : turns,
            fields.Initiative is null ? null : initiative, fields.Smoke is null ? null : fields.Smoke.SelectedIndex == 0 ? "none" : "light-smoke") { ColdItems = cold };
        return true;
    }

    private static string IndirectSummary5338(SessionPlayCastOutcome c)
    {
        var i = c.Indirect!;
        string result = PlayFormat("{0} · {1} · Force {2} · raw hits {3}/{4} → limited {5} · aim: {6} · DV {7} · AP {8}", c.DisplayName, PlayText(i.Kind), c.Force, c.CastingHits, c.CastingPool, c.LimitedHits, i.Aim, i.DamageValue, i.ArmorPenetration);
        if (i.Kind == "indirect-area") result += PlayFormat(" · radius {0} m · scatter {1} m · direction total {2} (SR5 p.182, relative to declared launch direction)", i.RadiusMeters, i.ScatterMeters, i.ScatterDirectionTotal?.ToString(CultureInfo.InvariantCulture) ?? PlayText("none"));
        if (i.IceSheet is { } ice)
        {
            result += PlayFormat("\nIce Sheet remains in the final area: radius {0} m; crossing threshold {1}. Movement and melting are not applied.", ice.RadiusMeters, ice.CrossingThreshold);
            foreach (var needed in ice.RequiredTableInputs)
                result += PlayFormat("\nRequired table input ({0}): {1}", needed.ValueType, needed.Purpose);
        }
        foreach (var t in i.Targets)
        {
            result += PlayFormat("\nDeclared {0}: {1}, defense {2}/{3}, net {4}, DV {5}, adjusted Armor {6}, soak {7}/{8} → {9}{10} boxes (target not changed).", t.Label, PlayText(t.Resolution), t.DefenseHits, t.DefensePool, t.NetHits, t.DamageValue, t.AdjustedArmor, t.SoakHits, t.SoakPool, t.Boxes, PlayText(t.DamageType));
            if (t.Elemental is { } e)
            {
                result += PlayFormat("\n{0} protection {1}; acid smoke decision: {2}.", PlayText(e.Element), e.ProtectionRating, PlayText(e.AcidSmoke ?? "not applicable"));
                foreach (var item in e.Items)
                    result += PlayFormat("\nItem {0}: {1}; Armor {2} → {3}", item.Label, PlayText(item.Resolution), item.ArmorBefore, item.ArmorAfter)
                        + (item.TestPool.HasValue ? PlayFormat("; {0} {1}/{2}, threshold {3}", (e.Element == "cold" ? "cold Armor test" : "ignition"), item.TestHits, item.TestPool, item.Threshold) : "")
                        + (item.FireDamage.HasValue ? PlayFormat("; fire DV {0}, next-turn DV {1} if not reduced", item.FireDamage, item.NextTurnFireDamage) : "") + PlayText(" (item not changed).");
                if (e.Electricity is { } shock)
                    result += PlayFormat("\nElectricity: action/defense penalty {0}, remaining turns {1}, initiative loss now {2}, at next turn {3} (target not changed).", shock.ActionAndDefensePenalty, shock.TurnsRemaining, shock.InitiativeLossNow, shock.InitiativeLossNextTurn);
                result += "\n" + string.Join("\n", e.TableFollowUp.Select(PlayText));
            }
        }
        return result + PlayFormat("\nCaster drain {0}, resisted {1}/{2} → {3} {4} boxes · condition {5} → {6}. Player-entered casting/defense/soak/drain rolls; elemental item outcomes are shown separately. Target monitors and equipment are not changed. Resolve the displayed elemental follow-up at the table; knockdown and overflow remain separate.", c.DrainValue, c.DrainHits, c.DrainResistancePool, c.DrainBoxes, PlayText(c.DrainTrack), c.ConditionBefore, c.ConditionAfter);
    }
}
