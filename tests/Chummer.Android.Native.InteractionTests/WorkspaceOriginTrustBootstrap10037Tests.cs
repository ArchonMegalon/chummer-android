using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Owners;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;

internal static class WorkspaceOriginTrustBootstrap10037Tests
{
    // Synthetic, in-memory test keys only; never a production issuer or app resource.
    public static void Run()
    {
        using var issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pin = Convert.ToBase64String(issuer.ExportSubjectPublicKeyInfo());
        string valid = Configuration("test-issuer10037", pin);
        var accepted = Configure(() => new ResourceStream(Encoding.UTF8.GetBytes(valid)));
        Require(accepted is { IssuerId: "test-issuer10037" } && accepted.IssuerPublicKey == pin
            && accepted.SyncDirectory is null && accepted.Clock is null,
            "Canonical public pin must be preserved exactly; Android composition supplies durability.");

        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        char[] noncanonical = pin.ToCharArray();
        noncanonical[^3] = alphabet[alphabet.IndexOf(noncanonical[^3]) + 1]; // nonzero padding bits
        foreach (string invalid in new[]
        {
            "", "null", "[]", "{}", "{", valid + "{}", valid + "/*comment*/",
            valid.Replace("\"schemaVersion\":1", "\"schemaVersion\":2"),
            valid.Replace("\"schemaVersion\":1", "\"schemaVersion\":\"1\""),
            valid.Replace("\"enabled\":true", "\"enabled\":\"true\""),
            valid.Replace("\"enabled\":true", "\"enabled\":false"),
            valid.Replace("\"enabled\":true", "\"enabled\":null"),
            valid.Replace("\"enabled\":true,", ""),
            valid.Replace("\"enabled\":true", "\"enabled\":false,\"enabled\":true"),
            valid.Replace("\"enabled\":true", "\"enabled\":true,\"enabled\":false"),
            valid.Replace("\"enabled\":true", "\"Enabled\":true"),
            valid.Insert(1, "\"privateKey\":\"refused\","),
            valid.Insert(1, "\"enrollmentResponse\":{},"),
            valid.Replace("\"issuerId\":\"test-issuer10037\"", "\"issuerId\":null"),
            valid.Replace("\"issuerPublicKey\":" + JsonSerializer.Serialize(pin), "\"issuerPublicKey\":{}"),
            Configuration("", pin), Configuration("bad issuer", pin),
            Configuration("issuer\n", pin), Configuration(new string('x', 65), pin),
            Configuration("test-issuer10037", ""), Configuration("test-issuer10037", new string('!', 124)),
            Configuration("test-issuer10037", " " + pin),
            Configuration("test-issuer10037", new string(noncanonical)),
            Configuration("test-issuer10037", Convert.ToBase64String([.. issuer.ExportSubjectPublicKeyInfo(), 0])),
            Configuration("test-issuer10037", Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo())),
            Configuration("test-issuer10037", Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())),
            Configuration("test-issuer10037", Convert.ToBase64String(issuer.ExportPkcs8PrivateKey()))
        })
            Require(Configure(() => new ResourceStream(Encoding.UTF8.GetBytes(invalid))) is null,
                "Invalid/disabled configuration must not register cross-install trust.");

        Require(Configure(() => null) is null, "Missing resource must remain local-only.");
        Require(Configure(() => throw new IOException("synthetic missing resource")) is null,
            "Resource opening failure must not break startup.");
        Require(Configure(() => new ResourceStream(Encoding.UTF8.GetBytes(valid), failRead: true)) is null,
            "Resource read failure must remain local-only.");
        Require(Configure(() => new ResourceStream(Encoding.UTF8.GetBytes(valid), failDispose: true)) is null,
            "Registration must follow successful resource disposal.");
        Require(Configure(() => new ResourceStream([0xff, 0xfe, 0xff])) is null,
            "Invalid UTF-8 must remain local-only.");
        byte[] invalidString = [.. Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"enabled\":true,\"issuerId\":\""),
            0xff, .. Encoding.UTF8.GetBytes("\",\"issuerPublicKey\":" + JsonSerializer.Serialize(pin) + "}")];
        Require(Configure(() => new ResourceStream(invalidString)) is null,
            "Malformed UTF-8 inside a JSON string must remain local-only.");
        var oversized = new ResourceStream(Encoding.UTF8.GetBytes(valid.PadRight(10000)));
        Require(Configure(() => oversized) is null && oversized.BytesRead == 4097 && oversized.WasDisposed,
            "Resource reads must be bounded and disposed.");
        Require(Configure(() => new ResourceStream(Encoding.UTF8.GetBytes(valid.PadRight(4096)))) is not null,
            "A valid document at the byte limit must remain supported.");

        CheckBundledRegistration();
        CheckLocalPersistenceWithoutPin();
        Console.WriteLine("PASS WorkspaceOrigin bootstrap10037: bundled registration, canonical pin validation, fail-closed configuration, local save/reopen, enrollment refusal");
    }

    private static string Configuration(string id, string key)
        => JsonSerializer.Serialize(new { schemaVersion = 1, enabled = true, issuerId = id, issuerPublicKey = key });

    private static WorkspaceOriginTrustConfiguration? Configure(Func<Stream?> open)
    {
        var services = new ServiceCollection();
        // Invalid and missing bundles must clear preexisting pins, not inherit them.
        services.AddSingleton(new WorkspaceOriginTrustConfiguration("stale", "untrusted"));
        services.AddSingleton(new WorkspaceOriginTrustConfiguration("other", "untrusted"));
        var sentinel = new object();
        services.AddSingleton(sentinel);
        var method = typeof(AndroidWorkspaceOriginTrustBootstrap).GetMethod("RegisterBundledConfiguration",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        method.Invoke(null, [services, open]);
        using var provider = services.BuildServiceProvider();
        Require(ReferenceEquals(sentinel, provider.GetRequiredService<object>()), "Unrelated DI registration changed.");
        var pins = provider.GetServices<WorkspaceOriginTrustConfiguration>().ToArray();
        Require(pins.Length <= 1, "Bootstrap must never accumulate issuer pins.");
        return pins.SingleOrDefault();
    }

    private static void CheckBundledRegistration()
    {
        using var resource = typeof(AndroidWorkspaceOriginTrustBootstrap).Assembly
            .GetManifestResourceStream("Chummer.Android.WorkspaceOriginTrust.json");
        Require(resource is not null, "The actual compiled app/test assembly must embed the fixed resource name.");
        using var document = JsonDocument.Parse(resource!);
        var services = new ServiceCollection();
        services.AddSingleton(new WorkspaceOriginTrustConfiguration("stale", "untrusted"));
        AndroidWorkspaceOriginTrustBootstrap.Register(services);
        AndroidWorkspaceOriginTrustBootstrap.Register(services);
        using var provider = services.BuildServiceProvider();
        var pins = provider.GetServices<WorkspaceOriginTrustConfiguration>().ToArray();
        if (!document.RootElement.GetProperty("enabled").GetBoolean())
            Require(pins.Length == 0, "Shipped disabled configuration must remain local-only.");
        else
            Require(pins.Length == 1
                && pins[0].IssuerId == document.RootElement.GetProperty("issuerId").GetString()
                && pins[0].IssuerPublicKey == document.RootElement.GetProperty("issuerPublicKey").GetString(),
                "Root-configured bundle must register its exact pin once.");
    }

    private static void CheckLocalPersistenceWithoutPin()
    {
        string root = Path.Combine(Path.GetTempPath(), "android-origin-bootstrap10037-" + Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = Configure(() => new ResourceStream(Encoding.UTF8.GetBytes("{}")));
            Require(configuration is null, "Invalid public bundle must not reach custody construction.");
            string custody = Path.Combine(root, "no-backup", "workspace-origin-custody");
            var trust = new FileWorkspaceStore.OriginTrustDomain(custody);
            var store = new FileWorkspaceStore(Path.Combine(root, "state"), trust);
            var created = store.CreateWorkspaceDocument(new WorkspaceDocument("<character><name>Local fixture</name></character>", "sr5"));
            Require(created.Success, "Local creation must work without an issuer pin.");
            var entry = created.Entry ?? throw new InvalidOperationException("Successful local creation must return a workspace entry.");
            Require(store.SaveCheckpoint(entry.Id, entry.ContentRevision).Success, "Local save must work without a pin.");
            using var owners = new RequestOwnerContextAccessor(new OwnerScope("install-account-v1:" + new string('a', 64)));
            var stamp = owners.Capture();
            var publicOrigin = trust.ExportOwnerOrigin(owners, stamp);
            var reopenedTrust = new FileWorkspaceStore.OriginTrustDomain(custody);
            var reopened = new FileWorkspaceStore(Path.Combine(root, "state"), reopenedTrust);
            Require(reopened.Get(entry.Id).Value?.Document.Content == "<character><name>Local fixture</name></character>"
                && reopenedTrust.ExportOwnerOrigin(owners, stamp) == publicOrigin,
                "Local saved document and private-origin identity must survive store reopen.");
            var localOwners = new LocalOwnerContextAccessor();
            Require(localOwners.TryAcquire(localOwners.Capture(), out var localLease), "Local owner lease unavailable.");
            using (localLease)
            {
                var roster = reopened.ListLocalRosterMetadata(localOwners, localOwners.Capture(), localLease!);
                Require(roster.Success && roster.Value is { Count: 1 }
                    && roster.Value[0].Id == entry.Id && roster.Value[0].Summary.Name == "Local fixture"
                    && roster.Value[0].ContentRevision == 0,
                    "Missing cross-install issuer pin must preserve local roster labels without granting edit authority.");
            }
            bool refused = false;
            try { reopenedTrust.PrepareOriginRequest(owners, stamp, "synthetic-install10037", Guid.NewGuid()); }
            catch (InvalidOperationException error) when (error.Message == "origin-enrollment-refused") { refused = true; }
            Require(refused && !Directory.EnumerateFiles(custody, "operation-*.json", SearchOption.AllDirectories).Any(),
                "Missing pin must refuse cross-install enrollment before creating an operation.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ResourceStream(byte[] bytes, bool failRead = false, bool failDispose = false)
        : MemoryStream(bytes, writable: false)
    {
        public int BytesRead { get; private set; }
        public bool WasDisposed { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (failRead) throw new IOException("synthetic resource read failure");
            int read = base.Read(buffer, offset, Math.Min(count, 17));
            BytesRead += read;
            return read;
        }
        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
            if (failDispose) throw new IOException("synthetic resource disposal failure");
        }
    }
}
