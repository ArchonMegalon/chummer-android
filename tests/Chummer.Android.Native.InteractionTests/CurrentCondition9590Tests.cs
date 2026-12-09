using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunCurrentConditionScope9600Async(string contentRoot, string stateDirectory, string workspaceId)
    {
        var id = new CharacterWorkspaceId(workspaceId);
        string record = Path.Combine(stateDirectory, "workspaces", workspaceId + ".json");
        string archive = Directory.EnumerateFiles(Path.Combine(stateDirectory, "workspaces", ".retained-rule-sources"),
            "*.bin", SearchOption.AllDirectories).Single();
        byte[] original = File.ReadAllBytes(record), source = File.ReadAllBytes(archive);
        await using var runtime = new NativeRewardRuntime(contentRoot,
            retainedStateDirectory: stateDirectory, retainedRuleSources: true);
        var owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        var owner = owners.Capture();
        var client = (IOwnerBoundWorkspaceProjectionClient)runtime.Client;
        var observer = (IOwnerBoundWorkspaceDisplayObservationClient)runtime.Client;
        var clock = Stopwatch.StartNew();
        var monitor = await observer.ObserveWorkspaceDisplayAsync(owner, id, async token =>
        {
            long start = clock.ElapsedMilliseconds;
            var before = await client.GetWorkspaceAsync(owner, id, token);
            Require(before.Success, "Current condition scope requires the actual admitted saved runner.");
            long firstRead = clock.ElapsedMilliseconds;
            var node = await client.GetSectionAsync(owner, id, "conditionmonitor", token);
            long conditionRead = clock.ElapsedMilliseconds;
            var after = await client.GetWorkspaceAsync(owner, id, token);
            Require(after.Success && before.Value is { } initial && after.Value is { } final
                && initial.Id == final.Id && initial.ContentRevision == final.ContentRevision
                && initial.SavedRevision == final.SavedRevision && initial.LastUpdatedUtc == final.LastUpdatedUtc
                && initial.Document.Content == final.Document.Content && initial.Document.Format == final.Document.Format,
                "Scoped condition reads must preserve the exact admitted document and revisions.");
            Console.WriteLine("CONDITION_SCOPE_TIMING " + JsonSerializer.Serialize(new
            {
                beforeMs = firstRead - start, conditionMs = conditionRead - firstRead,
                afterMs = clock.ElapsedMilliseconds - conditionRead
            }));
            return node.Deserialize<CharacterConditionMonitorSection>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }, CancellationToken.None);
        Require(monitor is { Created: true, PhysicalTrack: 9, StunTrack: 9, PhysicalOverflow: 1,
            PhysicalFilled: 0, StunFilled: 0, PhysicalActsAsCore: false, StunActsAsMatrix: false },
            "Scoped condition projection must retain current-rule derived tracks.");
        Console.WriteLine("PASS condition scope9600: admitted before/condition/after sequence.");

        foreach (string fault in new[] { "record", "source", "owner", "cancellation" })
        {
            using var cancellation = new CancellationTokenSource();
            bool childRefused = false, restoredReadRefused = false, outerRefused = false;
            DateTime recordTime = File.GetLastWriteTimeUtc(record), sourceTime = File.GetLastWriteTimeUtc(archive);
            try
            {
                await observer.ObserveWorkspaceDisplayAsync(owner, id, async token =>
                {
                    Require((await client.GetWorkspaceAsync(owner, id, token)).Success,
                        "Fault case must first bind a genuine saved observation.");
                    try
                    {
                        if (fault == "record")
                        {
                            var altered = JsonNode.Parse(original)!.AsObject();
                            altered["ContentRevision"] = altered["ContentRevision"]!.GetValue<long>() + 1;
                            File.WriteAllText(record, altered.ToJsonString());
                        }
                        if (fault == "source")
                        {
                            byte[] altered = (byte[])source.Clone();
                            altered[altered.Length / 2] ^= 1;
                            File.WriteAllBytes(archive, altered);
                        }
                        if (fault == "cancellation") cancellation.Cancel();
                        var requestedOwner = fault == "owner"
                            ? owner with { TransitionRevision = owner.TransitionRevision + 1 } : owner;
                        try { await client.GetSectionAsync(requestedOwner, id, "conditionmonitor", token); }
                        catch (Exception error) when (error is not OutOfMemoryException) { childRefused = true; }
                    }
                    finally
                    {
                        // Restore the isolated negative fixture, including its timestamp:
                        // a failed observation must remain retired even after exact ABA.
                        if (fault == "record") { File.WriteAllBytes(record, original); File.SetLastWriteTimeUtc(record, recordTime); }
                        if (fault == "source") { File.WriteAllBytes(archive, source); File.SetLastWriteTimeUtc(archive, sourceTime); }
                    }
                    try
                    {
                        var resumed = await client.GetWorkspaceAsync(owner, id, CancellationToken.None);
                        restoredReadRefused = !resumed.Success;
                    }
                    catch (Exception error) when (error is not OutOfMemoryException) { restoredReadRefused = true; }
                    return true;
                }, cancellation.Token);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { outerRefused = true; }
            Require(childRefused && restoredReadRefused && outerRefused,
                "Display observation must stay retired after condition failure, including restored inputs: " + fault);
            Require(original.SequenceEqual(File.ReadAllBytes(record)) && source.SequenceEqual(File.ReadAllBytes(archive)),
                "Scoped condition tests must preserve the fixture and retained source bytes.");
            Console.WriteLine("PASS condition scope9600: " + fault + " refusal poisons the scope; restored inputs cannot revive it.");
        }
    }

    // The caller supplies a disposable copy of a genuine current-rule runner.
    // No import, migration, command or confirmation is part of this read test.
    public static async Task RunCurrentConditionClient9590Async(string contentRoot, string stateDirectory, string workspaceId)
    {
        var id = new CharacterWorkspaceId(workspaceId);
        string path = Path.Combine(stateDirectory, "workspaces", workspaceId + ".json");
        byte[] before = File.ReadAllBytes(path);
        await using var runtime = new NativeRewardRuntime(contentRoot,
            retainedStateDirectory: stateDirectory, retainedRuleSources: true);
        var owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        var owner = owners.Capture();
        var client = (IOwnerBoundWorkspaceProjectionClient)runtime.Client;
        CharacterConditionMonitorSection? monitor = null;
        Exception? failure = null;
        try
        {
            var node = await client.GetSectionAsync(owner, id, "conditionmonitor", CancellationToken.None);
            monitor = node.Deserialize<CharacterConditionMonitorSection>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (Exception error) when (error is not OutOfMemoryException) { failure = error; }
        Require(failure is null && monitor is { Created: true, PhysicalTrack: 9, StunTrack: 9,
            PhysicalFilled: 0, StunFilled: 0, PhysicalOverflow: 1, PhysicalActsAsCore: false, StunActsAsMatrix: false },
            "Current-rule condition client must read derived tracks when cached track fields are absent.");
        bool staleRefused = false;
        try
        {
            await client.GetSectionAsync(owner with { TransitionRevision = owner.TransitionRevision + 1 },
                id, "conditionmonitor", CancellationToken.None);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { staleRefused = true; }
        Require(staleRefused, "A stale owner must not receive a current condition projection.");
        Require(before.SequenceEqual(File.ReadAllBytes(path)), "Condition display must leave the saved runner byte-identical.");
        Console.WriteLine($"PASS current condition client: Physical {monitor!.PhysicalTrack}, Stun {monitor.StunTrack}; stale owner refused; saved bytes unchanged.");
    }
}
