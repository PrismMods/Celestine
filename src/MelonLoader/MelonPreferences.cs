using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using MelonLoader.Utils;
using Tomlet;
using Tomlet.Exceptions;
using Tomlet.Models;
using UnityEngine;

namespace MelonLoader;

/// <summary>
/// ML's preference categories, kept in <c>UserData/MelonPreferences.cfg</c> in ML's TOML format. The file is shared by every ML mod,
/// installed or not: it is read whole, and a save only rewrites the entries of the categories created this run.
/// </summary>
public static class MelonPreferences
{
    public static readonly List<MelonPreferences_Category> Categories = new();

    // A Color is written as its four channels. ML's plain Tomlet writes every property of the struct (r, g, b, a and derived ones),
    // and reading only reads r, g, b, a back, so files from either side load on both.
    static MelonPreferences()
    {
        TomletMain.RegisterMapper<Color>(c =>
        {
            var t = new TomlTable();
            t.Put("r", c.r); t.Put("g", c.g); t.Put("b", c.b); t.Put("a", c.a);
            return t;
        }, v => v is TomlTable t ? new Color(t.GetFloat("r"), t.GetFloat("g"), t.GetFloat("b"), t.ContainsKey("a") ? t.GetFloat("a") : 1f)
                                  : throw new TomlTypeMismatchException(typeof(TomlTable), v.GetType(), typeof(Color)));
    }

    static TomlDocument? _doc;
    static string? _path;
    // The file couldn't be read: saving would overwrite other mods' categories, so it is off for this run.
    static bool _noSave;

    /// <summary>A value changed (or an entry was added) since the last save.</summary>
    internal static bool Dirty;
    internal static string FilePath => _path ?? Path.Combine(MelonEnvironment.UserDataDirectory, "MelonPreferences.cfg");

    /// <summary>Forgets every category and the loaded file; the next category reads <paramref name="path"/> (default: ML's file).</summary>
    internal static void Reset(string? path = null)
    {
        Categories.Clear();
        _doc = null;
        _path = path;
        _noSave = false;
        Dirty = false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MelonPreferences_Category CreateCategory(string identifier) => Create(identifier, null, false, true, Assembly.GetCallingAssembly());

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MelonPreferences_Category CreateCategory(string identifier, string? display_name = null) => Create(identifier, display_name, false, true, Assembly.GetCallingAssembly());

    /// <summary>The existing category of that identifier, else a new one.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static MelonPreferences_Category CreateCategory(string identifier, string? display_name = null, bool is_hidden = false, bool should_save = true)
        => Create(identifier, display_name, is_hidden, should_save, Assembly.GetCallingAssembly());

    static MelonPreferences_Category Create(string identifier, string? display_name, bool is_hidden, bool should_save, Assembly owner)
    {
        if (string.IsNullOrEmpty(identifier)) throw new ArgumentNullException(nameof(identifier));
        var c = GetCategory(identifier);
        if (c == null)
        {
            c = new MelonPreferences_Category(identifier, display_name ?? identifier, is_hidden) { ShouldSave = should_save };
            Categories.Add(c);
        }
        c.Creators.Remove(owner);
        c.Creators.Add(owner);
        return c;
    }

    /// <summary>
    /// Forgets <paramref name="owner"/>'s categories (a reload's teardown, after a save); one another assembly also
    /// created stays, owned by the latest other creator, minus its entries of types <paramref name="owner"/> declares
    /// (the next copy's same-named entry would clash with them). Values stay in the file's document, so the next copy reads them back.
    /// </summary>
    internal static void Unregister(Assembly owner)
    {
        foreach (var c in Categories.ToArray())
        {
            if (!c.Creators.Remove(owner)) continue;
            if (c.Creators.Count == 0) Categories.Remove(c);
            else c.Entries.RemoveAll(e => e.GetReflectedType().Assembly == owner); // ponytail: top-level type only; List<ModEnum> would still clash
        }
    }

    public static MelonPreferences_Category? GetCategory(string identifier) => Categories.Find(c => c.Identifier == identifier);

    /// <summary>The file's table for a category, or null.</summary>
    internal static TomlTable? FileTable(string category)
        => Doc.TryGetValue(category, out var v) ? v as TomlTable : null;

    static TomlDocument Doc => _doc ??= Read();

    static TomlDocument Read()
    {
        var path = FilePath;
        if (!File.Exists(path)) return TomlDocument.CreateEmpty();
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _noSave = true;
            MelonLogger.Sink.Warn($"can't read {path} ({e.Message}); preferences won't be saved this run so the file isn't overwritten");
            return TomlDocument.CreateEmpty();
        }
        if (string.IsNullOrWhiteSpace(text)) return TomlDocument.CreateEmpty();
        try { return new TomlParser().Parse(text); }
        catch (Exception e)
        {
            // Keep the unreadable file: the next save would overwrite it.
            try { File.Copy(path, path + ".bad", true); } catch { }
            MelonLogger.Sink.Warn($"{path} is not valid TOML ({e.Message}); starting empty, the old file is kept as {Path.GetFileName(path)}.bad");
            return TomlDocument.CreateEmpty();
        }
    }

    /// <summary>Writes this run's categories into the file's document, leaving every other category and key as read, then saves it.</summary>
    public static void Save()
    {
        try { SaveCore(); }
        catch (Exception e) { MelonLogger.Sink.Warn($"can't save {FilePath}: {e.Message}"); } // Dirty stays set: the next save tries again
    }

    static void SaveCore()
    {
        var doc = Doc;
        foreach (var c in Categories)
        {
            if (!c.ShouldSave) continue;
            var table = doc.TryGetValue(c.Identifier, out var v) && v is TomlTable t ? t : null;
            foreach (var e in c.Entries)
            {
                if (e.DontSaveDefault && e.IsDefault()) { table?.Entries.Remove(e.Identifier); continue; }
                if (table == null) doc.PutValue(c.Identifier, table = new TomlTable());
                var value = TomletMain.ValueFrom(e.GetReflectedType(), e.BoxedValue)!;
                if (!string.IsNullOrEmpty(e.Description)) value.Comments.PrecedingComment = e.Description;
                table.PutValue(e.Identifier, value);
            }
        }
        if (_noSave) return; // the document still has the values, for a reloaded mod to read back
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, doc.SerializedValue);
        if (File.Exists(FilePath)) File.Delete(FilePath);
        File.Move(tmp, FilePath);
        Dirty = false;
    }

    /// <summary>Saves only if something changed since the last save.</summary>
    internal static void SaveIfDirty() { if (Dirty) Save(); }
}
