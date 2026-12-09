using System.Reflection;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyPixieCheckpoint10679(WorkspaceStoredDocument saved,
        ICharacterSourceDataResolver resolver)
    {
        // Start with the genuinely finalized archive and its unchanged source
        // owners. Only revision metadata varies in these detached read probes.
        var qualityGraph = typeof(CharacterCareerQualityTransaction).Assembly
            .GetType("Chummer.Application.Characters.CharacterCareerQualityGraph")!;
        var readQualityIdentities = qualityGraph.GetMethod("TryReadIdentities", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool ReadsQualityRows(string xml) => (bool)readQualityIdentities.Invoke(null, new object?[] { xml, null })!;
        Require(ReadsQualityRows(saved.Document.Content), "Genuine native LifeModule rows must not withdraw unrelated Career quality authority.");
        var malformedModule = XElement.Parse(saved.Document.Content);
        var nativeModule = malformedModule.Element("qualities")!.Elements("quality")
            .First(row => row.Element("qualitytype")?.Value == "LifeModule");
        nativeModule.SetElementValue("qualitysource", "Selected");
        Require(!ReadsQualityRows(malformedModule.ToString(SaveOptions.DisableFormatting)),
            "A native module type with an ordinary selected origin must be refused.");
        Console.WriteLine("PASS Pixie10679 native LifeModule quality identities; rejects mismatched module origin.");
        var context = resolver.TryCreateContext(saved.Document.Content)!;
        var proof = typeof(CharacterCreationLifeModulePixie9115).GetNestedType(
            "SavedPowerAuthority9142", BindingFlags.NonPublic)!;
        var observe = proof.GetMethod("TryObserve", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Admits(WorkspaceStoredDocument value)
            => (bool)observe.Invoke(null, new object?[] { value, context, null })!;

        Require(saved.ContentRevision == saved.SavedRevision && Admits(saved),
            "Finalized Pixie checkpoint must have genuine current read authority.");
        Require(Admits(saved with { ContentRevision = saved.ContentRevision + 1 }),
            "A committed dirty revision must remain readable before the Career checkpoint.");
        Require(!Admits(saved with { SavedRevision = 0 })
            && !Admits(saved with { SavedRevision = saved.ContentRevision + 1 }),
            "Absent or future checkpoints must not grant Pixie read authority.");
        long creationCheckpoint = saved.Document.AuxiliaryState.CharacterCreationFinalizationReceipts!
            .Single().Receipt.SavedRevision;
        Require(!Admits(saved with { SavedRevision = creationCheckpoint - 1 }),
            "The checkpoint must cover the authentic creation receipt.");

        var compatible = XElement.Parse(saved.Document.Content);
        compatible.SetElementValue("metatypeguid", CharacterCreationLifeModulePixie9115.SourceId.ToUpperInvariant());
        compatible.SetElementValue("metavariantguid", Guid.Empty.ToString("D"));
        foreach (var power in compatible.Element("critterpowers")!.Elements())
        {
            power.Element("count")?.Remove();
            power.SetElementValue("counttowardslimit", "False");
            foreach (string field in new[] { "grade", "karma", "points", "sortorder" })
                power.SetElementValue(field, "0");
        }
        Require(Admits(PixieObservation9150(saved, compatible)),
            "Compatible saved aliases and native power defaults must preserve genuine ownership.");
        var foreign = new XElement(compatible);
        foreign.SetElementValue("metatypeguid", "a53d885d-a4a4-443d-b6a6-b0a55b0a96c7");
        Require(!Admits(PixieObservation9150(saved, foreign)),
            "Conflicting saved aliases must not borrow the Pixie creation archive.");
        var duplicate = new XElement(compatible);
        duplicate.Add(new XElement(duplicate.Element("metatypeguid")!));
        Require(!Admits(PixieObservation9150(saved, duplicate)),
            "Duplicate saved aliases must be refused.");
        Console.WriteLine("PASS Pixie10679 checkpoint read authority: saved/dirty; rejects absent/future/pre-creation checkpoints.");
        Console.WriteLine("PASS Pixie10679 compatible saved aliases/native defaults; rejects foreign/duplicate aliases.");
        var attributes = WorkspaceWizardTransaction.ReadAdvancement(saved, resolver, attributes: true);
        Require(attributes.Attributes.Any(row => row.Identity.Abbreviation == "MAG"
                && row.EffectiveValue == 1 && row.KarmaPoints == 0 && row.KarmaCost == 10),
            "Typed Career must admit innate MAG with the exact source-owned enable marker.");
        foreach (string mutation in new[] { "unknown-unique", "numeric-marker", "duplicate-marker" })
        {
            var changed = XElement.Parse(saved.Document.Content);
            var marker = changed.Element("improvements")!.Elements("improvement")
                .Single(row => row.Element("unique")?.Value == "enableattribute"
                    && row.Element("improvedname")?.Value == "MAG"
                    && row.Element("improvementsource")?.Value == "Metatype");
            if (mutation == "unknown-unique") marker.SetElementValue("unique", "unsupported10679");
            else if (mutation == "numeric-marker") marker.SetElementValue("aug", "1");
            else marker.AddAfterSelf(new XElement(marker));
            bool admitted;
            try { admitted = WorkspaceWizardTransaction.ReadAdvancement(PixieObservation9150(saved, changed), resolver, true)
                    .Attributes.Any(row => row.Identity.Abbreviation == "MAG"); }
            catch (InvalidOperationException) { admitted = false; }
            Require(!admitted, "Typed Career admitted an unproven MAG marker: " + mutation);
        }
        Console.WriteLine("PASS Pixie10679 typed MAG quote; rejects unknown, numeric and duplicate enable markers.");
    }
}
