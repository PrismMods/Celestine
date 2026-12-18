using NUnit.Framework;

namespace Celestine.Tests;

public class TypeLookupTests
{
    [Test]
    public void Finds_a_type_in_any_loaded_assembly_by_its_full_name()
    {
        Assert.That(TypeLookup.Find("SkyHook.SkyHookKeyMapper"), Is.Not.Null, "a namespaced type in this test assembly");
        Assert.That(TypeLookup.Find("System.Text.StringBuilder"), Is.EqualTo(typeof(System.Text.StringBuilder)));
    }

    // What a mod that isn't installed looks like: null, not a scan of every type nor a throw.
    [Test]
    public void A_type_no_assembly_has_is_null()
    {
        Assert.That(TypeLookup.Find("JALib.Core.Feature"), Is.Null);
        Assert.That(TypeLookup.Method("AdofaiTweaks.Utils.SkyHookUtils", "GetLabel"), Is.Null);
        Assert.That(TypeLookup.Field("KeyboardChatterBlocker.Nope", "keyLabels"), Is.Null);
    }

    [Test]
    public void Members_come_from_the_found_type()
    {
        Assert.That(TypeLookup.Method("SkyHook.SkyHookKeyMapper", "NativeKeyCodeToKeyLabel")?.Name, Is.EqualTo("NativeKeyCodeToKeyLabel"));
        Assert.That(TypeLookup.Field("KeyboardChatterBlocker.Main", "keyLabels")?.Name, Is.EqualTo("keyLabels"));
    }
}
