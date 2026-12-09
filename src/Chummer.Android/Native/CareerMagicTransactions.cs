using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android.Native;

// A platform adapter seam for the existing interaction harness; it contains no rule engine.
public interface ICareerMagicTransactions
{
    CharacterCareerMagicRead? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace);
    CharacterCareerPowerReview ReviewPower(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerPowerCommand command);
    CharacterCareerInitiationQuote? QuoteInitiation(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerInitiationSelection selection);
    CharacterCareerPowerResult CommitPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan);
    CharacterCareerInitiationResult CommitInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan);
    CharacterCareerPowerResult LookupPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan);
    CharacterCareerInitiationResult LookupInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan);
}

public sealed class CareerMagicTransactions(IServiceScopeFactory scopes) : ICareerMagicTransactions
{
    private T InScope<T>(Func<IServiceProvider, T> action)
    {
        using var scope = scopes.CreateScope();
        return action(scope.ServiceProvider);
    }
    public CharacterCareerMagicRead? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        => InScope(p => p.GetRequiredService<ICharacterCareerMagicReader>().Read(owner, workspace));
    public CharacterCareerPowerReview ReviewPower(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerPowerCommand command)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerPowerService>().ReviewDetailed(owner, workspace, command));
    public CharacterCareerInitiationQuote? QuoteInitiation(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerInitiationSelection selection)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerInitiationService>().Read(owner, workspace, selection));
    public CharacterCareerPowerResult CommitPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerPowerService>().Commit(owner, plan));
    public CharacterCareerInitiationResult CommitInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerInitiationService>().Commit(owner, plan));
    public CharacterCareerPowerResult LookupPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerPowerService>().Lookup(owner, plan));
    public CharacterCareerInitiationResult LookupInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        => InScope(p => p.GetRequiredService<OwnerBoundCharacterCareerInitiationService>().Lookup(owner, plan));
}
