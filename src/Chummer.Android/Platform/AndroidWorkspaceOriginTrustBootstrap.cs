using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chummer.Android.Platform;

/// <summary>Loads only Root-distributed public issuer configuration from the signed app.</summary>
public static class AndroidWorkspaceOriginTrustBootstrap
{
    private const string ResourceName = "Chummer.Android.WorkspaceOriginTrust.json";
    private const int MaximumConfigurationBytes = 4096;

    public static void Register(IServiceCollection services)
        => RegisterBundledConfiguration(services, static () =>
            typeof(AndroidWorkspaceOriginTrustBootstrap).Assembly.GetManifestResourceStream(ResourceName));

    // The stream factory is an internal test seam, never a runtime configuration source.
    // Production always reads the fixed manifest resource in this assembly, without
    // materializing it into writable content/state, reading preferences or making HTTP calls.
    internal static void RegisterBundledConfiguration(IServiceCollection services, Func<Stream?> openResource)
    {
        // This composition root owns the pin. An absent/invalid bundle must not fall
        // through to an earlier DI registration from another configuration source.
        services.RemoveAll<WorkspaceOriginTrustConfiguration>();
        try
        {
            WorkspaceOriginTrustConfiguration? configuration;
            using (Stream? resource = openResource())
                configuration = ReadConfiguration(resource);
            if (configuration is not null)
                services.AddSingleton(configuration);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or JsonException or FormatException or DecoderFallbackException
            or CryptographicException or NotSupportedException)
        {
            // Unavailable public configuration disables cross-install trust only.
            // Do not catch custody/store errors or replace an existing private origin.
        }
    }

    private static WorkspaceOriginTrustConfiguration? ReadConfiguration(Stream? resource)
    {
        if (resource is null) return null;
        byte[] bytes = new byte[MaximumConfigurationBytes + 1];
        int length = 0;
        while (length < bytes.Length)
        {
            int read = resource.Read(bytes, length, bytes.Length - length);
            if (read == 0) break;
            length += read;
        }
        if (length == 0 || length > MaximumConfigurationBytes) return null;

        // Reject malformed UTF-8 even inside a JSON property/string, before GetString.
        string json = new UTF8Encoding(false, true).GetString(bytes, 0, length);
        using JsonDocument document = JsonDocument.Parse(json,
            new JsonDocumentOptions { MaxDepth = 4 });
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (!names.Add(property.Name) || property.Name is not
                ("schemaVersion" or "enabled" or "issuerId" or "issuerPublicKey")) return null;
        }
        if (names.Count != 4) return null;
        JsonElement version = root.GetProperty("schemaVersion");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int schemaVersion)
            || schemaVersion != 1 || root.GetProperty("enabled").ValueKind != JsonValueKind.True) return null;
        JsonElement id = root.GetProperty("issuerId"), key = root.GetProperty("issuerPublicKey");
        if (id.ValueKind != JsonValueKind.String || key.ValueKind != JsonValueKind.String) return null;
        string issuerId = id.GetString()!, issuerPublicKey = key.GetString()!;
        // Reuse the shared protocol's bounded token and canonical P256 SPKI validators.
        // issuerId is the issuer's protocol token; it is NOT the SPKI fingerprint.
        if (!WorkspaceOriginProtocol.Token(issuerId, 64) || issuerPublicKey.Length != 124
            || !WorkspaceOriginProtocol.PublicKey(issuerPublicKey,
                WorkspaceOriginProtocol.Digest(Convert.FromBase64String(issuerPublicKey)))) return null;
        return new WorkspaceOriginTrustConfiguration(issuerId, issuerPublicKey);
    }
}
