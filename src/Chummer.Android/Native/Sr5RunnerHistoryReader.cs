using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>Read-only observation; the coordinator supplies owner and snapshot admission.</summary>
internal static class Sr5RunnerHistoryReader
{
    internal static async Task<WorkspaceChangeHistoryResult?> ReadAsync(
        Func<CancellationToken, Task<WorkspaceDocumentSnapshot>> read,
        Func<bool> current,
        Func<WorkspaceDocumentSnapshot, bool> admits,
        Func<WorkspaceDocumentSnapshot, WorkspaceDocumentSnapshot, bool> same,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!current()) return null;
        WorkspaceDocumentSnapshot first = await read(token);
        token.ThrowIfCancellationRequested();
        if (!current() || !admits(first)) return null;

        // Use the entire admitted saved document, including typed auxiliary receipts.
        // Never reconstruct a snapshot from the overview or character XML.
        WorkspaceChangeHistoryResult result = WorkspaceChangeHistory.Project(first, limit: 30);
        token.ThrowIfCancellationRequested();
        if (!current()) return null;
        WorkspaceDocumentSnapshot verified = await read(token);
        token.ThrowIfCancellationRequested();
        return current() && admits(verified) && same(first, verified) ? result : null;
    }
}
