using System.Collections.Generic;
using NUnit.Framework;

namespace KeyboardChatterBlocker
{
    public static class Main { public static Dictionary<ushort, string> keyLabels = new(); }
}

namespace SkyHook
{
    public enum KeyLabel { Q, Tab, F8, IgnoredInternal, Unknown }
    public static class SkyHookKeyMapper
    {
        public static KeyLabel NativeKeyCodeToKeyLabel(ushort code) => code switch
        {
            20 => KeyLabel.Q, 43 => KeyLabel.Tab, 65 => KeyLabel.F8, 0 => KeyLabel.IgnoredInternal, _ => KeyLabel.Unknown,
        };
    }
}

namespace Celestine.Tests
{
    public class KeyNamesTests
    {
        [Test]
        public void ChatterBlockerKeyListShowsTheNameOnly()
        {
            Assert.That(KeyNames.Label("43", "(", "Tab", ")"), Is.EqualTo("Tab"));
            Assert.That(KeyNames.Label("Profile ", "(", "x", ")"), Is.EqualTo("Profile (x)"));
            Assert.That(KeyNames.Label("a", "b", "c", "d"), Is.EqualTo("abcd"));
            Assert.That(KeyNames.Labels(new[] { "Tab  ", "20", "(", "Q", ")  " }), Is.EqualTo("Tab  Q  "));
            Assert.That(KeyNames.Labels(new[] { "a", "b", "c", "d", "e" }), Is.EqualTo("abcde"));
        }

        [Test]
        public void ChatterBlockerNamesComeFromTheGamesMapper()
        {
            var labels = KeyboardChatterBlocker.Main.keyLabels;
            labels.Clear();
            labels[65] = "A"; labels[20] = "CapsLock"; labels[47] = "Alpha?"; // Windows names for macOS codes
            KeyNames.Refill();
            Assert.That(labels, Is.EquivalentTo(new Dictionary<ushort, string> { [20] = "Q", [43] = "Tab", [65] = "F8", [224] = "LeftControl", [225] = "LeftShift", [226] = "LeftAlt", [227] = "LeftCommand", [228] = "RightControl", [229] = "RightShift", [230] = "RightAlt", [231] = "RightCommand" }));
        }


        // AdofaiTweaks names a key only once it is pressed this session, else "Unknown": the game's mapper names it instead,
        // and a key AdofaiTweaks has named keeps its name.
        [Test]
        public void AdofaiTweaksLabel_UnknownIsNamed()
        {
            string a = "Unknown", b = "Q", c = "Unknown", d = "Unknown";
            KeyNames.AtLabel(225, ref a);
            KeyNames.AtLabel(43, ref b);
            KeyNames.AtLabel(43, ref c);
            KeyNames.AtLabel(99, ref d);
            Assert.That((a, b, c, d), Is.EqualTo(("LeftShift", "Q", "Tab", "Unknown")));
        }
    }
}
