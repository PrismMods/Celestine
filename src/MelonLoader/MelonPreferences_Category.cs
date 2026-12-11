using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader.Preferences;
using Tomlet;

namespace MelonLoader;

public class MelonPreferences_Category
{
    public readonly List<MelonPreferences_Entry> Entries = new();

    internal MelonPreferences_Category(string identifier, string displayName, bool isHidden)
    {
        Identifier = identifier;
        DisplayName = displayName;
        IsHidden = isHidden;
    }

    internal bool ShouldSave = true;
    /// <summary>Every assembly that created this category, the latest last; a reload's teardown takes its own out.</summary>
    internal readonly List<Assembly> Creators = new();
    /// <summary>The assembly that last created this category: whose mod shows its entries.</summary>
    internal Assembly? Owner => Creators.Count == 0 ? null : Creators[Creators.Count - 1];

    public string Identifier { get; internal set; }
    public string DisplayName { get; set; }
    public bool IsHidden { get; set; }

    public MelonPreferences_Entry<T> CreateEntry<T>(string identifier, T default_value, string display_name, string description, bool is_hidden, bool dont_save_default, ValueValidator validator)
        => CreateEntry(identifier, default_value, display_name, description, is_hidden, dont_save_default, validator, null);

    /// <summary>
    /// The existing entry of that identifier, else a new one: the file's value if it has one (also under <paramref name="oldIdentifier"/>), else
    /// <paramref name="default_value"/>. Returning the existing entry is deliberate (ruling T4-d; ML 0.7.3 throws "Already Exists"): Task 7's reload re-creates entries.
    /// </summary>
    public MelonPreferences_Entry<T> CreateEntry<T>(string identifier, T default_value, string? display_name = null, string? description = null,
        bool is_hidden = false, bool dont_save_default = false, ValueValidator? validator = null, string? oldIdentifier = null)
    {
        if (string.IsNullOrEmpty(identifier)) throw new ArgumentNullException(nameof(identifier));
        var found = GetEntry(identifier);
        if (found != null)
            return found as MelonPreferences_Entry<T>
                ?? throw new InvalidOperationException($"{Identifier}.{identifier} already exists as {found.GetReflectedType()}");
        var e = new MelonPreferences_Entry<T>
        {
            Identifier = identifier, DisplayName = display_name ?? identifier, Description = description, IsHidden = is_hidden,
            DontSaveDefault = dont_save_default, Category = this, Validator = validator, DefaultValue = default_value,
        };
        var dirty = MelonPreferences.Dirty;
        e.Value = default_value;
        var fromFile = false;
        var table = MelonPreferences.FileTable(Identifier);
        foreach (var key in new[] { identifier, oldIdentifier })
        {
            if (key == null || table == null || !table.TryGetValue(key, out var tv)) continue;
            try { e.Value = (T)TomletMain.To(typeof(T), tv)!; fromFile = key == identifier; }
            catch (Exception ex) { MelonLogger.Sink.Warn($"{Identifier}.{key}: can't read the saved value as {typeof(T).Name} ({ex.Message}); using the default"); }
            break;
        }
        // A new entry is written at the next save; one read from the file is already there.
        MelonPreferences.Dirty = dirty || !fromFile;
        Entries.Add(e);
        return e;
    }

    public MelonPreferences_Entry? GetEntry(string identifier) => Entries.Find(e => e.Identifier == identifier);

    public void SaveToFile(bool printmsg = true) => MelonPreferences.Save();
}
