using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed record Sr5CareerSpecializationApplyObservation(
    CareerSkillSpecializationEditorState Editor,
    CharacterCareerSkillSpecializationQuote Quote,
    long SavedContentRevision);

public interface ISr5CareerSpecializationPresenter
{
    Sr5CareerRunnerBinding Binding { get; }

    Task<CareerSkillSpecializationEditorState?> LoadAsync(CancellationToken cancellationToken);

    Task<CharacterCareerSkillSpecializationQuote?> QuoteAsync(
        CareerSkillSpecializationQuoteRequest request,
        CancellationToken cancellationToken);

    Task<Sr5CareerSpecializationApplyObservation?> ApplyAndSaveAsync(
        CareerSkillSpecializationRequest request,
        CancellationToken cancellationToken);
}

internal sealed class RunnerSessionSr5CareerSpecializationPresenter(
    RunnerSessionCoordinator coordinator) : ISr5CareerSpecializationPresenter
{
    public Sr5CareerRunnerBinding Binding => new(
        coordinator.State.Profile?.Created == true,
        coordinator.State.Rules?.GameEdition,
        coordinator.State.WorkspaceId,
        coordinator.State.ContentRevision,
        coordinator.State.SavedRevision,
        coordinator.State.IsDirty,
        coordinator.State.Error);

    public Task<CareerSkillSpecializationEditorState?> LoadAsync(CancellationToken cancellationToken)
        => coordinator.PrepareCareerSkillSpecializationAsync(cancellationToken);

    public Task<CharacterCareerSkillSpecializationQuote?> QuoteAsync(
        CareerSkillSpecializationQuoteRequest request,
        CancellationToken cancellationToken)
        => coordinator.PrepareCareerSkillSpecializationQuoteAsync(request, cancellationToken);

    public Task<Sr5CareerSpecializationApplyObservation?> ApplyAndSaveAsync(
        CareerSkillSpecializationRequest request,
        CancellationToken cancellationToken)
        => coordinator.ApplyCareerSkillSpecializationAsync(request, cancellationToken);
}

public sealed class Sr5CareerSpecializationCoordinator(
    ISr5CareerSpecializationPresenter presenter,
    ISr5CareerCheckpointOwnerAuthority ownerAuthority)
{

    public async Task<CareerSkillSpecializationEditorState?> PrepareAsync(
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ownerAuthority);
        Sr5CareerRunnerGuard.RequireCreated(presenter.Binding);
        CareerSkillSpecializationEditorState? editor =
            await presenter.LoadAsync(cancellationToken).ConfigureAwait(false);
        Sr5CareerRunnerBinding after = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(after);
        if (editor is not null
            && (after.WorkspaceId != editor.WorkspaceId
                || after.ContentRevision != editor.ContentRevision))
        {
            throw new InvalidOperationException(
                "The SR5 runner changed while specialization choices were loading.");
        }
        return editor;
    }

    public async Task<CharacterCareerSkillSpecializationQuote?> QuoteAsync(
        CareerSkillSpecializationEditorState editor,
        CharacterCareerSkillIdentity identity,
        CharacterCareerSkillSpecializationSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(ownerAuthority);
        Sr5CareerRunnerGuard.RequireCreated(presenter.Binding);
        if (presenter.Binding.WorkspaceId != editor.WorkspaceId
            || presenter.Binding.ContentRevision != editor.ContentRevision)
        {
            throw new InvalidOperationException(
                "The runner changed before the specialization could be quoted.");
        }
        CharacterCareerSkillSpecializationQuote? quote = await presenter.QuoteAsync(
            new CareerSkillSpecializationQuoteRequest(
                editor.WorkspaceId,
                editor.ContentRevision,
                identity,
                selection),
            cancellationToken).ConfigureAwait(false);
        Sr5CareerRunnerBinding after = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(after);
        if (quote is not null
            && (after.WorkspaceId != editor.WorkspaceId
                || after.ContentRevision != editor.ContentRevision
                || !CharacterCareerSkillSpecializationRules.IsCoherent(quote)))
        {
            throw new InvalidOperationException(
                "The specialization quote is stale or incoherent under the current runner revision.");
        }
        return quote;
    }

    public async Task<Sr5CareerSpecializationApplyResult> ApplyAsync(
        Sr5CareerSpecializationDraft draft,
        Sr5CareerSpecializationCheckpoint applyingCheckpoint,
        Sr5CareerSpecializationCheckpointStore store,
        CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        throw new InvalidOperationException("This earlier review cannot be submitted. Abandon it explicitly and review a new purchase.");
    }

    public async Task<Sr5CareerSpecializationResolution> ResolveAsync(
        Sr5CareerSpecializationCheckpoint checkpoint,
        CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        ArgumentNullException.ThrowIfNull(checkpoint);
        return new(Sr5CareerSpecializationRecoveryStatus.OutcomeUnknown, null,
            "This earlier purchase has no durable Core receipt. Its original record must remain protected.", string.Empty);
    }

    // Legacy process signatures are not durable authority, even in this process.
    internal static bool VerifiesReceipt(Sr5CareerSpecializationDraft draft, Sr5CareerSpecializationReceipt receipt) => false;
    internal static bool VerifiesResolution(Sr5CareerSpecializationCheckpoint checkpoint, Sr5CareerSpecializationResolution resolution) => false;
}
