using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyCentaurFinalized10691(WorkspaceStoredDocument finished,
        CharacterCreationLifeModuleFinalizationBudgetQuote budget, WorkspaceStoredDocument reopened,
        ICharacterSourceDataResolver resolver)
    {
        const string id = "8768ec05-4fbb-43ae-b3ba-94ba57610069";
        RequireSameRewardDocument(finished, reopened);
        var coreCareer = WorkspaceWizardTransaction.ReadAdvancement(reopened, resolver, attributes: true);
        var coreMagic = coreCareer.Attributes.SingleOrDefault(row => row.Identity.Abbreviation == "MAG");
        Require(coreMagic is { EffectiveValue: 1, TargetValue: 2, KarmaCost: 10, AvailableKarma: 7, CanAdvance: false }
            && coreCareer.OmittedCount == 0, "Core Career wizard did not consume source-owned innate MAG exactly.");
        var root = XElement.Parse(reopened.Document.Content);
        Require(root.Element("metatype")?.Value == "Centaur"
            && new[] { "metatypeid", "metatypeguid" }.All(field => root.Element(field)?.Value == id)
            && new[] { "metavariantid", "metavariantguid" }.All(field => root.Element(field)?.Value == Guid.Empty.ToString("D"))
            && root.Element("metatypebp")?.Value == "60", "Cold-saved Centaur identity or actual 60-Karma debit changed.");
        Require(root.Element("magenabled")?.Value == "True" && root.Element("critter")?.Value == "True"
            && root.Element("resenabled")?.Value == "False", "Centaur innate MAG/critter flags or dormant RES changed.");
        Require(root.Element("walk")?.Value == "1/1/0" && root.Element("run")?.Value == "4/0/0"
            && root.Element("sprint")?.Value == "4/1/0", "Centaur source movement triples changed.");
        var racial = root.Element("qualities")!.Elements("quality").Where(q => q.Element("qualitysource")?.Value == "Metatype").ToArray();
        Require(racial.Select(q => q.Element("name")!.Value).Order().SequenceEqual(new[]
            { "Low-Light Vision", "Magic Sense", "Natural Weapon: Kick (Centaur)", "Thermographic Vision" }.Order()),
            "Centaur lost a racial sense/weapon quality or acquired another species' grants.");
        var kickQuality = racial.Single(q => q.Element("name")?.Value == "Natural Weapon: Kick (Centaur)");
        var weapon = root.Element("weapons")!.Elements("weapon").Single();
        Require(weapon.Element("name")?.Value == "Kick (Centaur)"
            && weapon.Element("parentid")?.Value == kickQuality.Element("guid")?.Value
            && weapon.Element("guid")?.Value == kickQuality.Element("weaponguid")?.Value,
            "Centaur must retain exactly one reciprocally owned Kick.");
        var powers = root.Element("critterpowers")!.Elements("critterpower").ToArray();
        Require(powers.Select(p => p.Element("sourceid")!.Value).SequenceEqual(new[]
            { "4f694634-7c91-4534-a9ff-7f8ae3002a1e", "9fc065db-9d63-4e8b-aba9-e19dfba07652" })
            && powers[1].Element("extra")?.Value == "Kick: DV ({STR} + 2)P, AP +1, +1 Reach",
            "Centaur saved power identities/order or forced Natural Weapon selection changed.");
        var sheet = ReadRacialSheet8590(reopened, resolver);
        Require(sheet.UnavailableReason is null, "Current Centaur sheet unavailable: " + sheet.UnavailableReason);
        Require(sheet.GrantedTraits.Count(t => t.ParentMetatypeId == Guid.Parse(id)) == 6,
            "Current Centaur grant reconstruction lost exact racial ownership.");
        Require(sheet.OtherPoolsAndModifiers["LifestyleCost"] == 150,
            "Centaur's 150-percent lifestyle modifier was lost or applied twice.");
        Require(sheet.RuleModifiers?.Count(modifier => modifier.Kind == CharacterSheetRuleModifierKind.AdditionalLimb
            && modifier.Target == "leg" && modifier.Value == 2 && modifier.OwnerId == Guid.Parse(id)) == 1,
            "The current rules consumer lost Centaur's two additional legs or their owner.");
        Require(root.Element("attributes")!.Elements("attribute").Single(row => row.Element("name")?.Value == "MAG")
            .Element("totalvalue")?.Value == "1", "Centaur innate MAG was lost or double-counted.");
        Require(decimal.Parse(root.Element("karma")!.Value, CultureInfo.InvariantCulture) == budget.KarmaCarried,
            "Centaur saved Karma differs from the exact finalization budget.");
        Console.WriteLine("CENTAUR_FINALIZED_10691 " + JsonSerializer.Serialize(new
        {
            optionId = id, speciesKarma = 60, karmaCarried = budget.KarmaCarried, careerNuyen = budget.CareerNuyen,
            racialOwners = racial.Select(q => new { sourceId = q.Element("sourceid")!.Value, ownerId = q.Element("guid")!.Value }),
            weaponOwner = weapon.Element("guid")!.Value, powerOwners = powers.Select(p => p.Element("guid")!.Value),
            walk = "1/1/0", run = "4/0/0", sprint = "4/1/0", lifestylePercent = 150,
            currentMovement = sheet.Movement, reopened.ContentRevision, reopened.SavedRevision
        }));
    }
}
