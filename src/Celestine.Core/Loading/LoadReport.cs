using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace Celestine;

public enum ModState { Loaded, Failed, Skipped, Unsupported, Off }

/// <summary>What happened to each mod this launch; written to celestine/load-report.json for the mod manager.</summary>
public sealed class LoadReport
{
    readonly List<(ModCandidate Mod, ModState State, string? Error)> _entries = new();

    internal IReadOnlyList<(ModCandidate Mod, ModState State, string? Error)> Entries => _entries;

    public void Add(ModCandidate m, ModState s, string? error) => _entries.Add((m, s, error));

    /// <summary>Replaces <paramref name="m"/>'s entry in place (a reload); adds one if it has none.</summary>
    public void Set(ModCandidate m, ModState s, string? error)
    {
        var i = _entries.FindIndex(e => e.Mod.Equals(m));
        if (i < 0) Add(m, s, error);
        else _entries[i] = (m, s, error);
    }

    public void WriteAtomically(string path)
    {
        var sw = new StringWriter();
        Write(sw);
        AtomicFile.WriteAllText(path, sw.ToString());
    }

    void Write(TextWriter tw)
    {
        using var w = new JsonTextWriter(tw) { Formatting = Formatting.Indented, Culture = CultureInfo.InvariantCulture, CloseOutput = false };
        w.WriteStartObject();
        w.WritePropertyName("loader"); w.WriteValue(LoaderInfo.Version.ToString(3));
        w.WritePropertyName("written"); w.WriteValue(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        w.WritePropertyName("mods");
        w.WriteStartArray();
        foreach (var (m, state, error) in _entries)
        {
            w.WriteStartObject();
            w.WritePropertyName("id"); w.WriteValue(m.Id);
            w.WritePropertyName("name"); w.WriteValue(m.Name);
            w.WritePropertyName("kind"); w.WriteValue(m.Kind.ToString().ToLowerInvariant());
            w.WritePropertyName("version"); w.WriteValue(m.Version);
            w.WritePropertyName("state"); w.WriteValue(state.ToString().ToLowerInvariant());
            w.WritePropertyName("error"); w.WriteValue(error);
            w.WritePropertyName("path"); w.WriteValue(m.Path);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }
}
