using System.Text.Json;
using Chummer.Presentation;

namespace Chummer.Android.Platform;

public sealed partial class AndroidRuleEnvironmentTransferJournal
{
    // One staging file under the existing cross-instance/process writer lease.
    // This is a disposable copy, never the saved runner or a resumable writer.
    private string PortableExportPath => Path.Combine(_root, "portable-export.json");
    private string PortableExportContentPath => Path.Combine(_root, "portable-export.tmp");
    internal sealed record PortableExportPending(string OwnerKey, int RequestCode, bool PickerStarted);

    internal PortableExportPending? ReadPortableExportPending()
    {
        if (!HasRestoreRoot()) return null;
        using var lease = Enter();
        // A live writer holds Enter across the picker and provider callback.
        // Obtaining it proves there is no writer whose staging file we can remove.
        File.Delete(PortableExportContentPath);
        return ReadPortableExportPendingUnderLease();
    }

    private PortableExportPending? ReadPortableExportPendingUnderLease()
    {
        try
        {
            // Only confirmed absence is empty; permission/I/O failures must not
            // allow a successor while the earlier external result is unresolved.
            _ = File.GetAttributes(PortableExportPath);
            var pending = Read<PortableExportPending>(PortableExportPath, 1024);
            if (pending.OwnerKey is not { Length: 64 } || !PortableRunnerDocumentRequestCodes.Contains(pending.RequestCode)) throw Invalid();
            return pending;
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException) { throw Invalid(); }
    }

    internal static bool IsPortableExportOwner(PortableExportPending pending, string owner)
        => pending.OwnerKey == Key(owner);

    internal void AcknowledgePortableExport(PortableExportPending expected, string owner)
    {
        using var lease = Enter();
        if (!IsPortableExportOwner(expected, owner) || ReadPortableExportPendingUnderLease() != expected) throw Invalid();
        File.Delete(PortableExportContentPath);
        File.Delete(PortableExportPath);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }

    private void ReplacePortableExportState(string path, ReadOnlySpan<byte> bytes)
    {
        string next = path + ".next";
        File.Delete(next);
        // Fixed-size state and a fixed sibling prevent unbounded crash leftovers.
        using (var file = new FileStream(next, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            file.Write(bytes);
            file.Flush(true);
        }
        File.Move(next, path, overwrite: true);
        AndroidPrivateFileDurability.SyncDirectory(_root);
    }

    internal PortableExportOperation BeginPortableExport(string owner)
    {
        IDisposable lease = Enter();
        try
        {
            if (ReadPortableExportPendingUnderLease() is not null)
                throw new IOException("Check the previous export in Android Files and acknowledge its interrupted result first.");
            File.Delete(PortableExportContentPath);
            // Never wrap/reuse codes: a restored Activity can still deliver an old
            // callback. Persist before issuing; preparation cancellation consumes it.
            string counter = Path.Combine(_root, "portable-export-request.json");
            int previous = File.Exists(counter) ? Read<int>(counter, 32) : PortableRunnerDocumentRequestCodes.First - 1;
            if (previous < PortableRunnerDocumentRequestCodes.First - 1 || previous >= PortableRunnerDocumentRequestCodes.Last)
                throw new IOException("Portable export request identities are unavailable. Keep the saved runner on this device.");
            int code = previous + 1;
            ReplacePortableExportState(counter, JsonSerializer.SerializeToUtf8Bytes(code));
            var pending = new PortableExportPending(Key(owner), code, false);
            ReplacePortableExportState(PortableExportPath, JsonSerializer.SerializeToUtf8Bytes(pending));
            try
            {
                var content = new FileStream(PortableExportContentPath, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 32 * 1024, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
                return new(this, pending, content, lease);
            }
            catch
            {
                File.Delete(PortableExportPath);
                AndroidPrivateFileDurability.SyncDirectory(_root);
                throw;
            }
        }
        catch { lease.Dispose(); throw; }
    }

    internal sealed class PortableExportOperation(AndroidRuleEnvironmentTransferJournal journal,
        PortableExportPending pending, FileStream content, IDisposable lease) : IDisposable
    {
        private bool _pickerStarted;
        private bool _settled;
        private bool _disposed;
        internal int RequestCode => pending.RequestCode;
        internal Stream Content => content;

        // Keep the entire export task/result in this short-lived frame. Neither
        // its continuation snapshot nor archive bytes escape into the picker await.
        internal async Task PrepareAsync(Func<Task<WorkspaceRuleEnvironmentExport>> export,
            Func<WorkspaceRuleEnvironmentExport, bool> isExpected, CancellationToken ct)
        {
            WorkspaceRuleEnvironmentExport? captured = null;
            try
            {
                captured = await export().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (!isExpected(captured)) throw new OperationCanceledException("The original export context changed.");
                WorkspacePortableRunnerFile.WriteTo(content, captured, ct);
                content.Flush();
                content.Position = 0;
            }
            finally
            {
                captured?.Dispose();
                captured = null;
            }
        }

        internal void MarkPickerStarted()
        {
            journal.ReplacePortableExportState(journal.PortableExportPath,
                JsonSerializer.SerializeToUtf8Bytes(pending with { PickerStarted = true }));
            _pickerStarted = true;
        }

        internal void Settle() => _settled = true;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                content.Dispose();
                File.Delete(journal.PortableExportContentPath);
                if (!_pickerStarted || _settled)
                {
                    File.Delete(journal.PortableExportPath);
                    AndroidPrivateFileDurability.SyncDirectory(journal._root);
                }
            }
            finally { lease.Dispose(); }
        }
    }
}
