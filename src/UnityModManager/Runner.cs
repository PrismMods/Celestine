using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityModManagerNet;
using static UnityModManagerNet.UnityModManager;

namespace Celestine;

/// <summary>
/// UMM's per-frame callbacks for started, active mods, with the deltas UMM passes. A throwing callback is logged
/// once per mod and callback, then only counted (the counts are logged when the mod unloads, at quit), and each one goes to the
/// diagnosis; the other mods still run.
/// </summary>
internal sealed class Runner : MonoBehaviour
{
    static readonly Dictionary<(string Id, string Callback), int> Errors = new();

    internal static void Create()
    {
        var go = new GameObject("Celestine UMM");
        DontDestroyOnLoad(go);
        go.AddComponent<Runner>()._gui = go.AddComponent<FixedGui>();
    }

    FixedGui _gui = null!;

    /// <summary>OnFixedGUI: drawn whether or not the menu is open. On only while a mod sets it; an OnGUI costs a layout pass a frame.</summary>
    sealed class FixedGui : MonoBehaviour
    {
        void OnGUI() => Tick("OnFixedGUI", e => e.OnFixedGUI is { } draw ? (m, _) => draw(m) : null, 0);
    }

    void Update()
    {
        Tick("OnUpdate", e => e.OnUpdate, Time.deltaTime);
        UnityModManager.Logger.WriteBuffers(); // JALib's own buffered lines
        var gui = false;
        for (var i = 0; i < modEntries.Count; i++) gui |= modEntries[i].OnFixedGUI != null;
        _gui.enabled = gui;
    }

    void LateUpdate() => Tick("OnLateUpdate", e => e.OnLateUpdate, Time.deltaTime);
    void FixedUpdate() => Tick("OnFixedUpdate", e => e.OnFixedUpdate, Time.fixedDeltaTime);

    internal static void Tick(string callback, Func<ModEntry, Action<ModEntry, float>?> pick, float dt)
    {
        var mods = modEntries;
        for (var i = 0; i < mods.Count; i++) // by index: a callback may add entries
        {
            var e = mods[i];
            if (!e.Started || !e.Active || pick(e) is not { } call) continue;
            try { call(e, dt); }
            catch (Exception x) when (x.GetType().Name != "ExitGUIException") // Unity's own way out of an OnGUI; by name, no IMGUI reference here
            {
                var key = (e.Info.Id!, callback);
                Errors.TryGetValue(key, out var n);
                Errors[key] = n + 1;
                if (n == 0) UnityModManager.Logger.Sink.Error($"{key.Item1}: {callback} threw (further errors counted)", x);
                ModErrors.Report(key.Item1, callback + " threw", x); // every time: the diagnosis counts and dedupes
            }
        }
    }

    /// <param name="drop">Also forget them (a reload), so the new copy's first error is logged again.</param>
    internal static void LogErrors(string id, bool drop = false)
    {
        foreach (var kv in Errors.Where(kv => kv.Key.Id == id).ToList())
        {
            UnityModManager.Logger.Sink.Warn($"{id}: {kv.Key.Callback} threw {kv.Value} times this session");
            if (drop) Errors.Remove(kv.Key);
        }
    }
}
