using Celestine;
using HarmonyLib;
using UnityEngine;

namespace SampleMod;

public enum Mode { A, B, C }

public class SampleSettings
{
    [Toggle("Enabled feature")] public bool enabledFeature = true;
    [Slider("Count", 0, 10, 1)] public int count = 3;
    [Keybind("Key")] public KeyCode key = KeyCode.F6;
    [Dropdown("Mode")] public Mode mode = Mode.B;
    [Text("Greeting", MaxLength = 32)] public string greeting = "hello";
    [Color("Tint")] public Color tint = Color.cyan;
}

public class SampleMod : Mod
{
    static ILog? _log;
    ModContext _ctx = null!;

    public override bool CanToggle => true;

    public override void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        _log = ctx.Log;
        var s = ctx.Settings<SampleSettings>();
        ctx.Log.Info($"sample: settings enabledFeature={s.enabledFeature} count={s.count} key={s.key} mode={s.mode} greeting={s.greeting} tint={s.tint}");
        Patch();
    }

    // The loader unpatches on disable, so enabling just patches again.
    public override void OnEnable() => Patch();

    void Patch()
    {
        var target = AccessTools.Method("scrController:Awake");
        if (target == null) { _ctx.Log.Warn("sample: scrController.Awake not found; nothing patched"); return; }
        _ctx.Harmony.Patch(target, postfix: new HarmonyMethod(typeof(SampleMod), nameof(AwakePostfix)));
    }

    static void AwakePostfix() => _log?.Info("sample: scrController.Awake");

    public override void OnSettingsChanged() => _ctx.Log.Info("sample: settings changed");

    public override void OnUnload() => _ctx.Log.Info("sample: unload");

    public override void OnCustomGUI() => GUILayout.Label("Sample custom section");
}
