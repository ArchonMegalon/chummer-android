using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    private sealed class ImportFeedbackDocument(byte[] bytes) : IAndroidDocumentService
    {
        public Task<AndroidDocument?> OpenAsync(CancellationToken ct)
            => Task.FromResult<AndroidDocument?>(new("synthetic.chum5", "content://synthetic/new-copy", "application/xml", bytes.ToArray()));
        public Task<bool> SaveAsAsync(string name, string type, Stream stream, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private sealed class UnavailableImportOverview(bool cancelled = false) : IWorkspaceOverviewLoader
    {
        public Task<WorkspaceOverviewLoadResult> LoadAsync(IChummerClient client, CharacterWorkspaceId id, CancellationToken ct)
            => cancelled ? throw new OperationCanceledException(ct)
                : throw new IOException("PRIVATE-SENTINEL content://private/character.xml <private-data/>");
    }

    internal static async Task RunNativeImportFeedback10865Async(string[] args)
    {
        string mode = args[0], content = args[1], directory = args[2], input = args[3], output = args[4];
        Require(mode == "reopen" || !Directory.Exists(directory), "Use a fresh synthetic workspace for each import case.");
        using var account = new ActualAccountFixture();
        await account.Owner.InitializeAsync();
        byte[] bytes = mode == "invalid" ? System.Text.Encoding.UTF8.GetBytes("<not-character/>") : File.ReadAllBytes(input);
        await using var rt = new NativeRewardRuntime(content, linkedOwners: account.Owner, accountService: account.Account,
            outputDocuments: new ImportFeedbackDocument(bytes), retainedStateDirectory: directory,
            localRosterMetadata: true, retainedRuleSources: true, productionCreationOverview: true);
        await rt.Coordinator.InitializeAsync();
        await AccountStartupTask(rt.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        Require(!AndroidE2EAuthority.Enabled, "Import checks must retain normal owner and XML authority gates.");
        if (mode == "reopen")
        {
            var retained = rt.Coordinator.State.OpenWorkspaces.Single();
            var opened = await rt.Coordinator.SwitchWorkspaceAsync(retained);
            var read = await rt.Client.GetWorkspaceAsync(retained.Id, default);
            Require(opened is not null && read.Success
                && read.Value!.Document.Content == AndroidCharacterDocumentReader.Decode(bytes),
                "Cold process must open the retained copy with complete original XML, without another import.");
            File.WriteAllText(output, JsonSerializer.Serialize(new { mode, passed = true, activated = true, rows = 1, payloadPreserved = true }));
            return;
        }
        Require(rt.Coordinator.State.OpenWorkspaces.Count == 0, "Unexpected initial workspace.");

        WorkspaceImportFailure? failure = null;
        rt.Presenter.StateChanged += (_, _) => failure ??= rt.Presenter.State.ImportFailure;
        object lifecycle = typeof(CharacterOverviewPresenter).GetField("_workspaceOverviewLifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rt.Presenter)!;
        var store = (FileWorkspaceStore)rt.Services.GetRequiredService<IWorkspaceStore>();
        FieldInfo root = typeof(FileWorkspaceStore).GetField("_stateDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string originalRoot = (string)root.GetValue(store)!;
        if (mode == "storage")
        {
            string blocked = Path.Combine(directory, "blocked-store");
            File.WriteAllText(blocked, "synthetic storage obstruction");
            root.SetValue(store, blocked);
        }
        if (mode is "activation" or "cancelled")
            lifecycle.GetType().GetField("_workspaceOverviewLoader", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(lifecycle, new UnavailableImportOverview(mode == "cancelled"));

        if (mode == "conflict")
        {
            Require(await rt.Coordinator.OpenLocalAsync() is not null, "Initial setup import failed.");
            CharacterOverviewState state = rt.Presenter.State;
            var conflict = new WorkspaceConflictState("save", state.ContentRevision, state.ContentRevision, "Synthetic modeled conflict");
            var rows = state.Session.OpenWorkspaces.Select(w => w with { ConflictState = conflict }).ToArray();
            typeof(CharacterOverviewPresenter).GetProperty(nameof(CharacterOverviewPresenter.State))!
                .SetValue(rt.Presenter, state with { Session = state.Session with { OpenWorkspaces = rows }, OpenWorkspaces = rows });
        }

        NativeWorkspaceActivationReceipt? activation;
        if (mode == "owner")
        {
            var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService).GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account.Account)!;
            await gate.WaitAsync();
            var pending = rt.Coordinator.OpenLocalAsync();
            try
            {
                await Task.Delay(300);
                Require(!pending.IsCompleted, "Import must wait for the credential writer.");
                account.Account.OwnerAuthority.Invalidate();
                account.Account.OwnerAuthority.PublishLocal();
            }
            finally { gate.Release(); }
            activation = await pending.WaitAsync(TimeSpan.FromSeconds(45));
        }
        else activation = await rt.Coordinator.OpenLocalAsync().WaitAsync(TimeSpan.FromSeconds(45));
        root.SetValue(store, originalRoot);
        var retainedRows = await rt.Client.ListWorkspacesAsync(default);
        int rowCount = retainedRows.Count;
        if (rowCount == 1)
        {
            var read = await rt.Client.GetWorkspaceAsync(retainedRows.Single().Id, default);
            Require(read.Success && read.Value!.Document.Content == AndroidCharacterDocumentReader.Decode(bytes),
                "Every retained copy must preserve the complete original XML.");
        }
        string notice = rt.Coordinator.Notice ?? "";
        File.WriteAllText(output + ".observed.json", JsonSerializer.Serialize(new {
            mode, rows = rowCount, activated = activation is not null,
            reasonCode = failure?.ReasonCode, presenterStillHasError = rt.Presenter.State.Error is not null,
            presenterStillHasFailure = rt.Presenter.State.ImportFailure is not null,
            noticeReasonCode = System.Text.RegularExpressions.Regex.Match(notice, @"import-[a-z-]+").Value,
            privateNoticeHasReason = ((string?)typeof(RunnerSessionCoordinator).GetField("_notice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rt.Coordinator))?.Contains(failure?.ReasonCode ?? "no-failure", StringComparison.Ordinal),
            noticeHasReasonCode = failure is not null && notice.Contains(failure.ReasonCode, StringComparison.Ordinal)
        }));
        Require(!notice.Contains("PRIVATE-SENTINEL", StringComparison.Ordinal)
            && !notice.Contains("content://", StringComparison.Ordinal)
            && !notice.Contains("<private-data", StringComparison.Ordinal), "Import feedback leaked exception data.");
        if (mode == "success")
            Require(activation is not null && rowCount == 1 && failure is null, "Normal import must activate exactly one copy.");
        else
        {
            Require(activation is null, "A failed/guarded import must never issue an activation receipt.");
            Require(rowCount == (mode is "activation" or "cancelled" or "conflict" ? 1 : 0), "Import copied or discarded a workspace unexpectedly.");
            if (mode == "conflict")
                Require(failure is null && notice.Contains("conflict", StringComparison.OrdinalIgnoreCase), "Preserve the modeled conflict notice.");
            else
            {
                string expected = mode switch
                {
                    "storage" => "import-store-storage-unavailable",
                    "activation" => "import-activation-storage-unavailable",
                    "cancelled" => "import-activation-cancelled",
                    "owner" => "import-store-owner-unavailable",
                    "invalid" => "import-store-invalid-document",
                    _ => throw new InvalidOperationException("Unknown synthetic case.")
                };
                Require(failure?.ReasonCode == expected, "Wrong safe import reason code.");
                Require(notice.Contains(expected, StringComparison.Ordinal), "Normal-build Home must retain the safe reason code after shell synchronization.");
                Require(failure!.LocalCopyCreated == (mode is "activation" or "cancelled"), "Created-copy recovery guidance was incorrect.");
                if (mode == "activation") Require(notice.Contains("instead of importing it again", StringComparison.Ordinal), "Do not encourage a duplicate import after commit.");
            }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { mode, passed = true, activated = activation is not null,
            rows = rowCount, reasonCode = failure?.ReasonCode, localCopyCreated = failure?.LocalCopyCreated }));
    }
}
