using NUnit.Framework;

namespace Celestine.Tests;

public class GameStartupLogTests
{
    [Test]
    public void StepsRunToAdoStartupDone_EachTimedToTheNext()
    {
        var g = new GameStartupLog();
        g.Add("GetPlatform", 1.0, false);
        g.Add("Setting platform to Mac.", 1.1, false);
        g.Add("ADOStartup done!", 1.5, false);
        g.Add("Setup Audio Settings", 3.0, false);
        Assert.That(g.Count, Is.EqualTo(3));
        Assert.That(g.Total, Is.EqualTo(0.5).Within(1e-9));
        Assert.That(g.Steps[0].Took, Is.EqualTo(0.1).Within(1e-9));
        Assert.That(g.Steps[2].Took, Is.EqualTo(0));
        Assert.That(g.HadError, Is.False);
    }

    [Test]
    public void Closed_IgnoresLaterLines_EvenWithoutTheDoneLine()
    {
        var g = new GameStartupLog();
        g.Add("GetPlatform", 1.0, false);
        g.Close();
        g.Add("Setup Audio Settings", 3.0, false);
        Assert.That(g.Count, Is.EqualTo(1));
    }

    [Test]
    public void AnErrorLine_IsRemembered()
    {
        var g = new GameStartupLog();
        g.Add("GetPlatform", 1.0, false);
        g.Add("no Steam", 1.2, true);
        Assert.That(g.HadError, Is.True);
    }
}
