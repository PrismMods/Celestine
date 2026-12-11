using System.Collections.Generic;
using NUnit.Framework;

namespace Celestine.Tests;

public class SplashGateTests
{
    readonly List<object> _calls = new();
    void GoToMenu(object o) => _calls.Add(o);

    [SetUp] public void SetUp() { SplashGate.Reset(); _calls.Clear(); }
    [TearDown] public void TearDown() => SplashGate.Reset();

    [Test]
    public void NotHolding_LetsItThrough()
    {
        Assert.That(SplashGate.Prefix(new object()), Is.True);
        SplashGate.Release(GoToMenu);
        Assert.That(_calls, Is.Empty);
    }

    [Test]
    public void Release_CallsGoToMenuOnce()
    {
        var splash = new object();
        SplashGate.Holding = true;
        Assert.That(SplashGate.Prefix(splash), Is.False);
        Assert.That(SplashGate.Prefix(splash), Is.False);
        SplashGate.Release(GoToMenu);
        Assert.That(_calls, Is.EqualTo(new[] { splash }));
        SplashGate.Release(GoToMenu);
        Assert.That(_calls, Has.Count.EqualTo(1));
        Assert.That(SplashGate.Prefix(splash), Is.True, "released: the call goes through");
    }

    [Test]
    public void NeverAsked_CallsNothing()
    {
        SplashGate.Holding = true;
        SplashGate.Release(GoToMenu);
        Assert.That(_calls, Is.Empty);
        Assert.That(SplashGate.Holding, Is.False);
    }
}
