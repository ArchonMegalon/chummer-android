using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Contracts.Session;

namespace Chummer.Android.Native;

internal sealed record Sr5RccPending(string Owner, string Character, SessionRccConfigurationCommand Command, string Hash);

/// <summary>Private original command custody. No replacement IDs, overwrite, expiry or automatic replay.</summary>
public sealed class Sr5RccConfigurationJournal(string directory)
{
    private readonly string _root = Path.GetFullPath(directory);
    private const int MaxRecord = 131072;
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    internal Sr5RccPending? ReadPending(string owner, string character) => Locked(owner, character, f => Pending(f, owner, character));
    internal Sr5RccPending Prepare(string owner, string character, SessionRccConfigurationCommand command)
        => Locked(owner, character, folder =>
        {
            if (Pending(folder, owner, character) is not null) throw new IOException("Recover the original RCC setup first.");
            if (Directory.EnumerateFiles(folder).Take(258).Count() >= 256
                || Directory.EnumerateFiles(folder).Sum(f => new FileInfo(f).Length) > 4L * 1024 * 1024 - MaxRecord)
                throw new IOException("The RCC journal is full.");
            var p = new Sr5RccPending(owner, character, command, Hash(JsonSerializer.Serialize(command)));
            Validate(p, owner, character);
            Write(Path.Combine(folder, Id(command.OperationId) + ".intent.json"), p);
            return p;
        });
    internal void Complete(Sr5RccPending pending) => Locked(pending.Owner, pending.Character, folder =>
    {
        var original = Read<Sr5RccPending>(Path.Combine(folder, Id(pending.Command.OperationId) + ".intent.json"));
        if (original.Hash != pending.Hash) throw new IOException("The original RCC command changed.");
        Write(Path.Combine(folder, Id(pending.Command.OperationId) + ".resolved.json"), pending.Hash);
        return true;
    });
    private static Sr5RccPending? Pending(string folder, string owner, string character)
    {
        Sr5RccPending? pending = null;
        foreach (var path in Directory.EnumerateFiles(folder, "*.intent.json"))
        {
            var p = Read<Sr5RccPending>(path); Validate(p, owner, character);
            if (Path.GetFileName(path) != Id(p.Command.OperationId) + ".intent.json") throw new IOException("RCC identity mismatch.");
            var result = Path.Combine(folder, Id(p.Command.OperationId) + ".resolved.json");
            if (File.Exists(result)) { if (Read<string>(result) != p.Hash) throw new IOException("RCC result mismatch."); }
            else if (pending is not null) throw new IOException("Multiple RCC originals need recovery.");
            else pending = p;
        }
        return pending;
    }
    private static void Validate(Sr5RccPending p, string owner, string character)
    {
        if (p.Owner != owner || p.Character != character || p.Command.BaseCharacterVersion.CharacterId != character
            || p.Command.BaseCharacterVersion.RulesetId != "sr5" || p.Hash != Hash(JsonSerializer.Serialize(p.Command)))
            throw new IOException("RCC binding mismatch.");
        _ = Id(p.Command.OperationId);
    }
    private T Locked<T>(string owner, string character, Func<string, T> action)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(character)) throw new IOException("RCC owner required.");
        NoLinks(_root); Create(_root);
        var gate = Path.Combine(_root, "writer.lock"); NoLinks(gate);
        using var stream = new FileStream(gate, Options(FileMode.OpenOrCreate));
        var folder = Path.Combine(_root, Hash(owner.Length + ":" + owner + character.Length + ":" + character));
        NoLinks(folder);
        if (!Directory.Exists(folder) && Directory.EnumerateDirectories(_root).Take(128).Count() >= 128) throw new IOException("RCC store full.");
        Create(folder); return action(folder);
    }
    private static string Id(string id) => Guid.TryParseExact(id, "N", out _) ? id : throw new IOException("RCC operation required.");
    private static T Read<T>(string path)
    {
        NoLinks(path); PrivateMode(path);
        if (new FileInfo(path).Length > MaxRecord) throw new IOException("RCC record too large.");
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? throw new IOException("RCC record unavailable.");
    }
    private static void Write<T>(string path, T value)
    {
        NoLinks(path); var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > MaxRecord) throw new IOException("RCC record too large.");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var file = new FileStream(temp, Options(FileMode.CreateNew))) { file.Write(bytes); file.Flush(true); }
        File.Move(temp, path, false);
    }
    private static FileStreamOptions Options(FileMode mode)
    {
        var result = new FileStreamOptions { Mode = mode, Access = FileAccess.ReadWrite, Share = FileShare.None, Options = FileOptions.WriteThrough };
        if (!OperatingSystem.IsWindows()) result.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return result;
    }
    private static void Create(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        PrivateMode(path);
    }
    private static void PrivateMode(string path)
    {
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) &
            (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
             UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new IOException("The RCC private path has unsafe permissions.");
    }
    private static void NoLinks(string path)
    {
        for (var entry = new FileInfo(Path.GetFullPath(path)); entry is not null; entry = entry.Directory is { } p ? new FileInfo(p.FullName) : null)
            if (entry.LinkTarget is not null || (entry.Exists && (entry.Attributes & FileAttributes.ReparsePoint) != 0)) throw new IOException("RCC private path unavailable.");
    }
}
