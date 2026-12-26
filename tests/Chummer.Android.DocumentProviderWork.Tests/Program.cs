using System.Collections.Concurrent;
using Chummer.Android.Native;
using Chummer.Android.Platform;

internal static class Program
{
    private const int CharacterImportLimit = 8 * 1024 * 1024;

    private static async Task Main()
    {
        ImageDecodeRequiresPremultiplicationOnlyForAlpha();
        await ProviderWorkLeavesAndReturnsToTheUiContextAsync();
        await AccountStartupWorkLeavesTheUiContextAsync();
        await CancellationReachesProviderWorkAndRunsCleanupAsync();
        await PreCancelledWorkNeverTouchesTheProviderAsync();
        await DocumentRequestOwnerAndCancellationAreScopedAsync();
        await CharacterReadsPreserveBytesWithinTheLimitAsync();
        await CharacterReadsRejectOversizeAfterOneProbeAsync();
        await JavaProviderFailuresAreTranslatedOnlyForCharacterImportsAsync();
        await ManagedProviderFailuresRemainUnchangedAsync();
        await CharacterReadCancellationDisposesTheStreamAsync();
        await PreCancelledCharacterReadDoesNotTouchTheStreamAsync();
        Console.WriteLine("Android document-provider boundary tests passed: 12");
    }

    private static async Task CharacterReadsPreserveBytesWithinTheLimitAsync()
    {
        Require(AndroidCharacterDocumentReader.MaxDocumentBytes == CharacterImportLimit,
            "The character import limit changed from 8 MiB.");
        foreach (int length in new[] { 0, 70_003, CharacterImportLimit })
        {
            // A non-seekable provider returns short chunks; Length is unavailable.
            var source = new ProviderReadStream(length, maximumChunk: 10_007);
            AndroidDocument document = await PickDocumentAsync(_ => source)
                ?? throw new InvalidOperationException("The selected document was lost.");
            Require(document.Content.Length == length, "The character read changed the byte count.");
            for (int index = 0; index < length; index++)
                if (document.Content[index] != ProviderReadStream.ByteAt(index))
                    throw new InvalidOperationException($"The character read changed byte {index}.");
            Require(source.BytesRead == length && source.ReadCalls > 0,
                "The character read did not consume the provider to EOF.");
            Require(source.MaximumRequestedBytes <= 32 * 1024,
                "The character reader requested an unbounded provider chunk.");
            Require(source.IsDisposed, "A successful import leaked its provider stream.");
            if (length == CharacterImportLimit)
                Require(source.LastRequestedBytes == 1, "An exact-limit file did not get a one-byte EOF probe.");
        }
    }

    private static async Task CharacterReadsRejectOversizeAfterOneProbeAsync()
    {
        // Supply a longer tail so a whole extra provider chunk would be observable.
        var source = new ProviderReadStream(CharacterImportLimit + 64 * 1024);
        await RequireThrowsAsync<AndroidCharacterDocumentTooLargeException>(PickDocumentAsync(_ => source));
        Require(source.BytesRead == CharacterImportLimit + 1,
            "The character reader consumed more than the limit plus one probe byte.");
        Require(source.LastRequestedBytes == 1, "The oversize probe requested more than one byte.");
        Require(source.MaximumRequestedBytes <= 32 * 1024,
            "The oversize read requested an unbounded provider chunk.");
        Require(source.IsDisposed, "An oversize import leaked its provider stream.");
    }

    private static async Task JavaProviderFailuresAreTranslatedOnlyForCharacterImportsAsync()
    {
        foreach (Exception providerError in new Exception[]
                 { new Java.IO.IOException(), new Java.Lang.SecurityException() })
        foreach (bool portable in new[] { false, true })
        foreach (bool failOnOpen in new[] { false, true })
        {
            var source = new ProviderReadStream(1) { ReadFailure = providerError };
            Task<AndroidDocument?> work = PickDocumentAsync(
                _ => failOnOpen ? throw providerError : source, portable);
            if (portable)
            {
                Exception actual = await RequireThrowsAsync<Exception>(work);
                Require(ReferenceEquals(actual, providerError),
                    "A portable import changed its provider exception.");
            }
            else
            {
                IOException actual = await RequireThrowsAsync<IOException>(work);
                Require(actual.GetType() == typeof(IOException)
                    && ReferenceEquals(actual.InnerException, providerError),
                    "A character import did not translate and retain its Java provider exception.");
            }

            Require(source.IsDisposed == !failOnOpen,
                "A failed provider read leaked its stream or disposed an unopened stream.");
        }
    }

    private static async Task ManagedProviderFailuresRemainUnchangedAsync()
    {
        foreach (Exception providerError in new Exception[]
                 { new IOException("Provider read failed."), new InvalidDataException("Invalid provider data.") })
        {
            var source = new ProviderReadStream(1) { ReadFailure = providerError };
            Exception actual = await RequireThrowsAsync<Exception>(PickDocumentAsync(_ => source));
            Require(ReferenceEquals(actual, providerError), "A managed provider exception was replaced.");
            Require(source.IsDisposed, "A managed provider failure leaked its stream.");
        }
    }

    private static async Task CharacterReadCancellationDisposesTheStreamAsync()
    {
        // Include EOF: a provider may ignore cancellation and return zero instead.
        foreach (int length in new[] { 0, 17 })
        {
            using var cancellation = new CancellationTokenSource();
            var source = new ProviderReadStream(length)
            {
                BeforeRead = async _ =>
                {
                    await Task.Yield();
                    cancellation.Cancel();
                }
            };
            await RequireCancelledAsync(
                PickDocumentAsync(_ => source, cancellationToken: cancellation.Token), cancellation.Token);
            Require(source.ReadCalls == 1 && source.BytesRead == length,
                "Cancellation did not stop after the provider's first result.");
            Require(source.ObservedToken == cancellation.Token, "The provider received the wrong cancellation token.");
            Require(source.IsDisposed, "A canceled character import leaked its provider stream.");
        }

        using var providerCancellation = new CancellationTokenSource();
        var providerError = new OperationCanceledException(providerCancellation.Token);
        var throwingSource = new ProviderReadStream(1)
        {
            BeforeRead = _ =>
            {
                providerCancellation.Cancel();
                return ValueTask.CompletedTask;
            },
            ReadFailure = providerError
        };
        OperationCanceledException actual = await RequireThrowsAsync<OperationCanceledException>(
            PickDocumentAsync(_ => throwingSource, cancellationToken: providerCancellation.Token));
        Require(ReferenceEquals(actual, providerError) && actual.CancellationToken == providerCancellation.Token,
            "A provider cancellation was translated or lost its token.");
        Require(throwingSource.IsDisposed, "A provider-thrown cancellation leaked its stream.");
    }

    private static async Task PreCancelledCharacterReadDoesNotTouchTheStreamAsync()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var source = new ProviderReadStream(1);
        await RequireCancelledAsync(
            AndroidCharacterDocumentReader.ReadAsync(source, cancellation.Token), cancellation.Token);
        Require(source.ReadCalls == 0, "A pre-canceled character read touched its provider stream.");
    }

    private static async Task<AndroidDocument?> PickDocumentAsync(
        Func<Android.Net.Uri, Stream?> openInputStream,
        bool portable = false,
        CancellationToken cancellationToken = default)
    {
        Android.App.Activity? previousActivity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
        var activity = new Android.App.Activity
        {
            ContentResolver = new Android.Content.ContentResolver { OpenInputStreamHandler = openInputStream }
        };
        Microsoft.Maui.ApplicationModel.Platform.CurrentActivity = activity;
        try
        {
            var service = new AndroidDocumentService();
            Task<AndroidDocument?> work = portable
                ? service.OpenPortableRunnerAsync(cancellationToken)
                : service.OpenAsync(cancellationToken);
            DocumentIntentBroker.Complete(
                activity, DocumentIntentBroker.OpenRequestCode, Android.App.Result.Ok, new Android.Net.Uri());
            return await work.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            DocumentIntentBroker.Cancel(activity);
            Microsoft.Maui.ApplicationModel.Platform.CurrentActivity = previousActivity;
        }
    }

    private sealed class ProviderReadStream(int length, int maximumChunk = int.MaxValue) : Stream
    {
        public Exception? ReadFailure { get; init; }
        public Func<CancellationToken, ValueTask>? BeforeRead { get; init; }
        public int BytesRead { get; private set; }
        public int ReadCalls { get; private set; }
        public int LastRequestedBytes { get; private set; }
        public int MaximumRequestedBytes { get; private set; }
        public CancellationToken ObservedToken { get; private set; }
        public bool IsDisposed { get; private set; }

        public static byte ByteAt(int position) => (byte)(position % 251);

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Require(!IsDisposed, "The provider stream was read after disposal.");
            ReadCalls++;
            LastRequestedBytes = buffer.Length;
            MaximumRequestedBytes = Math.Max(MaximumRequestedBytes, buffer.Length);
            ObservedToken = cancellationToken;
            if (BeforeRead is not null)
                await BeforeRead(cancellationToken);
            if (ReadFailure is not null)
                throw ReadFailure;

            // Deliberately ignore cancellation to exercise the production post-read check.
            int count = Math.Min(Math.Min(buffer.Length, maximumChunk), length - BytesRead);
            for (int index = 0; index < count; index++)
                buffer.Span[index] = ByteAt(BytesRead + index);
            BytesRead += count;
            return count;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }

        public override bool CanRead => !IsDisposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task<TException> RequireThrowsAsync<TException>(Task task)
        where TException : Exception
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TException exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private static void ImageDecodeRequiresPremultiplicationOnlyForAlpha()
    {
        // Execute the production guard against controlled Android decoder results.
        // A real opaque Bitmap has HasAlpha=false and IsPremultiplied=false,
        // even when decoded with InPremultiplied=true.
        var decode = typeof(AndroidImageDocumentService).GetMethod(
            "DecodeAndValidate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        object? Decode() => decode.Invoke(null,
            System.Reflection.BindingFlags.DoNotWrapExceptions, null, [new byte[] { 1 }], null);
        try
        {
            Android.Graphics.BitmapFactory.DecodedBitmap = new()
                { HasAlpha = false, IsPremultiplied = false };
            Require(Decode() is ValueTuple<int, int, string> result
                && result == (1, 1, "image/png"), "Opaque decoded pixels were rejected.");

            Android.Graphics.BitmapFactory.DecodedBitmap = new()
                { HasAlpha = true, IsPremultiplied = true };
            Require(Decode() is not null, "Premultiplied transparent pixels were rejected.");

            Android.Graphics.BitmapFactory.DecodedBitmap = new()
                { HasAlpha = true, IsPremultiplied = false };
            RequireThrows<InvalidDataException>(() => Decode());
            Android.Graphics.BitmapFactory.DecodedBitmap = null;
            RequireThrows<InvalidDataException>(() => Decode());
        }
        finally
        {
            Android.Graphics.BitmapFactory.DecodedBitmap = new();
        }
    }

    private static async Task AccountStartupWorkLeavesTheUiContextAsync()
    {
        using var ui = new SingleThreadSynchronizationContext();
        await ui.InvokeAsync(async () =>
        {
            int uiThreadId = Environment.CurrentManagedThreadId;
            int workerThreadId = -1;
            SynchronizationContext? workerContext = SynchronizationContext.Current;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Task work = AccountStartupWorkScheduler.RunAsync(
                async cancellationToken =>
                {
                    workerThreadId = Environment.CurrentManagedThreadId;
                    workerContext = SynchronizationContext.Current;
                    entered.TrySetResult(true);
                    await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                },
                CancellationToken.None);

            await entered.Task;
            Require(!work.IsCompleted, "Account startup waited for remote recovery before returning control to the UI.");
            Require(workerThreadId != uiThreadId, "Account startup entered on the simulated MAUI UI thread.");
            Require(workerContext is null, "Account startup inherited the simulated MAUI SynchronizationContext.");
            release.TrySetResult(true);
            await work;
            Require(
                Environment.CurrentManagedThreadId == uiThreadId
                && ReferenceEquals(SynchronizationContext.Current, ui),
                "The account-startup caller did not resume on its original UI synchronization context.");
        });
    }

    private static async Task ProviderWorkLeavesAndReturnsToTheUiContextAsync()
    {
        using var ui = new SingleThreadSynchronizationContext();
        await ui.InvokeAsync(async () =>
        {
            int uiThreadId = Environment.CurrentManagedThreadId;
            SynchronizationContext? uiContext = SynchronizationContext.Current;
            int workerEntryThreadId = -1;
            int workerContinuationThreadId = -1;
            SynchronizationContext? workerEntryContext = uiContext;
            SynchronizationContext? workerContinuationContext = uiContext;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<int> work = DocumentProviderWorkScheduler.RunAsync(
                async cancellationToken =>
                {
                    workerEntryThreadId = Environment.CurrentManagedThreadId;
                    workerEntryContext = SynchronizationContext.Current;
                    entered.TrySetResult(true);
                    await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    workerContinuationThreadId = Environment.CurrentManagedThreadId;
                    workerContinuationContext = SynchronizationContext.Current;
                    return 17;
                },
                CancellationToken.None);

            await entered.Task;
            Require(!work.IsCompleted, "Provider work did not remain asynchronous while its worker was blocked.");
            Require(workerEntryThreadId != uiThreadId, "Provider work entered on the simulated MAUI UI thread.");
            Require(workerEntryContext is null, "Provider work inherited the simulated MAUI SynchronizationContext.");

            release.TrySetResult(true);
            int result = await work;
            Require(result == 17, "Provider work lost its result across the worker boundary.");
            Require(workerContinuationThreadId != uiThreadId, "Provider work resumed on the simulated MAUI UI thread.");
            Require(workerContinuationContext is null, "Provider work recaptured the simulated MAUI SynchronizationContext.");
            Require(
                Environment.CurrentManagedThreadId == uiThreadId
                && ReferenceEquals(SynchronizationContext.Current, uiContext),
                "The caller did not resume on its original UI synchronization context.");
        });
    }

    private static async Task CancellationReachesProviderWorkAndRunsCleanupAsync()
    {
        using var ui = new SingleThreadSynchronizationContext();
        using var cancellation = new CancellationTokenSource();
        await ui.InvokeAsync(async () =>
        {
            int uiThreadId = Environment.CurrentManagedThreadId;
            CancellationToken observedToken = default;
            int cleanupThreadId = -1;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cleaned = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Task work = DocumentProviderWorkScheduler.RunAsync(
                async cancellationToken =>
                {
                    observedToken = cancellationToken;
                    entered.TrySetResult(true);
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        cleanupThreadId = Environment.CurrentManagedThreadId;
                        cleaned.TrySetResult(true);
                    }
                },
                cancellation.Token);

            await entered.Task;
            cancellation.Cancel();
            await RequireCancelledAsync(work, cancellation.Token);
            await cleaned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(observedToken == cancellation.Token, "Provider work did not receive the caller's cancellation token.");
            Require(cleanupThreadId != uiThreadId, "Cancelled provider cleanup ran on the simulated MAUI UI thread.");
        });
    }

    private static async Task PreCancelledWorkNeverTouchesTheProviderAsync()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        int calls = 0;
        Task work = DocumentProviderWorkScheduler.RunAsync(
            _ =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            },
            cancellation.Token);

        await RequireCancelledAsync(work, cancellation.Token);
        Require(calls == 0, "Pre-cancelled work still touched the document provider.");
    }

    private static async Task DocumentRequestOwnerAndCancellationAreScopedAsync()
    {
        var firstActivity = new Android.App.Activity();
        var secondActivity = new Android.App.Activity();
        var intent = new Android.Content.Intent(Android.Content.Intent.ActionOpenDocument);
        using var firstCancellation = new CancellationTokenSource();
        using var preCancellation = new CancellationTokenSource();
        preCancellation.Cancel();
        Require(
            await DocumentIntentBroker.LaunchAsync(
                firstActivity,
                intent,
                DocumentIntentBroker.OpenRequestCode,
                preCancellation.Token) is null,
            "A pre-canceled picker did not return without reserving a callback slot.");

        Task<Android.Net.Uri?> first = DocumentIntentBroker.LaunchAsync(
            firstActivity,
            intent,
            DocumentIntentBroker.OpenRequestCode,
            firstCancellation.Token);
        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Canceled,
            null);

        Task<Android.Net.Uri?> second = DocumentIntentBroker.LaunchAsync(
            secondActivity,
            intent,
            DocumentIntentBroker.OpenRequestCode,
            CancellationToken.None);
        firstCancellation.Cancel();
        DocumentIntentBroker.Cancel(firstActivity);
        await Task.Yield();
        Require(!second.IsCompleted, "A stale picker cancellation consumed the newer activity's request.");

        var selected = new Android.Net.Uri();
        var retiredSelection = new Android.Net.Uri();
        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Ok,
            retiredSelection);
        Require(!second.IsCompleted, "A late selection from the prior activity completed the newer activity's request.");
        DocumentIntentBroker.Complete(
            secondActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Ok,
            selected);
        Require(await first is null, "The completed first picker did not retain its cancellation result.");
        Require(ReferenceEquals(await second, selected), "The active picker lost its selected document URI.");

        using var sameOwnerCancellation = new CancellationTokenSource();
        Task<Android.Net.Uri?> retired = DocumentIntentBroker.LaunchAsync(
            firstActivity,
            intent,
            DocumentIntentBroker.OpenRequestCode,
            sameOwnerCancellation.Token);
        sameOwnerCancellation.Cancel();
        Require(await retired is null, "A canceled launched picker did not release its caller.");
        RequireThrows<InvalidOperationException>(() => DocumentIntentBroker.LaunchAsync(
            firstActivity,
            intent,
            DocumentIntentBroker.OpenRequestCode,
            CancellationToken.None));

        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Ok,
            retiredSelection);
        Require(await retired is null, "A late selection changed the canceled picker's result.");
        Task<Android.Net.Uri?> successor = DocumentIntentBroker.LaunchAsync(
            firstActivity,
            intent,
            DocumentIntentBroker.CreateRequestCode,
            CancellationToken.None);
        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Ok,
            retiredSelection);
        Require(!successor.IsCompleted, "A callback with the retired request code completed its successor.");
        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.OpenRequestCode,
            Android.App.Result.Canceled,
            null);
        Require(!successor.IsCompleted, "A cancellation callback with the retired request code completed its successor.");
        DocumentIntentBroker.Complete(
            firstActivity,
            DocumentIntentBroker.CreateRequestCode,
            Android.App.Result.Ok,
            selected);
        Require(ReferenceEquals(await successor, selected), "The exact successor callback was not retained.");
    }

    private static async Task RequireCancelledAsync(Task task, CancellationToken expectedToken)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            throw new InvalidOperationException("Expected document-provider work to be cancelled.");
        }
        catch (OperationCanceledException exception)
        {
            Require(exception.CancellationToken == expectedToken, "Cancellation lost the caller's token identity.");
        }
    }

    private static void RequireThrows<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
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
