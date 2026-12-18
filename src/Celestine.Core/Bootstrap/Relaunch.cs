using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Celestine;

internal enum RelaunchOs { Mac, Linux, Windows }

internal sealed record RelaunchCommand(string File, IReadOnlyList<string> Args);

/// <summary>Quits the game and starts it again with Celestine injected: a detached helper waits for this process to exit, then launches.</summary>
internal static class Relaunch
{
    const string SteamUrl = "steam://rungameid/977950";
    // Polls up to ~60 s for the game to exit, then gives up: a quit that didn't happen must not become a second game later.
    // The launch words arrive positionally so nothing is spliced into the script.
    const string Script = "p=$1; shift; i=0; while kill -0 \"$p\" 2>/dev/null; do [ $i -ge 300 ] && exit 0; sleep 0.2; i=$((i+1)); done; exec \"$@\"";
    static DateTime _helperUntil; // when the running helper gives up

    internal static bool BySteam(Func<string, string?> env) =>
        !string.IsNullOrEmpty(env("SteamAppId")) || !string.IsNullOrEmpty(env("SteamGameId"));

    /// <summary>Whether Steam started this run, as <see cref="NoteStart"/> saw it.</summary>
    internal static bool StartedBySteam { get; private set; }

    /// <summary>
    /// Call before the game's own code runs. Facepunch.Steamworks sets SteamAppId and SteamGameId itself when the game
    /// initialises Steam, also when Steam is closed, so from then on they no longer tell.
    /// </summary>
    internal static void NoteStart(Func<string, string?> env) => StartedBySteam = BySteam(env);

    /// <param name="target">Doorstop's target assembly (Celestine.Core.dll); <paramref name="arm64"/>: this process's architecture, kept on macOS.</param>
    internal static RelaunchCommand Plan(RelaunchOs os, int pid, bool steam, string gameRoot, string target, bool arm64, string exe, IReadOnlyList<string> args)
    {
        if (os == RelaunchOs.Windows)
        {
            static string Q(string s) => "'" + s.Replace("'", "''") + "'";
            var start = steam ? Q(SteamUrl)
                : "-FilePath " + Q(exe) + (args.Count > 0 ? " -ArgumentList " + string.Join(",", args.Select(Q)) : "");
            return new RelaunchCommand("powershell", new[] { "-NoProfile", "-WindowStyle", "Hidden", "-Command",
                $"Wait-Process -Id {pid} -Timeout 60 -ErrorAction SilentlyContinue; if (Get-Process -Id {pid} -ErrorAction SilentlyContinue) {{ exit }}; Start-Process {start}" });
        }
        // Without Steam, what run.sh does: Doorstop preloaded, pointed at Celestine. On macOS through open, as
        // "Play without Steam.command": a game the helper ran itself would ask for Input Monitoring in the helper's name.
        string[] doorstop = { (os == RelaunchOs.Mac ? "DYLD_INSERT_LIBRARIES=" : "LD_PRELOAD=") + Doorstop(os, gameRoot),
            "DOORSTOP_ENABLED=1", "DOORSTOP_TARGET_ASSEMBLY=" + target };
        if (!steam && os == RelaunchOs.Mac)
        {
            var legacy = gameRoot + "/celestine/legacy";
            var managed = AppOf(exe) + "/Contents/Resources/Data/Managed/";
            if (System.IO.File.Exists(legacy + "/netstandard.dll") && !System.IO.File.Exists(managed + "netstandard.dll")
                && !System.IO.File.Exists(managed + "Newtonsoft.Json.dll"))
                doorstop = doorstop.Append("DOORSTOP_MONO_DLL_SEARCH_PATH_OVERRIDE=" + legacy).ToArray();
        }
        string[] words;
        if (steam) words = new[] { os == RelaunchOs.Mac ? "open" : "xdg-open", SteamUrl };
        else if (os == RelaunchOs.Mac)
            words = new[] { "/usr/bin/open", "-n", "--arch", arm64 ? "arm64" : "x86_64" }.Concat(doorstop.SelectMany(d => new[] { "--env", d }))
                .Append(AppOf(exe)).Concat(args.Count > 0 ? args.Prepend("--args") : args).ToArray();
        else words = new[] { "/usr/bin/env" }.Concat(doorstop).Append(exe).Concat(args).ToArray();
        return new RelaunchCommand("/bin/sh", new[] { "-c", Script, "sh", pid.ToString() }.Concat(words).ToList());
    }

    /// <summary>The .app an executable is in.</summary>
    static string AppOf(string exe)
    {
        var i = exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        return i < 0 ? exe : exe.Substring(0, i + ".app".Length);
    }

    static string Doorstop(RelaunchOs os, string gameRoot) => gameRoot + (os == RelaunchOs.Mac ? "/libdoorstop.dylib" : "/libdoorstop.so");

    /// <summary>The non-Steam Unix launch preloads Doorstop after the game is gone, so a missing one must stop the restart before the quit.</summary>
    internal static string? CheckLauncher(RelaunchOs os, string gameRoot) =>
        System.IO.File.Exists(Doorstop(os, gameRoot)) ? null : Doorstop(os, gameRoot) + " is missing";

    /// <summary>What the next game must not inherit; SteamAppId and SteamGameId would make it look started by Steam (<see cref="NoteStart"/>).</summary>
    internal static bool DropFromEnv(string key) => key == "SteamAppId" || key == "SteamGameId" ||
        key.StartsWith("DOORSTOP_", StringComparison.Ordinal) || key == "LD_PRELOAD" || key == "DYLD_INSERT_LIBRARIES" || key == "DYLD_LIBRARY_PATH";

    /// <summary>Starts the command detached (no shell, no window, no pipes); null on success, else the error.</summary>
    internal static string? Start(RelaunchCommand c)
    {
        try
        {
            // ProcessStartInfo.ArgumentList isn't in the net472/Mono profile the tests run on, so quote by hand.
            var psi = new ProcessStartInfo(c.File, CommandLine(c)) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var k in psi.EnvironmentVariables.Keys.Cast<string>().Where(DropFromEnv).ToList()) psi.EnvironmentVariables.Remove(k);
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    internal static string CommandLine(RelaunchCommand c) =>
        string.Join(" ", c.Args.Select(c.File == "powershell" ? (Func<string, string>)QuoteWindows : Quote));

    static string Quote(string s)
    {
        var b = new StringBuilder("\"");
        foreach (var ch in s) { if (ch == '"' || ch == '\\') b.Append('\\'); b.Append(ch); }
        return b.Append('"').ToString();
    }

    // MSVCRT rules (what powershell.exe splits by): backslashes double only before a quote or the closing quote.
    static string QuoteWindows(string s)
    {
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (var ch in s)
        {
            if (ch == '\\') { slashes++; continue; }
            if (ch == '"') b.Append('\\', slashes * 2 + 1); else b.Append('\\', slashes);
            slashes = 0;
            b.Append(ch);
        }
        return b.Append('\\', slashes * 2).Append('"').ToString();
    }

    /// <summary>Starts the relaunch helper and quits the game; null on success (also when one is already under way), else why not.</summary>
    internal static string? Restart(GamePaths paths)
    {
        if (DateTime.UtcNow < _helperUntil) { Application.Quit(); return null; }
        RelaunchOs os;
        switch (Application.platform)
        {
            case RuntimePlatform.OSXPlayer: os = RelaunchOs.Mac; break;
            case RuntimePlatform.LinuxPlayer: os = RelaunchOs.Linux; break;
            case RuntimePlatform.WindowsPlayer: os = RelaunchOs.Windows; break;
            default: return "Restart isn't supported on " + Application.platform;
        }
        var steam = StartedBySteam;
        if (!steam && os != RelaunchOs.Windows && CheckLauncher(os, paths.Root) is { } missing) return missing;
        var argv = Environment.GetCommandLineArgs();
        var err = Start(Plan(os, Process.GetCurrentProcess().Id, steam, paths.Root, typeof(Relaunch).Assembly.Location,
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
            argv.Length > 0 ? System.IO.Path.GetFullPath(argv[0]) : "", argv.Skip(1).ToList()));
        if (err != null) return err;
        _helperUntil = DateTime.UtcNow.AddSeconds(60);
        Startup.Log.Info("restarting " + (steam ? "through Steam" : "without Steam, as this run was started"));
        Application.Quit();
        return null;
    }
}
