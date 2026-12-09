using System.Collections.Concurrent;
using Chummer.Android.Platform;
using Microsoft.Extensions.DependencyInjection;

internal static class Program
{
    private static async Task Main()
    {
        await RuntimePreparationLeavesTheUiContextAsync();
        await RuntimePreparationFailureIsRetainedAsync();
        await RuntimePreparationDisposalIsFencedAsync();
        Console.WriteLine("Android startup preparation tests passed: 3");
    }

    private static async Task RuntimePreparationLeavesTheUiContextAsync()
    {
        using var ui = new SingleThreadSynchronizationContext();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0, preparationThread = 0;
        SynchronizationContext? preparationContext = ui;
        using var startup = new AndroidStartupServices(() =>
        {
            Interlocked.Increment(ref calls);
            preparationThread = Environment.CurrentManagedThreadId;
            preparationContext = SynchronizationContext.Current;
            entered.SetResult();
            Require(release.Wait(TimeSpan.FromSeconds(5)), "Startup preparation was not released.");
            return new ServiceCollection().AddTransient(_ => new StartupThreadProbe()).BuildServiceProvider();
        });
        IServiceProvider composite = new AndroidStartupServiceProviderFactory(startup)
            .CreateServiceProvider(new ServiceCollection().AddSingleton("host-available"));
        try
        {
            await ui.InvokeAsync(async () =>
            {
                int uiThread = Environment.CurrentManagedThreadId;
                Task<IServiceProvider> first = startup.Ready;
                await entered.Task;
                Require(!first.IsCompleted, "Startup preparation blocked the caller.");
                Require(ReferenceEquals(first, startup.Ready) && calls == 1, "Startup preparation ran twice.");
                Require(preparationThread != uiThread && preparationContext is null,
                    "Runtime preparation inherited the main/UI context.");
                Require(composite.GetService<StartupThreadProbe>() is null,
                    "Unprepared runtime was exposed.");
                Require(composite.GetRequiredService<string>() == "host-available", "MAUI host was unavailable.");
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                try { await first.WaitAsync(cancelled.Token); throw new Exception("Cancelled wait succeeded."); }
                catch (OperationCanceledException) { }
                release.Set();
                await first;
                Require(Environment.CurrentManagedThreadId == uiThread, "Startup caller did not resume on UI.");
                Require(composite.GetRequiredService<StartupThreadProbe>().Thread == uiThread,
                    "Runtime service/view construction was eagerly moved to the preparation thread.");
                using (IServiceScope scope = composite.CreateScope())
                {
                    IServiceProvider scoped = scope.ServiceProvider.GetRequiredService<IServiceProvider>();
                    Require(scoped.GetRequiredService<StartupThreadProbe>().Thread == uiThread,
                        "MAUI window scope lost access to the prepared runtime.");
                    Require(scoped.GetRequiredService<string>() == "host-available", "Window scope lost the host.");
                }
                Require(composite.GetRequiredService<StartupThreadProbe>() is not null,
                    "Disposing an Activity scope retired the shared runtime.");
                Require(calls == 1, "A cancelled caller restarted preparation.");
            });
        }
        finally { release.Set(); ((IDisposable)composite).Dispose(); }
    }

    private static async Task RuntimePreparationFailureIsRetainedAsync()
    {
        int calls = 0;
        var failure = new InvalidDataException("Synthetic content failure");
        using var startup = new AndroidStartupServices(() => { calls++; throw failure; });
        Task<IServiceProvider> first = startup.Ready;
        for (int i = 0; i < 2; i++)
        {
            try { await startup.Ready; throw new Exception("Invalid content was accepted."); }
            catch (InvalidDataException error) { Require(ReferenceEquals(error, failure), "Startup failure changed."); }
        }
        Require(ReferenceEquals(first, startup.Ready) && calls == 1, "Failed preparation was replayed.");
        Require(startup.GetService(typeof(StartupThreadProbe)) is null, "Failed runtime became available.");
    }

    private static async Task RuntimePreparationDisposalIsFencedAsync()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new StartupDisposalProbe();
        var startup = new AndroidStartupServices(() =>
        {
            entered.SetResult();
            Require(release.Wait(TimeSpan.FromSeconds(5)), "Disposal test was not released.");
            return provider;
        });
        Task<IServiceProvider> ready = startup.Ready;
        try
        {
            await entered.Task;
            startup.Dispose();
            release.Set();
            try { await ready; throw new Exception("Disposed startup was published."); }
            catch (ObjectDisposedException) { }
            Require(provider.Disposed, "Retired runtime was leaked.");
            Require(startup.GetService(typeof(StartupThreadProbe)) is null, "Retired runtime was exposed.");
        }
        finally { release.Set(); startup.Dispose(); }
    }

    private sealed class StartupThreadProbe { public int Thread { get; } = Environment.CurrentManagedThreadId; }
    private sealed class StartupDisposalProbe : IServiceProvider, IDisposable
    {
        public bool Disposed { get; private set; }
        public object? GetService(Type type) => null;
        public void Dispose() => Disposed = true;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly ManualResetEventSlim _started = new();
        private readonly Thread _thread;

        public SingleThreadSynchronizationContext()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "document-provider-ui-test"
            };
            _thread.Start();
            Require(_started.Wait(TimeSpan.FromSeconds(5)), "The simulated MAUI UI thread did not start.");
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            _queue.Add((callback, state));
        }

        public Task InvokeAsync(Func<Task> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(
                async _ =>
                {
                    try
                    {
                        await action();
                        completion.TrySetResult(true);
                    }
                    catch (Exception exception)
                    {
                        completion.TrySetException(exception);
                    }
                },
                null);
            return completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            Require(_thread.Join(TimeSpan.FromSeconds(5)), "The simulated MAUI UI thread did not stop.");
            _started.Dispose();
            _queue.Dispose();
        }

        private void Run()
        {
            SynchronizationContext.SetSynchronizationContext(this);
            _started.Set();
            foreach ((SendOrPostCallback callback, object? state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }
}
