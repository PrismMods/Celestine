using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class SampleModTests
{
    // Runs the packed dist/mods/SampleMod (build.sh packs it first) from a root with a space and Hangul in its path.
    [Test]
    public void Sample_mod_discovers_and_loads_on_host()
    {
        var repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../.."));
        var packed = Path.Combine(repo, "dist", "mods", "SampleMod");
        var root = Path.Combine(Path.GetTempPath(), "Celestine 한글 " + Guid.NewGuid().ToString("N"));
        var paths = new GamePaths(root);
        var dest = Path.Combine(paths.ModsDir, "SampleMod");
        Directory.CreateDirectory(dest);
        LoadedMod[] loaded = Array.Empty<LoadedMod>();
        try
        {
            foreach (var f in Directory.GetFiles(packed)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
            var log = new ListLog();
            var report = new LoadReport();
            var plan = LoadOrder.Plan(Discovery.Scan(paths, log));
            loaded = NativeLoader.LoadAll(plan, paths, "3.0.0", report, log).Native.ToArray();

            Assert.That(loaded.Select(m => m.Context.Id), Is.EqualTo(new[] { "sample" }));
            Assert.That(loaded[0].Instance.CanToggle, Is.True);
            Assert.That(log.Lines, Has.Some.Contains("sample: settings enabledFeature=True count=3 key=F6 mode=B greeting=hello"));
            Assert.That(log.Lines, Has.Some.StartsWith("WARN ").And.Contains("sample: scrController.Awake not found"));
        }
        finally
        {
            foreach (var m in loaded) m.Context.Harmony.UnpatchSelf();
            Directory.Delete(root, true);
        }
    }
}
