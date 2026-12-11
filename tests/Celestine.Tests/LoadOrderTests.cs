using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class LoadOrderTests
{
    static ModCandidate M(string id, string version = "1.0.0", int priority = 0, string? problem = null,
        string[]? after = null, params (string Id, string Range)[] requires) =>
        new(id, id, version, null, ModKind.Native, "/" + id, 
            requires.Select(r => new Dependency(r.Id, VersionRange.Parse(r.Range))).ToList(),
            after ?? new string[0], priority, problem);

    static string[] Loaded(System.Collections.Generic.IEnumerable<Planned> p) =>
        p.Where(x => x.SkipReason == null).Select(x => x.Mod.Id).ToArray();

    static string? Reason(System.Collections.Generic.IEnumerable<Planned> p, string id) =>
        p.Single(x => x.Mod.Id == id).SkipReason;

    [Test]
    public void Dependencies_load_first()
    {
        var plan = LoadOrder.Plan(new[] { M("a", requires: ("b", "*")), M("b") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "b", "a" }));
    }

    [Test]
    public void LoadAfter_orders_without_requiring()
    {
        var plan = LoadOrder.Plan(new[] { M("a", after: new[] { "b", "ghost" }), M("b") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(Loaded(LoadOrder.Plan(new[] { M("a", after: new[] { "ghost" }) })), Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void Ties_break_by_priority_then_id()
    {
        var plan = LoadOrder.Plan(new[] { M("c"), M("b"), M("z", priority: 5), M("a") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "z", "a", "b", "c" }));
    }

    [Test]
    public void Duplicate_ids_skip_both_and_others_load()
    {
        var plan = LoadOrder.Plan(new[] { M("x"), M("X"), M("ok"), M("needy", requires: ("x", "*")) });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "ok" }));
        Assert.That(plan.Count, Is.EqualTo(4));
        Assert.That(plan.Where(p => p.SkipReason == "duplicate id").Count(), Is.EqualTo(2));
        Assert.That(Reason(plan, "needy"), Is.EqualTo("needs x, which was skipped"));
    }

    [Test]
    public void Missing_dependency_skips_and_cascades()
    {
        var plan = LoadOrder.Plan(new[] { M("a", requires: ("ghost", "*")), M("b", requires: ("a", "*")), M("c") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "c" }));
        Assert.That(Reason(plan, "a"), Is.EqualTo("missing dependency ghost"));
        Assert.That(Reason(plan, "b"), Is.EqualTo("needs a, which was skipped"));
        Assert.That(plan.Select(p => p.Mod.Id), Is.EqualTo(new[] { "c", "a", "b" }));
    }

    [Test]
    public void Problem_passes_through_and_dependents_cascade()
    {
        var plan = LoadOrder.Plan(new[] { M("a", version: "0.0.0", problem: "bad json"), M("b", requires: ("a", "*")) });
        Assert.That(Reason(plan, "a"), Is.EqualTo("bad json"));
        Assert.That(Reason(plan, "b"), Is.EqualTo("needs a, which was skipped"));
    }

    [Test]
    public void Version_mismatch_reason()
    {
        var plan = LoadOrder.Plan(new[] { M("a", requires: ("b", ">=2.0.0")), M("b", version: "1.5.0") });
        Assert.That(Reason(plan, "a"), Is.EqualTo("needs b >=2.0.0, found 1.5.0"));
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public void Cycle_reports_path_and_skips_members_only()
    {
        var plan = LoadOrder.Plan(new[]
        {
            M("b", requires: ("a", "*")), M("a", requires: ("b", "*")),
            M("dep", requires: ("a", "*")), M("fine", after: new[] { "a" }), M("solo"),
        });
        Assert.That(Reason(plan, "a"), Is.EqualTo("dependency cycle: a -> b -> a"));
        Assert.That(Reason(plan, "b"), Does.StartWith("dependency cycle: "));
        Assert.That(Reason(plan, "dep"), Is.EqualTo("needs a, which was skipped"));
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "fine", "solo" }));
    }

    [Test]
    public void Ids_compare_case_insensitively()
    {
        var plan = LoadOrder.Plan(new[] { M("A", requires: ("B", "*")), M("b") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "b", "A" }));
    }

    [Test]
    public void Throwing_version_fails_only_that_dependent()
    {
        // Discovery never emits this (no Problem, bad version), but Plan must survive it.
        var plan = LoadOrder.Plan(new[] { M("bad", version: "not-a-version"), M("a", requires: ("bad", ">=1.0.0")), M("ok") });
        Assert.That(Loaded(plan), Is.EqualTo(new[] { "bad", "ok" }));
        Assert.That(Reason(plan, "a"), Is.EqualTo("needs bad >=1.0.0, found not-a-version"));
    }

    [Test]
    public void Problem_dependency_never_reaches_Satisfies()
    {
        var plan = LoadOrder.Plan(new[] { M("p", version: "0.0.0", problem: "broken"), M("a", requires: ("p", ">=1.0.0")) });
        Assert.That(Reason(plan, "a"), Is.EqualTo("needs p, which was skipped"));
    }

    [Test]
    public void Requirements_Transitive_InLoadOrder()
    {
        var mods = new[] { M("a"), M("other"), M("b", requires: ("A", "*")), M("c", requires: ("b", "*")), M("d", requires: ("c", "*")) };
        Assert.That(LoadOrder.Requirements("c", mods), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(LoadOrder.Requirements("a", mods), Is.Empty);
    }
}
