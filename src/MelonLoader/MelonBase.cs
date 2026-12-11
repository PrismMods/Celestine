using System.Collections.Generic;
using HarmonyLib;

namespace MelonLoader;

/// <summary>What every Melon has: its info, Harmony instance, logger and lifecycle callbacks. MelonHost fills it in.</summary>
public abstract class MelonBase
{
    /// <summary>Loaded Melons, in load order; what <see cref="Melon{T}.Instance"/> searches.</summary>
    internal static readonly List<MelonBase> Registered = new();

    protected MelonBase() { }

    public MelonAssembly MelonAssembly { get; internal set; } = null!;
    public MelonInfoAttribute Info { get; internal set; } = null!;
    public int Priority { get; internal set; }
    public Harmony HarmonyInstance { get; internal set; } = null!;
    public MelonLogger.Instance LoggerInstance { get; internal set; } = null!;

    public virtual void OnEarlyInitializeMelon() { }
    public virtual void OnInitializeMelon() { }
    public virtual void OnLateInitializeMelon() { }
    public virtual void OnDeinitializeMelon() { }
    public virtual void OnUpdate() { }
    public virtual void OnFixedUpdate() { }
    public virtual void OnLateUpdate() { }
    public virtual void OnGUI() { }
    public virtual void OnApplicationQuit() { }
    public virtual void OnPreferencesSaved() { }
    public virtual void OnPreferencesSaved(string filepath) { }
    public virtual void OnPreferencesLoaded() { }
    public virtual void OnPreferencesLoaded(string filepath) { }
}
