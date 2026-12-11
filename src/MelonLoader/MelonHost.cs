using System;
using System.Collections.Generic;
using System.IO;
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
        try
        {
            ModAssemblies.Register(mod.Path, ModKind.Melon);
            var asm = ModAssemblies.Load(mod.Path);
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
            }
            return (ModState.Failed, e.ToString(), null);
        }

        _started.Add(melon);
        if (_lateStarted) LateInit(melon);
        return (ModState.Loaded, null, new MelonEntry(melon));
    }

    // Task 7 decides.
    public string? WhyNotReloadable(IForeignMod mod) => "not yet";

    public void Teardown(IForeignMod mod) => throw new NotSupportedException("ML reload is not implemented yet");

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

        public string Id => _m.Info.Name;
        // ML mods have no in-game switch (spec §6) and no menu GUI of their own; their preference entries are the Fields. Hiding the menu saves changed preferences, as UMM's OnSaveGUI.
        public bool Enabled => true;
        public bool CanToggle => false;
        public bool HasGUI => false;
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
