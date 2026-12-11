using System;
using System.IO;
using TinyJson;
using UnityModManagerNet;
using static UnityModManagerNet.UnityModManager;

namespace Celestine;

/// <summary>
/// Runs UMM mods on Celestine: builds each mod's ModEntry from its Info.json, checks its versions, and calls
/// <see cref="ModEntry.Load"/>. Needs Patching.Init to have run first (Startup does it) for mods that patch.
/// </summary>
public sealed class CelestineHost : IForeignHost
{
    readonly ILog _log;
    readonly string? _broken; // set when the UMM layer cannot run: every UMM mod fails with this line

    /// <param name="log">UMM's log lines ("[Id] message") go here.</param>
    public CelestineHost(GamePaths paths, ILog log) : this(paths, log, false) { }

    /// <param name="runFrames">Start the <see cref="Runner"/> for UMM's per-frame callbacks: Startup passes true; tests, with no player loop, false.</param>
    public CelestineHost(GamePaths paths, ILog log, bool runFrames)
    {
        _log = log;
        UnityModManager.Logger.Sink = log;
        modsPath = paths.ModsDir;

        // Mods bind to it by name; without it they would fail at JIT time with a FileNotFoundException each.
        var here = Path.GetDirectoryName(typeof(CelestineHost).Assembly.Location)!;
        if (!File.Exists(Path.Combine(here, "0Harmony_UMM.dll")))
        {
            _broken = $"0Harmony_UMM.dll is missing from {here}; reinstall Celestine";
            log.Error(_broken);
            return;
        }

        ModAssemblies.Init(Path.Combine(paths.LoaderDir, "Cache"), log);
        // Every UMM mod folder up front, as UMMBridge does before UMM starts: one mod may resolve another's DLL before
        // that one loads, LoadFrom is rewritten only inside these folders, and JALib's targets are claimed from them
        // before any mod patches.
        if (Directory.Exists(paths.ModsDir))
            foreach (var dir in Directory.GetDirectories(paths.ModsDir))
                if (File.Exists(Path.Combine(dir, "Info.json"))) ModAssemblies.Register(dir, ModKind.Umm);
        ModAssemblies.InterceptLoadFrom();
        UmmBridge.ClaimJALibPatchTargets();
        if (runFrames) Runner.Create();
    }

    /// <param name="gameVersion">Application.version; null skips the GameVersion check.</param>
    public (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion)
    {
        if (_broken != null) return (ModState.Failed, _broken, null);
        ModEntry entry;
        try
        {
            var info = File.ReadAllText(Path.Combine(mod.Path, "Info.json")).FromJson<ModInfo>();
            entry = new ModEntry(info, mod.Path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
        }
        catch (Exception e) { return (ModState.Failed, "reading Info.json: " + e.Message, null); }

        var game = gameVersion == null ? null : ParseVersion(gameVersion);
        if (game != null) UnityModManager.gameVersion = game;
        if (game != null && entry.GameVersion > game)
            return (ModState.Skipped, $"needs game {entry.GameVersion}, found {game}", null);
        if (entry.ManagerVersion > version)
            _log.Warn($"{mod.Id} asks for UMM {entry.ManagerVersion}; Celestine's UMM layer is {version}, loading it anyway");

        // In the list before it loads, as in UMM: an entry method may look itself or others up.
        modEntries.RemoveAll(e => e.Info.Id == entry.Info.Id);
        modEntries.Add(entry);
        Params.ModParams.RemoveAll(p => p.Id == entry.Info.Id);
        Params.ModParams.Add(new Param.Mod { Id = entry.Info.Id!, Enabled = entry.Enabled });

        return entry.Load() ? (ModState.Loaded, null, new ForeignEntry(entry)) : (ModState.Failed, entry.LoadError, null);
    }

    // Task 8 adds UMM's rule.
    public string? WhyNotReloadable(IForeignMod mod) => "not yet";

    public void Teardown(IForeignMod mod) => throw new NotSupportedException("UMM reload is not implemented yet");

    sealed class ForeignEntry : IForeignMod
    {
        readonly ModEntry _e;
        public ForeignEntry(ModEntry e) => _e = e;

        public string Id => _e.Info.Id!;
        public bool Enabled => _e.Active;
        public bool CanToggle => _e.Toggleable;
        public bool HasGUI => _e.OnGUI != null;
        public System.Reflection.Assembly? Assembly => _e.Assembly;
        public System.Collections.Generic.IReadOnlyList<SettingField> Fields => Array.Empty<SettingField>();

        // Active stays on for a mod without OnToggle; Enabled (what the player wants, UMM's flag) follows the switch.
        // An OnToggle that refuses leaves both as they were.
        public void SetEnabled(bool on)
        {
            _e.Active = on;
            if (_e.Toggleable && _e.Active != on) return;
            _e.Enabled = on;
            var p = Params.ModParams.Find(m => m.Id == Id);
            if (p != null) p.Enabled = on;
        }

        public void OnGUI() => _e.OnGUI?.Invoke(_e);
        bool _menuOpen;

        public void OnMenuShown()
        {
            _menuOpen = true;
            _e.OnShowGUI?.Invoke(_e);
        }

        public void SaveOnQuit()
        {
            if (!_menuOpen) _e.OnSaveGUI?.Invoke(_e);
        }

        public void OnMenuHidden()
        {
            _menuOpen = false;
            _e.OnHideGUI?.Invoke(_e);
            _e.OnSaveGUI?.Invoke(_e);
        }

        public void Unload()
        {
            try { _e.OnUnload?.Invoke(_e); }
            finally { Runner.LogErrors(Id); }
        }
    }
}
