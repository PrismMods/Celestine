using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Celestine;

/// <summary>One mod's line in the menu: what happened to it and what can be drawn for it.</summary>
public sealed class MenuRow
{
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public ModState State { get; }
    public string? Error { get; }
    /// <summary>Loaded and the mod allows a session on/off toggle.</summary>
    public bool CanToggleNow { get; }
    public IReadOnlyList<SettingField> Fields { get; }
    public bool HasCustomSection { get; }
    /// <summary>Null unless the mod loaded.</summary>
    public LoadedMod? Mod { get; }

    internal MenuRow(string id, string name, string version, ModState state, string? error, LoadedMod? mod)
    {
        Id = id; Name = name; Version = version; State = state; Error = error; Mod = mod;
        Fields = Array.Empty<SettingField>();
        if (mod == null) return;
        CanToggleNow = state == ModState.Loaded && mod.Instance.CanToggle;
        if (mod.Context.SettingsObject is { } o) Fields = SettingsModel.Of(o.GetType());
        HasCustomSection = mod.Instance.GetType().GetMethod("OnCustomGUI", Type.EmptyTypes)!.DeclaringType != typeof(Mod);
    }
}

static class MenuModel
{
    /// <summary>One row per report entry, in report order; loaded ones are matched to their <see cref="LoadedMod"/> by id.</summary>
    public static IReadOnlyList<MenuRow> Build(IReadOnlyList<LoadedMod> mods, LoadReport report)
    {
        var byId = new Dictionary<string, LoadedMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods) byId.TryAdd(m.Context.Id, m);
        return report.Entries.Select(e =>
        {
            byId.TryGetValue(e.Mod.Id, out var lm);
            return new MenuRow(e.Mod.Id, e.Mod.Name, e.Mod.Version, e.State, e.Error, e.State == ModState.Loaded ? lm : null);
        }).ToList();
    }
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuSave
{
    /// <summary>Saves each dirty mod's settings, then calls its OnSettingsChanged once; a throwing callback goes to <paramref name="fail"/> for its row only.</summary>
    internal static void Flush(IEnumerable<string> ids, IReadOnlyList<MenuRow> rows, ILog log, Action<MenuRow, Exception> fail)
    {
        foreach (var id in ids)
        {
            var row = rows.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (row?.Mod == null) continue;
            bool saved;
            try { saved = row.Mod.Context.SaveSettings(); }
            catch (Exception ex) { log.Error($"menu: could not save settings of {id}", ex); continue; }
            if (!saved) continue;
            try { row.Mod.Instance.OnSettingsChanged(); }
            catch (Exception ex) { fail(row, ex); }
        }
    }
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuKeys
{
    /// <summary>False for None, Escape (cancels) and the modifier keys.</summary>
    internal static bool IsCapturable(KeyCode k) => k switch
    {
        KeyCode.None or KeyCode.Escape or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftShift or KeyCode.RightShift
            or KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand => false,
        _ => true,
    };
}
