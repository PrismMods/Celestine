using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Celestine;

/// <summary>Rewritten mod assemblies, one file per (input bytes, loader version).</summary>
internal static class RewriteCache
{
    /// <summary>Bump when <see cref="ModAssemblies"/>' rewrite changes, so old entries stop matching without a loader version bump.</summary>
    internal const int RewriteSchema = 4;

    /// <summary>
    /// Lowercase hex SHA-256 of the input, then '-' and the loader version, then '-r' and <see cref="RewriteSchema"/>; a
    /// non-UMM kind and a rename map each add a suffix, as they change the output.
    /// </summary>
    public static string Key(byte[] input, Version loader, ModKind kind = ModKind.Umm, IReadOnlyDictionary<string, string>? renames = null)
    {
        using var sha = SHA256.Create();
        var sb = new StringBuilder();
        foreach (var b in sha.ComputeHash(input)) sb.Append(b.ToString("x2"));
        sb.Append('-').Append(loader).Append("-r").Append(RewriteSchema);
        if (kind != ModKind.Umm) sb.Append('-').Append(kind.ToString().ToLowerInvariant());
        if (renames is { Count: > 0 })
        {
            var map = string.Join(";", renames.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Key + "=" + r.Value));
            sb.Append("-m");
            foreach (var b in sha.ComputeHash(Encoding.UTF8.GetBytes(map)).Take(8)) sb.Append(b.ToString("x2"));
        }
        return sb.ToString();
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
