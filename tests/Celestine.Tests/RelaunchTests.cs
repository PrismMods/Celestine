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
        var c = Relaunch.Plan(RelaunchOs.Mac, 42, true, "/g", "/g/ADOFAI", new string[0]);
        Assert.That(c.File, Is.EqualTo("/bin/sh"));
        Assert.That(c.Args.Skip(2).ToArray(), Is.EqualTo(new[] { "sh", "42", "open", Steam }));
        Assert.That(c.Args[0], Is.EqualTo("-c"));
        Assert.That(c.Args[1], Does.Contain("kill -0").And.Contain("exec \"$@\""));
    }

    [Test]
    public void Plan_Linux_NoSteam_RunsLauncher()
    {
        var c = Relaunch.Plan(RelaunchOs.Linux, 7, false, "/g", "/g/ADOFAI.x86_64", new[] { "-x", "a b" });
        Assert.That(c.Args.Skip(4).ToArray(), Is.EqualTo(new[] { "/g/run.sh", "/g/ADOFAI.x86_64", "-x", "a b" }));
        Assert.That(Relaunch.Plan(RelaunchOs.Linux, 7, true, "/g", "x", new string[0]).Args.Skip(4).ToArray(),
            Is.EqualTo(new[] { "xdg-open", Steam }));
    }

    [Test]
    public void Plan_Windows_QuotesArgs()
    {
        var c = Relaunch.Plan(RelaunchOs.Windows, 9, false, "C:\\g", "C:\\g\\a.exe", new[] { "it's" });
        Assert.That(c.File, Is.EqualTo("powershell"));
        Assert.That(c.Args.Take(4).ToArray(), Is.EqualTo(new[] { "-NoProfile", "-WindowStyle", "Hidden", "-Command" }));
        Assert.That(c.Args[4], Does.StartWith("Wait-Process -Id 9 -Timeout 60 -ErrorAction SilentlyContinue; Start-Process "));
        Assert.That(c.Args[4], Does.Contain("'it''s'").And.Contain("-FilePath 'C:\\g\\a.exe'"));
        Assert.That(Relaunch.Plan(RelaunchOs.Windows, 9, true, "", "", new string[0]).Args[4], Does.EndWith("Start-Process '" + Steam + "'"));
    }

    [Test]
    public void CommandLine_Windows_BackslashesFollowMsvcrt()
    {
        var c = Relaunch.Plan(RelaunchOs.Windows, 9, false, "", @"C:\Games\ADOFAI\A Dance of Fire and Ice.exe", new[] { @"C:\x\", "it's" });
        var cmd = c.Args[4];
        Assert.That(Relaunch.CommandLine(c), Is.EqualTo("\"-NoProfile\" \"-WindowStyle\" \"Hidden\" \"-Command\" \"" + cmd + "\""));
        Assert.That(cmd, Does.Contain(@"-FilePath 'C:\Games\ADOFAI\A Dance of Fire and Ice.exe'"));
        Assert.That(Relaunch.CommandLine(new RelaunchCommand("powershell", new[] { @"a\""b", @"c\" })), Is.EqualTo("\"a\\\\\\\"b\" \"c\\\\\""));
    }

    [Test]
    public void CheckLauncher_MissingRunSh_Errors()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cel-rl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.That(Relaunch.CheckLauncher(dir), Does.Contain("run.sh"));
            File.WriteAllText(Path.Combine(dir, "run.sh"), "#!/bin/sh\n");
            Assert.That(Relaunch.CheckLauncher(dir), Is.Null);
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
            var run = Path.Combine(dir, "run.sh");
            File.WriteAllText(run, "#!/bin/sh\nexec \"$@\"\n");
            Process.Start("/bin/chmod", "+x \"" + run + "\"")!.WaitForExit();
            var marker = Path.Combine(dir, "marker");
            sleeper = Process.Start("/bin/sleep", "0.5")!;
            var os = Directory.Exists("/Applications") ? RelaunchOs.Mac : RelaunchOs.Linux;
            Assert.That(Relaunch.Start(Relaunch.Plan(os, sleeper.Id, false, dir, "/usr/bin/touch", new[] { marker })), Is.Null);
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
