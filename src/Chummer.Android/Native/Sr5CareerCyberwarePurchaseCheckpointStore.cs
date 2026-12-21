using System.Text.Json;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public sealed class PreferencesSr5CareerCyberwarePurchaseCheckpointStore(CareerCommerceOwnerAdmission admission)
    : ISr5CareerCyberwarePurchaseCheckpointStore
{
    private const string KeyPrefix = "chummer.android.sr5-career-cyberware-purchase.v1.";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    public Sr5CareerCyberwarePurchaseCheckpoint? Read(CharacterWorkspaceId workspaceId)
    {
        string key = Key(workspaceId);
        if (!Preferences.Default.ContainsKey(key))
            return null;
        string payload = Preferences.Default.Get(key, string.Empty);
        try
        {
            Sr5CareerCyberwarePurchaseCheckpoint? checkpoint =
                JsonSerializer.Deserialize<Sr5CareerCyberwarePurchaseCheckpoint>(payload, Json);
            if (checkpoint is not null)
                return checkpoint;
        }
        catch (JsonException)
        {
            // Preserve the original bytes. An unreadable record is not an absent draft.
        }
        // An invalid schema makes this an in-memory blocked result. The service
        // must not reconcile or persist it over the evidence in Preferences.
        return new Sr5CareerCyberwarePurchaseCheckpoint(
            string.Empty, workspaceId, -1, string.Empty, string.Empty,
            Sr5CareerCyberwarePurchaseService.EmptySelection,
            Sr5CareerCyberwarePurchasePhase.RecoveryUnknown, Command: null, Receipt: null);
    }

    public void Write(Sr5CareerCyberwarePurchaseCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (!checkpoint.BelongsTo(checkpoint.WorkspaceId))
            throw new InvalidOperationException("The Cyberware purchase checkpoint is not structurally bound.");
        Preferences.Default.Set(
            Key(checkpoint.WorkspaceId),
            JsonSerializer.Serialize(checkpoint, Json));
    }

    public void Clear(CharacterWorkspaceId workspaceId)
        => Preferences.Default.Remove(Key(workspaceId));

    private string Key(CharacterWorkspaceId workspaceId) => admission.CheckpointKey(KeyPrefix, workspaceId);
}
