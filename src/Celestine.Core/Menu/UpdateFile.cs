using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Celestine;

/// <summary>What Celestine Client learned about one mod: a newer release (<see cref="Update"/>), or the game build it was made for
/// when the installed one doesn't fit (<see cref="Game"/>), and whether switching to <see cref="Branch"/> would fix it.</summary>
internal sealed record UpdateHint(string? Update, string? Game, string? Branch, bool Switch);

/// <summary>Reads <c>celestine/updates.json</c>, which Celestine Client (FINAL before) writes. Celestine stays offline and never writes it.</summary>
internal static class UpdateFile
{
    /// <summary>Per mod id (any case). A missing, half-written or garbled file is empty: no dots, no hints.</summary>
    public static IReadOnlyDictionary<string, UpdateHint> Read(string path)
    {
        var hints = new Dictionary<string, UpdateHint>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path) || JToken.Parse(File.ReadAllText(path)) is not JObject { } root || root["mods"] is not JObject mods) return hints;
            foreach (var p in mods.Properties())
                if (p.Value is JObject m)
                    hints[p.Name] = new UpdateHint(Str(m["update"]), Str(m["game"]), Str(m["branch"]), m["switch"] is { Type: JTokenType.Boolean } s && (bool)s);
        }
        catch (Exception) { hints.Clear(); } // Celestine Client's file, not the player's: nothing to report in the menu
        return hints;
    }

    /// <summary>Drops the game advice of a hint written for the game build that is running now ("3.3.2 r140"): Celestine Client
    /// told the player to switch to it, they did, and the mod still fails, so the advice is stale.</summary>
    public static UpdateHint ForGame(UpdateHint h, string? runningGame) =>
        runningGame != null && h.Game == runningGame ? h with { Game = null, Branch = null, Switch = false } : h;

    static string? Str(JToken? t) => t is { Type: JTokenType.String } ? (string?)t : null;
}
