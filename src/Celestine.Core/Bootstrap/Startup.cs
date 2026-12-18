using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace Celestine;

/// <summary>The game install's root: the folder holding the .app on macOS, else the exe's folder.</summary>
internal static class GameRoot
{
    // '\' counts as a separator even on Unix, so host tests can feed it any OS's path.
    internal static string From(string processPath)
    {
        var p = processPath;
        var app = p.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        if (app > 0) p = p.Substring(0, app + ".app".Length);
        return p.Substring(0, p.LastIndexOfAny(new[] { '/', '\\' }));
    }
}

/// <summary>
/// What Doorstop starts: the resolver, paths and log, then a one-shot hook that loads mods from the first
/// scnSplash.Start, the earliest point where Unity APIs work (docs/spike-findings.md, "In-game result").
/// Every stage logs its own failure and the next still runs; nothing throws into Doorstop or the game.
/// </summary>
internal static class Startup
{
    // Nothing Run reaches before the resolver is in may name a Harmony, MonoMod or Cecil type, in a body or a
    // static field: those assemblies sit in celestine/, which only Resolve knows. StartupPatches holds the Harmony use.
    static GamePaths _paths = null!;
    internal static GamePaths Paths => _paths;
    static DateTime? _processStart;
    static int _hooked;
    internal static ILog Log = new NullLog();

    internal static void Run()
    {
        try { Relaunch.NoteStart(Environment.GetEnvironmentVariable); } catch { } // now: the game's Steam init changes what it reads
        try
        {
            _paths = new GamePaths(FindRoot());
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }
        catch { return; } // No root means no resolver and nowhere to log: stay out of the game's way.

        try { Log = new FileLog(_paths.LogsDir, LoaderInfo.Name); }
        catch { } // e.g. latest.log locked by another instance: carry on with the no-op log.

        try { _processStart = Process.GetCurrentProcess().StartTime; } catch (Exception e) { Fail("reading the process start time", e); }
        try { Log.Info($"{LoaderInfo.Name} {LoaderInfo.Version.ToString()} started by Doorstop; root {_paths.Root}; {RuntimeInformation.ProcessArchitecture}{SinceStart()}"); }
        catch (Exception e) { Fail("start log", e); }

        try { if (LegacyJson.DisarmBrokenConverters() is var n and > 0) Log.Info($"Json.NET: {n} built-in converters need assemblies this game lacks; turned off"); }
        catch (Exception e) { Fail("checking Json.NET's converters", e); }

        // As when Steam starts it. Opened by macOS (Play without Steam), the game starts in /, where a mod's relative paths would miss.
        try { Environment.CurrentDirectory = _paths.Root; }
        catch (Exception e) { Fail("setting the working folder", e); }

        try
        {
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            var acs = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");
            if (acs != null) Hook(acs);
        }
        catch (Exception e) { Fail("installing the startup hook", e); }
    }

    // DOORSTOP_PROCESS_PATH is the game executable; without it, assume <root>/celestine/Celestine.Core.dll.
    static string FindRoot()
    {
        var exe = Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH");
        return string.IsNullOrEmpty(exe)
            ? Path.GetDirectoryName(Path.GetDirectoryName(typeof(Startup).Assembly.Location))!
            : GameRoot.From(exe);
    }

    // By simple name: 0HarmonyX asks for Mono.Cecil 0.10.4 and nothing redirects it to the shipped 0.11.4 (spike).
    static Assembly? Resolve(object? sender, ResolveEventArgs e)
    {
        try
        {
            var file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in new[] { _paths.LoaderDir, _paths.UserLibsDir })
            {
                var path = Path.Combine(dir, file);
                if (!File.Exists(path)) continue;
                Log.Info($"resolve {e.Name} -> {path}");
                return Assembly.LoadFrom(path);
            }
        }
        catch (Exception x) { Fail("resolving " + e.Name, x); }
        return null;
    }

    static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs e)
    {
        try { if (e.LoadedAssembly.GetName().Name == "Assembly-CSharp") Hook(e.LoadedAssembly); }
        catch (Exception x) { Fail("AssemblyLoad handler", x); }
    }

    // Once, from whichever sees Assembly-CSharp first: the AssemblyLoad event or Run's own check.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Hook(Assembly acs)
    {
        if (Interlocked.Exchange(ref _hooked, 1) == 1) return;
        AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        try { Patching.Init(Log); } catch (Exception e) { Fail("Patching.Init", e); }
        try { StartupPatches.Install(acs, _paths.Root, Log); } catch (Exception e) { Fail("patching scnSplash.Start", e); }
        try { ReadAhead(_paths, Log); } catch (Exception e) { Fail("reading mods ahead", e); }
    }

    static Task<(IReadOnlyList<ModCandidate> Mods, IReadOnlyList<Planned> Plan, double Ms)>? _ahead;

    // ADOFAI takes over two seconds from here to its splash, where mods may load: what needs no Unity and no mod code
    // runs meanwhile on other threads. Mods themselves start on the main thread, in order.
    internal static void ReadAhead(GamePaths paths, ILog log)
    {
        _ahead = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            var mods = Discovery.Scan(paths, log);
            return (mods, LoadOrder.Plan(mods), clock.Elapsed.TotalMilliseconds);
        });
        Task.Run(() =>
        {
            try { JALibClaims.ReadAhead(paths.ModsDir); } catch (Exception e) { Fail("reading JALib mods ahead", e); }
        });
    }

    /// <summary>The mods and their order as read ahead; read now when that did not start or failed.</summary>
    internal static (IReadOnlyList<ModCandidate> Mods, IReadOnlyList<Planned> Plan) Mods(GamePaths paths, ILog log)
    {
        var ahead = Interlocked.Exchange(ref _ahead, null);
        if (ahead != null)
        {
            try
            {
                var clock = Stopwatch.StartNew();
                var (read, order, ms) = ahead.GetAwaiter().GetResult();
                log.Info($"loading starts{SinceStart()}; {read.Count} mods read ahead in {ms:0} ms, waited {clock.Elapsed.TotalMilliseconds:0} ms for them");
                return (read, order);
            }
            catch (Exception e) { Fail("reading mods ahead", e); }
        }
        IReadOnlyList<ModCandidate> mods = Array.Empty<ModCandidate>();
        IReadOnlyList<Planned> plan = Array.Empty<Planned>();
        try { mods = Discovery.Scan(paths, log); } catch (Exception e) { Fail("discovery", e); }
        try { plan = LoadOrder.Plan(mods); } catch (Exception e) { Fail("load order", e); }
        return (mods, plan);
    }

    /// <summary>One launch's load: what Begin found, filled by Each, closed by Finish.</summary>
    internal sealed class LoadRun
    {
        internal IReadOnlyList<ModCandidate> Mods = Array.Empty<ModCandidate>();
        internal IReadOnlyList<Planned> Plan = Array.Empty<Planned>();
        internal string? GameVersion;
        internal readonly LoadReport Report = new();
        internal SettingsStore Store = null!;
        internal ISet<string> Off = new HashSet<string>();
        /// <summary>The mod the game died starting last launch (now in <see cref="Off"/>), for the diagnosis.</summary>
        internal string? Crashed;
        internal ModLookup? Lookup;
        internal Diagnosis? Diagnosis;
        internal Lazy<IForeignHost> Umm = null!, Ml = null!;
        internal readonly List<LoadedMod> Native = new();
        internal readonly List<IForeignMod> Foreign = new();
    }

    // From the first scnSplash.Start: the loading screen loads mods across frames, or (setting off, or no screen) all now.
    internal static void LoadMods()
    {
        try { MarkModded(); } catch (Exception e) { Fail("marking the game log as modded", e); }
        var run = Begin();
        var screen = true;
        try { screen = LoadingScreenOn(); } catch (Exception e) { Fail("reading the loading screen setting", e); }
        if (screen && SplashGate.Installed)
        {
            try { ShowLoadingScreen(run); return; } catch (Exception e) { Fail("showing the loading screen", e); }
        }
        try { using var each = Each(run); while (each.MoveNext()) { } } catch (Exception e) { Fail("loading mods", e); }
        Finish(run);
    }

    /// <summary>The game died starting a mod last launch: switch it off (and keep it off) so this launch gets past it. Returns its id.</summary>
    internal static string? ApplyCrashGuard(GamePaths paths, ISet<string> off, IEnumerable<string> knownIds, ILog log)
    {
        var id = CrashGuard.Recover(paths, knownIds);
        if (id == null) return null;
        off.Add(id);
        try { OffList.Write(paths.OffListPath, off); } catch (Exception e) { log.Error("writing " + paths.OffListPath, e); }
        log.Warn($"{id}: the game closed while it was starting; switched off");
        return id;
    }

    // One store serves the mods and the menu.
    internal static LoadRun Begin()
    {
        OwnMenuKeys.TrackLoads(); // before any mod loads, so Quartz.Bootstrap is seen loading Quartz
        var r = new LoadRun { Store = new SettingsStore(_paths.SettingsDir, Log) };
        (r.Mods, r.Plan) = Mods(_paths, Log);
        // A run that crashed left its switches.json: until this run's menu writes one, nothing switches live.
        try { File.Delete(_paths.SwitchesPath); } catch (Exception e) { Fail("removing " + _paths.SwitchesPath, e); }
        try { r.Off = OffList.AtLaunch(_paths, Path.GetDirectoryName(typeof(object).Assembly.Location)!, Log); } catch (Exception e) { Fail("reading the off list", e); }
        try { r.Crashed = ApplyCrashGuard(_paths, r.Off, r.Plan.Select(p => p.Mod.Id), Log); } catch (Exception e) { Fail("crash guard", e); }
        // Before any mod loads: its errors during OnLoad count. Mods load between Begin and Finish.
        try { StartDiagnosis(r); } catch (Exception e) { Fail("starting the diagnosis", e); }
        try { r.GameVersion = GameVersion(); } catch (Exception e) { Fail("reading Application.version", e); }
        // One host per layer for the launch and every reload; each factory still runs at most once.
        r.Umm = new Lazy<IForeignHost>(UmmHost);
        r.Ml = new Lazy<IForeignHost>(MlHost);
        return r;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartDiagnosis(LoadRun r)
    {
        var lookup = r.Lookup = new ModLookup(() => r.Mods);
        var d = r.Diagnosis = new Diagnosis(_paths, Log, lookup.ModOfType, lookup.OwnersOf, () => CrashGuard.Current);
        ModErrors.Target = d;
        SubscribeLog(d);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SubscribeLog(Diagnosis d) => Application.logMessageReceivedThreaded += d.OnLog;

    // LoadEach runs Patching.Init (again; Hook ran it first) before it calls UmmHost or MlHost, so UMM and ML mods patch on the chosen backend.
    internal static IEnumerator<ModOutcome> Each(LoadRun r) =>
        NativeLoader.LoadEach(r.Plan, _paths, r.GameVersion, r.Report, Log, r.Store, () => r.Umm.Value, () => r.Ml.Value, r.Native, r.Foreign, r.Off).GetEnumerator();

    internal static void Finish(LoadRun r)
    {
        var loaded = new LoadResult(r.Native, r.Foreign);
        try { r.Report.WriteAtomically(_paths.ReportPath); } catch (Exception e) { Fail("writing " + _paths.ReportPath, e); }
        try { var g = GameStartupLog.Current; Log.Info($"game startup: {g.Count} steps, {g.Total.ToString("0.00", CultureInfo.InvariantCulture)} s"); }
        catch (Exception e) { Fail("game startup log", e); }
        try { Log.Info($"Loaded {loaded.Native.Count + loaded.Foreign.Count} of {r.Mods.Count} mods; patching backend: {Patching.Backend}{SinceStart()}"); }
        catch (Exception e) { Fail("summary log", e); }
        ModSession? session = null;
        try { session = new ModSession(r.Plan, loaded, r.Report, _paths, r.GameVersion, Log, r.Store, () => r.Umm.Value, () => r.Ml.Value, r.Off); }
        catch (Exception e) { Fail("starting the mod session", e); }
        try
        {
            if (session != null && r.Diagnosis is { } d)
                session.Restarted += id => { d.Reset(id); r.Lookup?.Invalidate(); };
            if (r.Crashed != null) r.Diagnosis?.Crashed(r.Crashed);
            foreach (var e in r.Report.Entries)
                if (e.State == ModState.Unsupported && NativeLoader.Incompatible.ContainsKey(e.Mod.Id)) r.Diagnosis?.Incompatible(e.Mod.Id);
        }
        catch (Exception e) { Fail("connecting the diagnosis", e); }
        try { CreateMenu(session?.Rows ?? MenuModel.Build(loaded, r.Report), r.Store, r.GameVersion, session, r.Diagnosis); } catch (Exception e) { Fail("creating the menu", e); }
        // What is loaded at quit, after any reloads.
        try { SubscribeQuit(() => OnQuit(session?.Loaded ?? loaded)); } catch (Exception e) { Fail("subscribing to quit", e); }
    }

    static bool LoadingScreenOn() => ClientSettings.Read(Log, _paths.SettingsDir).loadingScreen;

    // CelestineSettings has Unity-typed fields: read in its own method, so a type that won't load fails here, not LoadMods.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SetLanguage(SettingsStore store)
    {
        MenuText.Current = MenuText.Resolve(store.LoadOrCreate<CelestineSettings>("celestine").language, MenuText.GameLanguage());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ShowLoadingScreen(LoadRun r)
    {
        var go = new GameObject(LoaderInfo.Name + " Loading");
        UnityEngine.Object.DontDestroyOnLoad(go);
        MenuStyles.LoadFonts(Path.Combine(_paths.LoaderDir, "Fonts"), Log);
        try { SetLanguage(r.Store); } catch (Exception e) { Fail("reading the language setting", e); }
        // A screen that fails to start is taken down (its OnDestroy clears the hold and the input block); LoadMods then loads in one go.
        try { go.AddComponent<LoadingScreen>().Run(r, Log); }
        catch { UnityEngine.Object.Destroy(go); throw; }
    }

    static Action? _flushMenu;

    static void OnQuit(LoadResult loaded)
    {
        try { File.Delete(_paths.SwitchesPath); } catch (Exception e) { Fail("removing " + _paths.SwitchesPath, e); }
        // Mods whose menu section is open are saved by the flush (hide, then save); the rest here.
        try { NativeLoader.SaveAll(loaded, Log); } catch (Exception e) { Fail("saving UMM and ML mods on quit", e); }
        try { _flushMenu?.Invoke(); } catch (Exception e) { Fail("flushing settings on quit", e); }
        NativeLoader.UnloadAll(loaded, Log);
    }

    // At the first UMM mod only: a launch without one never loads UnityModManager.dll or 0Harmony.dll.
    // By reflection, since the facade references Core; LoadFrom matches what Resolve returns for "UnityModManager".
    static IForeignHost UmmHost()
    {
        var asm = Assembly.LoadFrom(Path.Combine(_paths.LoaderDir, "UnityModManager.dll"));
        var log = Log is FileLog fl ? fl.For("UMM") : Log;
        return (IForeignHost)Activator.CreateInstance(asm.GetType("Celestine.CelestineHost", true), _paths, log, true)!;
    }

    // At the first ML mod only: a launch without one never loads MelonLoader.dll or Tomlet.dll (Resolve finds Tomlet beside it).
    // The host creates the ML runner, which relays Unity's callbacks.
    static IForeignHost MlHost()
    {
        var asm = Assembly.LoadFrom(Path.Combine(_paths.LoaderDir, "MelonLoader.dll"));
        var log = Log is FileLog fl ? fl.For("ML") : Log;
        return (IForeignHost)Activator.CreateInstance(asm.GetType("Celestine.MelonHost", true), _paths, log, true)!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SubscribeQuit(Action handler) => Application.quitting += handler;

    // Unity calls get their own methods (spike): a Unity type that will not load fails that call, not LoadMods' JIT.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string GameVersion() => Application.version;

    // 7th Beat Games' modding rules: the game's own log must say it is modded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void MarkModded() => UnityEngine.Debug.Log($"This game is modded ({LoaderInfo.Name} {LoaderInfo.Version.ToString()}).");

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CreateMenu(IReadOnlyList<MenuRow> rows, SettingsStore store, string? gameVersion, ModSession? session, Diagnosis? diagnosis)
    {
        var go = new GameObject(LoaderInfo.Name);
        UnityEngine.Object.DontDestroyOnLoad(go);
        var menu = go.AddComponent<MenuBehaviour>();
        menu.Init(rows, store, Log, _paths, gameVersion, session, diagnosis);
        _flushMenu = menu.FlushOnQuit;
    }

    internal static string SinceStart() => _processStart is { } t
        ? " (" + (DateTime.Now - t).TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s after process start)"
        : "";

    internal static void Fail(string stage, Exception e)
    {
        try { Log.Error("startup: " + stage + " failed", e); } catch { }
    }
}

/// <summary>Startup's Harmony use, apart from Startup so nothing JIT-compiles a HarmonyLib reference before the resolver is in.</summary>
internal static class StartupPatches
{
    static int _splash, _awake;

    internal static void Install(Assembly acs, string gameRoot, ILog log)
    {
        var harmony = new Harmony("celestine.loader");
        harmony.Patch(Method(acs, "scnSplash", "Start"), prefix: new HarmonyMethod(typeof(StartupPatches), nameof(SplashPrefix)),
            postfix: new HarmonyMethod(typeof(StartupPatches), nameof(SplashPostfix)));
        log.Info("startup: patched scnSplash.Start");
        // Timing marker only: Task 8 compares process start to the first scrController.Awake (level select).
        try { harmony.Patch(Method(acs, "scrController", "Awake"), postfix: new HarmonyMethod(typeof(StartupPatches), nameof(AwakePostfix))); }
        catch (Exception e) { log.Warn("startup: no scrController.Awake timing marker: " + e.Message); }
        // ADOFAI's own startup steps, for the loading screen: they run (RuntimeInitializeOnLoadMethod) after this, before the splash.
        foreach (var (name, post) in new[] { ("StartupLog", nameof(StartupLogPostfix)), ("StartupLogError", nameof(StartupErrorPostfix)) })
        {
            // 1.16 has no startup progress methods. The splash hook still loads mods.
            if (acs.GetType("ADOStartup")?.GetMember(name, BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic).Length is not > 0) continue;
            try { harmony.Patch(Method(acs, "ADOStartup", name), postfix: new HarmonyMethod(typeof(StartupPatches), post)); }
            catch (Exception e) { log.Warn($"startup: ADOStartup.{name} not patched; the loading screen lists no game steps: " + e.Message); }
        }
        // The loading screen holds the splash's way to the menu until mods are loaded, and names where it goes.
        try { harmony.Patch(Method(acs, "scnSplash", "GoToMenu"), prefix: new HarmonyMethod(typeof(StartupPatches), nameof(GoToMenuPrefix))); SplashGate.Installed = true; }
        catch (Exception e) { log.Warn("startup: scnSplash.GoToMenu not patched; the splash is not held for loading: " + e.Message); }
        foreach (var (name, pre) in new[] { ("GoToLevelSelect", nameof(LevelSelectPrefix)), ("GoToCalibration", nameof(CalibrationPrefix)) })
        {
            try { harmony.Patch(Method(acs, "ADOBase", name), prefix: new HarmonyMethod(typeof(StartupPatches), pre)); }
            catch (Exception e) { log.Warn($"startup: ADOBase.{name} not patched: " + e.Message); }
        }
        // Now, before game code is compiled, so no caller holds an inlined copy of an Input method.
        try { InputBlock.Install(harmony, acs, log); }
        catch (Exception e) { log.Warn("input block: not installed; the game still gets input while the menu is open: " + e.Message); }
        try { OfflineWorkshop.Install(acs.GetType("scnCLS", true), gameRoot, log); }
        catch (Exception e) { log.Warn("startup: Workshop levels won't be listed without Steam: " + e.Message); }
    }

    static MethodInfo Method(Assembly asm, string type, string name) =>
        AccessTools.DeclaredMethod(asm.GetType(type, true), name) ?? throw new MissingMethodException(type, name);

    // Holds the splash from the start of the first scnSplash.Start: ADOFAI 1.8's Start calls GoToMenu itself, which
    // went through before the loading screen held it, so the level select loaded before the mods (and the screen
    // then waited its full time for a scene that had already loaded).
    static void SplashPrefix()
    {
        if (_splash == 0 && SplashGate.Installed) SplashGate.Holding = true;
    }

    static void SplashPostfix()
    {
        if (Interlocked.Exchange(ref _splash, 1) == 1) return;
        GameStartupLog.Current.Close(); // ADOFAI's startup is over by the splash
        try { Startup.LoadMods(); } catch (Exception e) { Startup.Fail("loading", e); } // e.g. a Unity assembly that will not JIT
        finally
        {
            // No loading screen took the splash over (setting off, or it failed): mods are loaded, let it go on.
            if (!LoadingScreen.Up && SplashGate.Holding)
                try { SplashGate.Release(LoadingScreen.GoToMenu); } catch (Exception e) { Startup.Fail("releasing the splash", e); }
        }
    }

    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    static void StartupLogPostfix(object __0) { try { GameStartupLog.Current.Add(__0?.ToString() ?? "", Now, false); } catch { } }
    static void StartupErrorPostfix(object __0) { try { GameStartupLog.Current.Add(__0?.ToString() ?? "", Now, true); } catch { } }

    static bool GoToMenuPrefix(object __instance) => SplashGate.Prefix(__instance);
    static void LevelSelectPrefix() => SplashGate.Target = Scene.LevelSelect;
    static void CalibrationPrefix() => SplashGate.Target = Scene.Calibration;

    static void AwakePostfix()
    {
        if (Interlocked.Exchange(ref _awake, 1) == 1) return;
        try { Startup.Log.Info("first scrController.Awake" + Startup.SinceStart()); } catch { }
    }
}

sealed class NullLog : ILog
{
    public void Info(string m) { }
    public void Warn(string m) { }
    public void Error(string m, Exception? e = null) { }
}
