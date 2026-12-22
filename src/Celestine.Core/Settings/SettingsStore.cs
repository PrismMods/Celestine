using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Celestine;

/// <summary>Reads and writes <c>&lt;dir&gt;/&lt;mod id&gt;.json</c> for settings classes declared with the setting attributes.</summary>
public sealed class SettingsStore
{
    readonly string _dir;
    readonly ILog _log;
    readonly HashSet<string> _unread = new(); // ids whose file could not be opened: a save would replace settings nobody has seen

    public event Action<string, object>? Changed;

    public SettingsStore(string settingsDir, ILog log) { _dir = settingsDir; _log = log; }

    string PathFor(string id)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) id = id.Replace(c, '_');
        return Path.Combine(_dir, id + ".json");
    }

    public T Load<T>(string id) where T : class, new()
    {
        var obj = new T();
        var path = PathFor(id);
        if (!File.Exists(path)) return obj;

        JObject root;
        try
        {
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
            root = JObject.Load(reader);
            _unread.Remove(id);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) // in use or no rights: the file itself may be fine
        {
            _unread.Add(id);
            _log.Warn($"settings {id}: can't open {Path.GetFileName(path)} ({e.Message}); using defaults, and changes are not saved until the next start");
            return obj;
        }
        catch (JsonException e)
        {
            var moved = "kept as " + Path.GetFileName(path) + ".bad";
            try
            {
                File.Delete(path + ".bad");
                File.Move(path, path + ".bad");
            }
            catch (Exception m) { moved = "could not keep a .bad copy (" + m.Message + ")"; }
            _log.Warn($"settings {id}: {Path.GetFileName(path)} is unreadable ({e.Message}); using defaults, {moved}");
            return new T();
        }

        foreach (var f in SettingsModel.Of(typeof(T)))
        {
            if (!root.TryGetValue(f.Name, out var tok)) continue;
            try
            {
                if (TryRead(f, tok, out var v, out var why)) f.Set(obj, v);
                else _log.Warn($"settings {id}: field '{f.Name}' {why}; using default");
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidCastException)
            {
                _log.Warn($"settings {id}: field '{f.Name}' has a type its attribute cannot store ({e.Message}); using default");
            }
        }
        return obj;
    }

    /// <summary>Writes every attributed member, defaults included, so the file is complete for hand editing.</summary>
    public bool Save(string id, object settings)
    {
        if (_unread.Contains(id)) return false;
        var o = new JObject();
        foreach (var f in SettingsModel.Of(settings.GetType()))
        {
            var v = f.Get(settings);
            o[f.Name] = f.Kind switch
            {
                SettingKind.Keybind or SettingKind.Dropdown => new JValue(v!.ToString()),
                SettingKind.Color => new JValue(ToHex((Color)v!)),
                _ => new JValue(v),
            };
        }
        try { AtomicFile.WriteAllText(PathFor(id), o.ToString(Formatting.Indented)); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            _log.Error($"settings {id}: could not save", e);
            return false;
        }
        Changed?.Invoke(id, settings);
        return true;
    }

    /// <summary>Like <see cref="Load{T}"/>, but writes the defaults when there is no file yet, so the file can be found and edited.</summary>
    public T LoadOrCreate<T>(string id) where T : class, new()
    {
        var existed = File.Exists(PathFor(id));
        var obj = Load<T>(id);
        if (!existed) Save(id, obj);
        return obj;
    }

    static bool TryRead(SettingField f, JToken t, out object? v, out string why)
    {
        v = null; why = "has wrong type";
        switch (f.Kind)
        {
            case SettingKind.Toggle:
                if (t.Type != JTokenType.Boolean) return false;
                v = (bool)t; return true;
            case SettingKind.Slider:
                if (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) return false;
                v = f.Normalize((double)t); return true;
            case SettingKind.Keybind:
            case SettingKind.Dropdown:
                if (t.Type != JTokenType.String) return false;
                try { v = f.Normalize((string)t!); return true; }
                catch (ArgumentException) { why = $"has unknown value '{(string)t!}'"; return false; }
            case SettingKind.Text:
                if (t.Type != JTokenType.String) return false;
                v = f.Normalize((string)t!); return true;
            default:
                if (t.Type != JTokenType.String) return false;
                if (TryParseHex((string)t!, out var c)) { v = c; return true; }
                why = $"has unreadable color '{(string)t!}'"; return false;
        }
    }

    static string ToHex(Color c)
    {
        static int B(float x) => (int)Math.Round(Math.Min(Math.Max(x, 0f), 1f) * 255f, MidpointRounding.AwayFromZero);
        return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}{3:X2}", B(c.r), B(c.g), B(c.b), B(c.a));
    }

    static bool TryParseHex(string s, out Color c)
    {
        c = default;
        if (s.Length != 9 || s[0] != '#') return false;
        var ch = new float[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(s.Substring(1 + i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b)) return false;
            ch[i] = b / 255f;
        }
        c = new Color(ch[0], ch[1], ch[2], ch[3]);
        return true;
    }
}
