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
    // Polls up to ~60 s for the game to exit; the launch words arrive positionally so nothing is spliced into the script.
    const string Script = "p=$1; shift; i=0; while kill -0 \"$p\" 2>/dev/null && [ $i -lt 300 ]; do sleep 0.2; i=$((i+1)); done; exec \"$@\"";
    static bool _underWay;

    internal static bool BySteam(Func<string, string?> env) =>
        !string.IsNullOrEmpty(env("SteamAppId")) || !string.IsNullOrEmpty(env("SteamGameId"));

    internal static RelaunchCommand Plan(RelaunchOs os, int pid, bool steam, string gameRoot, string exe, IReadOnlyList<string> args)
    {
        if (os == RelaunchOs.Windows)
        {
            static string Q(string s) => "'" + s.Replace("'", "''") + "'";
            var target = steam ? Q(SteamUrl)
                : "-FilePath " + Q(exe) + (args.Count > 0 ? " -ArgumentList " + string.Join(",", args.Select(Q)) : "");
            return new RelaunchCommand("powershell", new[] { "-NoProfile", "-WindowStyle", "Hidden", "-Command",
                $"Wait-Process -Id {pid} -Timeout 60 -ErrorAction SilentlyContinue; Start-Process {target}" });
        }
        var words = steam ? new[] { os == RelaunchOs.Mac ? "open" : "xdg-open", SteamUrl }
            : new[] { gameRoot + "/run.sh", exe }.Concat(args).ToArray();
        return new RelaunchCommand("/bin/sh", new[] { "-c", Script, "sh", pid.ToString() }.Concat(words).ToList());
    }

    /// <summary>The non-Steam Unix launch execs run.sh after the game is gone, so a missing one must stop the restart before the quit.</summary>
    internal static string? CheckLauncher(string gameRoot) =>
        System.IO.File.Exists(gameRoot + "/run.sh") ? null : "Can't restart: " + gameRoot + "/run.sh is missing";

    internal static bool DropFromEnv(string key) =>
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

    /// <summary>Starts the relaunch helper and quits the game; null on success (or when one is already under way), else why not.</summary>
    internal static string? Restart(GamePaths paths)
    {
        if (_underWay) return null;
        RelaunchOs os;
        switch (Application.platform)
        {
            case RuntimePlatform.OSXPlayer: os = RelaunchOs.Mac; break;
            case RuntimePlatform.LinuxPlayer: os = RelaunchOs.Linux; break;
            case RuntimePlatform.WindowsPlayer: os = RelaunchOs.Windows; break;
            default: return "Restart isn't supported on " + Application.platform;
        }
        var steam = BySteam(Environment.GetEnvironmentVariable);
        if (!steam && os != RelaunchOs.Windows && CheckLauncher(paths.Root) is { } missing) return missing;
        var argv = Environment.GetCommandLineArgs();
        var err = Start(Plan(os, Process.GetCurrentProcess().Id, steam,
            paths.Root, argv.Length > 0 ? argv[0] : "", argv.Skip(1).ToList()));
        if (err != null) return err;
        _underWay = true;
        Application.Quit();
        return null;
    }
}
