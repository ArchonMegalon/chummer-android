using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

internal sealed class AndroidAccountLinkHttpTransport : IDisposable
{
    private sealed record StarterHint(string Languages, long ObservedAt);
    private StarterHint? _starterHint;
    internal string? StarterLanguages => Volatile.Read(ref _starterHint) is { } hint
        && Stopwatch.GetElapsedTime(hint.ObservedAt) < TimeSpan.FromHours(1) ? hint.Languages : null;

    internal static string? ReadStarterLanguages(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("Chummer-Starter-Languages", out var values)) return null;
        using var e = values.GetEnumerator();
        if (!e.MoveNext() || e.Current is not { Length: > 0 and <= 24 } value || e.MoveNext()) return null;
        string[] codes = value.Split(' ');
        return codes.Length <= 6 && codes.All(code => code.Length is 2 or 3 && code.All(c => c is >= 'a' and <= 'z'))
            ? value : null;
    }

    // Preserve a typed, credential-free interruption after redacting the handler
    // exception. Callers still decide whether an operation was read-only; this
    // marker never authorizes replay of a possibly committed request.
    internal sealed class InterruptedException : HttpRequestException
    {
        internal InterruptedException(bool readingBody)
            : base(readingBody ? "Chummer account response timed out."
                : "Chummer account request timed out.") { }
    }

    internal const long MaxResponseBodyBytes = 16L * 1024 * 1024;
    internal const int MaxContinuationRequestBodyBytes = 768 * 1024;
    internal static readonly Uri TrustedOrigin = new("https://chummer.run/");
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    // Finish performs full Core preparation/replay and quality calculations,
    // including on status reads. Use its existing bounded protocol window for
    // these exact routes. Headers and body share one budget; cancellation and
    // uncertain-outcome reconciliation still prohibit an automatic retry.
    internal static readonly TimeSpan CompletionRequestTimeout =
        TimeSpan.FromSeconds(CompletionRoundLimits.MaximumSupportedSeconds);
    // Scene creation is not a status lookup: Hub durably admits the request
    // before a bounded 120-second local renderer handoff. Live traces show
    // replay admission alone taking up to 16.5 seconds. Leave one minute for
    // admission/disclosure around that handoff, not another request attempt.
    internal static readonly TimeSpan OriginSceneRequestTimeout = TimeSpan.FromMinutes(3);
    // The authenticated image read includes durable replay admission, fresh
    // disclosure checks and a separately bounded 15-second media read. The
    // live third-scene download was canceled inside media-read after admission
    // consumed most of the ordinary 20-second budget. Keep this exact route
    // bounded to one minute; this neither retries nor creates another image.
    internal static readonly TimeSpan OriginSceneReadTimeout = TimeSpan.FromMinutes(1);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 64,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private static readonly ConditionalWeakTable<
        HttpResponseMessage,
        RedactedResponseAuthorization> ResponseAuthorizations = new();

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _responseReadTimeout;
    private readonly TimeSpan _completionRequestTimeout;
    private readonly TimeSpan _originSceneRequestTimeout;
    private readonly TimeSpan _originSceneReadTimeout;
    private readonly ConditionalWeakTable<HttpResponseMessage, RequestStart> _requestStarts = new();

    // Monotonic request timing only, never account or mutation authority. A
    // weak response key does not retain disposed responses or their contents.
    private sealed record RequestStart(long Timestamp, TimeSpan Budget);

    internal AndroidAccountLinkHttpTransport(
        HttpMessageHandler terminalHandler,
        TimeSpan? requestTimeout = null)
        : this(terminalHandler, requestTimeout, null) { }

    internal AndroidAccountLinkHttpTransport(
        HttpMessageHandler terminalHandler,
        TimeSpan? requestTimeout,
        TimeSpan? originSceneRequestTimeout)
        : this(terminalHandler, requestTimeout, originSceneRequestTimeout, null) { }

    internal AndroidAccountLinkHttpTransport(
        HttpMessageHandler terminalHandler,
        TimeSpan? requestTimeout,
        TimeSpan? originSceneRequestTimeout,
        TimeSpan? originSceneReadTimeout)
    {
        ArgumentNullException.ThrowIfNull(terminalHandler);
        TimeSpan timeout = requestTimeout ?? RequestTimeout;
        if (timeout <= TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        }
        TimeSpan sceneTimeout = originSceneRequestTimeout ?? requestTimeout ?? OriginSceneRequestTimeout;
        if (sceneTimeout <= TimeSpan.Zero && sceneTimeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(originSceneRequestTimeout));
        TimeSpan sceneReadTimeout = originSceneReadTimeout ?? requestTimeout ?? OriginSceneReadTimeout;
        if (sceneReadTimeout <= TimeSpan.Zero && sceneReadTimeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(originSceneReadTimeout));

        _httpClient = new HttpClient(
            new AndroidAccountLinkAuthorizationHandler(terminalHandler),
            disposeHandler: true)
        {
            BaseAddress = TrustedOrigin,
            // Own the deadline so a native handler that throws WebException
            // when cancellation closes its socket cannot hide its cause. The
            // selected operation budget is shared with the body; there is
            // still only one request attempt.
            Timeout = Timeout.InfiniteTimeSpan
        };
        _responseReadTimeout = timeout;
        _completionRequestTimeout = requestTimeout ?? CompletionRequestTimeout;
        _originSceneRequestTimeout = sceneTimeout;
        _originSceneReadTimeout = sceneReadTimeout;
    }

    internal TimeSpan ResolveRequestTimeout(string exactPath)
        => exactPath switch
        {
            "/api/v2/android/linked/origin/scenes/request" => _originSceneRequestTimeout,
            "/api/v2/android/linked/origin/scenes/read" => _originSceneReadTimeout,
            "/api/v2/android/linked/characters/completion-rounds/open"
                or "/api/v2/android/linked/characters/completion-rounds/round"
                or "/api/v2/android/linked/characters/completion-rounds/status"
                or "/api/v2/android/linked/characters/completion-rounds/quality-status"
                or "/api/v2/android/linked/characters/completion-rounds/quality-review"
                or "/api/v2/android/linked/characters/completion-rounds/quality-confirm" => _completionRequestTimeout,
            _ => _responseReadTimeout
        };

    internal static AndroidAccountLinkHttpTransport CreateDefault()
        => new(new HttpClientHandler
        {
            // The transport evaluates every redirect itself. A bearer credential must never be
            // entrusted to framework redirect behavior or replayed outside the exact origin.
            AllowAutoRedirect = false,
            UseCookies = false
        });

    internal async Task<HttpResponseMessage> PostJsonAsync(
        string path,
        object payload,
        AndroidAccountLinkRequestAuthority? authority,
        CancellationToken cancellationToken, bool respondAsync = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(payload);

        Uri requestUri = ResolveTrustedRequestUri(path);
        EnsureAllowedRoute(requestUri.AbsolutePath, authority is not null);
        byte[] json = SerializeCredentialFreePayload(payload, authority?.AccessToken);
        // Check the bytes actually signed and sent. Re-serializing a captured
        // JsonElement can expand escaping (for example a timestamp's '+'), so
        // the earlier typed-object bound alone is insufficient at the limit.
        if (requestUri.AbsolutePath is "/api/v2/install-linking/continuation/workspaces/upsert"
                or "/api/v2/install-linking/continuation/workspaces/publications/publish"
            && json.Length > MaxContinuationRequestBodyBytes)
        {
            CryptographicOperations.ZeroMemory(json);
            throw new JsonException("Continuation exceeds its request byte bound.");
        }
        using HttpRequestMessage request = new RedactedAccountLinkRequestMessage(
            HttpMethod.Post,
            requestUri)
        {
            Content = new ByteArrayContent(json)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = Encoding.UTF8.WebName
        };
        if (respondAsync)
        {
            if (authority is null || requestUri.AbsolutePath is not (
                CompletionHostedIdentity.Root + "/open" or CompletionHostedIdentity.Root + "/round"
                or CompletionHostedIdentity.Root + "/quality-review" or CompletionHostedIdentity.Root + "/quality-confirm"))
                throw new InvalidDataException("Invalid hosted command route.");
            request.Headers.Add("Prefer", "respond-async");
        }
        if (authority is not null)
        {
            await authority.ApplyAsync(request, json, cancellationToken);
            AndroidAccountLinkAuthorizationHandler.SetBearerToken(request, authority.AccessToken);
        }

        HttpResponseMessage response;
        long startedAt = Stopwatch.GetTimestamp();
        TimeSpan budget = ResolveRequestTimeout(requestUri.AbsolutePath);
        using CancellationTokenSource? timeoutSource = CreateTransportTimeoutSource(cancellationToken, budget);
        try
        {
            response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutSource?.Token ?? cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The request deadline is a transport failure, not caller
            // cancellation or broken SecureStorage. Do not retain exception
            // details from the HTTP handler, which may contain credentials.
            throw new InterruptedException(readingBody: false);
        }
        catch (Exception error) when ((error is WebException or IOException)
            && error is not InvalidDataException)
        {
            throw RedactedTransportFailure(error, cancellationToken,
                timeoutSource?.IsCancellationRequested == true, readingBody: false);
        }
        if (!IsRedirect(response.StatusCode))
        {
            _requestStarts.Add(response, new RequestStart(startedAt, budget));
            CaptureResponseAuthorization(response);
            // Advisory only, scoped to this transport. Never persist or forward location data.
            if (authority is not null && response.IsSuccessStatusCode)
                Volatile.Write(ref _starterHint, ReadStarterLanguages(response.Headers) is { } languages
                    ? new StarterHint(languages, Stopwatch.GetTimestamp()) : null);
            return response;
        }

        bool crossOrigin;
        try
        {
            crossOrigin = response.Headers.Location is Uri location
                && !IsTrustedRedirect(requestUri, location);
        }
        finally
        {
            response.Dispose();
        }
        throw new HttpRequestException(
            crossOrigin
                ? "A cross-origin Chummer account redirect was rejected."
                : "A Chummer account redirect was rejected.");
    }

    internal async Task<T> ReadJsonAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        long maximumBytes = MaxResponseBodyBytes)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (maximumBytes <= 0 || maximumBytes > MaxResponseBodyBytes)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        long? contentLength = response.Content.Headers.ContentLength;
        if (contentLength > maximumBytes)
        {
            throw OversizedResponse();
        }

        _requestStarts.TryGetValue(response, out RequestStart? start);
        using CancellationTokenSource? timeoutSource = CreateTransportTimeoutSource(cancellationToken,
            start?.Budget ?? _responseReadTimeout, start?.Timestamp);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            CancellationToken readToken = timeoutSource?.Token ?? cancellationToken;
            // StreamContent and buffered JSON may finish synchronously. Reject
            // an expired request before materializing any of its response.
            readToken.ThrowIfCancellationRequested();
            await using Stream responseStream = await response.Content.ReadAsStreamAsync(readToken);
            await using var cappedStream = new CappedReadStream(
                responseStream,
                maximumBytes,
                leaveOpen: true);
            T? payload = await JsonSerializer.DeserializeAsync<T>(
                cappedStream,
                JsonOptions,
                readToken);
            readToken.ThrowIfCancellationRequested();
            return payload
                ?? throw new InvalidDataException("Chummer returned an empty account response.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
            && timeoutSource?.IsCancellationRequested == true)
        {
            // Headers and body share the original request budget, including
            // time between these calls. This never authorizes another attempt.
            throw new InterruptedException(readingBody: true);
        }
        catch (ResponseBodyTooLargeException)
        {
            throw OversizedResponse();
        }
        catch (JsonException)
        {
            // Do not retain parser details: hostile response fragments can contain credentials.
            throw new InvalidDataException("Chummer returned an invalid account response.");
        }
        catch (NotSupportedException)
        {
            throw new InvalidDataException("Chummer returned an invalid account response.");
        }
        catch (Exception error) when ((error is WebException or IOException)
            && error is not InvalidDataException)
        {
            throw RedactedTransportFailure(error, cancellationToken,
                timeoutSource?.IsCancellationRequested == true, readingBody: true);
        }
    }

    private static Exception RedactedTransportFailure(Exception error, CancellationToken cancellationToken,
        bool deadlineReached, bool readingBody)
    {
        // AndroidMessageHandler can surface a closed Java socket as WebException
        // instead of HttpRequestException, including after its own deadline.
        // This is not a SecureStorage failure. Never retain the native message,
        // inner exception or URI: they may carry private request details.
        if (cancellationToken.IsCancellationRequested)
            return new OperationCanceledException("Chummer account request was cancelled.", cancellationToken);

        // This is the transport's actual cancellation signal, not elapsed-time
        // inference or matching native exception text. Never convert a typed
        // TLS/protocol failure into a retryable timeout, even at the deadline.
        if (deadlineReached && !HasSecurityOrProtocolFailure(error))
            return new InterruptedException(readingBody);

        // Unknown deliberately grants no transient-read retry reserve. A socket
        // failure alone proves neither a deadline nor safe replay; TLS failures
        // and uncertain writes must remain fail-closed at their callers.
        return new HttpRequestException("The connection to Chummer was interrupted.");
    }

    private static bool HasSecurityOrProtocolFailure(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is System.Security.Authentication.AuthenticationException
                or WebException { Status: WebExceptionStatus.TrustFailure
                    or WebExceptionStatus.SecureChannelFailure or WebExceptionStatus.ProtocolError })
                return true;
#if ANDROID
            if (current is global::Javax.Net.Ssl.SSLException) return true;
#endif
        }
        return false;
    }

    public void Dispose()
        => _httpClient.Dispose();

    internal static string FormatRequestForDiagnostics(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string authorization = request.Headers.Authorization is null
            ? "none"
            : $"{request.Headers.Authorization.Scheme} [REDACTED]";
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Method={request.Method}; Uri={request.RequestUri}; Authorization={authorization}");
    }

    internal static AndroidAccountLinkResponseGrantAuthority ReadResponseGrantAuthority(
        HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        try
        {
            IEnumerable<string> authorizationValues;
            if (ResponseAuthorizations.TryGetValue(
                    response,
                    out RedactedResponseAuthorization? captured))
            {
                authorizationValues = captured.TakeValues()
                    ?? throw InvalidGrantHeaders();
            }
            else if (response.Headers.TryGetValues(
                         "Authorization",
                         out IEnumerable<string>? headerValues))
            {
                authorizationValues = headerValues;
            }
            else
            {
                throw InvalidGrantHeaders();
            }

            string authorization = ReadSingleResponseHeader(
                authorizationValues,
                1024,
                allowSpaces: true);
            string grantId = ReadSingleResponseHeader(
                response,
                AndroidAccountLinkRequestAuthority.GrantHeader,
                128);
            if (!AuthenticationHeaderValue.TryParse(authorization, out AuthenticationHeaderValue? parsed)
                || !string.Equals(parsed.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(parsed.Parameter)
                || parsed.Parameter.Length > 256)
            {
                throw InvalidGrantHeaders();
            }
            return new AndroidAccountLinkResponseGrantAuthority(grantId, parsed.Parameter);
        }
        finally
        {
            // A response object is frequently included wholesale in diagnostics. Once the rotated
            // credential has crossed the explicit parsing boundary, keep it out of that surface
            // and make the authority a one-shot value that cannot be replayed from this response.
            // Keep the weak-table holder as a consumed latch; removing it would let a caller add
            // a replacement public header after a failed parse and reuse the response boundary.
            response.Headers.Remove("Authorization");
        }
    }

    private static void CaptureResponseAuthorization(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(
                "Authorization",
                out IEnumerable<string>? values))
        {
            return;
        }

        string[] captured = values.ToArray();
        response.Headers.Remove("Authorization");
        ResponseAuthorizations.Remove(response);
        ResponseAuthorizations.Add(response, new RedactedResponseAuthorization(captured));
    }

    private Uri ResolveTrustedRequestUri(string path)
    {
        if (!path.StartsWith("/", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal)
            || path.Contains("\\", StringComparison.Ordinal)
            || path.Contains("?", StringComparison.Ordinal)
            || path.Contains("#", StringComparison.Ordinal)
            || !Uri.TryCreate(path, UriKind.Relative, out Uri? relative))
        {
            throw new InvalidOperationException("The account-link request path is invalid.");
        }

        Uri requestUri = new(_httpClient.BaseAddress!, relative);
        return IsTrustedOrigin(requestUri)
            && string.Equals(path, requestUri.AbsolutePath, StringComparison.Ordinal)
            ? requestUri
            : throw new InvalidOperationException("The account-link request origin is not trusted.");
    }

    private static void EnsureAllowedRoute(string exactPath, bool authenticated)
    {
        bool allowed = authenticated
            ? exactPath is "/api/v2/install-linking/grants/status"
                or "/api/v2/install-linking/grants/refresh"
                or "/api/v2/install-linking/grants/revoke"
                or "/api/v2/install-linking/continuation/workspaces/list"
                or "/api/v2/install-linking/continuation/workspaces/upsert"
                or "/api/v2/install-linking/continuation/workspaces/publications/publish"
                or "/api/v2/install-linking/continuation/workspaces/publications/recover"
                or "/api/v2/install-linking/continuation/environments/chunk/read"
                or "/api/v2/install-linking/continuation/environments/chunks/read"
                or "/api/v2/install-linking/continuation/environments/chunk/put"
                or "/api/v2/install-linking/continuation/environments/chunks/put"
                or "/api/v2/install-linking/continuation/environments/reference"
                or "/api/v2/install-linking/continuation/environments/retire"
                or "/api/v2/install-linking/continuation/environments/seal"
                or "/api/v2/install-linking/origins/begin"
                or "/api/v2/install-linking/origins/prove"
                or "/api/v2/install-linking/origins/recover"
                or "/api/v2/install-linking/origins/snapshot"
                || exactPath.StartsWith("/api/v2/android/linked/", StringComparison.Ordinal)
            : string.Equals(
                exactPath,
                AndroidAccountLinkBootstrapProof.PollPath,
                StringComparison.Ordinal);
        if (!allowed)
        {
            throw new InvalidOperationException("The account-link request route is not allowed.");
        }
    }

    private static bool IsTrustedRedirect(Uri requestUri, Uri location)
    {
        Uri resolved = location.IsAbsoluteUri ? location : new Uri(requestUri, location);
        return IsTrustedOrigin(resolved);
    }

    internal static bool IsTrustedOrigin(Uri uri)
        => uri.IsAbsoluteUri
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, TrustedOrigin.Host, StringComparison.OrdinalIgnoreCase)
            && uri.Port == TrustedOrigin.Port
            && string.IsNullOrEmpty(uri.UserInfo);

    private static bool IsRedirect(HttpStatusCode statusCode)
        => (int)statusCode is >= 300 and <= 399;

    private static string ReadSingleResponseHeader(
        HttpResponseMessage response,
        string name,
        int maxLength,
        bool allowSpaces = false)
    {
        if (!response.Headers.TryGetValues(name, out IEnumerable<string>? values))
        {
            throw InvalidGrantHeaders();
        }

        return ReadSingleResponseHeader(values, maxLength, allowSpaces);
    }

    private static string ReadSingleResponseHeader(
        IEnumerable<string> values,
        int maxLength,
        bool allowSpaces)
    {
        string[] materialized = values.ToArray();
        if (materialized.Length != 1)
        {
            throw InvalidGrantHeaders();
        }
        string value = materialized[0];
        return value.Length is > 0
            && value.Length <= maxLength
            && string.Equals(value, value.Trim(), StringComparison.Ordinal)
            && !value.Contains(',', StringComparison.Ordinal)
            && !value.Any(character => char.IsControl(character)
                || (!allowSpaces && char.IsWhiteSpace(character)))
            ? value
            : throw InvalidGrantHeaders();
    }

    private static InvalidDataException InvalidGrantHeaders()
        => new("Chummer returned invalid account grant headers.");

    private static byte[] SerializeCredentialFreePayload(object payload, string? accessToken)
    {
        byte[] json = payload is AndroidAccountLinkService.OriginalPublicationEnvelope original
            ? original.Encode() : JsonSerializer.SerializeToUtf8Bytes(
            payload,
            payload.GetType(),
            JsonOptions);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (ContainsAccessTokenProperty(document.RootElement)
                || (!string.IsNullOrEmpty(accessToken)
                    && ContainsStringValue(document.RootElement, accessToken)))
            {
                throw new InvalidOperationException(
                    "An account-link bearer credential cannot be serialized into a request body.");
            }
            return json;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(json);
            throw;
        }
    }

    private static bool ContainsAccessTokenProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, "accessToken", StringComparison.OrdinalIgnoreCase)
                    || ContainsAccessTokenProperty(property.Value))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (ContainsAccessTokenProperty(item))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool ContainsStringValue(JsonElement element, string accessToken)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()?.Contains(accessToken, StringComparison.Ordinal) == true;
        }
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (ContainsStringValue(property.Value, accessToken))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (ContainsStringValue(item, accessToken))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static CancellationTokenSource? CreateTransportTimeoutSource(
        CancellationToken cancellationToken, TimeSpan budget, long? startedAt = null)
    {
        if (budget == Timeout.InfiniteTimeSpan)
        {
            return null;
        }

        CancellationTokenSource timeoutSource =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        TimeSpan remaining = startedAt is { } timestamp
            ? budget - Stopwatch.GetElapsedTime(timestamp)
            : budget;
        if (remaining <= TimeSpan.Zero) timeoutSource.Cancel();
        else timeoutSource.CancelAfter(remaining);
        return timeoutSource;
    }

    private static InvalidDataException OversizedResponse()
        => new("The Chummer account response is too large to open safely.");

    private sealed class RedactedAccountLinkRequestMessage : HttpRequestMessage
    {
        internal RedactedAccountLinkRequestMessage(HttpMethod method, Uri requestUri)
            : base(method, requestUri)
        {
        }

        public override string ToString()
            => FormatRequestForDiagnostics(this);
    }

    private sealed class CappedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private readonly bool _leaveOpen;
        private long _bytesRead;

        internal CappedReadStream(Stream inner, long limit, bool leaveOpen)
        {
            _inner = inner;
            _limit = limit;
            _leaveOpen = leaveOpen;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, AllowedReadSize(count));
            RecordRead(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = _inner.Read(buffer[..AllowedReadSize(buffer.Length)]);
            RecordRead(read);
            return read;
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            int read = await _inner.ReadAsync(
                buffer,
                offset,
                AllowedReadSize(count),
                cancellationToken);
            RecordRead(read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            int read = await _inner.ReadAsync(
                buffer[..AllowedReadSize(buffer.Length)],
                cancellationToken);
            RecordRead(read);
            return read;
        }

        public override void Flush()
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_leaveOpen)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_leaveOpen)
            {
                await _inner.DisposeAsync();
            }
            GC.SuppressFinalize(this);
        }

        private int AllowedReadSize(int requested)
        {
            if (requested <= 0)
            {
                return 0;
            }

            long remainingWithProbe = _limit - _bytesRead + 1;
            return (int)Math.Min(requested, Math.Max(1, remainingWithProbe));
        }

        private void RecordRead(int read)
        {
            if (_bytesRead + read > _limit)
            {
                throw new ResponseBodyTooLargeException();
            }
            _bytesRead += read;
        }
    }

    private sealed class ResponseBodyTooLargeException : IOException;

    private sealed class RedactedResponseAuthorization
    {
        private string[]? _values;

        internal RedactedResponseAuthorization(string[] values)
        {
            _values = values;
        }

        internal IReadOnlyList<string>? TakeValues()
            => Interlocked.Exchange(ref _values, null);

        public override string ToString() => "[REDACTED]";
    }
}

internal sealed class AndroidAccountLinkResponseGrantAuthority
{
    internal AndroidAccountLinkResponseGrantAuthority(string grantId, string accessToken)
    {
        GrantId = grantId;
        AccessToken = accessToken;
    }

    internal string GrantId { get; }
    internal string AccessToken { get; }

    public override string ToString()
        => $"AndroidAccountLinkResponseGrantAuthority {{ GrantId = {GrantId}, AccessToken = [REDACTED] }}";
}

internal static class AndroidAccountLinkBootstrapProof
{
    internal const string Scheme = "chummer.install-link.remote-callback.v2";
    internal const string PollPath = "/api/v2/install-linking/callbacks/poll";

    internal static byte[] CreateCanonicalPayload(
        string installLinkTransport,
        string operationId,
        string installationId,
        string headId,
        string applicationVersion,
        string channelId,
        string platform,
        string architecture,
        long issuedAtUnixSeconds,
        string nonce,
        string hostLabel)
        => Encoding.UTF8.GetBytes(string.Join(
            '\n',
            Scheme,
            "POST",
            PollPath,
            installLinkTransport,
            operationId,
            installationId,
            headId,
            applicationVersion,
            channelId,
            platform,
            architecture,
            issuedAtUnixSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            nonce,
            hostLabel));
}

internal sealed class AndroidAccountLinkRequestAuthority
{
    internal const string Scheme = "chummer.android.packet.v2";
    internal const string SchemeHeader = "X-Chummer-App-Proof";
    internal const string InstallationHeader = "X-Chummer-Installation";
    internal const string GrantHeader = "X-Chummer-Grant";
    internal const string PacketKeyHeader = "X-Chummer-Packet-Key";
    internal const string IssuedHeader = "X-Chummer-Packet-Issued";
    internal const string SignatureHeader = "X-Chummer-Packet-Signature";
    internal const int PacketKeyBytes = 32;

    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> _signCanonicalPayload;

    internal AndroidAccountLinkRequestAuthority(
        string installationId,
        string grantId,
        string accessToken,
        long issuedAtUnixSeconds,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> signCanonicalPayload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(signCanonicalPayload);
        if (installationId.Length > 128 || grantId.Length > 128 || accessToken.Length > 256)
        {
            throw new ArgumentException("Android account request authority is invalid.");
        }
        try
        {
            _ = new AuthenticationHeaderValue("Bearer", accessToken);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Android account bearer credential is invalid.");
        }
        if (issuedAtUnixSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(issuedAtUnixSeconds));
        }

        InstallationId = installationId;
        GrantId = grantId;
        AccessToken = accessToken;
        IssuedAtUnixSeconds = issuedAtUnixSeconds;
        _signCanonicalPayload = signCanonicalPayload;
    }

    internal string InstallationId { get; }
    internal string GrantId { get; }
    internal string AccessToken { get; }
    internal long IssuedAtUnixSeconds { get; }

    internal async Task ApplyAsync(
        HttpRequestMessage request,
        ReadOnlyMemory<byte> exactBody,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is null
            || !AndroidAccountLinkHttpTransport.IsTrustedOrigin(request.RequestUri)
            || !string.IsNullOrEmpty(request.RequestUri.Query))
        {
            throw new InvalidOperationException(
                "Android account request proof requires one trusted query-free URI.");
        }

        byte[] packetBytes = RandomNumberGenerator.GetBytes(PacketKeyBytes);
        string packetKey;
        try
        {
            packetKey = Convert.ToBase64String(packetBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
        finally
        {
            CryptographicOperations.ZeroMemory(packetBytes);
        }

        byte[] canonical = CreateCanonicalPayload(
            request.Method,
            request.RequestUri.AbsolutePath,
            InstallationId,
            GrantId,
            IssuedAtUnixSeconds,
            packetKey,
            exactBody.Span);
        byte[] signatureBytes;
        try
        {
            signatureBytes = await _signCanonicalPayload(canonical, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(canonical);
        }
        if (signatureBytes is null || signatureBytes.Length == 0)
        {
            throw new CryptographicException("Android account request proof signing failed.");
        }
        string signature;
        try
        {
            signature = Convert.ToBase64String(signatureBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signatureBytes);
        }

        request.Headers.Add(SchemeHeader, Scheme);
        request.Headers.Add(InstallationHeader, InstallationId);
        request.Headers.Add(GrantHeader, GrantId);
        request.Headers.Add(
            IssuedHeader,
            IssuedAtUnixSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add(PacketKeyHeader, packetKey);
        request.Headers.Add(SignatureHeader, signature);
    }

    internal static byte[] CreateCanonicalPayload(
        HttpMethod method,
        string exactPath,
        string installationId,
        string grantId,
        long issuedAtUnixSeconds,
        string packetKey,
        ReadOnlySpan<byte> exactBody)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(exactPath);
        string bodyDigest = Convert.ToHexString(SHA256.HashData(exactBody)).ToLowerInvariant();
        return Encoding.UTF8.GetBytes(string.Join(
            '\n',
            Scheme,
            method.Method.ToUpperInvariant(),
            exactPath,
            installationId,
            grantId,
            issuedAtUnixSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            packetKey,
            $"sha256:{bodyDigest}"));
    }

    public override string ToString()
        => $"AndroidAccountLinkRequestAuthority {{ InstallationId = {InstallationId}, GrantId = {GrantId}, AccessToken = [REDACTED], IssuedAtUnixSeconds = {IssuedAtUnixSeconds} }}";
}

internal sealed class AndroidAccountLinkAuthorizationHandler : DelegatingHandler
{
    private static readonly HttpRequestOptionsKey<SensitiveBearerToken> BearerTokenKey =
        new("Chummer.Android.AccountLink.BearerToken");

    internal AndroidAccountLinkAuthorizationHandler(HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
    }

    internal static void SetBearerToken(HttpRequestMessage request, string accessToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        request.Options.Set(BearerTokenKey, new SensitiveBearerToken(accessToken));
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (!request.Options.TryGetValue(BearerTokenKey, out SensitiveBearerToken? bearerToken))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        if (request.RequestUri is null
            || !AndroidAccountLinkHttpTransport.IsTrustedOrigin(request.RequestUri))
        {
            throw new HttpRequestException(
                "The Chummer account credential was not sent to an untrusted origin.");
        }

        try
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken.Value);
            return await base.SendAsync(request, cancellationToken);
        }
        finally
        {
            request.Headers.Authorization = null;
            request.Options.Set(BearerTokenKey, SensitiveBearerToken.Redacted);
        }
    }

    private sealed class SensitiveBearerToken
    {
        internal static SensitiveBearerToken Redacted { get; } = new(string.Empty);

        internal SensitiveBearerToken(string value)
        {
            Value = value;
        }

        internal string Value { get; }

        public override string ToString() => "[REDACTED]";
    }
}
