using System.Security.Cryptography;

namespace Farm.Protocol.Client;

/// <summary>
/// The random per-install secret that identifies this player to servers (ADR-002). Generated once, stored in a local
/// config file and never shown/shared; servers only keep its hash. Godot-free: the client passes its user-data dir.
/// </summary>
public static class ClientIdentity
{
    public const string FileName = "client_id.secret";

    public static string LoadOrCreate(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length is >= 16 and <= 128) return existing;
        }
        Directory.CreateDirectory(directory);
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(); // 64 chars
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, secret);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
        return secret;
    }
}
