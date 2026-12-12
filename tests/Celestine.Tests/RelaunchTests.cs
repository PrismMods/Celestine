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

    // Facepunch.Steamworks sets both variables itself before its init can fail, so later in the run they say nothing.
    [Test]
    public void StartedBySteam_IsWhatDoorstopSaw_NotWhatTheGameSetLater()
    {
        var env = new System.Collections.Generic.Dictionary<string, string>();
        string? Get(string k) => env.TryGetValue(k, out var v) ? v : null;
        Relaunch.NoteStart(Get);
        env["SteamAppId"] = env["SteamGameId"] = "977950";
        Assert.That(Relaunch.StartedBySteam, Is.False);
        Relaunch.NoteStart(Get);
        Assert.That(Relaunch.StartedBySteam, Is.True);
    }

    // PrismLib finds it by these names.
    [Test]
    public void PublicEntry_KeepsItsNameAndShape()
    {
        var now = typeof(Relaunch).Assembly.GetType("Celestine.GameRestart")?.GetMethod("Now", Type.EmptyTypes);
        Assert.That(now, Is.Not.Null);
        Assert.That(now!.IsPublic && now.IsStatic && now.DeclaringType!.IsPublic, Is.True);
        Assert.That(now.ReturnType, Is.EqualTo(typeof(string)));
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

    // Through open: a game this process's helper started itself would ask for Input Monitoring in the helper's name.
    [Test]
    public void Plan_Mac_NoSteam_OpensTheApp_SameArch()
    {
        var c = Relaunch.Plan(RelaunchOs.Mac, 7, false, "/g", Target, true, "/g/A.app/Contents/MacOS/A", new[] { "-x" });
        Assert.That(c.Args.Skip(4).ToArray(), Is.EqualTo(new[] { "/usr/bin/open", "-n", "--arch", "arm64", "--env", "DYLD_INSERT_LIBRARIES=/g/libdoorstop.dylib",
            "--env", "DOORSTOP_ENABLED=1", "--env", "DOORSTOP_TARGET_ASSEMBLY=" + Target, "/g/A.app", "--args", "-x" }));
        c = Relaunch.Plan(RelaunchOs.Mac, 7, false, "/g", Target, false, "/g/A.app/Contents/MacOS/A", new string[0]);
        Assert.That(c.Args[7], Is.EqualTo("x86_64"));
        Assert.That(c.Args.Last(), Is.EqualTo("/g/A.app"));
    }

    [Test]
    public void Plan_Windows_QuotesArgs()
    {
        var c = Relaunch.Plan(RelaunchOs.Windows, 9, false, "C:\\g", "", false, "C:\\g\\a.exe", new[] { "it's" });
        Assert.That(c.File, Is.EqualTo("powershell"));
        Assert.That(c.Args.Take(4).ToArray(), Is.EqualTo(new[] { "-NoProfile", "-WindowStyle", "Hidden", "-Command" }));
        Assert.That(c.Args[4], Does.StartWith("Wait-Process -Id 9 -Timeout 60 -ErrorAction SilentlyContinue; if (Get-Process -Id 9 -ErrorAction SilentlyContinue) { exit }; Start-Process "));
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
    public void DropFromEnv_DoorstopPreloadsAndSteam()
    {
        // open and Start-Process hand their environment to the game: SteamAppId from this run would make the next look started by Steam.
        foreach (var k in new[] { "SteamAppId", "SteamGameId", "DOORSTOP_ENABLED", "LD_PRELOAD", "DYLD_INSERT_LIBRARIES", "DYLD_LIBRARY_PATH" })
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
            // The Linux launch on either: macOS's opens an .app, and there is none here.
            Assert.That(Relaunch.Start(Relaunch.Plan(RelaunchOs.Linux, sleeper.Id, false, dir, Target, false, "/usr/bin/touch", new[] { marker })), Is.Null);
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
