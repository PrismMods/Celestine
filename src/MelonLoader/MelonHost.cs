using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using MelonLoader.Utils;

namespace Celestine;

/// <summary>
/// Runs ML mods on Celestine. Each one starts as in MelonLoader 0.7.3 (MelonAssembly.LoadMelons, then
/// MelonBase.Register): construct the MelonInfo type, set Info, MelonAssembly, LoggerInstance and HarmonyInstance,
/// OnEarlyInitializeMelon, PatchAll (unless HarmonyDontPatchAll), OnInitializeMelon; OnLateInitializeMelon at the
/// runner's Start (ML's OnApplicationLateStart, the first frame), or at once for a Melon loaded after that.
/// <see cref="MelonRunner"/> relays the per-frame callbacks. Needs Patching.Init to have run first (Startup does it).
/// </summary>
public sealed class MelonHost : IForeignHost
{
    readonly List<MelonMod> _started = new();
    bool _lateStarted;

    public MelonHost(GamePaths paths, ILog log) : this(paths, log, false) { }

    /// <param name="runFrames">Create the runner: Startup passes true; tests, with no player loop, false.</param>
    public MelonHost(GamePaths paths, ILog log, bool runFrames)
    {
        MelonLogger.Sink = log;
        MelonEnvironment.Init(paths.Root);
        MelonPreferences.Reset();
        ModAssemblies.Init(Path.Combine(paths.LoaderDir, "Cache"), log);
        MelonRunner.Reset(this);
        if (runFrames) MelonRunner.Create();
    }

    public (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion)
    {
        MelonMod? melon = null;
        Assembly? asm = null;
        try
        {
            ModAssemblies.Register(mod.Path, ModKind.Melon);
            asm = ModAssemblies.Load(mod.Path);
            var info = (MelonInfoAttribute?)Attribute.GetCustomAttribute(asm, typeof(MelonInfoAttribute));
            if (info?.SystemType == null) return (ModState.Failed, "no MelonInfo naming the Melon's type", null);
            if (!typeof(MelonMod).IsAssignableFrom(info.SystemType) || info.SystemType.IsAbstract)
                return (ModState.Unsupported, $"{info.SystemType.FullName} is not a MelonMod; Celestine loads MelonMods only", null);

            melon = (MelonMod)Activator.CreateInstance(info.SystemType, nonPublic: true)!;
            melon.Info = info;
            melon.MelonAssembly = new MelonAssembly(asm, mod.Path, Attribute.IsDefined(asm, typeof(HarmonyDontPatchAllAttribute)));
            melon.Priority = mod.Priority;
            melon.LoggerInstance = new MelonLogger.Instance(info.Name);
            melon.HarmonyInstance = new Harmony(asm.FullName + ":" + info.Name);
            // Findable through Melon<T>.Instance from its first callback, as in ML.
            MelonBase.Registered.Add(melon);

            melon.OnEarlyInitializeMelon();
            if (!melon.MelonAssembly.HarmonyDontPatchAll) melon.HarmonyInstance.PatchAll(asm);
            melon.OnInitializeMelon();
            MelonRunner.Register(melon);
        }
        catch (Exception e)
        {
            e = e is TargetInvocationException { InnerException: { } i } ? i : e;
            if (melon != null)
            {
                MelonBase.Registered.Remove(melon);
                try { melon.HarmonyInstance?.UnpatchSelf(); } catch (Exception u) { MelonLogger.Sink.Error($"{mod.Id}: could not undo patches", u); }
                // What its init got to before it threw: a stale entry of a mod-defined type would fail the next copy. Not saved
                // first: the file keeps the values the mod read, and a failed init's changes aren't worth keeping.
                Try(mod.Id, "dropping its coroutines", () => MelonCoroutines.StopAll(asm!));
                Try(mod.Id, "unregistering its preferences", () => MelonPreferences.Unregister(asm!));
            }
            return (ModState.Failed, e.ToString(), null);
        }

        _started.Add(melon);
        if (_lateStarted) LateInit(melon);
        return (ModState.Loaded, null, new MelonEntry(melon));
    }

    /// <summary>A Melon that loaded can be reloaded (reload spec), unless it loads more of its own code itself.</summary>
    public string? WhyNotReloadable(string id, IForeignMod? mod) => mod is MelonEntry e ? WhyNotFresh(e.Melon.MelonAssembly.Location) : null;

    public string? WhyNotStartable(ModCandidate mod) => WhyNotFresh(mod.Path);

    // Mono gives a second LoadFrom/LoadFile of a path the assembly it already has, so a fresh copy of a mod that loads its
    // real code that way (Quartz's bootstrap) gets the old, shut-down code back and never starts. Read with Cecil, nothing loaded.
    static string? WhyNotFresh(string dll)
    {
        try
        {
            using var a = Mono.Cecil.AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(dll)));
            return a.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is Mono.Cecil.MethodReference r && r.DeclaringType.FullName == "System.Reflection.Assembly"
                    && r.Name is "LoadFrom" or "LoadFile" or "UnsafeLoadFrom")
                ? "Can't reload: it loads more of its own code with Assembly.LoadFrom, which only a restart starts fresh" : null;
        }
        catch (Exception e) { return "Can't start: " + e.Message; }
    }

    /// <summary>
    /// A reload's teardown of one Melon: save, its own OnDeinitializeMelon (no OnApplicationQuit: that is the quit's,
    /// sent to every Melon), save what that changed, then drop its callbacks, coroutines and preference categories
    /// (their values stay in the file) and forget it. Patches are the caller's (PatchOwners).
    /// </summary>
    public void Teardown(IForeignMod mod)
    {
        var m = ((MelonEntry)mod).Melon;
        var asm = m.MelonAssembly.Assembly;
        Try(mod.Id, "saving preferences", MelonPreferences.Save);
        Try(mod.Id, "OnDeinitializeMelon", m.OnDeinitializeMelon);
        Try(mod.Id, "saving preferences", MelonPreferences.SaveIfDirty);
        Try(mod.Id, "dropping its callbacks", () => MelonRunner.Unregister(m));
        Try(mod.Id, "dropping its coroutines", () => MelonCoroutines.StopAll(asm));
        Try(mod.Id, "unregistering its preferences", () => MelonPreferences.Unregister(asm));
        MelonBase.Registered.Remove(m);
        _started.Remove(m);
    }

    // Each teardown step on its own, so one that throws doesn't skip the rest.
    static void Try(string id, string what, Action a)
    {
        try { a(); }
        catch (Exception e) { MelonLogger.Sink.Error($"{id}: {what} failed", e is TargetInvocationException { InnerException: { } i } ? i : e); }
    }

    /// <summary>OnLateInitializeMelon for every Melon started so far; once. The runner's Start, as ML's OnApplicationLateStart.</summary>
    internal void LateStart()
    {
        if (_lateStarted) return;
        _lateStarted = true;
        foreach (var m in _started.ToArray()) LateInit(m);
    }

    static void LateInit(MelonMod m)
    {
        try { m.OnLateInitializeMelon(); }
        catch (Exception e) { m.LoggerInstance.Error("OnLateInitializeMelon failed", e); }
    }

    sealed class MelonEntry : IForeignMod
    {
        readonly MelonMod _m;
        public MelonEntry(MelonMod m) => _m = m;
        internal MelonMod Melon => _m;

        public string Id => _m.Info.Name;
        // ML mods have no in-game switch (spec §6) and no menu GUI of their own; their preference entries are the Fields. Hiding the menu saves changed preferences, as UMM's OnSaveGUI.
        public bool Enabled => true;
        public bool CanToggle => false;
        public bool HasGUI => false;
        public string? UpdateUrl => _m.Info.DownloadLink;
        public Assembly? Assembly => _m.MelonAssembly.Assembly;
        IReadOnlyList<SettingField>? _fields;
        int _fieldsFor = -1;

        /// <summary>Its preference entries; rebuilt when the mod has created more since.</summary>
        public IReadOnlyList<SettingField> Fields
        {
            get
            {
                var n = PreferenceFields.Count(Assembly!);
                if (_fields == null || n != _fieldsFor) { _fields = PreferenceFields.Of(Assembly!); _fieldsFor = n; }
                return _fields;
            }
        }
        public void SetEnabled(bool on) { }
        public void OnGUI() { }
        public void OnMenuShown() { }
        public void OnMenuHidden() => MelonPreferences.SaveIfDirty();
        public void SaveOnQuit() => MelonPreferences.SaveIfDirty();
        // At quit, as ML: every mod's OnApplicationQuit (once, unless Unity's quit message ran it), then this one's
        // OnDeinitializeMelon, then a save of what they changed.
        public void Unload()
        {
            try { MelonRunner.ApplicationQuit(); _m.OnDeinitializeMelon(); }
            finally { MelonRunner.LogErrors(Id); MelonPreferences.SaveIfDirty(); }
        }
    }
}
