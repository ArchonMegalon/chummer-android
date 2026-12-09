using Microsoft.Extensions.DependencyInjection;

namespace Chummer.Android.Platform;

/// <summary>
/// Prepares the local runtime once, away from Android's application/Activity callbacks.
/// No caller synchronously waits for it. Pages and native callbacks await readiness
/// before resolving runtime services; the MAUI host remains available throughout.
/// </summary>
public sealed class AndroidStartupServices : IDisposable
{
    private readonly Lazy<Task<IServiceProvider>> _ready;
    private readonly object _gate = new();
    private IServiceProvider? _services;
    private bool _disposed;

    public AndroidStartupServices(Func<IServiceProvider> prepare)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        _ready = new(() => Task.Run(() =>
        {
            IServiceProvider services = prepare();
            lock (_gate)
            {
                if (!_disposed)
                {
                    _services = services;
                    return services;
                }
            }
            (services as IDisposable)?.Dispose();
            throw new ObjectDisposedException(nameof(AndroidStartupServices));
        }), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public Task<IServiceProvider> Ready
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _ready.Value;
            }
        }
    }

    // Platform lookups before readiness fail closed instead of blocking the looper.
    internal object? GetService(Type type)
    {
        IServiceProvider? services;
        lock (_gate) services = _services;
        return services?.GetService(type);
    }

    public void Dispose()
    {
        IServiceProvider? services;
        lock (_gate)
        {
            _disposed = true;
            services = _services;
            _services = null;
        }
        (services as IDisposable)?.Dispose();
    }
}

internal sealed class AndroidStartupServiceProviderFactory(AndroidStartupServices startup)
    : IServiceProviderFactory<IServiceCollection>
{
    public IServiceCollection CreateBuilder(IServiceCollection services) => services;

    public IServiceProvider CreateServiceProvider(IServiceCollection services)
        => new Provider(services.BuildServiceProvider(), startup, ownsStartup: true);

    private sealed class Provider(IServiceProvider host, AndroidStartupServices startup, bool ownsStartup)
        : IServiceProvider, IServiceScopeFactory, IDisposable
    {
        public object? GetService(Type type)
            => type == typeof(IServiceProvider) || type == typeof(IServiceScopeFactory)
                ? this : host.GetService(type) ?? startup.GetService(type);

        // MAUI creates application/window scopes. Keep runtime lookup in those
        // scopes without giving an Activity ownership of the process-wide runtime.
        public IServiceScope CreateScope() => new Scope(host.CreateScope(), startup);

        public void Dispose()
        {
            if (ownsStartup) startup.Dispose();
            (host as IDisposable)?.Dispose();
        }
    }

    private sealed class Scope(IServiceScope host, AndroidStartupServices startup) : IServiceScope
    {
        public IServiceProvider ServiceProvider { get; } = new Provider(host.ServiceProvider, startup, ownsStartup: false);
        public void Dispose() => host.Dispose();
    }
}
