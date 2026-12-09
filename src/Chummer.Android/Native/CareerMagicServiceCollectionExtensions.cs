using Chummer.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chummer.Android.Native;

public static class CareerMagicServiceCollectionExtensions
{
    public static IServiceCollection AddAndroidCareerMagic(this IServiceCollection services, string stateDirectory)
    {
        // Core owns the evaluated reader, campaign-denying authority and typed services.
        services.AddCharacterCareerMagic();
        services.AddCharacterCareerInitiation();
        // The singleton platform adapter creates an operation scope for Core's scoped
        // initiation service; the singleton coordinator never captures that service.
        services.TryAddSingleton<ICareerMagicTransactions, CareerMagicTransactions>();
        services.TryAddSingleton(new CareerMagicPendingStore(Path.Combine(stateDirectory, "career-magic")));
        return services;
    }
}
