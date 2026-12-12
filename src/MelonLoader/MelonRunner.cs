using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Celestine;

/// <summary>
/// Relays Unity's callbacks to ML mods, as ML 0.7.3's support module (SM_Component, SceneHandler) does: each callback
/// only to the mods whose type overrides it. A throwing callback is logged once per mod and callback, then only counted
/// (the counts are logged when the mod unloads, at quit), and each one goes to the diagnosis; the other mods still run.
/// OnGUI has its own component, added only once a mod overrides OnGUI: with none, there is no IMGUI pass for ML at all.
/// </summary>
internal sealed class MelonRunner : MonoBehaviour
{
    internal enum Cb { OnUpdate, OnFixedUpdate, OnLateUpdate, OnGUI, OnSceneWasLoaded, OnSceneWasInitialized, OnSceneWasUnloaded, OnApplicationQuit }

    static readonly Cb[] All = (Cb[])Enum.GetValues(typeof(Cb));
    static readonly Type[] SceneArgs = { typeof(int), typeof(string) };
    // Per callback, the overriding mods in load order.
    static readonly List<MelonMod>[] Subs = All.Select(_ => new List<MelonMod>()).ToArray();
    static readonly Dictionary<(string Mod, Cb Callback), int> Errors = new();
    // Loaded scenes whose OnSceneWasInitialized is due; Seen once an Update has passed since the load.
    static readonly List<(int Index, string Name, bool Seen)> Initializing = new();
    static bool _quit;
    static MelonHost? _host;
    static GameObject? _go;

    internal static bool NeedsGui => Subs[(int)Cb.OnGUI].Count > 0;
    internal static IReadOnlyList<MelonMod> Overriders(Cb c) => Subs[(int)c];

    /// <summary>Forgets every mod and count: one host per launch, and per test.</summary>
    internal static void Reset(MelonHost host)
    {
        _host = host;
        foreach (var s in Subs) s.Clear();
        Errors.Clear();
        Initializing.Clear();
        _quit = false;
        MelonCoroutines.Runner = null;
        MelonCoroutines.Queued.Clear();
        MelonCoroutines.Started.Clear();
    }

    internal static void Register(MelonMod m)
    {
        var t = m.GetType();
        // All reflection first: a throw (a parameter type that won't load) leaves the mod on no list.
        var overridden = All.Where(c =>
        {
            var mi = t.GetMethod(c.ToString(), c is >= Cb.OnSceneWasLoaded and <= Cb.OnSceneWasUnloaded ? SceneArgs : Type.EmptyTypes);
            return mi != null && mi.DeclaringType != mi.GetBaseDefinition().DeclaringType;
        }).ToArray();
        foreach (var c in overridden) Subs[(int)c].Add(m);
        if (NeedsGui && _go is { } go && go.GetComponent<MelonGuiRunner>() == null) go.AddComponent<MelonGuiRunner>();
    }

    /// <summary>Takes <paramref name="m"/> off every callback and forgets its error counts, logging them first (a reload's teardown).</summary>
    internal static void Unregister(MelonMod m)
    {
        foreach (var s in Subs) s.Remove(m);
        LogErrors(m.Info.Name);
        foreach (var k in Errors.Keys.Where(k => k.Mod == m.Info.Name).ToArray()) Errors.Remove(k);
    }

    /// <summary>In game: the runner object and its scene hooks. Its Start is ML's OnApplicationLateStart.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Create()
    {
        _go = new GameObject("Celestine ML");
        DontDestroyOnLoad(_go);
        _go.AddComponent<MelonRunner>();
        if (NeedsGui) _go.AddComponent<MelonGuiRunner>();
        SceneManager.sceneLoaded += (s, _) => SceneLoaded(s.buildIndex, s.name);
        SceneManager.sceneUnloaded += s => Call(Cb.OnSceneWasUnloaded, m => m.OnSceneWasUnloaded(s.buildIndex, s.name));
    }

    // At Start, after every mod loaded (Create runs in the host's ctor, before the first Melon): as in ML, where mods
    // load before its component exists, coroutines started during init queue until now; then OnLateInitializeMelon.
    void Start()
    {
        MelonCoroutines.Runner = this;
        MelonCoroutines.Drain(StartCoroutine);
        _host?.LateStart();
    }
    void Update() => RunUpdate();
    void FixedUpdate() => Call(Cb.OnFixedUpdate, m => m.OnFixedUpdate());
    void LateUpdate() => Call(Cb.OnLateUpdate, m => m.OnLateUpdate());
    void OnApplicationQuit() => ApplicationQuit();

    internal static void SceneLoaded(int index, string name)
    {
        Call(Cb.OnSceneWasLoaded, m => m.OnSceneWasLoaded(index, name));
        if (Subs[(int)Cb.OnSceneWasInitialized].Count > 0) Initializing.Add((index, name, false));
    }

    internal static void RunUpdate()
    {
        for (var i = 0; i < Initializing.Count; i++)
        {
            var (index, name, seen) = Initializing[i];
            if (!seen) { Initializing[i] = (index, name, true); continue; }
            Initializing.RemoveAt(i--);
            Call(Cb.OnSceneWasInitialized, m => m.OnSceneWasInitialized(index, name));
        }
        Call(Cb.OnUpdate, m => m.OnUpdate());
    }

    /// <summary>OnApplicationQuit for every overriding mod, once: from Unity's quit message, or the first unload, whichever comes first.</summary>
    internal static void ApplicationQuit()
    {
        if (_quit) return;
        _quit = true;
        Call(Cb.OnApplicationQuit, m => m.OnApplicationQuit());
    }

    internal static void Call(Cb c, Action<MelonMod> call)
    {
        var mods = Subs[(int)c];
        for (var i = 0; i < mods.Count; i++)
        {
            var m = mods[i];
            try { call(m); }
            catch (Exception x)
            {
                if (x.GetType().Name == "ExitGUIException") throw; // IMGUI's own control flow
                var key = (m.Info.Name, c);
                Errors.TryGetValue(key, out var n);
                Errors[key] = n + 1;
                if (n == 0) MelonLogger.Sink.Error($"{key.Name}: {c} threw (further errors counted)", x);
                ModErrors.Report(key.Name, c + " threw", x); // every time: the diagnosis counts and dedupes
            }
        }
    }

    internal static void LogErrors(string name)
    {
        foreach (var kv in Errors)
            if (kv.Key.Mod == name) MelonLogger.Sink.Warn($"{name}: {kv.Key.Callback} threw {kv.Value} times this session");
    }
}

/// <summary>The runner's OnGUI, apart so a launch whose mods don't draw has no IMGUI pass for ML.</summary>
internal sealed class MelonGuiRunner : MonoBehaviour
{
    void OnGUI() => MelonRunner.Call(MelonRunner.Cb.OnGUI, m => m.OnGUI());
}
