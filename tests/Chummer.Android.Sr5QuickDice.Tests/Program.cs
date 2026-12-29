using System.Globalization;
using Chummer.Android.Native;
using Chummer.Rulesets.Sr5;

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

int passed = 0;
void Check(string name, Action test) { test(); passed++; Console.WriteLine($"PASS {name}"); }

Check("Canonical SR5 strict majority, hits and critical glitch", () =>
{
    var provider = new SR5DiceProvider();
    foreach (var (faces, hits, glitch, critical) in new (int[], int, bool, bool)[]
    {
        ([1], 0, true, true), ([2], 0, false, false), ([1, 5], 1, false, false),
        ([1, 2], 0, false, false), ([1, 1, 6], 1, true, false),
        ([1, 1, 2], 0, true, true), ([1, 1, 2, 6], 1, false, false),
        ([1, 1, 1, 6], 1, true, false), ([5, 6, 4], 2, false, false)
    })
    {
        var session = new Sr5QuickDiceRollSession();
        int next = 0, saves = 0;
        Require(session.TryBegin(faces.Length, () => true, _ => saves++, out var roll, () => faces[next++]), "admission");
        using (roll)
        {
            Require(roll!.Result.Summary == provider.Evaluate(faces), "uses canonical evaluator");
            Require(roll.Result.Summary.Hits == hits && roll.Result.Summary.Glitch == glitch && roll.Result.Summary.CriticalGlitch == critical, "classification");
            Require(next == faces.Length && saves == 1, "one determination and save");
        }
    }
});

Check("Double taps and rebuild share the coordinator dispatch guard", () =>
{
    var coordinator = new RunnerSessionCoordinator();
    int generated = 0, saved = 0;
    Require(coordinator.QuickDiceSession.TryBegin(6, () => true, _ => saved++, out var first, () => { generated++; return 6; }), "first");
    Parallel.For(0, 20, index => Require(!coordinator.QuickDiceSession.TryBegin(6, () => true, _ => saved++, out _, () => { generated++; return 1; }), "duplicate admitted"));
    Require(generated == 6 && saved == 1, "duplicate rolled or saved");
    first!.Dispose();
    Require(coordinator.QuickDiceSession.TryBegin(1, () => true, _ => saved++, out var next, () => 5), "next deliberate action");
    first.Dispose(); // A stale release must not unlock the newer action.
    Require(!coordinator.QuickDiceSession.TryBegin(1, () => true, _ => saved++, out _), "stale release");
    next!.Dispose();
});

Check("Stale callbacks cannot roll or save", () =>
{
    var session = new Sr5QuickDiceRollSession();
    int generated = 0, saved = 0;
    Require(!session.TryBegin(6, () => false, _ => saved++, out _, () => { generated++; return 6; }), "stale admission");
    Require(generated == 0 && saved == 0, "stale work");
    bool current = true;
    Require(!session.TryBegin(6, () => current, _ => saved++, out _, () => { current = false; generated++; return 6; }), "stale commit");
    Require(saved == 0, "stale save");
});

Check("Optional, system reduced motion and cancelled visuals preserve the stored roll", () =>
{
    foreach (bool user in new[] { false, true })
    foreach (bool system in new[] { false, true })
    foreach (bool current in new[] { false, true })
        Require(Sr5QuickDiceRollSession.ShouldAnimate(user, system, current) == (user && system && current), "motion gate");
    var session = new Sr5QuickDiceRollSession();
    Sr5QuickDiceRollResult? stored = null;
    int generated = 0;
    session.TryBegin(20, () => true, r => stored = r, out var roll, () => { generated++; return 5; });
    roll!.Dispose(); // Animation/page cancellation only retires the dispatch lease.
    Require(stored is not null && stored.Faces.Count == 20 && stored.Summary.Hits == 20 && generated == 20, "cancel lost result");
    try { ((IList<int>)stored!.Faces)[0] = 1; throw new Exception("mutable result"); } catch (NotSupportedException) { }
});

Check("Large pools use secure faces and all faces remain readable", () =>
{
    var session = new Sr5QuickDiceRollSession();
    Require(session.TryBegin(1000, () => true, _ => { }, out var roll), "large pool");
    using (roll)
    {
        Require(roll!.Result.Faces.Count == 1000 && roll.Result.Faces.All(face => face is >= 1 and <= 6), "secure dice bounds");
        Require(roll.Result.Summary == new SR5DiceProvider().Evaluate(roll.Result.Faces), "large evaluation");
    }
    foreach (int pool in new[] { 0, -1, 1001 })
        try { session.TryBegin(pool, () => true, _ => throw new Exception("invalid saved"), out _); throw new Exception("invalid admitted"); }
        catch (ArgumentOutOfRangeException) { }
});

Check("Free dice only stores pool and roll, with no resource side effects", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    var owner = c.CaptureSr5QuickDiceOwner()!;
    Require(c.QuickDiceSession.TryBegin(3, owner, c.SaveSr5QuickDiceRoll, out var roll, () => 6), "coordinator route");
    using (roll)
    {
        Require(c.Play.PhysicalDamage == 3 && c.Play.StunDamage == 4 && c.Play.Notes == "unchanged notes", "resource mutation");
        Require(c.Play.LastPool == 3 && c.Play.Hits == 3 && c.LastSr5QuickDiceRoll == roll!.Result, "result missing");
        Require(Preferences.Default.Writes == 1 && Preferences.Default.Values.Keys.Single().EndsWith(".pool"), "extra persistence");
        Require(c.GenericRolls == 0, "generic SR5 evaluation");
    }
});

Check("Owner, runner, campaign, edition and A to B to A lifecycle fences", () =>
{
    var c = new RunnerSessionCoordinator();
    var owner = c.CaptureSr5QuickDiceOwner()!;
    c.Owner = "owner-a.epoch-2";
    Require(!owner(), "owner epoch");
    owner = c.CaptureSr5QuickDiceOwner()!;
    c.State.WorkspaceId = "runner-b";
    Require(!owner(), "runner");
    c.State.WorkspaceId = "runner-a";
    owner = c.CaptureSr5QuickDiceOwner()!;
    c.Group = "campaign-b";
    Require(!owner(), "campaign");
    owner = c.CaptureSr5QuickDiceOwner()!;
    c.ChangeContext();
    Require(!owner(), "restore epoch");
    c.State.Rules = new("sr6");
    Require(!c.CanRollSr5QuickDice && c.CaptureSr5QuickDiceOwner() is null, "SR6 isolation");
    c.State.Rules = new("sr5"); c.State.ActiveWorkspace = new("sr6");
    Require(!c.CanRollSr5QuickDice, "conflicting edition");
    c.State.ActiveWorkspace = new("sr5"); c.State.Session = new("runner-b");
    Require(!c.CanRollSr5QuickDice, "transitioning active workspace");
});

Check("SR5 roll results count dice and hits independently in each language", () =>
{
    var previous = CultureInfo.CurrentUICulture;
    var provider = new SR5DiceProvider();
    try
    {
        foreach (var (language, one, miss, perception, several, face) in new[]
        {
            ("en", "1 die · 1 hit", "1 die · 0 hits", "7 dice · 1 hit", "2 dice · 2 hits", "Die 26: 4"),
            ("de", "1 Würfel · 1 Erfolg", "1 Würfel · 0 Erfolge", "7 Würfel · 1 Erfolg", "2 Würfel · 2 Erfolge", "Würfel 26: 4"),
            ("es", "1 dado · 1 éxito", "1 dado · 0 éxitos", "7 dados · 1 éxito", "2 dados · 2 éxitos", "Dado 26: 4")
        })
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            View Show(int[] faces) => Sr5QuickDiceRollView.CreateInlineResult(
                new(faces, provider.Evaluate(faces)), "Test", "roll");
            string Heading(params int[] faces) => DiceTestNavigation.Find<Label>(Show(faces), "roll-summary").Text;
            Require(Heading(6) == one && Heading(4) == miss, language + " single die");
            Require(Heading(3, 2, 1, 4, 1, 3, 6) == perception, language + " Perception");
            Require(Heading(5, 6) == several, language + " multiple hits");
            string Explanation(params int[] faces) =>
                DiceTestNavigation.Find<Label>(Show(faces), "roll-glitch-explanation").Text;
            var (half, ordinary, critical) = language switch
            {
                "de" => ("2 von 4", "Ein Erfolg verhindert", "keinen Erfolg"),
                "es" => ("2 de 4", "Un éxito evita", "no hubo éxitos"),
                _ => ("2 of 4", "A hit keeps", "no hits")
            };
            Require(Explanation(1, 1, 2, 4).Contains(half), language + " half is no glitch");
            string withHit = Explanation(1, 1, 1, 5);
            Require(withHit.Contains("3/4") && withHit.Contains(ordinary), language + " hit prevents critical glitch");
            string noHits = Explanation(1, 1, 1, 4);
            Require(noHits.Contains("3/4") && noHits.Contains(critical), language + " critical glitch");
            Require(!DiceTestNavigation.Descendants(Show([5, 6])).OfType<Label>().Any(
                label => label.AutomationId == "roll-glitch-explanation"), language + " no ones, no extra detail");
            var grouped = Show(Enumerable.Repeat(4, 26).ToArray());
            Require(DiceTestNavigation.Find<Label>(grouped, "roll-faces-26").Text == face, language + " final die");
        }
    }
    finally { CultureInfo.CurrentUICulture = previous; }
});

Check("DE EN ES result, glitch and controls", () =>
{
    foreach (string key in new[] { "Dice", "Roll", "Pool", "Free dice", "Dice result", "{0} dice · {1} hits", "No glitch", "Glitch", "Critical glitch", "Individual faces", "Dice {0}–{1}: {2}", "Animate dice", "System motion is off. Results appear immediately.", "Close", "The dice roller needs an updated SR5 rules component." })
    {
        Require(Sr5QuickDiceRollText.Text(key, new CultureInfo("en")) == key, "English");
        Require(Sr5QuickDiceRollText.Text(key, new CultureInfo("de")) != key, "German " + key);
        Require(Sr5QuickDiceRollText.Text(key, new CultureInfo("es")) != key, "Spanish " + key);
    }
});

Check("Actual Play Roll button uses shared SR5 action, shows every face and persists animation choice", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    var (page, navigation) = DiceTestNavigation.Open(c);
    var pool = DiceTestNavigation.Descendants(page).OfType<Stepper>().First();
    pool.Value = 1000;
    var button = DiceTestNavigation.Find<Button>(page, "play-free-dice-roll");
    ((IButtonController)button).SendClicked();
    var result = navigation.ModalStack.Single();
    if (page.LastAction!.IsFaulted) throw page.LastAction.Exception!;
    Require(result is Sr5QuickDiceRollView && c.Play.LastRoll.Count == 1000 && c.GenericRolls == 0, "product route");
    Require(Preferences.Default.Writes == 1, "single pool write");
    var rows = DiceTestNavigation.Descendants(result).OfType<Label>().Where(l => l.AutomationId?.StartsWith("sr5-quick-dice-faces-") == true).ToArray();
    Require(rows.Length == 40 && rows[^1].Text.StartsWith("Dice 976–1000:"), "all face groups readable");
    Require(rows.All(l => l.LineBreakMode == LineBreakMode.WordWrap), "faces wrap");
    Require(DiceTestNavigation.Find<Label>(result, "sr5-quick-dice-summary").Text.StartsWith("1000 dice"), "pool and hits");
    var animate = DiceTestNavigation.Find<CheckBox>(result, "sr5-quick-dice-animation");
    Require(SemanticProperties.GetDescription(animate) == "Animate dice", "accessible toggle");
    Require(!Sr5QuickDiceRollView.SystemMotionEnabled(), "portable test must disable platform motion");
    var beforeHide = c.Play.LastRoll;
    navigation.HideResult();
    navigation.RestoreResult();
    Require(ReferenceEquals(beforeHide, c.Play.LastRoll) && Preferences.Default.Writes == 1, "visual cancellation rerolled or saved");
    animate.IsChecked = false;
    Require(!Preferences.Default.Get(Sr5QuickDiceRollView.AnimationPreferenceKey, true), "persistent opt-out");
    int writes = Preferences.Default.Writes;
    ((IButtonController)button).SendClicked(); // The modal retired the source appearance.
    Require(Preferences.Default.Writes == writes && c.Play.LastRoll.Count == 1000, "stale button dispatched");
    var faces = c.Play.LastRoll;
    ((IButtonController)DiceTestNavigation.Find<Button>(result, "sr5-quick-dice-close")).SendClicked();
    page.LastAction!.GetAwaiter().GetResult();
    Require(navigation.ModalStack.Count == 0 && ReferenceEquals(c.Play.LastRoll, faces), "close lost or rerolled result");
    page.Rebuild();
    ((IButtonController)DiceTestNavigation.Find<Button>(page, "play-free-dice-roll")).SendClicked();
    var nextResult = navigation.ModalStack.Single();
    Require(!DiceTestNavigation.Find<CheckBox>(nextResult, "sr5-quick-dice-animation").IsChecked, "new result forgot opt-out");
    navigation.PopModalAsync(false).GetAwaiter().GetResult(); // Android back follows the same modal-pop lifetime.
    page.LastAction!.GetAwaiter().GetResult();
});

Check("Table result stays on the page, preserves drafts and retires on an owner change", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    var (page, navigation) = DiceTestNavigation.OpenTable();
    var draft = page.Content;
    var roll = Sr5QuickDiceRollView.ShowAsync(c, 7, "Perception", () => true);
    var stored = c.Play.LastRoll;
    Require(!roll.IsCompleted && stored.Count == 7 && navigation.ModalStack.Count == 0, "table roll pushed a modal or closed early");
    Require(page.Content?.AutomationId == "sr5-quick-dice-result", "missing table result");
    Sr5QuickDiceRollView.ShowAsync(c, 9, "Favorite", () => true).GetAwaiter().GetResult();
    Require(Preferences.Default.Writes == 1 && ReferenceEquals(c.Play.LastRoll, stored), "duplicate table tap rerolled");
    ((IButtonController)DiceTestNavigation.Find<Button>(page, "sr5-quick-dice-close")).SendClicked();
    roll.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    Require(ReferenceEquals(page.Content, draft) && ReferenceEquals(c.Play.LastRoll, stored), "close lost table or rerolled");
    var second = Sr5QuickDiceRollView.ShowAsync(c, 6, "Perception", () => true);
    var staleToggle = DiceTestNavigation.Find<CheckBox>(page, "sr5-quick-dice-animation");
    c.Owner = "changed-owner";
    c.ChangeContext();
    second.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    staleToggle.IsChecked = false;
    Require(page.Content is null && Preferences.Default.Writes == 2, "stale table result or draft survived");
});

Check("Actual modal rejects duplicate shared calls and retires on a changed runner", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    var (page, navigation) = DiceTestNavigation.Open(c);
    var oldButton = DiceTestNavigation.Find<Button>(page, "play-free-dice-roll");
    ((IButtonController)oldButton).SendClicked();
    var originalTask = page.LastAction!;
    var result = navigation.ModalStack.Single();
    var staleToggle = DiceTestNavigation.Find<CheckBox>(result, "sr5-quick-dice-animation");
    var stored = c.Play.LastRoll;
    Sr5QuickDiceRollView.ShowAsync(c, 9, "Favorite", () => true).GetAwaiter().GetResult();
    Require(Preferences.Default.Writes == 1 && ReferenceEquals(stored, c.Play.LastRoll), "favorite duplicate generated/saved");
    c.Owner = "changed-owner";
    c.ChangeContext();
    originalTask.GetAwaiter().GetResult();
    Require(((ContentPage)result).Content is null && navigation.ModalStack.Count == 0, "stale result leaked");
    staleToggle.IsChecked = false;
    Require(Preferences.Default.Writes == 1, "retired visual callback wrote preferences");
    var toggle = DiceTestNavigation.Find<CheckBox>(page, "sr5-quick-dice-animation", required: false);
    Require(toggle is null, "result attached to old page");
    page.Rebuild();
    ((IButtonController)oldButton).SendClicked();
    Require(Preferences.Default.Writes == 1, "rebuild retained stale dispatch");
});

Check("SR6 keeps its existing generic Roll path", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    c.State.Rules = new("sr6"); c.State.ActiveWorkspace = new("sr6");
    var (page, navigation) = DiceTestNavigation.Open(c);
    ((IButtonController)DiceTestNavigation.Find<Button>(page, "play-free-dice-roll")).SendClicked();
    Require(c.GenericRolls == 1 && navigation.ModalStack.Count == 0 && Preferences.Default.Writes == 0, "SR6 changed");
});

Check("Runner changes during pending modal navigation cannot leave an old result or reroll", () =>
{
    Preferences.Default.Reset();
    var c = new RunnerSessionCoordinator();
    var (page, navigation) = DiceTestNavigation.Open(c);
    navigation.HoldNextPush = true;
    ((IButtonController)DiceTestNavigation.Find<Button>(page, "play-free-dice-roll")).SendClicked();
    var action = page.LastAction!;
    Require(!action.IsCompleted && Preferences.Default.Writes == 1, "roll not stored before navigation");
    var faces = c.Play.LastRoll;
    c.Owner = "new-owner";
    c.ChangeContext();
    Sr5QuickDiceRollView.ShowAsync(c, 9, "Favorite", () => true).GetAwaiter().GetResult();
    Require(Preferences.Default.Writes == 1, "pending navigation released duplicate guard");
    navigation.CompletePendingPush();
    Require(action.Wait(TimeSpan.FromSeconds(5)), "navigation failed to retire");
    action.GetAwaiter().GetResult();
    Require(navigation.ModalStack.Count == 0 && ReferenceEquals(c.Play.LastRoll, faces) && Preferences.Default.Writes == 1, "stale pending result leaked or rerolled");
});

Console.WriteLine($"Passed {passed} managed quick-dice tests (actual product view and PlayPage; managed navigation/preferences adapters, no Android provider).");
