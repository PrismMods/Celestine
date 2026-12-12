using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Celestine;

internal enum ProblemKind { GameVersion, Missing, ModError }

/// <summary>Detail: the missing member or type, the missing assembly name, or the exception's first line.</summary>
internal sealed record Problem(ProblemKind Kind, string Detail);

internal sealed record Frame(string Type, string Method, string? PatchedType, string? PatchedMethod);

/// <summary>Pure text triage of an error: what kind it is, and which mods its stack points at.</summary>
internal static class Triage
{
    // Types that never belong to a mod; Celestine/UnityModManagerNet/MelonLoader are our own facades.
    static readonly string[] SharedPrefixes =
    {
        "HarmonyLib.", "MonoMod.", "Mono.", "System.", "Microsoft.", "UnityEngine.", "Unity.", "TMPro.",
        "Celestine.", "UnityModManagerNet.", "MelonLoader.", "DG.Tweening.",
    };

    static readonly Regex ExceptionLine = new(@"^\s*(?:[\w.`+]*\.)?(\w+Exception):\s*(.*)$", RegexOptions.Singleline);
    static readonly Regex FieldNotFound = new(@"Field not found:\s*\S+\s+\.(.+?)(?:\s+Due to:|$)", RegexOptions.Singleline);
    static readonly Regex MethodNotFound = new(@"Method not found:\s*(?:.*\s)?([^\s(]+)");
    static readonly Regex TypeNotLoaded = new(@"Could not load type '([^']+)'");
    static readonly Regex AssemblyNotLoaded = new(@"Could not load file or assembly '([^',]+)");
    static readonly Regex Dmd = new(@"^(.+?)[.:](DMD<(.+?)::(.+?)>)");
    static readonly Regex MonoLine = new(@"^\s*at\s+(\(wrapper [^)]*\)\s+)?(.*)$");

    public static Problem Classify(Exception e)
    {
        while (e.InnerException != null) e = e.InnerException;
        return Classify(e.ToString());
    }

    public static Problem Classify(string text)
    {
        var segment = text;
        var arrow = text.LastIndexOf(" ---> ", StringComparison.Ordinal);
        if (arrow >= 0) segment = text.Substring(arrow + 6);

        var m = ExceptionLine.Match(segment);
        var type = m.Success ? m.Groups[1].Value : "";
        var message = m.Success ? m.Groups[2].Value : segment;
        var first = segment.Split('\n')[0].Trim();

        switch (type)
        {
            case "MissingFieldException" when FieldNotFound.Match(message) is { Success: true } f:
                return new(ProblemKind.GameVersion, f.Groups[1].Value);
            case "MissingMethodException" when MethodNotFound.Match(message) is { Success: true } meth:
                return new(ProblemKind.GameVersion, meth.Groups[1].Value);
            case "TypeLoadException" when TypeNotLoaded.Match(message) is { Success: true } t:
                return new(ProblemKind.GameVersion, t.Groups[1].Value);
            case "FileNotFoundException" or "FileLoadException" when AssemblyNotLoaded.Match(message) is { Success: true } a:
                return new(ProblemKind.Missing, a.Groups[1].Value);
            default:
                return new(ProblemKind.ModError, first);
        }
    }

    public static IReadOnlyList<Frame> Frames(string stack)
    {
        var frames = new List<Frame>();
        foreach (var raw in stack.Split('\n'))
        {
            var line = raw.Trim();
            var wrapper = false;
            var mono = MonoLine.Match(line);
            if (mono.Success) { wrapper = mono.Groups[1].Success; line = mono.Groups[2].Value; }

            var d = Dmd.Match(line);
            if (d.Success) { frames.Add(new(d.Groups[1].Value, d.Groups[2].Value, d.Groups[3].Value, d.Groups[4].Value)); continue; }
            if (wrapper) continue; // managed-to-native and friends: no mod code

            var end = line.IndexOfAny(new[] { ' ', '(' });
            var name = end < 0 ? line : line.Substring(0, end);
            var cut = name.IndexOf(':') is var c and >= 0 ? c : name.LastIndexOf('.');
            if (cut > 0 && name[cut] == '.' && name[cut - 1] == '.') cut--; // Foo..ctor / Foo..cctor: the method keeps its dot
            if (cut <= 0 || cut == name.Length - 1) continue;
            frames.Add(new(name.Substring(0, cut), name.Substring(cut + 1), null, null));
        }
        return frames;
    }

    public static IReadOnlyList<string> Culprits(string stack, Func<string, string?> modOfType,
        Func<string, string, IReadOnlyList<string>> ownersOfPatched)
    {
        var frames = Frames(stack);
        foreach (var f in frames)
        {
            if (IsShared(f.Type)) continue;
            if (modOfType(f.Type) is { } mod) return new[] { mod };
        }
        foreach (var f in frames)
        {
            if (f.PatchedType == null || f.PatchedMethod == null) continue;
            var owners = ownersOfPatched(f.PatchedType, f.PatchedMethod);
            if (owners.Count > 0) return owners;
        }
        return Array.Empty<string>();
    }

    static bool IsShared(string type)
    {
        foreach (var p in SharedPrefixes) if (type.StartsWith(p, StringComparison.Ordinal)) return true;
        return false;
    }
}
