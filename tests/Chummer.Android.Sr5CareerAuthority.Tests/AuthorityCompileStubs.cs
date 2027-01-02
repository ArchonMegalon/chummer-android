using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Chummer.Presentation.Overview
{
    public sealed record CareerActiveSkillAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerActiveSkillAdvanceQuote> Skills,
        int OmittedSkillCount);

    public sealed record CareerActiveSkillAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerActiveSkillAdvanceQuote ExpectedSkill,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal);

    public sealed record CareerAttributeAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerAttributeAdvanceQuote> Attributes,
        int OmittedAttributeCount,
        IReadOnlyList<CharacterCareerAttributeAdvanceReceipt> RecoverableReceipts,
        int OmittedReceiptCount);

    public sealed record CareerAttributeAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerAttributeAdvanceQuote ExpectedAttribute,
        string ExpectedLogicalRevision,
        string ExpectedSourceRevision,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal);

    public sealed record CareerKnowledgeSkillAdvanceEditorState(
        CharacterWorkspaceId WorkspaceId,
        long ContentRevision,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceQuote> Skills,
        int OmittedSkillCount,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceReceipt> RecoverableReceipts,
        int OmittedReceiptCount)
    {
        public IReadOnlyList<CharacterCareerKnowledgeSkillLearningChoice> LearningSkills { get; init; } = [];
        public IReadOnlyList<string> CustomLearningCategories { get; init; } = [];
        internal Func<string, string, CharacterCareerKnowledgeSkillLearningChoice?>? NamedLearningQuote { get; init; }
        internal Func<CharacterCareerKnowledgeSkillLearningIntent, CharacterCareerKnowledgeSkillLearningChoice?>? LearningQuote { get; init; }

        public bool TryCreateNamedLearning(string name, string category, out CharacterCareerKnowledgeSkillLearningChoice choice)
        {
            choice = NamedLearningQuote?.Invoke(name, category)!;
            return choice is not null;
        }

        // Re-resolves from this editor's saved XML and source resolver, including cold
        // retained selections absent from the finite catalog-picker choices.
        public bool TryResolveLearning(CharacterCareerKnowledgeSkillLearningIntent intent,
            out CharacterCareerKnowledgeSkillLearningChoice choice)
        {
            choice = LearningQuote is not null ? LearningQuote(intent)!
                : LearningSkills.SingleOrDefault(x => x.Intent == intent)!;
            return choice is not null;
        }

    }

    public sealed record CareerKnowledgeSkillAdvanceRequest(
        CharacterWorkspaceId WorkspaceId,
        long ExpectedContentRevision,
        CharacterCareerKnowledgeSkillAdvanceQuote ExpectedSkill,
        string ExpectedCharacterRevision,
        string ExpectedLogicalRevision,
        string ExpectedSourceRevision,
        string ExpectedRuleDigest,
        bool Confirmed,
        Guid ExpenseId,
        DateTime ExpenseDateLocal)
    {
        public CharacterCareerKnowledgeSkillLearningIntent? LearningIntent { get; init; }
    }


    internal static class DesktopLocalizationCatalog
    {
        public const string DefaultLanguage = "en-us";

        public static string NormalizeOrDefault(string? languageCode)
            => string.Equals(languageCode, DefaultLanguage, StringComparison.OrdinalIgnoreCase)
                ? DefaultLanguage
                : DefaultLanguage;

        public static string GetCurrentLanguage() => DefaultLanguage;

        public static string GetChummer5ExpenseRefundLabel(string languageCode)
            => "Refund";
    }
}

namespace Chummer.Android.Native
{
    public static class Sr5CareerWizardPage
    {
        public static string LaneToken(Sr5CareerWizardLane lane)
            => lane.ToString().ToLowerInvariant();
    }

    internal sealed record RunnerSessionProfileStub(bool Created);
    internal sealed record RunnerSessionRulesStub(string? GameEdition);

    internal sealed class CharacterOverviewState
    {
        public RunnerSessionProfileStub? Profile { get; set; }
        public RunnerSessionRulesStub? Rules { get; set; }
        public CharacterWorkspaceId? WorkspaceId { get; set; }
        public long ContentRevision { get; set; }
        public long SavedRevision { get; set; }
        public bool IsDirty { get; set; }
        public bool IsBusy { get; set; }
        public string? Error { get; set; }
        public OwnerContextStamp? DisplayOwnerContext { get; set; }
        public (OwnerContextStamp? OwnerContext, bool TestOnly) Session { get; set; }
        public object? ConflictState { get; set; }
    }

    // This isolated checkpoint harness has no device-local training store.
    internal sealed class Sr5DowntimeTrainingStore
    {
        internal bool RetainReceipt<TCheckpoint, TReceipt>(string? owner, Func<bool> current, TCheckpoint checkpoint, TReceipt receipt)
            => throw new NotSupportedException();
    }

    internal static class Sr5TrainingReceiptRetention
    {
        internal static Func<bool> Capture(RunnerSessionCoordinator coordinator,
            Func<Sr5DowntimeTrainingStore, string?, Func<bool>, bool> retain)
            => () => throw new NotSupportedException("This fixture cannot acknowledge a device training plan.");
    }

    public sealed partial class RunnerSessionCoordinator
    {
        public event EventHandler? Changed { add { } remove { } }
        internal CharacterOverviewState State { get; } = new();
        internal long RunnerSelectionGeneration { get; set; } = 1;

        // Explicit managed host seams, denied until a fixture supplies both.
        // They do not model Android credential custody or Core persistence.
        internal OwnerContextStamp? PersistenceOwnerContext { get; set; }
        internal bool DamageJournalOwnerLeaseAvailable { get; set; }

        internal bool IsCareerNavigationOwnerCurrent(OwnerContextStamp? owner)
            => owner is { IsValid: true }
                && State.DisplayOwnerContext == owner && State.Session.OwnerContext == owner
                && PersistenceOwnerContext == owner;

        internal bool TryAcquireDamageJournalOwner(OwnerContextStamp? expected,
            CharacterWorkspaceId workspaceId, out IOwnerContextLease? lease)
        {
            lease = null;
            if (expected is not { IsValid: true } stamp
                || !DamageJournalOwnerLeaseAvailable || !IsCareerNavigationOwnerCurrent(expected)
                || State.WorkspaceId != workspaceId || State.IsBusy
                || State.Error is not null || State.ConflictState is not null) return false;
            lease = new SimulatedOwnerLease(stamp);
            return true;
        }

        private sealed class SimulatedOwnerLease(OwnerContextStamp stamp) : IOwnerContextLease
        {
            private readonly int _thread = Environment.CurrentManagedThreadId;
            private bool _disposed;
            public OwnerContextStamp Stamp => !_disposed && _thread == Environment.CurrentManagedThreadId
                ? stamp : throw new InvalidOperationException("The simulated owner lease is inactive on this thread.");
            public void Dispose()
            {
                if (_disposed) return;
                if (_thread != Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException("Release the simulated owner lease on its acquiring thread.");
                _disposed = true;
            }
        }

        // This fixture has no Core store. It cannot grant historical authority.
        internal Task<Func<bool>?> VerifySavedActiveSkillAsync(CharacterWorkspaceId workspace,
            long originalRevision, long displayedRevision, WorkspaceActiveSkillAdvance action,
            CancellationToken token) => Task.FromResult<Func<bool>?>(null);

        public Task SaveAsync() => Task.CompletedTask;

        public Task<Chummer.Presentation.Overview.CareerAttributeAdvanceEditorState?>
            PrepareCareerAttributeAdvanceAsync(CancellationToken cancellationToken)
            => Task.FromResult<Chummer.Presentation.Overview.CareerAttributeAdvanceEditorState?>(null);

        public Task<bool> ApplyCareerAttributeAdvanceAsync(
            Chummer.Presentation.Overview.CareerAttributeAdvanceRequest request,
            CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceEditorState?>
            PrepareCareerKnowledgeSkillAdvanceAsync(CancellationToken cancellationToken)
            => Task.FromResult<Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceEditorState?>(null);

        public Task<bool> ApplyCareerKnowledgeSkillAdvanceAsync(
            Chummer.Presentation.Overview.CareerKnowledgeSkillAdvanceRequest request,
            CancellationToken cancellationToken) => Task.FromResult(false);

        public Task InitializeAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<Chummer.Presentation.Overview.CareerActiveSkillAdvanceEditorState?>
            PrepareCareerActiveSkillAdvanceAsync(CancellationToken cancellationToken)
            => Task.FromResult<Chummer.Presentation.Overview.CareerActiveSkillAdvanceEditorState?>(null);

        public Task<Chummer.Presentation.Overview.CareerKarmaExpenseEditorState?>
            PrepareCareerKarmaExpenseEditAsync(CancellationToken cancellationToken)
            => Task.FromResult<Chummer.Presentation.Overview.CareerKarmaExpenseEditorState?>(null);

        public Task<bool> ApplyCareerActiveSkillAdvanceAsync(
            Chummer.Presentation.Overview.CareerActiveSkillAdvanceRequest request,
            CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    public abstract class NativePageBase : ContentPage
    {
        protected NativePageBase(RunnerSessionCoordinator coordinator)
        {
            Coordinator = coordinator;
        }

        protected RunnerSessionCoordinator Coordinator { get; }

        protected virtual void Refresh()
        {
        }

        // Signature-only seam for the current native page. This lightweight
        // authority harness does not simulate or qualify the MAUI lifecycle.
        protected virtual Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException("Native appearance requires the actual MAUI lifecycle harness.");

        // Modeled appearance only. This is not a native lifecycle assertion.
        private long _appearance = 1;
        public void ModelDeparture() { _appearance++; OnDisappearing(); }
        public async Task ModelAppearance() { await PrepareForAppearanceRefreshAsync(CancellationToken.None); Refresh(); }
        protected long CaptureAppearanceGeneration() => _appearance;
        protected bool IsCurrentAppearanceGeneration(long appearance) => appearance == _appearance;
        public Task LastAction { get; private set; } = Task.CompletedTask;
        public int Alerts { get; private set; }
        protected bool IsPageActionRunning { get; private set; }
        protected virtual void OnPageActionAvailabilityChanged() { }
        protected Task RunAsync(Func<Task> action)
            => IsPageActionRunning ? LastAction : LastAction = RunOnceAsync(action);

        private async Task RunOnceAsync(Func<Task> action)
        {
            IsPageActionRunning = true;
            try
            {
                OnPageActionAvailabilityChanged();
                await action();
            }
            finally
            {
                IsPageActionRunning = false;
                OnPageActionAvailabilityChanged();
            }
        }

        protected new Task DisplayAlertAsync(string title, string message, string cancel)
            { Alerts++; return Task.CompletedTask; }

        protected new Task<bool> DisplayAlertAsync(
            string title,
            string message,
            string accept,
            string cancel)
            => Task.FromResult(false);
    }

    public static class NativeTheme
    {
        internal static bool TechnicalDetailsEnabled { get; set; }
        public static Color Surface { get; } = Colors.Black;
        public static Color Text { get; } = Colors.White;
        public static Color Danger { get; } = Colors.Red;
        public static Color Muted { get; } = Colors.Gray;

        public static T WithColors<T>(T view, params BindableProperty[] properties) where T : BindableObject => view;

        public static View TechnicalDetails(View content, string automationId)
            => new ContentView { Content = content, AutomationId = automationId };
        public static void BindColor(BindableObject view, BindableProperty property, Color color)
            => view.SetValue(property, color);

        public static Label Eyebrow(string text) => new() { Text = text };
        public static Label Title(string text) => new() { Text = text };
        public static Label FieldLabel(string text) => new() { Text = text };
        public static Label Body(string text, Color color) => new() { Text = text, TextColor = color };
        public static Label Metric(string label, string value) => new() { Text = $"{label}: {value}" };
        public static ContentView Card(View content) => new() { Content = content };
        public static Entry TextField(string automationId, string? value, string placeholder = "") => new() { AutomationId = automationId, Text = value, Placeholder = placeholder };
        public static Button PrimaryButton(string text) => new() { Text = text };
        public static Button SecondaryButton(string text) => new() { Text = text };
    }
}

// Signature-only learning contracts copied from the frozen Application source.
// Normal advancement tests do not qualify learning/source resolution.
namespace Chummer.Application.Characters
{
public sealed record CharacterCareerKnowledgeSkillLearningIntent(Guid SkillId, Guid SourceSkillId)
{
    // Null/null preserves the original catalog-picker contract. Typed selections
    // retain both values even when their exact name resolves to a real source row.
    public string? Name { get; init; }
    public string? Category { get; init; }
    public bool MatchesQuote(CharacterCareerKnowledgeSkillAdvanceQuote quote)
        => SkillId != Guid.Empty && quote.Identity.SkillId == SkillId
            && quote.Identity.SourceSkillId == (SourceSkillId == Guid.Empty ? (Guid?)null : SourceSkillId)
            && (Name is null && Category is null ? SourceSkillId != Guid.Empty
                : !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Category)
                    && Name == quote.Name && Category == quote.SkillType && Category == quote.SkillCategory);
}

public sealed record CharacterCareerKnowledgeSkillLearningChoice(
    CharacterCareerKnowledgeSkillLearningIntent Intent,
    CharacterCareerKnowledgeSkillAdvanceQuote Quote);

}
