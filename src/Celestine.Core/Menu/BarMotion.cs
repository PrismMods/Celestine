using System;

namespace Celestine;

/// <summary>
/// The loading bar's movement, worked out ahead as one position per 1/60 s, so that macOS can play it while a mod holds
/// the main thread (<see cref="NativeScreen"/>). It moves at the pace the mod loading took last launch, slows down if this
/// one takes longer, never passes the mod's end before the mod is done, and changes speed without a jolt.
/// </summary>
internal sealed class BarMotion
{
    internal const float Step = 1 / 60f;
    const float Follow = 8f;      // how fast the bar catches up with where it should be, per second
    const float OnTime = 0.9f;    // the part of a mod's stretch covered in the time expected; the rest is for running late
    const float Longest = 30f;    // seconds worked out ahead at most

    double _start;

    internal float[] Keys { get; private set; } = { 0f };

    /// <summary>From wherever the bar is at <paramref name="now"/>: the stretch <paramref name="from"/>..<paramref name="to"/>, expected to take <paramref name="seconds"/>.</summary>
    internal void Go(double now, float from, float to, float seconds)
    {
        var (x, v) = At(now);
        from = Math.Max(from, x);
        to = Math.Max(to, from);
        seconds = Math.Max(seconds, 0.05f);
        var keys = new float[(int)(Math.Min(3 * seconds + 2, Longest) / Step) + 1];
        keys[0] = x;
        for (var i = 1; i < keys.Length; i++)
        {
            var t = i * Step / seconds; // 1: the time expected
            // Even speed, then ever slower: same speed where the two meet.
            var done = t <= 1 ? OnTime * t : 1 - (1 - OnTime) * (float)Math.Exp(-(t - 1) * OnTime / (1 - OnTime));
            // A critically damped spring towards it.
            v += (Follow * Follow * (from + (to - from) * done - x) - 2 * Follow * v) * Step;
            v = Math.Max(v, 0);
            x = Math.Min(x + v * Step, to);
            keys[i] = x;
        }
        Keys = keys;
        _start = now;
    }

    /// <summary>Where the bar is (0..1), and its speed per second.</summary>
    internal (float At, float Speed) At(double now)
    {
        var f = Math.Max(0, (now - _start) / Step);
        if (f >= Keys.Length - 1) return (Keys[Keys.Length - 1], 0);
        var i = (int)f;
        return (Keys[i] + (Keys[i + 1] - Keys[i]) * (float)(f - i), (Keys[i + 1] - Keys[i]) / Step);
    }
}
