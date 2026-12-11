using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Celestine;

/// <summary>Rewritten mod assemblies, one file per (input bytes, loader version).</summary>
internal static class RewriteCache
{
    /// <summary>Bump when <see cref="UmmAssemblies"/>' rewrite changes, so old entries stop matching without a loader version bump.</summary>
    internal const int RewriteSchema = 2;

    /// <summary>Lowercase hex SHA-256 of the input, then '-' and the loader version, then '-r' and <see cref="RewriteSchema"/>.</summary>
    public static string Key(byte[] input, Version loader)
    {
        using var sha = SHA256.Create();
        var sb = new StringBuilder();
        foreach (var b in sha.ComputeHash(input)) sb.Append(b.ToString("x2"));
        return sb.Append('-').Append(loader).Append("-r").Append(RewriteSchema).ToString();
    }

    public static string PathFor(string dir, string key) => Path.Combine(dir, key + ".dll");

    public static void Store(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        try { File.Move(tmp, path); }
        catch (IOException) { File.Delete(tmp); } // another process stored the same content first
    }
}
