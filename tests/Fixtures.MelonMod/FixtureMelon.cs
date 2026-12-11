using System;
using System.Collections.Generic;
using Fixtures;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(Fixtures.MelonMod.FixtureMelon), "FixtureMelon", "1.0.0", "Tester")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace Fixtures.MelonMod;

/// <summary>Records each callback and what init saw; a MelonInfo name ending in "Throws" (set by the tests with Cecil) fails init.</summary>
public class FixtureMelon : MelonLoader.MelonMod
{
    public static readonly List<string> Calls = new();

    public override void OnEarlyInitializeMelon()
        => Calls.Add($"early {Info.Name} {HarmonyInstance.Id} {Melon<FixtureMelon>.Instance == this} {MelonTargets.Value()}");

    public override void OnInitializeMelon()
    {
        Calls.Add("init " + MelonTargets.Value());
        var prefs = MelonPreferences.CreateCategory(Info.Name);
        prefs.CreateEntry("Show", true, "Show");
        prefs.CreateEntry("Mode", FixtureMode.A, is_hidden: true); // of the mod's own type: a stale copy's entry would clash
        MelonCoroutines.Start(Routine());
        // After the preferences and the coroutine: a failed init leaves them for the host to clean up.
        if (Info.Name.EndsWith("Throws")) throw new InvalidOperationException("fixture init failed");
        LoggerInstance.Msg("initialized");
        MelonLogger.Msg("static line");
    }

    public override void OnLateInitializeMelon() => Calls.Add("late");

    static System.Collections.IEnumerator Routine()
    {
        Calls.Add("coroutine");
        yield break;
    }

    // A MelonInfo name containing "Boom" makes OnUpdate throw.
    public override void OnUpdate()
    {
        Calls.Add("update");
        if (Info.Name.Contains("Boom")) throw new InvalidOperationException("update boom");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName) => Calls.Add($"loaded {buildIndex} {sceneName}");
    public override void OnSceneWasInitialized(int buildIndex, string sceneName) => Calls.Add($"initialized {buildIndex} {sceneName}");
    public override void OnApplicationQuit() => Calls.Add("quit");
    public override void OnDeinitializeMelon() => Calls.Add("deinit");
}

public enum FixtureMode { A, B }

/// <summary>Overrides nothing; the tests point MelonInfo at it with Cecil.</summary>
public class QuietMelon : MelonLoader.MelonMod { }

/// <summary>Overrides OnGUI only.</summary>
public class GuiMelon : MelonLoader.MelonMod
{
    public override void OnGUI() { }
}

[HarmonyPatch(typeof(MelonTargets), nameof(MelonTargets.Value))]
static class ValuePatch
{
    static bool Prefix(ref string __result)
    {
        __result = "melon";
        return false;
    }
}
