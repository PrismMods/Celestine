using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace MelonLoader;

/// <summary>Coroutines on Celestine's ML runner, each recorded with the mod that started it. Until the runner exists they queue, as in ML.</summary>
public class MelonCoroutines
{
    /// <summary>Set by the ML runner, which starts <see cref="Queued"/> when it does.</summary>
    internal static MonoBehaviour? Runner;
    internal static readonly List<(Assembly Owner, IEnumerator Routine)> Queued = new();
    // ponytail: every routine started this session, kept for reload to stop a mod's own; grows by one per Start. Prune finished ones if a mod starts many.
    internal static readonly List<(Assembly Owner, Coroutine Routine)> Started = new();

    [MethodImpl(MethodImplOptions.NoInlining)] // GetCallingAssembly must see the mod
    public static object Start(IEnumerator routine)
    {
        var owner = Assembly.GetCallingAssembly();
        if (Runner is { } r)
        {
            var c = r.StartCoroutine(routine);
            Started.Add((owner, c));
            return c;
        }
        Queued.Add((owner, routine));
        return routine;
    }

    /// <summary>Starts every queued routine with <paramref name="start"/> (the runner's StartCoroutine), recording each.</summary>
    internal static void Drain(Func<IEnumerator, Coroutine> start)
    {
        var queued = Queued.ToArray();
        Queued.Clear();
        foreach (var (owner, routine) in queued) Started.Add((owner, start(routine)));
    }

    /// <summary>Drops <paramref name="owner"/>'s queued routines and stops its started ones (a reload's teardown).</summary>
    internal static void StopAll(Assembly owner)
    {
        Queued.RemoveAll(q => q.Owner == owner);
        foreach (var (o, c) in Started)
            if (o == owner && c != null) Runner?.StopCoroutine(c);
        Started.RemoveAll(s => s.Owner == owner);
    }

    public static void Stop(object coroutineToken)
    {
        if (coroutineToken is IEnumerator e && Queued.RemoveAll(q => q.Routine == e) > 0) return;
        if (Runner is not { } r) return;
        if (coroutineToken is Coroutine c) r.StopCoroutine(c);
        else if (coroutineToken is IEnumerator started) r.StopCoroutine(started); // queued before the runner, started since
    }
}
