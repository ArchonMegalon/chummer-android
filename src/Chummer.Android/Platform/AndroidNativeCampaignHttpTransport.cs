using System.Net;
using System.Text.Json;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

// A separate, proof-only transport: the default Android HttpClientHandler may be
// native and does not promise Send. .NET 10 SocketsHttpHandler explicitly does.
// HTTP/1.1 exact also avoids the synchronous HTTP/2/3 restriction.
internal sealed class AndroidNativeCampaignHttpTransport : IDisposable
{
    private readonly HttpClient client;
    internal AndroidNativeCampaignHttpTransport() : this(CreateHandler()) { }
    // Internal injection used only by the managed interaction harness; origin is never injectable.
    internal AndroidNativeCampaignHttpTransport(HttpMessageHandler handler)
    {
        client = new(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = CompletionNativeCampaignProtocol.MaximumResponseBytes
        };
    }
    private static SocketsHttpHandler CreateHandler()
    {
        if (!SocketsHttpHandler.IsSupported) throw new PlatformNotSupportedException();
        return new()
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(CompletionNativeCampaignProtocol.MaximumSeconds),
            MaxResponseHeadersLength = 8, MaxResponseDrainSize = 0,
            ActivityHeadersPropagator = null
        };
    }
    internal CompletionNativeCampaignResponse Observe(HttpRequestMessage request,
        CompletionNativeCampaignRequest comparison, CancellationToken ct)
    {
        bool resultExecution = comparison.Schema == CompletionNativeCampaignProtocol.ResultSchema;
        bool purchase = comparison.Schema == CompletionNativeCampaignProtocol.PurchaseSchema;
        bool sourcebooks = comparison.Schema == CompletionNativeCampaignProtocol.SourcebookSchema;
        if (!(resultExecution ? CompletionNativeCampaignProtocol.ValidResultRequest(comparison)
            : sourcebooks ? CompletionNativeCampaignProtocol.ValidSourcebookRequest(comparison)
            : purchase ? CompletionNativeCampaignProtocol.ValidPurchaseRequest(comparison)
            : CompletionNativeCampaignProtocol.ValidRequest(comparison))) throw new InvalidDataException();
        var uri = new Uri(AndroidAccountLinkHttpTransport.TrustedOrigin,
            purchase || sourcebooks || resultExecution ? CompletionNativeCampaignProtocol.PurchasePath : CompletionNativeCampaignProtocol.Path);
        if (request.Method != HttpMethod.Post || request.RequestUri != uri
            || request.Version != HttpVersion.Version11 || request.VersionPolicy != HttpVersionPolicy.RequestVersionExact)
            throw new InvalidDataException();
        ct.ThrowIfCancellationRequested();
        // ResponseContentRead includes bounded synchronous body buffering under the SAME
        // cancellation token. No unbounded ReadAsStream/Read wait after the header deadline.
        using var response = client.Send(request, HttpCompletionOption.ResponseContentRead, ct);
        ct.ThrowIfCancellationRequested();
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > CompletionNativeCampaignProtocol.MaximumResponseBytes
            || response.Content.Headers.ContentType?.MediaType != "application/json"
            || response.Content.Headers.ContentEncoding.Count != 0)
            throw new InvalidDataException();
        using var stream = response.Content.ReadAsStream(ct); // already bounded, fully buffered
        var result = JsonSerializer.Deserialize<CompletionNativeCampaignResponse>(stream,
            CompletionNativeCampaignProtocol.CreateJsonOptions());
        ct.ThrowIfCancellationRequested();
        if (!(resultExecution ? CompletionNativeCampaignProtocol.MatchesResultResponse(result, comparison)
            : sourcebooks ? CompletionNativeCampaignProtocol.MatchesSourcebookResponse(result, comparison)
            : purchase ? CompletionNativeCampaignProtocol.MatchesPurchaseResponse(result, comparison)
            : CompletionNativeCampaignProtocol.MatchesResponse(result, comparison))) throw new InvalidDataException();
        return result!;
    }
    public void Dispose() => client.Dispose();
    public override string ToString() => nameof(AndroidNativeCampaignHttpTransport);
}
