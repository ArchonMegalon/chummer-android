using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerMagicPage
{
    // The settled read contains current effects in both arrays, not a grade preview.
    // The caller has already checked the screen binding and excluded pending/review UI.
    private void OwnedMetamagics(CharacterCareerMagicRead catalog)
    {
        if (catalog.Family != CharacterCareerInitiationFamily.Magic
            || catalog.OwnedMetamagics is not { Count: > 0 } owned) return;
        MetamagicLine(PhoneStrings.Get("CareerMagicOwnedBenefits", "Owned benefits"));
        foreach (var update in owned)
        {
            MetamagicIdentity(update);
            var effects = MetamagicEffects(update.EffectsAfter, update.InstanceId);
            if (effects is null)
                MetamagicLine(S("Effect details cannot be displayed here."));
            else
                foreach (var effect in effects)
                    MetamagicLine(F("{0}: {1}.", effect.Label, SignedEffect(effect.Value)));
        }
    }

    // Display the reviewed Core snapshots only. Never compile SourceXml, evaluate
    // Rating, change the acquisition grade, or read a modified character to infer effects.
    private void RecompiledMetamagics(CharacterCareerInitiationQuote quote, bool saved = false)
    {
        if (quote.RecompiledMetamagics is not { Count: > 0 } updates) return;
        MetamagicLine(saved ? S("Owned effects saved by this initiation")
            : PhoneStrings.Get("CareerMagicOwnedBenefits", "Owned benefits"));
        foreach (var update in updates)
        {
            var before = MetamagicEffects(update.EffectsBefore, update.InstanceId);
            var after = MetamagicEffects(update.EffectsAfter, update.InstanceId);
            bool paired = before is not null && after is not null
                && before.Select(x => x.Key).Distinct().Count() == before.Length
                && before.Select(x => x.Key).Order(StringComparer.Ordinal)
                    .SequenceEqual(after.Select(x => x.Key).Order(StringComparer.Ordinal));
            MetamagicIdentity(update);
            if (before is null || after is null)
                MetamagicLine(S("Effect details cannot be displayed here."));
            else if (paired)
            {
                foreach (var old in before)
                {
                    var next = after.Single(x => x.Key == old.Key);
                    // Retained values are useful at the next grade too. Keep them
                    // distinct from changes, using only the reviewed snapshots.
                    MetamagicLine(old.Value == next.Value
                        ? PhoneStrings.Format("CareerMagicRetainedEffect", "{0} stays at {1}.", next.Label, SignedEffect(next.Value))
                        : saved ? F("{0}: {1}.", next.Label, SignedEffect(next.Value))
                        : F("{0}: {1} → {2}.", next.Label, SignedEffect(old.Value), SignedEffect(next.Value)));
                }
            }
            else
            {
                // A changed target/shape is not a numeric delta. Preserve both lists
                // without inventing a zero, matching by position, or adding modifiers.
                if (!saved) foreach (var effect in before)
                    MetamagicLine(F("Before: {0}: {1}.", effect.Label, SignedEffect(effect.Value)));
                foreach (var effect in after)
                    MetamagicLine(F(saved ? "{0}: {1}." : "After: {0}: {1}.", effect.Label, SignedEffect(effect.Value)));
            }
        }
    }

    private void MetamagicIdentity(CharacterCareerInitiationMetamagicRecompilation update)
    {
        var instance = MetamagicSnapshot(update.InstanceXml, "metamagic");
        string name = instance?.Element("name")?.Value ?? "";
        MetamagicLine(string.IsNullOrWhiteSpace(name) ? S("Owned metamagic")
            : F("Owned benefit: {0}", MagicCatalogStrings.OptionName("metamagic", update.SourceId.ToString("D"), name)));
        if (int.TryParse(instance?.Element("grade")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int grade))
            MetamagicLine(F("Learned at initiation grade {0}.", grade));
    }

    private void MetamagicLine(string text)
    {
        var label = NativeTheme.Body(text);
        label.AutomationId = "career-magic-owned-effect";
        SemanticProperties.SetDescription(label, text);
        _body.Add(label);
    }

    private static string SignedEffect(decimal value)
        => value.ToString("+0.############################;-0.############################;0", CultureInfo.CurrentUICulture);

    private sealed record MetamagicEffect(string Key, string Label, decimal Value);

    private static MetamagicEffect[]? MetamagicEffects(IReadOnlyList<string> snapshots, Guid owner)
    {
        List<MetamagicEffect> result = [];
        foreach (string snapshot in snapshots)
        {
            var effect = MetamagicSnapshot(snapshot, "improvement");
            // These are the flat, unconditional numeric snapshot forms currently
            // emitted by Core's metamagic compiler. Unknown semantics get no number.
            string[] fields = ["target", "unique", "improvedname", "sourcename", "min", "max", "aug", "augmax", "val", "rating",
                "exclude", "condition", "improvementttype", "improvementsource", "custom", "customname", "customid", "customgroup",
                "addtorating", "enabled", "order", "notes", "notesColor"];
            if (effect is null || effect.Elements().Any(x => !fields.Contains(x.Name.LocalName))
                || !Guid.TryParse(effect.Element("sourcename")?.Value, out var source) || source != owner
                || effect.Element("improvementsource")?.Value != "Metamagic"
                || effect.Element("enabled")?.Value is not ("1" or "True" or "true")
                || effect.Element("addtorating")?.Value is not ("0" or "False" or "false")
                || effect.Element("custom")?.Value is not ("0" or "False" or "false")
                || new[] { "target", "unique", "exclude", "condition", "customname", "customid", "customgroup" }
                    .Any(x => !string.IsNullOrEmpty(effect.Element(x)?.Value))
                || new[] { "min", "max", "aug", "augmax" }.Any(x => !decimal.TryParse(effect.Element(x)?.Value,
                    NumberStyles.Number, CultureInfo.InvariantCulture, out var bound) || bound != 0)
                || !decimal.TryParse(effect.Element("rating")?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var rating) || rating != 1
                || !decimal.TryParse(effect.Element("val")?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)) return null;
            string kind = effect.Element("improvementttype")?.Value ?? "";
            string target = effect.Element("improvedname")?.Value ?? "";
            string? label = kind switch
            {
                "Skill" when !string.IsNullOrWhiteSpace(target) => F("{0} modifier", SkillCatalogStrings.EffectTargetName(target)),
                "PathogenContactResist" => S("Contact pathogen resistance"),
                "PathogenIngestionResist" => S("Ingested pathogen resistance"),
                "PathogenInhalationResist" => S("Inhaled pathogen resistance"),
                "PathogenInjectionResist" => S("Injected pathogen resistance"),
                "ToxinContactResist" => S("Contact toxin resistance"),
                "ToxinIngestionResist" => S("Ingested toxin resistance"),
                "ToxinInhalationResist" => S("Inhaled toxin resistance"),
                "ToxinInjectionResist" => S("Injected toxin resistance"),
                _ => null
            };
            if (label is null || kind != "Skill" && target.Length != 0) return null;
            result.Add(new(kind + "\0" + target, label, value));
        }
        return result.ToArray();
    }

    private static XElement? MetamagicSnapshot(string xml, string root)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_048_576 });
            var element = XElement.Load(reader);
            return element.Name == root && !element.HasAttributes
                && !element.Elements().GroupBy(x => x.Name).Any(x => x.Count() != 1)
                && (root != "improvement" || (!element.Elements().Any(x => x.HasAttributes || x.HasElements || x.Name.Namespace != XNamespace.None)
                    && !element.Nodes().OfType<XText>().Any(x => !string.IsNullOrWhiteSpace(x.Value))))
                ? element : null;
        }
        catch (XmlException) { return null; }
    }
}
