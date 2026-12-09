using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Run.Contracts.Community;

namespace Chummer.Android.Platform;

// The installation is supplied by the signed account transport, never by UI.
public sealed record AndroidLifeModuleSuggestionInput(LifeModuleSuggestionBinding Binding,
    LifeModuleSuggestionContext Context, string TurnSeedDigest);

public sealed record AndroidLifeModuleSuggestionResult(string Status,
    LifeModuleSuggestionResponse? Response = null, bool Admitted = false);

internal static class AndroidLifeModuleSuggestions
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    internal static AndroidLifeModuleSuggestionInput Capture(AndroidLifeModuleSuggestionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);
        // Capture every mutable array before the first await or background task.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(input, Json);
        if (bytes.Length > 16 * 1024) throw new ArgumentException("Suggestion context is oversized.");
        var captured = JsonSerializer.Deserialize<AndroidLifeModuleSuggestionInput>(bytes, Json)!;
        Validate(captured);
        return captured;
    }

    internal static void Validate(AndroidLifeModuleSuggestionInput input)
    {
        var b = input.Binding; var c = input.Context;
        if (b is null || c is null || !Digest(input.TurnSeedDigest)
            || !Id(b.WorkspaceId) || b.WorkspaceRevision is < 0 or > 9_007_199_254_740_991
            || !Id(b.DecisionId) || !Id(b.PromptId) || !Digest(b.CheckpointDigest)
            || !Digest(b.SourceDigest) || !Digest(b.DecisionDigest) || !Digest(b.ContextDigest)
            || c.Edition is not ("sr5" or "sr6") || c.SettingYear is < 2000 or > 2200
            || !Id(c.Locale) || c.Locale.Length > 32 || !Plain(c.ExpectedAnswer, 240)
            || c.AnswerKind is not ("city" or "region" or "person-name" or "organization-name" or "narrative-text")
            || c.Facts is not { Length: <= 12 } || c.LocationFactIds is not { Length: <= 4 }) throw Invalid();
        foreach (var f in c.Facts)
            if (f is null || !Id(f.FactId) || !Id(f.AcceptedDecisionId) || !Digest(f.FactDigest)
                || f.Kind is not ("history" or "city" or "region" or "relationship") || !Plain(f.Text, 240)
                || f.SourceAnchorIds is not { Length: > 0 and <= 4 } || f.SourceAnchorIds.Any(x => !Id(x))
                || f.SourceAnchorIds.Distinct(StringComparer.Ordinal).Count() != f.SourceAnchorIds.Length) throw Invalid();
        if (c.Facts.Select(f => f.FactId).Distinct(StringComparer.Ordinal).Count() != c.Facts.Length
            || c.LocationFactIds.Distinct(StringComparer.Ordinal).Count() != c.LocationFactIds.Length
            || c.LocationFactIds.Any(id => !c.Facts.Any(f => f.FactId == id && f.Kind is "city" or "region"))
            || LifeModuleSuggestionIdentity.ContextDigest(c) != b.ContextDigest) throw Invalid();
    }

    internal static bool Matches(LifeModuleSuggestionResponse? response, AndroidLifeModuleSuggestionInput input)
    {
        if (response is null || response.Schema != LifeModuleSuggestionIdentity.ResponseSchema
            || response.Binding != input.Binding || response.ContextState != (input.Context.LocationFactIds.Length == 0
                ? "location-missing" : "installation-supplied-location")
            || response.Status is not ("completed" or "not-requested" or "not-dispatched" or "unavailable"
                or "outcome-unknown" or "context-needed" or "provider-not-ready" or "admitted-not-started") || response.Suggestions is null) return false;
        if (response.AdmissionState is not ("not-admitted" or "admitted" or "unknown")) return false;
        if (response.Status is "not-requested" or "provider-not-ready" && response.AdmissionState != "not-admitted") return false;
        if (response.Status is "completed" or "admitted-not-started" && response.AdmissionState != "admitted") return false;
        bool needsLocation = (input.Context.AnswerKind is "city" or "region") && input.Context.LocationFactIds.Length == 0;
        if (needsLocation != (response.Status == "context-needed")) return false;
        if (response.Status != "completed") return response.Suggestions.Count == 0;
        if (response.Suggestions.Count is < 3 or > 5) return false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var suggestion in response.Suggestions)
        {
            if (suggestion is null || !OutputPlain(suggestion.Answer, 120) || suggestion.Context is null
                || suggestion.Context.Length != 0 && !OutputPlain(suggestion.Context, 180)) return false;
            string normalized = string.Join(' ', suggestion.Answer.Normalize(NormalizationForm.FormKC)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (normalized.Equals("Custom", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("Custom ·", StringComparison.OrdinalIgnoreCase) || !seen.Add(normalized)) return false;
        }
        return true;
    }

    internal static string Hash(object value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Json)));
    internal static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static bool Id(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 && value == value.Trim()
        && !value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate)
        && value.IsNormalized(NormalizationForm.FormC);
    internal static bool Plain(string? value, int length) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= length && value == value.Trim()
        && !value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate
            || "<>[]{}\\`".Contains(c)) && value.IsNormalized(NormalizationForm.FormC) && !value.Contains("://", StringComparison.Ordinal)
        && !value.Contains("www.", StringComparison.OrdinalIgnoreCase);
    private static bool OutputPlain(string value, int length) => Plain(value, length) && !value.Any(c => "*#|".Contains(c));
    private static ArgumentException Invalid() => new("Invalid suggestion context.");
}

// Deliberately no automatic retry. A durable admission wins over any later
// not-requested/not-dispatched response, even after process death.
internal static class LifeModuleSuggestionProtocol
{
    internal static async Task<AndroidLifeModuleSuggestionResult> RunAsync(
        LifeModuleSuggestionFenceStore store, string scope, string binding,
        bool explicitRequest, bool aiConsent, bool externalConsent, Func<bool> current,
        Func<bool, Task<AndroidLifeModuleSuggestionResult>> send, bool explicitRecovery = false)
    {
        if (!current()) return new("stale");
        var state = store.Read(scope, binding);
        if (state == SuggestionFenceState.Conflict) return new("conflict");
        bool admitted = state == SuggestionFenceState.Admitted;
        if (!admitted && (explicitRecovery || !explicitRequest || !aiConsent || !externalConsent)) return new("not-requested");
        var observed = await send(false);
        if (!current()) return new("stale");
        if (admitted)
        {
            // Only the typed exact server admission can offer recovery. The
            // server still owns the single paid claim/start CAS; no fence resets.
            if (!explicitRecovery || observed.Status != "admitted-not-started"
                || observed.Response?.AdmissionState != "admitted")
                return observed with { Admitted = true };
            if (!current()) return new("stale", Admitted: true);
            try { return (await send(true)) with { Admitted = true }; }
            catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException)
            { return new("outcome-unknown", Admitted: true); }
        }
        if (observed.Response is null) return observed;
        if (observed.Status == "provider-not-ready" && observed.Response.AdmissionState == "not-admitted")
            return observed; // No admission and no dispatch: keep first use available.
        if (observed.Status != "not-requested")
        {
            // Unknown outcomes remain fenced; a typed context-needed response
            // is the only other non-startable observation, never retry authority.
            bool retain = observed.Status != "context-needed";
            if (retain) store.Claim(scope, binding);
            return observed with { Admitted = retain };
        }
        if (observed.Response.AdmissionState != "not-admitted") return new("unavailable");
        if (!explicitRequest || !aiConsent || !externalConsent || !current()) return observed;
        if (!store.Claim(scope, binding)) return (await send(false)) with { Admitted = true };
        if (!current()) return new("stale", Admitted: true);
        try { return (await send(true)) with { Admitted = true }; }
        catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException)
        { return new("outcome-unknown", Admitted: true); }
    }
}
