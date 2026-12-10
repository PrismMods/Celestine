using NUnit.Framework;

namespace Celestine.Tests;

public class GamePathsTests
{
    [Test]
    public void GamePaths_joins_under_root()
    {
        var p = new GamePaths("/tmp/A Dance 얼불춤");
        Assert.That(p.ModsDir, Is.EqualTo("/tmp/A Dance 얼불춤/Mods"));
        Assert.That(p.LoaderDir, Is.EqualTo("/tmp/A Dance 얼불춤/celestine"));
        Assert.That(p.UserLibsDir, Is.EqualTo("/tmp/A Dance 얼불춤/UserLibs"));
        Assert.That(p.SettingsDir, Is.EqualTo("/tmp/A Dance 얼불춤/celestine/Settings"));
        Assert.That(p.LogsDir, Is.EqualTo("/tmp/A Dance 얼불춤/celestine/Logs"));
        Assert.That(p.ReportPath, Is.EqualTo("/tmp/A Dance 얼불춤/celestine/load-report.json"));
    }

    [Test]
    public void GameRoot_is_the_folder_holding_the_app_on_macOS() =>
        Assert.That(GameRoot.From("/Users/me/Library/Application Support/Steam/A Dance 얼불춤/ADanceOfFireAndIce.app/Contents/MacOS/ADanceOfFireAndIce"),
            Is.EqualTo("/Users/me/Library/Application Support/Steam/A Dance 얼불춤"));

    [Test]
    public void GameRoot_is_the_exe_folder_on_Windows() =>
        Assert.That(GameRoot.From(@"C:\Program Files (x86)\Steam\steamapps\common\A Dance of Fire and Ice\A Dance of Fire and Ice.exe"),
            Is.EqualTo(@"C:\Program Files (x86)\Steam\steamapps\common\A Dance of Fire and Ice"));

    [Test]
    public void GameRoot_is_the_exe_folder_on_Linux() =>
        Assert.That(GameRoot.From("/home/me/.steam/steam/steamapps/common/A Dance of Fire and Ice/ADanceOfFireAndIce.x86_64"),
            Is.EqualTo("/home/me/.steam/steam/steamapps/common/A Dance of Fire and Ice"));
}
