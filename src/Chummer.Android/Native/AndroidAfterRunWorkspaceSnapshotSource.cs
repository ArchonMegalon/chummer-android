using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Chummer.Application.Workspaces;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Read-only Android adapter that gives the manual run-result host the same
/// clean saved character facts later consumed by Core's settlement workspace.
/// It never writes or rewrites generic XML.
/// </summary>
internal sealed class AndroidAfterRunWorkspaceSnapshotSource(IWorkspaceStore store, IOwnerContextAccessor? owners = null) :
    IAndroidAfterRunWorkspaceSnapshotSource
{
    private const long MaximumCharacterXmlLength = 67_108_864;
    private readonly IWorkspaceStore _store = store
        ?? throw new ArgumentNullException(nameof(store));

    public bool TryRead(
        CharacterWorkspaceId workspaceId,
        out Sr5AfterRunWorkspaceSnapshot snapshot,
        out string blocker)
    {
        snapshot = null!;
        blocker = string.Empty;
        if (!CharacterAfterRunSettlementServiceIntegrity.IsValidWorkspaceId(workspaceId))
        {
            blocker = "The saved runner workspace identity is invalid.";
            return false;
        }

        WorkspaceStoreReadResult read;
        string context = "";
        OwnerContextStamp? capturedOwner = null;
        try
        {
            if (owners is null) read = _store.Get(workspaceId);
            else
            {
                if (owners is not IOwnerContextLeaseAccessor authority || _store is not ICharacterAfterRunSettlementCurrentStore current)
                    throw new InvalidOperationException("after_run_owner_lease_unavailable");
                var stamp = authority.Capture();
                if (!stamp.IsValid || !authority.TryAcquire(stamp, out var lease))
                    throw new InvalidOperationException("after_run_owner_lease_unavailable");
                using (lease)
                {
                    var result = current.ReadAfterRunSettlementSnapshot(authority, lease, workspaceId);
                    read = result.Read; context = result.CurrentContextDigest;
                    capturedOwner = stamp;
                }
            }
        }
        catch (Exception error) when (error is IOException
            or UnauthorizedAccessException
            or InvalidOperationException)
        {
            blocker = "The saved runner workspace is unavailable.";
            return false;
        }
        if (!read.Success
            || read.Value is not { } saved
            || saved.Id != workspaceId
            || saved.ContentRevision <= 0
            || saved.SavedRevision != saved.ContentRevision
            || !CharacterAfterRunRewardProjector.IsSupportedDocument(saved.Document)
            || !string.Equals(
                saved.Document.RulesetId,
                CharacterAfterRunSettlementRules.RulesetId,
                StringComparison.Ordinal))
        {
            blocker = "After Run entry requires an exact clean saved SR5 runner.";
            return false;
        }

        try
        {
            XDocument document = Parse(saved.Document.Content);
            XElement root = document.Root
                ?? throw new InvalidOperationException("missing_character_root");
            if (root.Name != XName.Get("character"))
            {
                throw new InvalidOperationException("invalid_character_root");
            }
            snapshot = new Sr5AfterRunWorkspaceSnapshot(
                workspaceId,
                saved.ContentRevision,
                saved.SavedRevision,
                saved.Document.RulesetId,
                ReadBool(root, "created"),
                ReadReputationAdjustment(root, "streetcred"),
                ReadReputationAdjustment(root, "notoriety"),
                ReadReputationAdjustment(root, "publicawareness"),
                ReadNonNegativeInt(root, "karma"),
                Convert.ToHexStringLower(SHA256.HashData(
                    Encoding.UTF8.GetBytes(saved.Document.Content))))
            {
                CurrentContextDigest = context,
                // The local store allocates N-format workspace UUIDs. Do not
                // guess identities for arbitrary legacy aliases or XML fields.
                GuidedFacts = capturedOwner is { } owner
                    && Guid.TryParseExact(saved.Id.Value, "N", out var localId) && localId != Guid.Empty
                    ? new(owner, localId,
                        Array.AsReadOnly((saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts ?? []).ToArray()),
                        Array.AsReadOnly((saved.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts ?? []).ToArray()))
                        { RunnerName = root.Elements("name").SingleOrDefault()?.Value ?? "" }
                    : null
            };
            if (!snapshot.IsExact())
            {
                snapshot = null!;
                blocker = "The saved runner projection is incomplete or incoherent.";
                return false;
            }
            return true;
        }
        catch (Exception error) when (error is XmlException
            or InvalidOperationException
            or FormatException
            or OverflowException)
        {
            snapshot = null!;
            blocker = "The saved SR5 runner cannot be projected exactly for After Run entry.";
            return false;
        }
    }

    private static XDocument Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaximumCharacterXmlLength)
        {
            throw new InvalidOperationException("character_xml_size_invalid");
        }
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumCharacterXmlLength
        };
        using var text = new StringReader(xml);
        using XmlReader reader = XmlReader.Create(text, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static bool ReadBool(XElement root, string name)
        => bool.TryParse(RequireSingle(root, name).Value.Trim(), out bool value)
            ? value
            : throw new InvalidOperationException($"invalid_{name}");

    private static int ReadNonNegativeInt(XElement root, string name)
        => int.TryParse(
                RequireSingle(root, name).Value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value)
            && value is >= 0 and <= CharacterAfterRunSettlementRules.MaximumValue
                ? value
                : throw new InvalidOperationException($"invalid_{name}");

    // Character.Load leaves these manual adjustments at zero when unwritten.
    // Earned reputation comes from expenses/improvements/settings, not these
    // fields. Never synthesize it into the saved adjustment or default a
    // malformed present value. Reading must also preserve absence in the XML.
    private static int ReadReputationAdjustment(XElement root, string name)
    {
        XElement[] values = root.Elements().Where(element => element.Name.LocalName == name).Take(2).ToArray();
        if (values.Length == 0) return 0;
        if (values.Length != 1 || values[0].Name != name)
            throw new InvalidOperationException($"invalid_{name}");
        XElement value = values[0];
        if (value.HasAttributes || value.HasElements)
            throw new InvalidOperationException($"invalid_{name}");
        return ReadNonNegativeInt(root, name);
    }

    private static XElement RequireSingle(XElement root, string name)
    {
        XElement[] values = root.Elements(name).Take(2).ToArray();
        return values.Length == 1
            ? values[0]
            : throw new InvalidOperationException($"missing_or_duplicate_{name}");
    }
}
