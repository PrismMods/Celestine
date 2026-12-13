using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Celestine.Tests
{
    public class PrismModsTests
    {
        static readonly Assembly[] Here = { typeof(PrismModsTests).Assembly };

        [TestCase("Quartz")] [TestCase("topaz")] [TestCase("Sapphire")] [TestCase("Amethyst")] [TestCase("CamDisplay")] [TestCase("Facet")]
        [TestCase("Facet Gallery")] // its Melon build's id is its name
        public void Knows_the_Prism_mods(string id) => Assert.That(PrismMod.Of(id), Is.Not.Null);

        [TestCase("PrismLib")] [TestCase("AdofaiTweaks")] [TestCase("Quartz2")] [TestCase("")]
        public void Others_stay_in_the_list(string id) => Assert.That(PrismMod.Of(id), Is.Null);

        [Test]
        public void Opens_with_the_first_method_the_mod_has()
        {
            Sapphire.PrismBridge.Toggled = 0;
            PrismMod.Of("Sapphire")!.Opener(Here)!(); // this copy has no UICore.Open, as Sapphire for Celestine has none
            Assert.That(Sapphire.PrismBridge.Toggled, Is.EqualTo(1));
        }

        [Test]
        public void Optional_parameters_take_their_defaults()
        {
            Quartz.UI.UICore.NoAnimate = null;
            PrismMod.Of("Quartz")!.Opener(Here)!();
            Assert.That(Quartz.UI.UICore.NoAnimate, Is.False);
        }

        [Test]
        public void No_known_method_is_no_opener()
        {
            Assert.That(PrismMod.Of("CamDisplay")!.Opener(Here), Is.Null, "its ToggleSettings here needs an argument");
            Assert.That(PrismMod.Of("Amethyst")!.Opener(Here), Is.Null);
            Assert.That(PrismMod.Of("Quartz")!.Opener(Enumerable.Empty<Assembly>()), Is.Null);
        }

        [Test]
        public void A_mod_s_assemblies_are_its_own_without_others()
        {
            var of = OwnMenuKeys.AssembliesOf(Here[0]).ToList();
            Assert.That(of, Does.Contain(Here[0]));
            Assert.That(of, Does.Not.Contain(typeof(string).Assembly));
        }

        [Test]
        public void Each_has_its_own_crystal_the_main_mods_first()
        {
            var ids = new[] { "Quartz", "Topaz", "Sapphire", "Amethyst", "CamDisplay", "Facet" };
            Assert.That(ids.Select(id => PrismMod.Of(id)!.Crystal), Is.EqualTo(Enumerable.Range(0, MenuStyles.Crystals)));
            Assert.That(ids.Where(id => PrismMod.Of(id)!.Main), Is.EqualTo(ids.Take(4)));

            int one = MenuStyles.CrystalSize * MenuStyles.CrystalSize * 4, all = MenuStyles.Crystals * one;
            var px = MenuStyles.Pixels("Celestine.crystals", all)!;
            Assert.That(px, Is.Not.Null);
            Assert.That(MenuStyles.Pixels("Celestine.crystals", all + 1), Is.Null, "as many as the mods, no more");
            for (int i = 0; i < MenuStyles.Crystals; i++)
            {
                Assert.That(px[i * one + 3], Is.Zero, "clear in the corner");
                Assert.That(Enumerable.Range(0, one / 4).Count(k => px[i * one + k * 4 + 3] > 128), Is.GreaterThan(one / 4 / 10), "and a crystal in the middle");
            }
        }
    }
}

// Stand-ins for the mods' own types, by the names PrismMod looks for.
namespace Quartz.UI { static class UICore { public static bool? NoAnimate; public static void Open(bool noAnimate = false) => NoAnimate = noAnimate; } }
namespace Sapphire { static class PrismBridge { public static int Toggled; internal static void ToggleMenu() => Toggled++; } }
namespace CamDisplay { static class PrismBridge { internal static void ToggleSettings(int tab) { } } }
