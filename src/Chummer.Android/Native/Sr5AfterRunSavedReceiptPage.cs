using System.Globalization;
using Chummer.Contracts.Characters;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Explicit saved-ledger read from either ordinary After Run entry.</summary>
internal sealed class Sr5AfterRunSavedReceiptAction : VerticalStackLayout
{
    private readonly RunnerSessionCoordinator _coordinator;
    private readonly Sr5AfterRunGuidedSelection? _selection;
    private readonly Func<bool> _canOpen;
    private readonly Func<Page, Task> _open;
    private readonly Func<Sr5AfterRunRewardConsequencesHandoff?>? _reward;
    private readonly Button _button;
    private readonly Label _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
    private CancellationTokenSource? _lifetime;
    private bool _reading;

    internal Sr5AfterRunSavedReceiptAction(RunnerSessionCoordinator coordinator,
        Func<bool> canOpen, Func<Func<Task>, Task> run, Func<Page, Task> open,
        Func<Sr5AfterRunRewardConsequencesHandoff?>? reward = null)
    {
        _coordinator = coordinator;
        _selection = coordinator.State.WorkspaceId is { } id
            ? coordinator.CaptureGuidedAfterRunSelection(id, coordinator.State.ContentRevision) : null;
        _canOpen = canOpen;
        _open = open;
        _reward = reward;
        _button = NativeTheme.SecondaryButton(PhoneStrings.Get("AfterRunViewSavedReceipt", "View last saved settlement"));
        _button.AutomationId = "sr5-after-run-view-saved-receipt";
        _button.Clicked += async (_, _) => await run(OpenAsync);
        _status.AutomationId = "sr5-after-run-saved-receipt-read-status";
        Children.Add(_button);
        Children.Add(_status);
        IsVisible = coordinator.SupportsManualAfterRunProposalEntry;
        Refresh();
    }

    internal void Appear()
    {
        Disappear();
        _lifetime = new();
        _status.Text = string.Empty;
        Refresh();
    }

    internal void Disappear()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }

    private Sr5AfterRunGuidedSelection? CurrentSelection(CancellationToken token,
        Sr5AfterRunRewardConsequencesHandoff? reward)
    {
        if (token.IsCancellationRequested || _lifetime?.Token != token || _selection is null
            || !_canOpen() || !ReferenceEquals(reward, _reward?.Invoke())) return null;

        // A verified reward can advance the saved revision on this same page.
        // Keep the original account, runner and activation even on A -> B -> A.
        var target = _selection;
        if (reward is not null)
        {
            if (reward.Runner.WorkspaceId != target.WorkspaceId
                || reward.Runner.ActivationGeneration != target.Activation
                || reward.Runner.ContentRevision < target.Revision
                || reward.Runner != _coordinator.CaptureAfterRunRewardBinding(reward.Runner.OwnerId)) return null;
            target = target with { Revision = reward.Runner.ContentRevision };
        }
        return _coordinator.IsGuidedAfterRunSelectionCurrent(target) ? target : null;
    }

    internal void Refresh() => _button.IsEnabled = !_reading
        && _lifetime is { } lifetime && CurrentSelection(lifetime.Token, _reward?.Invoke()) is not null;

    private async Task OpenAsync()
    {
        if (_reading || _lifetime is not { } lifetime) return;
        var token = lifetime.Token;
        var reward = _reward?.Invoke();
        if (CurrentSelection(token, reward) is not { } selection) return;
        _reading = true;
        _status.Text = PhoneStrings.Get("AfterRunRewardWorking", "Working… Please wait.");
        Refresh();
        try
        {
            var read = reward is null
                ? await _coordinator.ReadGuidedAfterRunAsync(selection, token)
                : await _coordinator.ReadGuidedAfterRunRewardReturnAsync(_selection!, reward, token);
            if (CurrentSelection(token, reward) != selection)
            {
                if (!token.IsCancellationRequested) _status.Text = PhoneStrings.Get("AfterRunSavedReceiptChanged",
                    "The saved runner changed. Reopen After Run to view its saved receipt.");
                return;
            }
            if (read.Snapshot is not { } snapshot || snapshot.GuidedFacts is not { } facts
                || !facts.IsExact(snapshot))
                _status.Text = PhoneStrings.Get("AfterRunSavedReceiptReadFailed",
                    "The saved settlement could not be read. Reopen After Run to check again.");
            else if (facts.Settlements.LastOrDefault() is not { } saved)
                _status.Text = PhoneStrings.Get("AfterRunSavedReceiptEmpty", "This runner has no saved settlement yet.");
            else if (!Sr5AfterRunSavedReceiptPage.MatchesSavedResult(snapshot, selection, saved))
                _status.Text = PhoneStrings.Get("AfterRunSavedReceiptChanged",
                    "The saved runner changed. Reopen After Run to view its saved receipt.");
            else
            {
                _status.Text = string.Empty;
                await _open(new Sr5AfterRunSavedReceiptPage(_coordinator, selection, snapshot));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (CurrentSelection(token, reward) == selection) _status.Text = PhoneStrings.Get("AfterRunSavedReceiptReadFailed",
                "The saved settlement could not be read. Reopen After Run to check again.");
        }
        finally { _reading = false; Refresh(); }
    }
}

/// <summary>Read-only projection of the admitted saved ledger, independent of the mutation checkpoint.</summary>
internal sealed class Sr5AfterRunSavedReceiptPage : NativePageBase
{
    private readonly Sr5AfterRunGuidedSelection _selection;
    private readonly VerticalStackLayout _details;
    private readonly Label _status;
    private readonly Label _savedSync;

    internal static bool MatchesSavedResult(Sr5AfterRunWorkspaceSnapshot snapshot,
        Sr5AfterRunGuidedSelection selection, CharacterAfterRunSettlementReceiptLedgerEntry saved)
        => snapshot.GuidedFacts is { } facts && facts.IsExact(snapshot)
            && facts.Owner == selection.Owner && snapshot.WorkspaceId == selection.WorkspaceId
            && snapshot.ContentRevision == selection.Revision
            && facts.Settlements.LastOrDefault() is { } last
            && last == saved
            && last.EntryDigest == saved.EntryDigest && last.TransactionId == saved.TransactionId
            && saved.Receipt.Identity.CharacterId == facts.LocalCharacterId;

    internal Sr5AfterRunSavedReceiptPage(RunnerSessionCoordinator coordinator,
        Sr5AfterRunGuidedSelection selection, Sr5AfterRunWorkspaceSnapshot snapshot) : base(coordinator)
    {
        var saved = snapshot.GuidedFacts?.Settlements.LastOrDefault();
        if (saved is null || !MatchesSavedResult(snapshot, selection, saved)
            || !coordinator.IsGuidedAfterRunSelectionCurrent(selection))
            throw new InvalidOperationException(PhoneStrings.Get("AfterRunSavedReceiptChanged",
                "The saved runner changed. Reopen After Run to view its saved receipt."));
        _selection = selection;
        var receipt = saved.Receipt;
        Title = Text("Settlement receipt");
        AutomationId = Sr5CareerWizardRoutes.AfterRunReceipt;
        var body = Sr5AfterRunSettlementWizardPage.Body();
        body.Add(NativeTheme.Title(Text("Recorded settlement")));
        _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _status.AutomationId = "sr5-after-run-receipt-status";
        body.Add(_status);
        _savedSync = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _savedSync.AutomationId = "sr5-after-run-receipt-saved-sync";
        body.Add(_savedSync);
        _details = new VerticalStackLayout { Spacing = 12 };
        _details.AutomationId = "sr5-after-run-saved-receipt-details";
        _details.Add(NativeTheme.Body(PhoneStrings.Get("AfterRunSavedReceiptReadOnly",
            "This is the saved settlement receipt. Viewing it does not apply rewards or contacts again."), NativeTheme.Muted));
        _details.Add(NativeTheme.Body(snapshot.GuidedFacts!.RunnerName));
        Add("sr5-after-run-receipt-revisions", PhoneStrings.Format("AfterRunSavedReceiptRevision",
            "Recorded revision: {0}. Current saved runner revision: {1}.", saved.CommittedWorkspaceRevision, snapshot.SavedRevision));
        Add("sr5-after-run-receipt-transaction-id", receipt.TransactionId.ToString("D"));
        Add("sr5-after-run-receipt-digest", receipt.ReceiptDigest);
        var reward = snapshot.GuidedFacts.Rewards.SingleOrDefault(r => r.RewardId == receipt.Identity.RunId);
        if (reward is not null)
            Add("sr5-after-run-saved-receipt-reward", PhoneStrings.Format("AfterRunSavedReceiptReward",
                "Recorded reward: {0} Karma / {1} ¥.", reward.Command.KarmaAmount, reward.Command.NuyenAmount));
        _details.Add(NativeTheme.Metric(Text("Karma"), $"{receipt.KarmaBefore} → {receipt.KarmaAfter}"));
        _details.Add(new Sr5AfterRunExpenseView(receipt));
        _details.Add(NativeTheme.Metric(Text("Heat"), $"{receipt.HeatBefore} → {receipt.HeatAfter}"));
        _details.Add(NativeTheme.Metric(Text("Street Cred adjustment"), $"{receipt.StreetCredBefore} → {receipt.StreetCredAfter}"));
        _details.Add(NativeTheme.Metric(Text("Notoriety adjustment"), $"{receipt.NotorietyBefore} → {receipt.NotorietyAfter}"));
        _details.Add(NativeTheme.Metric(Text("Public Awareness adjustment"), $"{receipt.PublicAwarenessBefore} → {receipt.PublicAwarenessAfter}"));
        _details.Add(NativeTheme.Metric(Text("Contacts added"), receipt.AddedContacts.Count.ToString(CultureInfo.InvariantCulture)));
        Add("sr5-after-run-saved-receipt-contacts", string.Join("\n", receipt.AddedContacts.Select(c =>
            PhoneStrings.Format("AfterRunSavedReceiptContact",
                "{0} · {1} · {2} · Connection {3} / Loyalty {4} · {5} Karma",
                c.Name, c.Role, c.Location, c.Connection, c.Loyalty, c.KarmaCost))));
        body.Add(_details);
        var close = NativeTheme.SecondaryButton(Text("Back"));
        close.AutomationId = "sr5-after-run-saved-receipt-back";
        close.Clicked += async (_, _) => await RunAsync(async () => { await Navigation.PopAsync(); });
        body.Add(close);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    private void Add(string id, string text)
    {
        var label = NativeTheme.Body(text);
        label.AutomationId = id;
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        _details.Add(label);
    }

    protected override void Refresh()
    {
        bool current = Coordinator.IsGuidedAfterRunSelectionCurrent(_selection);
        _details.IsVisible = current;
        _savedSync.Text = current
            ? Coordinator.AfterRunSavedSyncHint(_selection.WorkspaceId, _selection.Owner) ?? string.Empty : string.Empty;
        _savedSync.IsVisible = !string.IsNullOrEmpty(_savedSync.Text);
        _status.Text = current ? string.Empty : PhoneStrings.Get("AfterRunSavedReceiptChanged",
            "The saved runner changed. Reopen After Run to view its saved receipt.");
    }
}
