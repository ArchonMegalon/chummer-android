using System.Collections;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Contracts.LifeModules;

internal static partial class OriginDossierBookRuntimeTests
{
    // Uses real file I/O and the existing deterministic Core authority fixture.
    // These checks cannot establish emulator/physical power-loss durability.
    public static async Task RunDraftDurabilityAsync()
    {
        Require(OperatingSystem.IsLinux() || OperatingSystem.IsAndroid(),
            "The production directory-sync helper requires Linux/Android.");
        var authority = new DecisionAuthority(1);
        authority.Current = authority.Current with { RunnerDisplayName = "Grüße — Ω 🌧️" };
        var interaction = new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority));
        var opening = interaction.Start("workspace-1").Value!;
        var pending = interaction.Prepare(opening, "choice-1").Value!;
        var terminal = interaction.Confirm(pending, pending.PendingPreview!.PreviewDigest, "durability-test", true).Value!.Checkpoint;

        string directory = Directory.CreateTempSubdirectory("chummer-origin-durability-").FullName;
        try
        {
            var files = new FileOriginDossierDraftTimelineStore(directory);
            string path = DraftTestPath(directory, opening);
            Require(await files.LoadAsync(opening.OwnerId, opening.WorkspaceId) is null, "Absent directory was not absent.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".orphan.tmp", "unpublished");
            Require(await files.LoadAsync(opening.OwnerId, opening.WorkspaceId) is null, "Orphan temp became a draft.");
            File.Delete(path + ".orphan.tmp");

            await files.SaveAsync(opening);
            Require(File.ReadAllBytes(path).SequenceEqual(DraftBytes(opening)), "UTF-8 serialization changed.");
            await files.SaveAsync(pending);
            var cold = await new FileOriginDossierDraftTimelineStore(directory).LoadAsync(opening.OwnerId, opening.WorkspaceId);
            Require(DraftBytes(cold!).SequenceEqual(DraftBytes(pending)), "Full pending checkpoint did not round-trip.");
            Require(await files.LoadAsync("other-account", opening.WorkspaceId) is null
                && await files.LoadAsync(opening.OwnerId, "other-workspace") is null, "Cross-owner/workspace data leaked.");
            Require(File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                "Checkpoint permissions are not private.");

            byte[] preserved = File.ReadAllBytes(path);
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await RequireDraftExceptionAsync<OperationCanceledException>(() => files.LoadAsync(opening.OwnerId, opening.WorkspaceId, cancelled.Token));
                await RequireDraftExceptionAsync<OperationCanceledException>(() => files.SaveAsync(terminal, cancelled.Token));
            }
            Require(File.ReadAllBytes(path).SequenceEqual(preserved), "Pre-cancelled save replaced old data.");

            await RequireDraftExceptionAsync<InvalidOperationException>(() => files.SaveAsync(terminal with
            {
                TimelineChapterDigests = new DraftSerializationList(terminal.TimelineChapterDigests,
                    () => throw new InvalidOperationException("Injected serialization failure"))
            }));
            Require(File.ReadAllBytes(path).SequenceEqual(preserved), "Serialization failure replaced old data.");

            using (var cancelDuringSerialization = new CancellationTokenSource())
            {
                await RequireDraftExceptionAsync<OperationCanceledException>(() => files.SaveAsync(terminal with
                {
                    TimelineChapterDigests = new DraftSerializationList(terminal.TimelineChapterDigests,
                        cancelDuringSerialization.Cancel)
                }, cancelDuringSerialization.Token));
            }
            Require(File.ReadAllBytes(path).SequenceEqual(preserved), "Cancellation before publication replaced old data.");
            Require(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length == 0, "Failed write left a temp file.");

            // Hold actual serialization under the production instance gate;
            // queued reads/writes must wait, and a cancelled waiter must not
            // release the first writer's gate or publish a replacement.
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var queuedCancellation = new CancellationTokenSource();
            Task first = Task.Run(() => files.SaveAsync(pending with
            {
                TimelineChapterDigests = new DraftSerializationList(pending.TimelineChapterDigests, () =>
                {
                    entered.Set();
                    Require(release.Wait(TimeSpan.FromSeconds(10)), "Serialization release timed out.");
                })
            }));
            Task<LifeModuleOriginDossierDraftCheckpoint?>? read = null;
            Task? last = null;
            try
            {
                Require(entered.Wait(TimeSpan.FromSeconds(10)), "First writer never entered serialization.");
                read = files.LoadAsync(opening.OwnerId, opening.WorkspaceId);
                Task cancelledWrite = files.SaveAsync(terminal, queuedCancellation.Token);
                last = files.SaveAsync(terminal);
                Require(!read.IsCompleted && !last.IsCompleted, "Operations escaped the store gate.");
                queuedCancellation.Cancel();
                await RequireDraftExceptionAsync<OperationCanceledException>(() => cancelledWrite);
                Require(File.ReadAllBytes(path).SequenceEqual(preserved), "Cancelled waiter published data.");
            }
            finally
            {
                release.Set();
                await first;
                if (read is not null) await read;
                if (last is not null) await last;
            }
            byte[] readBytes = DraftBytes((await read!)!);
            Require(readBytes.SequenceEqual(DraftBytes(pending)) || readBytes.SequenceEqual(DraftBytes(terminal)),
                "Concurrent read observed a partial/mixed checkpoint.");
            Require(File.ReadAllBytes(path).SequenceEqual(DraftBytes(terminal)), "Last complete write was lost.");
            Require(Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1, "Write retained unexpected files.");
        }
        finally { Directory.Delete(directory, recursive: true); }

        await RunUnreadableDraftCasesAsync(opening);
        await RunDraftPostCommitCancellationAsync();
        Console.WriteLine("PASS Origin draft absence/corruption, private exact round-trip, cancellation, serialization failure and gated I/O; no power-loss proof.");
    }

    private static async Task RunUnreadableDraftCasesAsync(LifeModuleOriginDossierDraftCheckpoint checkpoint)
    {
        byte[][] corrupt =
        [
            [], Encoding.UTF8.GetBytes(" "), Encoding.UTF8.GetBytes("{"), Encoding.UTF8.GetBytes("null"),
            Encoding.UTF8.GetBytes("[]"), Encoding.UTF8.GetBytes("{}"), [0xff],
            DraftBytes(checkpoint with { OwnerId = "other-account" }),
            DraftBytes(checkpoint with { WorkspaceId = "other-workspace" }),
            DraftBytes(checkpoint with { Schema = "unsupported" }),
            DraftBytes(checkpoint with { CheckpointDigest = "" }),
            DraftBytes(checkpoint with { Projection = null! })
        ];
        foreach (byte[] bytes in corrupt)
        {
            string directory = Directory.CreateTempSubdirectory("chummer-origin-corrupt-").FullName;
            try
            {
                string path = DraftTestPath(directory, checkpoint);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes); // Synthetic files in this test's unique directory only.
                var files = new FileOriginDossierDraftTimelineStore(directory);
                await RequireDraftExceptionAsync<OriginDossierDraftReadException>(() => files.LoadAsync(checkpoint.OwnerId, checkpoint.WorkspaceId));
                await RequireDraftExceptionAsync<OriginDossierDraftReadException>(() => files.SaveAsync(checkpoint));
                var neverStart = new UnreadableDraftOrigin();
                var runtime = new OriginDossierLifeModulePhoneRuntime(neverStart, files);
                foreach (var result in new[]
                {
                    await runtime.OpenAsync(TestOwner, checkpoint.WorkspaceId),
                    await runtime.PrepareAsync(TestOwner, checkpoint.WorkspaceId, "choice-1"),
                    await runtime.ConfirmAsync(TestOwner, checkpoint.WorkspaceId, "choice-1", "preview")
                })
                {
                    Require(!result.IsSuccess && result.StoryCheckpoint is null && result.State is null
                        && result.Blockers.SequenceEqual(new[] { OriginDossierLifeModulePhoneRuntime.SavedDraftUnreadable }),
                        "Unreadable checkpoint did not produce a bounded failure.");
                    foreach (string locale in new[] { "en-US", "de-DE", "es-ES" })
                    {
                        var copy = AndroidSurfaceStrings.Resolve(locale);
                        Require(!copy.UsesEnglishFallback
                            && BuildPage.OriginLifeModuleFailureDetail(result, copy, "Origin.UnavailableDetail") == copy["Origin.SavedDraftUnreadable"],
                            "Storage blocker did not map to the localized recovery notice.");
                    }
                }
                Require(neverStart.Calls == 0 && File.ReadAllBytes(path).SequenceEqual(bytes),
                    "Corrupt data reached Core or was overwritten.");
                Require(Directory.GetFiles(Path.GetDirectoryName(path)!).Length == 1, "Corrupt data was renamed or discarded.");
            }
            finally { Directory.Delete(directory, recursive: true); }
        }

        string unreadableDirectory = Directory.CreateTempSubdirectory("chummer-origin-unreadable-").FullName;
        try
        {
            // A directory at the file path reliably fails even in root-run test
            // containers, where chmod-based permission tests can falsely pass.
            string path = DraftTestPath(unreadableDirectory, checkpoint);
            Directory.CreateDirectory(path);
            var files = new FileOriginDossierDraftTimelineStore(unreadableDirectory);
            await RequireDraftExceptionAsync<OriginDossierDraftReadException>(() => files.LoadAsync(checkpoint.OwnerId, checkpoint.WorkspaceId));
            await RequireDraftExceptionAsync<OriginDossierDraftReadException>(() => files.SaveAsync(checkpoint));
            Require(Directory.Exists(path), "Unreadable target was replaced.");
        }
        finally { Directory.Delete(unreadableDirectory, recursive: true); }
    }

    private static async Task RunDraftPostCommitCancellationAsync()
    {
        string directory = Directory.CreateTempSubdirectory("chummer-origin-committed-").FullName;
        try
        {
            var authority = new DecisionAuthority(1);
            var files = new FileOriginDossierDraftTimelineStore(directory);
            var runtime = new OriginDossierLifeModulePhoneRuntime(new TestOrigin(
                new LifeModuleOriginDossierInteractionService(new LifeModuleOriginDossierService(authority))), files);
            Require((await runtime.OpenAsync(TestOwner, "workspace-1")).IsSuccess, "True absence did not start normally.");
            var preview = await runtime.PrepareAsync(TestOwner, "workspace-1", "choice-1");
            using var cancellation = new CancellationTokenSource();
            authority.AfterCommit = cancellation.Cancel;
            var confirmed = await runtime.ConfirmAsync(TestOwner, "workspace-1", "choice-1", preview.State!.PendingPreviewDigest!, cancellation.Token);
            var saved = await new FileOriginDossierDraftTimelineStore(directory).LoadAsync("local-single-user", "workspace-1");
            Require(cancellation.IsCancellationRequested && authority.MutationCount == 1
                && confirmed.IsSuccess && confirmed.Completed && saved?.CheckpointDigest == confirmed.StoryCheckpoint!.CheckpointDigest,
                "Cancellation after Core commit discarded the saved chapter.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static byte[] DraftBytes(LifeModuleOriginDossierDraftCheckpoint checkpoint)
        => JsonSerializer.SerializeToUtf8Bytes(checkpoint, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static string DraftTestPath(string directory, LifeModuleOriginDossierDraftCheckpoint checkpoint)
        => Path.Combine(directory, "origin-dossier-drafts", Digest(checkpoint.OwnerId + "\0" + checkpoint.WorkspaceId) + ".json");

    private static async Task RequireDraftExceptionAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private sealed class DraftSerializationList(IReadOnlyList<string> inner, Action serialize) : IReadOnlyList<string>
    {
        public int Count => inner.Count;
        public string this[int index] => inner[index];
        public IEnumerator<string> GetEnumerator() { serialize(); return inner.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class UnreadableDraftOrigin : IOwnerBoundLifeModuleOriginService
    {
        public int Calls { get; private set; }
        public bool IsCurrent(OwnerContextStamp owner) => owner == TestOwner;
        private T Unexpected<T>() { Calls++; throw new InvalidOperationException("Unreadable draft reached Core."); }
        public LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint> Start(OwnerContextStamp owner, string id)
            => Unexpected<LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint>>();
        public LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint> Restore(OwnerContextStamp owner, LifeModuleOriginDossierDraftCheckpoint checkpoint)
            => Unexpected<LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint>>();
        public LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint> Prepare(OwnerContextStamp owner, LifeModuleOriginDossierDraftCheckpoint checkpoint, string choiceId, IReadOnlyDictionary<string, string>? followUpValues = null)
            => Unexpected<LifeModuleOriginDossierResult<LifeModuleOriginDossierDraftCheckpoint>>();
        public LifeModuleOriginDossierResult<LifeModuleOriginDossierInteractionAdvance> Confirm(OwnerContextStamp owner, LifeModuleOriginDossierDraftCheckpoint checkpoint, string previewDigest, string idempotencyKey, bool explicitlyConfirmed)
            => Unexpected<LifeModuleOriginDossierResult<LifeModuleOriginDossierInteractionAdvance>>();
    }
}
