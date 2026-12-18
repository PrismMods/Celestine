using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
    // Ids UMM's rule let reload once. They stay reloadable, as UMM's CanReload does, so a reload whose DLL fails can be retried.
    readonly HashSet<string> _reloadable = new();
    // Ids this process has loaded a copy of: only their next load is a reload.
    readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);
    // The player's on/off of a mod being reloaded, for its new copy (UMM reloads in the same ModEntry, which keeps it).
    readonly Dictionary<string, bool> _enabled = new();
    // Its old copy, for the new one's [SaveOnReload] statics.
    readonly Dictionary<string, Assembly> _previous = new();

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
        if (!File.Exists(Path.Combine(here, "0Harmony.dll")))
        {
            _broken = $"0Harmony.dll is missing from {here}; reinstall Celestine";
            log.Error(_broken);
            return;
        }

        ModAssemblies.Init(Path.Combine(paths.LoaderDir, "Cache"), log);
        // Every UMM mod folder up front, as UMMBridge does before UMM starts: one mod may resolve another's DLL before
        // that one loads, LoadFrom treats only these folders as UMM mods', and JALib's targets are claimed from them
        // before any mod patches.
        if (Directory.Exists(paths.ModsDir))
            foreach (var dir in Directory.GetDirectories(paths.ModsDir))
                if (File.Exists(Path.Combine(dir, "Info.json"))) ModAssemblies.Register(dir, ModKind.Umm);
        UmmBridge.ClaimJALibPatchTargets();
        if (runFrames) Runner.Create();
    }

    /// <param name="gameVersion">Application.version; null skips the GameVersion check.</param>
    public (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion)
    {
        _loaded.Add(mod.Id);
        if (_broken != null) return (ModState.Failed, _broken, null);
        ModEntry entry;
        try
        {
            var info = File.ReadAllText(Path.Combine(mod.Path, "Info.json")).FromJson<ModInfo>();
            entry = new ModEntry(info, mod.Path.TrimEnd(new[] { Path.DirectorySeparatorChar }) + Path.DirectorySeparatorChar);
        }
        catch (Exception e) { return (ModState.Failed, "reading Info.json: " + e.Message, null); }
        if (_enabled.TryGetValue(entry.Info.Id!, out var on)) { entry.Enabled = on; _enabled.Remove(entry.Info.Id!); }
        if (_previous.TryGetValue(entry.Info.Id!, out var old)) { entry.Previous = old; _previous.Remove(entry.Info.Id!); }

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

        if (entry.Load()) return (ModState.Loaded, null, new ForeignEntry(entry));
        Why(entry); // a marked mod that failed keeps its answer, so its fixed DLL can be reloaded
        return (ModState.Failed, entry.LoadError, null);
    }

    const string NotMarked = "Can't reload: UMM reloads only mods marked [EnableReloading]";
    static readonly string[] JALib = { "JALib", "JALib.Bootstrap", "JAMod.Bootstrap" };

    /// <summary>
    /// UMM's rule (a class with [EnableReloading]); never JALib or its mods, which JALib loads and reloads itself.
    /// A mod without a copy here (it failed) is reloadable when it was once.
    /// </summary>
    public string? WhyNotReloadable(string id, IForeignMod? mod) =>
        mod is ForeignEntry f ? Why(f.Entry) : _reloadable.Contains(id) ? null : NotMarked;

    const string JALibReason = "Can't reload: JALib and its mods reload through JALib";

    /// <summary>A first load needs nothing, a JALib mod's included; a load after an unload needs the reload rule, read from the DLL with Cecil. The attribute is nested in the game's UMM, top-level in Celestine's.</summary>
    public string? WhyNotStartable(ModCandidate mod)
    {
        try
        {
            var dll = Path.Combine(mod.Path, UmmInfo.ReadEntry(mod.Path)!.AssemblyName);
            using var a = Mono.Cecil.AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(dll)));
            // Never loaded here: its first load is the load it would have had at launch, JALib's mods too.
            if (!_loaded.Contains(mod.Id)) return null;
            if (JALib.Contains(a.Name.Name) || a.MainModule.AssemblyReferences.Any(r => JALib.Contains(r.Name))) return JALibReason;
            return a.MainModule.GetTypes().Any(t => t.CustomAttributes.Any(c => c.AttributeType.FullName is "UnityModManagerNet.UnityModManager/EnableReloadingAttribute" or "UnityModManagerNet.EnableReloadingAttribute"))
                ? null : NotMarked;
        }
        catch (Exception e) { return "Can't start: " + e.Message; }
    }

    string? Why(ModEntry e)
    {
        if (_reloadable.Contains(e.Info.Id!)) return null;
        // JAMod.Setup points mAssembly at the JA mod's own assembly, which references JALib.
        if (e.Assembly is { } a && (JALib.Contains(a.GetName().Name) || a.GetReferencedAssemblies().Any(r => JALib.Contains(r.Name))))
            return JALibReason;
        if (!e.CanReload) return NotMarked;
        _reloadable.Add(e.Info.Id!);
        return null;
    }

    /// <summary>A reload's teardown, as UMM's Reload: OnSaveGUI, OnToggle(false), OnUnload; then the entry leaves modEntries. Never throws.</summary>
    public void Teardown(IForeignMod mod)
    {
        if (mod is not ForeignEntry { Entry: var e }) return;
        var id = e.Info.Id!;
        _enabled[id] = e.Enabled;
        if (e.Assembly != null) _previous[id] = e.Assembly;
        Step(id, "OnSaveGUI", () => e.OnSaveGUI?.Invoke(e));
        Step(id, "OnToggle(false)", () => e.Active = false);
        Step(id, "OnUnload", () => e.OnUnload?.Invoke(e));
        modEntries.Remove(e);
        Runner.LogErrors(id, drop: true);
    }

    void Step(string id, string what, Action a)
    {
        try { a(); }
        catch (Exception e) { _log.Error($"{id}: reload: {what} threw", e is TargetInvocationException { InnerException: { } inner } ? inner : e); }
    }

    /// <summary>Where a newer version is: the home page. Never Repository: that is the JSON UMM's update check downloads.</summary>
    internal static string? UpdateLink(ModInfo info) => string.IsNullOrEmpty(info.HomePage) ? null : info.HomePage;

    internal static string? BootstrapStatus(string? name)
    {
        if (name == null) return null;
        if (name.Contains("[JALib Install Failed]") || name.Contains("[JALib Setup Failed]") ||
            name.Contains("[JALib Error]") || name.Contains("[Need Enable JALib]"))
            return "Settings unavailable. Install or enable JALib and restart the game.";
        if (name.Contains("[Waiting Install JALib]") || name.Contains("[JALib Install") || name.Contains("[JALib Applying"))
            return "Waiting for JALib to finish loading settings.";
        return null;
    }

    sealed class ForeignEntry : IForeignMod, ISettingsBootstrap
    {
        readonly ModEntry _e;
        public ForeignEntry(ModEntry e) => _e = e;
        internal ModEntry Entry => _e;

        public string Id => _e.Info.Id!;
        public bool Enabled => _e.Active;
        public bool CanToggle => _e.Toggleable;
        // JAMod writes its asynchronous status into the live UMM display name.
        public string? SettingsStatus => BootstrapStatus(_e.Info.DisplayName);
        public bool HasGUI => _e.OnGUI != null;
        public string? UpdateUrl => UpdateLink(_e.Info);
        public Assembly? Assembly => _e.Assembly;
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
