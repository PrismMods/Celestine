using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class ColorControlTests
{
    static readonly Color Orange = new(1f, 128 / 255f, 0f, 64 / 255f);

    [Test]
    public void ParseHex_AcceptsSixAndEight_WithOrWithoutHash_RejectsOthers()
    {
        Assert.That(ColorControl.ParseHex("#FF8000", true), Is.EqualTo(new Color(1f, 128 / 255f, 0f, 1f)));
        Assert.That(ColorControl.ParseHex("ff8000", false), Is.EqualTo(new Color(1f, 128 / 255f, 0f, 1f)));
        Assert.That(ColorControl.ParseHex("#ff800040", true), Is.EqualTo(Orange));
        Assert.That(ColorControl.ParseHex(" FF800040 ", true), Is.EqualTo(Orange), "surrounding spaces are ignored");
        // RGB-only: eight digits still parse, the alpha digits are dropped.
        Assert.That(ColorControl.ParseHex("FF800040", false), Is.EqualTo(new Color(1f, 128 / 255f, 0f, 1f)));

        foreach (var bad in new[] { "", "#", "#FFF", "#FF80", "#FF800", "#FF8000F", "#FF800040F", "##FF8000", "#GG8000", "0xFF8000", "#FF 800", "#+F8000" })
        {
            Assert.That(ColorControl.ParseHex(bad, true), Is.Null, bad);
            Assert.That(ColorControl.ParseHex(bad, false), Is.Null, bad);
        }
    }

    [Test]
    public void Hex_KeepsCaseAndHash()
    {
        Assert.That(ColorControl.Hex(Orange, true, true, true), Is.EqualTo("#FF800040"));
        Assert.That(ColorControl.Hex(Orange, true, false, false), Is.EqualTo("ff800040"));
        Assert.That(ColorControl.Hex(Orange, false, true, false), Is.EqualTo("#ff8000"));
        Assert.That(ColorControl.Hex(Orange, false, false, true), Is.EqualTo("FF8000"));
        Assert.That(ColorControl.Hex(new Color(-1f, 2f, 0.5f, 1f), false, true, true), Is.EqualTo("#00FF80"), "clamped, rounded to 1/255");
        Assert.That(ColorControl.ParseHex(ColorControl.Hex(Orange, true, true, false), true), Is.EqualTo(Orange), "round trip");
    }
}
