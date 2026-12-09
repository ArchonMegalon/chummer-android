using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

// Display data and explicit player choices only. No source XML, Core capability,
// provider request or mutation is retained by the editor.
internal sealed record CompletionQualityChoiceOption(string Id, string Name, string Type,
    int Rating, int SourceKarma, string? FollowUp, bool Original, bool Selectable);

internal sealed record NativeCompletionQualitySnapshot(string Identity,
    CompletionQualityBundleStatus Status, IReadOnlyList<CompletionQualityChoiceOption> Options,
    bool PendingCommand);

internal sealed class CompletionQualityChoiceDraft
{
    internal NativeCompletionQualitySnapshot Snapshot { get; }
    internal CompletionQualityBundleSelection Selection { get; private set; }
    private readonly Dictionary<string, CompletionQualityChoiceOption> _options;
    private readonly HashSet<string> _originals;
    private string? _displayedContactReview;
    private string? _renderableContactReview;

    internal CompletionQualityChoiceDraft(NativeCompletionQualitySnapshot snapshot)
    {
        Snapshot = snapshot;
        var selection = snapshot.Status.Selection ?? throw new ArgumentException("Quality selection unavailable.");
        Selection = selection with { SelectedOptionIds = selection.SelectedOptionIds.ToArray(),
            RemovedOriginalOptionIds = selection.RemovedOriginalOptionIds.ToArray(),
            AcceptedNegativeOptionIds = selection.AcceptedNegativeOptionIds.ToArray(),
            Equipment = CompletionEquipmentChoices.Copy(selection.Equipment) };
        _options = snapshot.Options.ToDictionary(x => x.Id, StringComparer.Ordinal);
        _originals = snapshot.Options.Where(x => x.Original).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
    }

    internal bool MatchesQuote => Snapshot.Status.Quote is { } quote
        && CharacterCreationFinalizationDigest.Compute(Selection) == quote.SelectionDigest;
    internal bool CanEdit => !Snapshot.PendingCommand && Snapshot.Status.State != "confirmed"
        && Snapshot.Status.ExpiresUtc > DateTimeOffset.UtcNow;
    internal bool CanConfirm => CanEdit && MatchesQuote
        && Snapshot.Status.Quote is { CanConfirm: true, Blockers.Count: 0 } quote
        && (quote.AddedContacts is not { Count: > 0 }
            || Selection.SupportsQualityContactReviewV1 && _displayedContactReview == quote.ReviewDigest);

    // The page renders these exact Core-priced additions before enabling Confirm.
    // A cold reopen creates a new draft and must display them again.
    internal string[]? ContactReviewLines(Func<string, string, object[], string> text)
    {
        if (!MatchesQuote || Snapshot.Status.Quote is not { } quote) return null;
        if (quote.AddedContacts is not { Count: > 0 } contacts) return [];
        if (!Selection.SupportsQualityContactReviewV1 || contacts.Count > 32
            || quote.Balances.ContactsKarmaCost is not (>= 0)
            || contacts.Any(c => c is null || c.Identity is null || string.IsNullOrWhiteSpace(c.Identity.Name)
                || c.Connection < 0 || c.Loyalty < 0 || c.ContactPointCost < 0 || c.IsAbsent)) return null;
        var lines = new List<string>();
        foreach (var contact in contacts)
        {
            string pool = contact.CountsAgainstHighPlacesBudget
                ? text("Quality.ContactQualityPool", "points from this quality", [])
                : text("Quality.ContactOrdinaryPool", "regular contact points", []);
            lines.Add(text("Quality.ContactSuggestion",
                "Suggested contact: {0} · Connection {1}, Loyalty {2} · {3} contact points ({4})",
                [contact.Identity.Name, contact.Connection, contact.Loyalty, contact.ContactPointCost, pool]));
            var identity = contact.Identity;
            Detail("Role", "Role: {0}", identity.Role);
            Detail("Location", "Location: {0}", identity.Location);
            Detail("Notes", "Notes: {0}", identity.Notes);
            Detail("CustomName", "Custom name: {0}", identity.CustomName);
            Detail("Metatype", "Metatype: {0}", identity.Metatype);
            Detail("Gender", "Gender: {0}", identity.Gender);
            Detail("Age", "Age: {0}", identity.Age);
            Detail("Type", "Contact type: {0}", identity.ContactType);
            Detail("Payment", "Preferred payment: {0}", identity.PreferredPayment);
            Detail("Hobbies", "Hobbies/vice: {0}", identity.HobbiesVice);
            Detail("PersonalLife", "Personal life: {0}", identity.PersonalLife);
            Detail("GroupName", "Group name: {0}", identity.GroupName);
            if (contact.IsGroup) lines.Add(text("Quality.ContactGroup", "Group contact", []));
            if (contact.Free) lines.Add(text("Quality.ContactFree", "Free contact", []));
            if (contact.Family) lines.Add(text("Quality.ContactFamily", "Family contact", []));
            if (contact.Blackmail) lines.Add(text("Quality.ContactBlackmail", "Blackmailed contact", []));
        }
        lines.Add(text("Quality.ContactCostSummary",
            "Added contacts: {0} quality points; {1} regular contact points. Total contact Karma after these choices: {2}.",
            [contacts.Where(c => c.CountsAgainstHighPlacesBudget).Sum(c => (long)c.ContactPointCost),
             contacts.Where(c => c.CountsAgainstContactBudget).Sum(c => (long)c.ContactPointCost), quote.Balances.ContactsKarmaCost.Value]));
        _renderableContactReview = quote.ReviewDigest;
        return lines.ToArray();

        void Detail(string key, string fallback, string? value)
        {
            if (!string.IsNullOrEmpty(value)) lines.Add(text("Quality.Contact" + key, fallback, [value]));
        }
    }

    internal void MarkContactReviewDisplayed(string reviewDigest)
    {
        if (MatchesQuote && Selection.SupportsQualityContactReviewV1
            && _renderableContactReview == reviewDigest
            && Snapshot.Status.Quote?.ReviewDigest == reviewDigest)
            _displayedContactReview = reviewDigest;
    }

    internal bool Choose(string id, bool selected)
    {
        if (!CanEdit
            || !_options.TryGetValue(id, out var option)
            || selected && !option.Original && !option.Selectable) return false;
        var ids = Selection.SelectedOptionIds.ToHashSet(StringComparer.Ordinal);
        if (selected ? !ids.Add(id) : !ids.Remove(id)) return false;
        if (ids.Count > 256) return false;
        Selection = Selection with { Mode = "custom", SelectedOptionIds = Ordered(ids),
            RemovedOriginalOptionIds = Ordered(_originals.Except(ids)),
            // Choosing a negative option does not itself grant consent. Removing
            // and adding it again requires a new explicit acknowledgement.
            AcceptedNegativeOptionIds = Ordered(Selection.AcceptedNegativeOptionIds.Where(ids.Contains)) };
        return true;
    }

    internal bool AcceptNegative(string id, bool accepted)
    {
        if (!CanEdit
            || !_options.TryGetValue(id, out var option) || option.Original || option.Type != "Negative"
            || !Selection.SelectedOptionIds.Contains(id, StringComparer.Ordinal)) return false;
        var ids = Selection.AcceptedNegativeOptionIds.ToHashSet(StringComparer.Ordinal);
        if (accepted ? !ids.Add(id) : !ids.Remove(id)) return false;
        Selection = Selection with { Mode = "custom", AcceptedNegativeOptionIds = Ordered(ids) };
        return true;
    }

    internal bool Skip()
    {
        if (!CanEdit) return false;
        Selection = Selection with { Mode = "skip", SelectedOptionIds = Ordered(_originals),
            RemovedOriginalOptionIds = [], AcceptedNegativeOptionIds = [] };
        return true;
    }

    internal bool ChooseEquipment(string id)
    {
        if (!CanEdit || Snapshot.Status.Quote?.Equipment is not { } offer) return false;
        Selection = Selection with { Equipment = CompletionEquipmentChoices.Choose(offer, Selection.Equipment, id) };
        return true;
    }

    private static string[] Ordered(IEnumerable<string> ids) => ids.Order(StringComparer.Ordinal).ToArray();
}
