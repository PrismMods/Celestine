using System;
using HarmonyLib;

namespace Celestine;

public sealed class ModContext
{
    public string Id { get; }
    public string Folder { get; }
    public ILog Log { get; }
    public Harmony Harmony { get; }

    readonly SettingsStore _settings;
    internal object? SettingsObject { get; private set; }

    internal ModContext(string id, string folder, ILog log, SettingsStore settings)
    {
        _settings = settings;
        Id = id;
        Folder = folder;
        Log = log;
        Harmony = new Harmony("celestine.mod." + id);
    }

    /// <summary>
    /// Loads this mod's settings on the first call and returns the same instance afterwards.
    /// Call it in <see cref="Mod.OnLoad"/>: the menu's controls are built after OnLoad returns.
    /// </summary>
    public T Settings<T>() where T : class, new()
    {
        if (SettingsObject == null) SettingsObject = _settings.Load<T>(Id);
        else if (SettingsObject is not T) throw new InvalidOperationException($"settings for {Id} were already loaded as {SettingsObject.GetType().Name}, not {typeof(T).Name}");
        return (T)SettingsObject;
    }

    /// <summary>Saves the object returned by <see cref="Settings{T}"/>; does nothing if it was never loaded. False when nothing was written.</summary>
    public bool SaveSettings() => SettingsObject != null && _settings.Save(Id, SettingsObject);
}
