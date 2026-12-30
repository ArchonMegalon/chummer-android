global using Microsoft.Maui;
global using Microsoft.Maui.Controls;
global using Microsoft.Maui.Graphics;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Application.Owners;

namespace Chummer.Android.Native;

// Test-only adapter boundary: page and draft/render/command decisions are production source.
// The coordinator records every read and command and permits reads to fail or remain pending.
internal sealed record CareerContactsRunnerBinding(
    string OwnerKey, string Workspace, long ActivationGeneration, long ContentRevision, long SavedRevision)
{
    internal CharacterWorkspaceId WorkspaceId => default;
    internal bool SameSelection(CareerContactsRunnerBinding other)
        => OwnerKey == other.OwnerKey && Workspace == other.Workspace
            && ActivationGeneration == other.ActivationGeneration;
}

internal sealed record CareerSocialEntry(string OwnerKey, string Workspace, int Revision,
    int OwnerGeneration = 1, long ActivationGeneration = 1)
{
    // Synthetic identity for page tests only; Core owner admission is not exercised here.
    internal OwnerContextStamp Owner => new(default, OwnerKey, OwnerGeneration);
    internal CareerContactsRunnerBinding Runner
        => new(OwnerKey, Workspace, ActivationGeneration, Revision, Revision);
}
internal sealed record CareerContactsScreen(CareerSocialEntry Entry, CharacterContactsSection Section);
public sealed record CareerContactsPending(CharacterCareerContactsCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser);

internal sealed record CareerContactsRecovery(CareerSocialEntry Entry, CareerContactsPending Pending);

public sealed partial class RunnerSessionCoordinator
{
    internal OwnerContextStamp? ContactsOwnerContext { get; set; }
    internal CareerContactsPending? ContactsJournal { get; set; }
    internal Queue<Func<Task<CareerContactsPending?>>> RecoveryReads { get; } = [];
    private readonly HashSet<CareerContactsRecovery> _contactRecoveries = new(ReferenceEqualityComparer.Instance);
    private TaskCompletionSource? _nextLearningResponse;
    internal CancellationToken LearningWait { get; private set; }

    internal TaskCompletionSource PauseLearningResponse()
        => _nextLearningResponse = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task WaitForLearningResponseAsync(CancellationToken token)
    {
        if (_nextLearningResponse is not { } response) return Task.CompletedTask;
        _nextLearningResponse = null;
        LearningWait = token;
        return response.Task.WaitAsync(token);
    }

    internal CareerSocialEntry Current { get; set; } = new("owner-a", "workspace-a", 1);
    internal List<string> Calls { get; } = [];
    internal List<CharacterCareerContactsCommand> Writes { get; } = [];
    internal Queue<Func<CareerContactsScreen?>> ListReads { get; } = [];
    internal Queue<Func<Task<CareerContactsScreen?>>> AsyncListReads { get; } = [];
    internal Queue<Func<CareerContactsActions?>> ActionsReads { get; } = [];
    internal Queue<Func<Task<CareerContactsActions?>>> AsyncActionsReads { get; } = [];
    internal CharacterContactSummary SavedContact { get; private set; } = Contact("Before save");
    internal int Previews { get; private set; }
    internal Queue<Func<Task>> PreviewWaits { get; } = [];
    internal bool FailNextPreview { get; set; }
    internal List<CharacterCareerContactChange> PreviewChanges { get; } = [];
    internal int Confirms { get; private set; }
    internal int Recoveries { get; private set; }
    internal bool InterruptAfterSave { get; init; }
    internal CareerContactsPending? CheckedPending { get; private set; }
    internal int Cancels { get; private set; }
    internal int ListReadCount => Calls.Count(x => x == "list");
    internal int ActionsReadCount => Calls.Count(x => x == "actions");

    internal static readonly Guid ContactId = Guid.Parse("d3a36a59-cb54-4ccb-9340-e3fc8aa66acf");
    internal static CharacterContactSummary Contact(string name) => new(name, "Broker", "Seattle", 3, 2,
        Guid: ContactId.ToString(), Notes: "Prior runner notes");
    internal CareerContactsScreen Screen() => new(Current, new(1, [SavedContact]));
    internal bool IsCareerSocialEntryCurrent(CareerSocialEntry entry) => entry == Current && IsCareerContactsIdentityCurrent(entry);
    internal bool IsCareerContactsIdentityCurrent(CareerSocialEntry entry)
        => entry.Owner == Current.Owner && entry.Runner.SameSelection(Current.Runner)
            && (ContactsOwnerContext ?? Current.Owner) == entry.Owner;
    internal bool IsCareerContactsScreenCurrent(CareerContactsScreen screen)
        => IsCareerSocialEntryCurrent(screen.Entry);

    internal Task<CareerContactsScreen?> LoadCareerContactsAsync(CareerSocialEntry entry,
        Func<bool> isCurrent, CancellationToken token)
    {
        Calls.Add("list");
        // Intentionally do not suppress a late answer: the page must reject stale completion too.
        if (AsyncListReads.TryDequeue(out var delayed)) return delayed();
        return Task.FromResult(ListReads.TryDequeue(out var read) ? read() : Screen());
    }

    internal Task<CareerContactsActions?> LoadCareerContactsActionsAsync(CareerContactsScreen screen,
        Func<bool> isCurrent, CancellationToken token)
    {
        Calls.Add("actions");
        if (AsyncActionsReads.TryDequeue(out var delayed)) return delayed();
        return Task.FromResult(ActionsReads.TryDequeue(out var read) ? read() : new(screen, ContactsJournal));
    }

    internal async Task<CareerContactsRecovery?> LoadCareerContactsRecoveryAsync(CareerSocialEntry entry,
        Func<bool> isCurrent, CancellationToken token)
    {
        Calls.Add("recovery-read");
        bool CurrentEntry() => !token.IsCancellationRequested && isCurrent()
            && IsCareerSocialEntryCurrent(entry);
        if (!CurrentEntry()) return null;
        var pending = RecoveryReads.TryDequeue(out var read) ? await read() : ContactsJournal;
        if (!CurrentEntry() || pending is null) return null;
        var recovery = new CareerContactsRecovery(entry, pending);
        _contactRecoveries.Add(recovery);
        return recovery;
    }

    internal async Task<CareerContactsReview?> PreviewCareerContactsAsync(CareerContactsActions actions,
        CharacterCareerContactChange change, Func<bool> isCurrent, CancellationToken token)
    {
        Calls.Add("preview");
        ++Previews;
        PreviewChanges.Add(change);
        if (PreviewWaits.TryDequeue(out var wait)) await wait();
        if (FailNextPreview)
        {
            FailNextPreview = false;
            throw new IOException("private preview error");
        }
        var request = new CharacterCareerContactsRequest(default(CharacterWorkspaceId), Guid.NewGuid(), change);
        var binding = new CharacterCareerContactsBinding(Current.OwnerKey, request.WorkspaceId,
            Current.Revision, "source", "auxiliary", "rules", "runtime", "target");
        var command = new CharacterCareerContactsCommand(request, binding, ExpectedPreviewDigest: "preview");
        var authority = new CharacterContactEditSemantics(3, 6, 2, false, false, false, false,
            true, true, true, true, true, true, true, true);
        var before = new CharacterCareerContactState(ContactId, new(Name: SavedContact.Name),
            CharacterCareerContactEntityType.Contact, 3, 2, false, false, false, false);
        var after = before with { Identity = change.Identity ?? before.Identity };
        var quote = new CharacterCareerContactsQuote(before, after, authority, authority, [], -2, -125m);
        var preview = new CharacterCareerContactsPreview(command, quote, "preview");
        return new(actions, preview, new(command, "command", true));
    }

    internal Task<CareerContactsResolution?> ConfirmCareerContactsAsync(CareerContactsReview review,
        Func<bool> isCurrent, CancellationToken token)
    {
        Calls.Add("confirm");
        ++Confirms;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        Writes.Add(command);
        Current = Current with { Revision = Current.Revision + 1 };
        SavedContact = Contact(command.Request.Change.Identity?.Name ?? "Saved contact");
        if (InterruptAfterSave)
        {
            var pending = new CareerContactsPending(command, "confirmed-digest", true);
            ContactsJournal = pending;
            ActionsReads.Enqueue(() => new(Screen(), pending));
            return Task.FromResult<CareerContactsResolution?>(new(CareerContactsStatus.Pending, Current, pending));
        }
        var receipt = new CharacterCareerContactsReceipt(command, review.Preview.Quote, "command",
            Current.Revision, "payload-after", "previous", "receipt");
        return Task.FromResult<CareerContactsResolution?>(new(CareerContactsStatus.Saved, Current, null, receipt));
    }

    internal Task<bool> CancelCareerContactsReviewAsync(CareerContactsReview review,
        Func<bool> isCurrent, CancellationToken token)
    { Calls.Add("cancel"); ++Cancels; return Task.FromResult(true); }

    internal Task<CareerContactsResolution?> RecoverCareerContactsAsync(CareerContactsActions actions,
        Func<bool> isCurrent, CancellationToken token)
    {
        if (token.IsCancellationRequested || !isCurrent() || !IsCareerContactsScreenCurrent(actions.Screen)
            || actions.Pending is not { } pending) return Task.FromResult<CareerContactsResolution?>(null);
        return RecoverContactsPendingAsync(actions.Screen.Entry, pending);
    }

    internal Task<CareerContactsResolution?> RecoverCareerContactsAsync(CareerContactsRecovery recovery,
        Func<bool> isCurrent, CancellationToken token)
    {
        if (token.IsCancellationRequested || !isCurrent() || !IsCareerSocialEntryCurrent(recovery.Entry)
            || !_contactRecoveries.Remove(recovery)) return Task.FromResult<CareerContactsResolution?>(null);
        return RecoverContactsPendingAsync(recovery.Entry, recovery.Pending);
    }

    private Task<CareerContactsResolution?> RecoverContactsPendingAsync(CareerSocialEntry entry,
        CareerContactsPending pending)
    {
        Calls.Add("recover");
        ++Recoveries;
        CheckedPending = pending;
        if (!pending.Command.ExplicitlyConfirmed)
        {
            ContactsJournal = null;
            return Task.FromResult<CareerContactsResolution?>(new(CareerContactsStatus.NotApplied, entry, null));
        }
        // No receipt is supplied by this fixture: a confirmed command remains unresolved.
        return Task.FromResult<CareerContactsResolution?>(new(CareerContactsStatus.Pending, entry, pending));
    }

}

// Minimal lifecycle/action gate, deliberately not the production NativePageBase/host.
// Uses real MAUI NavigationPage, buttons, entries, labels and Clicked dispatch.
public abstract class NativePageBase(RunnerSessionCoordinator coordinator) : ContentPage
{
    protected RunnerSessionCoordinator Coordinator { get; } = coordinator;
    private long _appearance;
    private bool _visible;
    private bool _busy;
    private CancellationTokenSource? _lifetime;
    internal Task AppearanceRead { get; private set; } = Task.CompletedTask;
    internal Task LastAction { get; private set; } = Task.CompletedTask;
    protected override void OnAppearing()
    {
        base.OnAppearing();
        ++_appearance;
        _visible = true;
        _lifetime = new();
        AppearanceRead = AppearAsync(_appearance, _lifetime.Token);
    }
    private async Task AppearAsync(long appearance, CancellationToken token)
    {
        await PrepareForAppearanceRefreshAsync(token);
        // Match production's generation guard when an old read finishes after a return.
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
    }
    protected override void OnDisappearing()
    {
        _visible = false;
        _lifetime?.Cancel();
        base.OnDisappearing();
    }
    protected long CaptureAppearanceGeneration() => _appearance;
    protected bool IsCurrentAppearanceGeneration(long appearance) => _visible && appearance == _appearance;
    protected Task RunAsync(Func<Task> action)
    {
        if (_busy) return Task.CompletedTask;
        return LastAction = ActAsync(action);
    }
    private async Task ActAsync(Func<Task> action)
    {
        _busy = true;
        try { await action(); if (_visible) Refresh(); }
        finally { _busy = false; }
    }
    protected Task RefreshAfterBackgroundReadAsync(long appearance)
    {
        if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        return Task.CompletedTask;
    }
    internal void NotifyCoordinatorChanged() => Refresh();
    protected virtual Task PrepareForAppearanceRefreshAsync(CancellationToken token) => Task.CompletedTask;
    protected abstract void Refresh();
}

internal static class NativeTheme
{
    internal static readonly Color Signal = Colors.Teal;
    internal static T WithColors<T>(T view, BindableProperty property) where T : View => view;
    internal static readonly Color Muted = Colors.Gray;
    internal static Label Title(string? text) => new() { Text = text };
    internal static Label FieldLabel(string text) => new() { Text = text };
    internal static Label Body(string text, Color? color = null) => new() { Text = text, TextColor = color };
    internal static Button SecondaryButton(string text) => new() { Text = text };
    internal static View Card(View content) => new ContentView { Content = content };
    internal static View TechnicalDetails(View details, string id, Func<bool> current) => details;
}

internal static class PhoneStrings
{
    private static readonly System.Resources.ResourceManager Resources =
        new("Chummer.Android.Resources.Localization.PhoneStrings", typeof(PhoneStrings).Assembly);
    internal static string Get(string key, string fallback) => Resources.GetString(key) ?? fallback;
}
