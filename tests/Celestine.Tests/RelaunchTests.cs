using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class RelaunchTests
{
    const string Steam = "steam://rungameid/977950";

    [Test]
    public void BySteam_EitherVariable()
    {
        Assert.That(Relaunch.BySteam(k => k == "SteamAppId" ? "1" : null), Is.True);
        Assert.That(Relaunch.BySteam(k => k == "SteamGameId" ? "1" : null), Is.True);
        Assert.That(Relaunch.BySteam(k => null), Is.False);
        Assert.That(Relaunch.BySteam(k => ""), Is.False);
    }

    [Test]
    public void Plan_Mac_Steam()
    {
        var c = Relaunch.Plan(RelaunchOs.Mac, 42, true, "/g", Target, true, "/g/ADOFAI", new string[0]);
        Assert.That(c.File, Is.EqualTo("/bin/sh"));
        Assert.That(c.Args.Skip(2).ToArray(), Is.EqualTo(new[] { "sh", "42", "open", Steam }));
        Assert.That(c.Args[0], Is.EqualTo("-c"));
        Assert.That(c.Args[1], Does.Contain("kill -0").And.Contain("exec \"$@\""));
    }

    const string Target = "/g/celestine/Celestine.Core.dll";

    [Test]
    public void Plan_Linux_NoSteam_PreloadsDoorstop()
    {
        var c = Relaunch.Plan(RelaunchOs.Linux, 7, false, "/g", Target, false, "/g/ADOFAI.x86_64", new[] { "-x", "a b" });
        Assert.That(c.Args.Skip(4).ToArray(), Is.EqualTo(new[] { "/usr/bin/env", "LD_PRELOAD=/g/libdoorstop.so", "DOORSTOP_ENABLED=1",
            "DOORSTOP_TARGET_ASSEMBLY=" + Target, "/g/ADOFAI.x86_64", "-x", "a b" }));
        Assert.That(Relaunch.Plan(RelaunchOs.Linux, 7, true, "/g", Target, false, "x", new string[0]).Args.Skip(4).ToArray(),
            Is.EqualTo(new[] { "xdg-open", Steam }));
    }

    // Through arch -e: /bin/sh is SIP-protected on macOS and drops DYLD_* from what it inherits, as run.sh's own exec does.
    [Test]
    public void Plan_Mac_NoSteam_InsertsDoorstop_SameArch()
    {
        var c = Relaunch.Plan(RelaunchOs.Mac, 7, false, "/g", Target, true, "/g/A.app/Contents/MacOS/A", new[] { "-x" });
        Assert.That(c.Args.Skip(4).ToArray(), Is.EqualTo(new[] { "/usr/bin/arch", "-arm64", "-e", "DYLD_INSERT_LIBRARIES=/g/libdoorstop.dylib",
            "-e", "DOORSTOP_ENABLED=1", "-e", "DOORSTOP_TARGET_ASSEMBLY=" + Target, "/g/A.app/Contents/MacOS/A", "-x" }));
        Assert.That(Relaunch.Plan(RelaunchOs.Mac, 7, false, "/g", Target, false, "e", new string[0]).Args[5], Is.EqualTo("-x86_64"));
    }

    [Test]
    public void Plan_Windows_QuotesArgs()
    {
        var c = Relaunch.Plan(RelaunchOs.Windows, 9, false, "C:\\g", "", false, "C:\\g\\a.exe", new[] { "it's" });
        Assert.That(c.File, Is.EqualTo("powershell"));
        Assert.That(c.Args.Take(4).ToArray(), Is.EqualTo(new[] { "-NoProfile", "-WindowStyle", "Hidden", "-Command" }));
        Assert.That(c.Args[4], Does.StartWith("Wait-Process -Id 9 -Timeout 60 -ErrorAction SilentlyContinue; Start-Process "));
        Assert.That(c.Args[4], Does.Contain("'it''s'").And.Contain("-FilePath 'C:\\g\\a.exe'"));
        Assert.That(Relaunch.Plan(RelaunchOs.Windows, 9, true, "", "", false, "", new string[0]).Args[4], Does.EndWith("Start-Process '" + Steam + "'"));
    }

    [Test]
    public void CommandLine_Windows_BackslashesFollowMsvcrt()
    {
        var c = Relaunch.Plan(RelaunchOs.Windows, 9, false, "", "", false, @"C:\Games\ADOFAI\A Dance of Fire and Ice.exe", new[] { @"C:\x\", "it's" });
        var cmd = c.Args[4];
        Assert.That(Relaunch.CommandLine(c), Is.EqualTo("\"-NoProfile\" \"-WindowStyle\" \"Hidden\" \"-Command\" \"" + cmd + "\""));
        Assert.That(cmd, Does.Contain(@"-FilePath 'C:\Games\ADOFAI\A Dance of Fire and Ice.exe'"));
        Assert.That(Relaunch.CommandLine(new RelaunchCommand("powershell", new[] { @"a\""b", @"c\" })), Is.EqualTo("\"a\\\\\\\"b\" \"c\\\\\""));
    }

    [Test]
    public void CheckLauncher_MissingDoorstop_Errors()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cel-rl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.That(Relaunch.CheckLauncher(RelaunchOs.Mac, dir), Does.Contain("libdoorstop.dylib"));
            File.WriteAllText(Path.Combine(dir, "libdoorstop.dylib"), "");
            Assert.That(Relaunch.CheckLauncher(RelaunchOs.Mac, dir), Is.Null);
            Assert.That(Relaunch.CheckLauncher(RelaunchOs.Linux, dir), Does.Contain("libdoorstop.so"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void DropFromEnv_DoorstopAndPreloads()
    {
        foreach (var k in new[] { "DOORSTOP_ENABLED", "LD_PRELOAD", "DYLD_INSERT_LIBRARIES", "DYLD_LIBRARY_PATH" })
            Assert.That(Relaunch.DropFromEnv(k), Is.True, k);
        foreach (var k in new[] { "PATH", "HOME" }) Assert.That(Relaunch.DropFromEnv(k), Is.False, k);
    }

    [Test, Platform(Exclude = "Win")]
    public void Script_WaitsForPid_ThenRuns()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cel-relaunch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Process? sleeper = null;
        try
        {
            var marker = Path.Combine(dir, "marker");
            sleeper = Process.Start("/bin/sleep", "0.5")!;
            var os = Directory.Exists("/Applications") ? RelaunchOs.Mac : RelaunchOs.Linux;
            Assert.That(Relaunch.Start(Relaunch.Plan(os, sleeper.Id, false, dir, Target,
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64, "/usr/bin/touch", new[] { marker })), Is.Null);
            Assert.That(File.Exists(marker), Is.False);
            var until = DateTime.UtcNow.AddSeconds(3);
            while (!File.Exists(marker) && DateTime.UtcNow < until) System.Threading.Thread.Sleep(50);
            Assert.That(File.Exists(marker), Is.True);
            Assert.That(sleeper.HasExited, Is.True);
            Assert.That(File.GetLastWriteTimeUtc(marker), Is.GreaterThanOrEqualTo(sleeper.ExitTime.ToUniversalTime().AddSeconds(-0.1)));
        }
        finally
        {
            try { if (sleeper != null && !sleeper.HasExited) sleeper.Kill(); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
