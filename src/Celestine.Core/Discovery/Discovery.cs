using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Celestine;

public static class Discovery
{
    /// <summary>The folder in Mods/ of Celestine Client's UMM mod, which is no mod of the player's.</summary>
    public const string ClientLinkFolder = ".celestine-client-link";

    public static IReadOnlyList<ModCandidate> Scan(GamePaths paths, ILog log)
    {
        var found = new List<ModCandidate>();
        if (!Directory.Exists(paths.ModsDir)) return found;

        foreach (var dir in Directory.GetDirectories(paths.ModsDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            // Celestine Client's link into Unity Mod Manager: Celestine speaks to the client itself.
            if (Path.GetFileName(dir) == ClientLinkFolder) continue;
            var native = File.Exists(Path.Combine(dir, "mod.json"));
            var umm = File.Exists(Path.Combine(dir, "Info.json"));
            if (native && umm) log.Warn($"{dir} has both mod.json and Info.json; treating it as a native mod");
            if (native) found.Add(Try(dir, NativeManifest.Read, ModKind.Native, log, true));
            else if (umm) found.Add(Try(dir, UmmInfo.Read, ModKind.Umm, log, false));
        }

        foreach (var dll in Directory.GetFiles(paths.ModsDir, "*.dll").OrderBy(d => d, StringComparer.Ordinal))
        {
            try
            {
                var m = MelonInfoReader.Read(dll);
                if (m != null) found.Add(Validate(m, false));
                else log.Info($"{dll} has no MelonInfo; skipped");
            }
            catch (Exception e)
            {
                log.Error($"Could not read {dll}", e);
                found.Add(Broken(dll, ModKind.Melon, e));
            }
        }
        return found;
    }

    static ModCandidate Try(string dir, Func<string, ModCandidate> read, ModKind kind, ILog log, bool needsEntry)
    {
        try { return Validate(read(dir), needsEntry); }
        catch (Exception e)
        {
            log.Error($"Could not read manifest in {dir}", e);
            return Broken(dir, kind, e);
        }
    }

    // Problems here keep the candidate listed; the resolver can then rely on every version and range being parseable.
    static ModCandidate Validate(ModCandidate m, bool needsEntry)
    {
        if (m.Problem != null) return m;
        if (m.Id.Equals("celestine", StringComparison.OrdinalIgnoreCase)) return m with { Problem = "id is reserved" };
        if (!VersionRange.IsValidVersion(m.Version)) return m with { Problem = $"unreadable version '{m.Version}'" };
        if (needsEntry && NativeManifest.ReadEntry(m.Path) == null) return m with { Problem = "mod.json has no entry" };
        return m;
    }

    static ModCandidate Broken(string path, ModKind kind, Exception e)
    {
        var name = Path.GetFileNameWithoutExtension(path.TrimEnd(new[] { Path.DirectorySeparatorChar }));
        if (string.IsNullOrEmpty(name)) name = "unknown";
        return new ModCandidate(name, name, "0.0.0", null, kind, path, new List<Dependency>(), new List<string>(), 0, e.Message);
    }
}
