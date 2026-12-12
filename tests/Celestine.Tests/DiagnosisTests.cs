using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class DiagnosisTests
{
    string _root = "";
    GamePaths _paths = null!;
    ListLog _log = null!;
    DateTime _t;
    string? _starting;
    Dictionary<string, string> _types = null!;
    Dictionary<string, string[]> _owners = null!;
    int _typeCalls;
    Diagnosis _d = null!;

    const string StackA = "at ModA.Thing.Run () [0x00000] in <abc>:0";

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "cel-diag-" + Guid.NewGuid().ToString("N"));
        _paths = new GamePaths(_root);
        _log = new ListLog();
        _t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        _starting = null;
        _typeCalls = 0;
        _types = new() { ["ModA.Thing"] = "A", ["ModB.Thing"] = "B" };
        _owners = new();
        _d = Make();
    }

    [TearDown] public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Test]
    public void Conflict_ShowsOnBothMods_NoNotice()
    {
        _d.Conflict("BetterCalibration", "OtherMod", "scrController.Hit");
        _d.Pump();
        Assert.That(_d.ProblemsOf("BetterCalibration").Single().Kind, Is.EqualTo(ProblemKind.Conflict));
        Assert.That(_d.ProblemsOf("OtherMod").Single().Candidates, Is.EqualTo(new[] { "BetterCalibration", "OtherMod" }));
        Assert.That(_d.Pending, Is.Null);
        Assert.That(_d.ProblemsOf("OtherMod").Single().Text.IndexOf((char)0), Is.EqualTo(-1));
    }

    [Test]
    public void Conflict_Repeated_CountsOnce()
    {
        _d.Conflict("A", "B", "X.Y");
        _d.Conflict("A", "B", "X.Y");
        _d.Pump();
        var p = _d.ProblemsOf("A").Single();
        Assert.That((p.Count, p.Detail), Is.EqualTo((2, "X.Y")));
    }

    [Test]
    public void Conflict_ByType_ResolvedInPump_FallbackWhenUnknown()
    {
        _d.Conflict(("Unknown.Type", "JALib"), ("ModB.Thing", "ModB"), "X.Y");
        Assert.That(_typeCalls, Is.Zero, "the caller may hold HarmonyX's lock: no lookup until Pump");
        _d.Pump();
        Assert.That(_typeCalls, Is.EqualTo(2));
        Assert.That(_d.ProblemsOf("JALib").Single().Candidates, Is.EqualTo(new[] { "JALib", "B" }));
        Assert.That(_d.ProblemsOf("B").Single().Text, Is.EqualTo("JALib and B change X.Y"));
    }

    // One mod against two others on one method: two clashes, each named in its own row.
    [Test]
    public void Conflict_SameModTwoPartners_RowPerPair()
    {
        _d.Conflict("A", "B", "X.Y");
        _d.Conflict("A", "C", "X.Y");
        _d.Pump();
        Assert.That(_d.ProblemsOf("A").Select(p => (string.Join(",", p.Candidates), p.Text)),
            Is.EqualTo(new[] { ("A,B", "A and B change X.Y"), ("A,C", "A and C change X.Y") }));
        Assert.That(_d.ProblemsOf("C").Single().Candidates, Is.EqualTo(new[] { "A", "C" }));
    }

    // A mod whose assembly loads after the first report: the next report names it, not the fallback again.
    [Test]
    public void Conflict_TypeKnownLater_NamedAfterItsMod()
    {
        _d.Conflict(("ModC.Thing", "Fallback"), ("ModB.Thing", "ModB"), "X.Y");
        _d.Pump();
        _types["ModC.Thing"] = "C";
        _d.Conflict(("ModC.Thing", "Fallback"), ("ModB.Thing", "ModB"), "X.Y");
        _d.Pump();
        Assert.That(_d.ProblemsOf("C").Single().Candidates, Is.EqualTo(new[] { "C", "B" }));
    }

    // (A, B) and (B, A) are one clash: one row each, counted twice, in the first report's order.
    [Test]
    public void Conflict_EitherOrder_OneRow()
    {
        _d.Conflict("A", "B", "X.Y");
        _d.Conflict("B", "A", "X.Y");
        _d.Pump();
        _d.Conflict("B", "A", "X.Y");
        _d.Pump();
        Assert.That(_d.ProblemsOf("A").Select(p => (string.Join(",", p.Candidates), p.Count)), Is.EqualTo(new[] { ("A,B", 3) }));
        Assert.That(_d.ProblemsOf("B").Select(p => p.Count), Is.EqualTo(new[] { 3 }));
    }

    // "Turn one of them off" means nothing when both sides are one mod: no conflict (the bridge's warning stays in the log).
    [Test]
    public void Conflict_SameModBothSides_NotReported()
    {
        _d.Conflict(("ModA.Thing", "x"), ("ModA.Other", "A"), "X.Y");
        _d.Conflict("Q", "q", "X.Y");
        _d.Pump();
        Assert.That(_d.ProblemsOf("A"), Is.Empty);
        Assert.That(_d.ProblemsOf("Q"), Is.Empty);
        Assert.That(_d.Pending, Is.Null);
    }

    [Test]
    public void ModErrorsConflict_DetailIsTypeDotMethod_OrJustTheMethod()
    {
        var before = ModErrors.Target;
        ModErrors.Target = _d;
        try
        {
            ModErrors.Conflict(null, "JALib", null, "Other", typeof(DiagnosisTests).GetMethod(nameof(SetUp))!);
            ModErrors.Conflict(null, "JALib", null, "Other2", new System.Reflection.Emit.DynamicMethod("Hit", typeof(void), Type.EmptyTypes));
            _d.Pump();
            Assert.That(_d.ProblemsOf("JALib").Select(p => p.Detail), Is.EqualTo(new[] { "DiagnosisTests.SetUp", "Hit" }));
            Assert.That(_d.ProblemsOf("Other").Single().Candidates, Is.EqualTo(new[] { "JALib", "Other" }));
        }
        finally { ModErrors.Target = before; }
    }

    Diagnosis Make(Func<string, string?>? typeLookup = null) => new(_paths, _log,
        typeLookup ?? (t => { _typeCalls++; return _types.TryGetValue(t, out var m) ? m : null; }),
        (t, m) => _owners.TryGetValue(t + "." + m, out var o) ? o : Array.Empty<string>(),
        () => _starting, () => _t);

    void Err(string cond = "boom", string stack = StackA, int n = 1, double stepSeconds = 0)
    {
        for (var i = 0; i < n; i++) { _d.OnLog(cond, stack, LogType.Exception); _t = _t.AddSeconds(stepSeconds); }
        _d.Pump();
    }

    [Test]
    public void Pump_TenInTenSeconds_Notice()
    {
        Err(n: 9);
        Assert.That(_d.Pending, Is.Null);
        Err();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
        Assert.That(_d.Pending.Kind, Is.EqualTo(ProblemKind.ModError));
        Assert.That(_d.Pending.Crash, Is.False);
    }

    [Test]
    public void Pump_TenSpreadOverMoreThanTenSeconds_NoNotice()
    {
        Err(n: 10, stepSeconds: 2);
        Assert.That(_d.Pending, Is.Null);
    }

    [Test]
    public void Starting_OneError_Notice()
    {
        _starting = "A";
        Err();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
    }

    // A game-version break never goes away by itself, and one inside the game's own setup can leave the game broken
    // (XPerfect: two errors in scrController.Awake, then 141,000 null errors that blame no mod): tell at once.
    [Test]
    public void GameVersion_OneError_Notice()
    {
        Err("MissingFieldException: Field not found: UnityEngine.GameObject .scrHitErrorMeter.straightMeter Due to: Could not find field in class");
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
        Assert.That(_d.Pending.Kind, Is.EqualTo(ProblemKind.GameVersion));
    }

    [Test]
    public void Notice_OncePerSession()
    {
        Err(n: 10);
        _d.Dismiss();
        Err(n: 50);
        Assert.That(_d.Pending, Is.Null);
    }

    [Test]
    public void Pending_IsFifoOfSeveralMods()
    {
        Err(n: 10);
        Err(stack: "at ModB.Thing.Run () [0x00000] in <abc>:0", n: 10);
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
        _d.Dismiss();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "B" }));
        _d.Dismiss();
        Assert.That(_d.Pending, Is.Null);
    }

    [Test]
    public void Muted_NoNotice_AndPersists()
    {
        _d.Mute(new[] { "A" });
        var d2 = Make();
        Assert.That(d2.IsMuted("A"), Is.True);
        _d = d2;
        Err(n: 10);
        Assert.That(_d.Pending, Is.Null);
        _d.Unmute("A");
        Assert.That(Make().IsMuted("A"), Is.False);
    }

    [Test]
    public void Muted_CorruptFile_Empty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.DiagnosisPath)!);
        File.WriteAllText(_paths.DiagnosisPath, "{not json");
        var d = Make();
        Assert.That(d.IsMuted("A"), Is.False);
    }

    [Test]
    public void Ignore_UntilReset()
    {
        Err(n: 10);
        var n = _d.Pending!;
        _d.Dismiss();
        _d.Ignore(n);
        Err(n: 10);
        Assert.That(_d.Pending, Is.Null);
        _d.Reset("A");
        Err(n: 10);
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public void Reset_ClearsProblems()
    {
        Err(n: 3);
        Assert.That(_d.ProblemsOf("A"), Is.Not.Empty);
        _d.Reset("A");
        Assert.That(_d.ProblemsOf("A"), Is.Empty);
    }

    [Test]
    public void Unattributed_RecordedNoNotice()
    {
        Err(stack: "at Game.Thing.Run () [0x00000] in <abc>:0", n: 20);
        Assert.That(_d.Pending, Is.Null);
        Assert.That(_d.ProblemsOf("A"), Is.Empty);
        Assert.That(_d.ProblemsOf("B"), Is.Empty);
    }

    [Test]
    public void SeveralOwners_OneNotice_AllCandidates()
    {
        _owners["Game.Thing.Run"] = new[] { "B", "A" };
        _starting = "A";
        _d.OnLog("boom", "at Foo.DMD<Game.Thing::Run> () [0x0] in <a>:0", LogType.Error);
        _d.Pump();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "B", "A" }));
        Assert.That(_d.ProblemsOf("A").Single().Candidates, Is.EqualTo(new[] { "B", "A" }));
        Assert.That(_d.ProblemsOf("B"), Has.Count.EqualTo(1));
    }

    [Test]
    public void ModError_AttributesDirectly()
    {
        var ex = new InvalidOperationException("can't save");
        for (var i = 0; i < 10; i++) _d.ModError("A", "can't save", ex);
        _d.Pump();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
        Assert.That(_d.Pending.Kind, Is.EqualTo(ProblemKind.ModError));
        _d.Reset("A");
        _d.ModError("A", "x", new MissingFieldException("Field not found: Foo .Bar Due to: x"));
        _d.Pump();
        Assert.That(_d.ProblemsOf("A").Single().Kind, Is.EqualTo(ProblemKind.GameVersion));
    }

    [Test]
    public void Pump_Flood_ParsesOnce()
    {
        for (var i = 0; i < 5000; i++) _d.OnLog("boom", StackA, LogType.Exception);
        _d.Pump();
        Assert.That(_d.ProblemsOf("A").Single().Count, Is.EqualTo(5000));
        Assert.That(_typeCalls, Is.EqualTo(1));
    }

    [Test]
    public void LookupThrows_NoEscape_LogsOnce()
    {
        var d = Make(_ => throw new InvalidOperationException("nope"));
        for (var i = 0; i < 100; i++) d.OnLog("boom " + i, StackA, LogType.Exception);
        Assert.DoesNotThrow(d.Pump);
        Assert.That(_log.Lines.Count(l => l.StartsWith("ERROR")), Is.EqualTo(1));
    }

    [Test]
    public void OnLog_InfoAndWarning_Ignored()
    {
        _starting = "A";
        _d.OnLog("boom", StackA, LogType.Log);
        _d.OnLog("boom", StackA, LogType.Warning);
        _d.Pump();
        Assert.That(_d.Pending, Is.Null);
        Assert.That(_d.ProblemsOf("A"), Is.Empty);
    }

    [Test]
    public void Starting_CapturedAtLogTime()
    {
        _starting = "A";
        _d.OnLog("boom", StackA, LogType.Exception);
        _starting = null;
        _d.Pump();
        Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public void ParseCache_Bounded_CountsStillRight()
    {
        for (var round = 0; round < 5; round++)
        {
            for (var i = 0; i < 500; i++) _d.OnLog("boom " + round + "/" + i, StackA, LogType.Exception);
            _d.Pump();
        }
        Assert.That(_d.ParsedCount, Is.LessThanOrEqualTo(Diagnosis.MaxParsed));
        Assert.That(_d.ProblemsOf("A").Sum(p => p.Count), Is.EqualTo(2500));
    }

    [Test]
    public void Problems_ManyDistinct_Capped_CountsStillRight()
    {
        for (var i = 0; i < 100; i++) _d.OnLog("boom " + i, StackA, LogType.Exception);
        _d.OnLog("boom 0", StackA, LogType.Exception);
        _d.Pump();
        var ps = _d.ProblemsOf("A");
        Assert.That(ps, Has.Count.EqualTo(Diagnosis.MaxProblems));
        Assert.That(ps.Sum(p => p.Count), Is.EqualTo(101));
        Assert.That(_d.ProblemCount("A"), Is.EqualTo(Diagnosis.MaxProblems));
    }

    [Test]
    public void Crashed_SetsCrashNotice()
    {
        _d.Crashed("A");
        Assert.That(_d.Pending, Is.EqualTo(new Notice(new[] { "A" }, ProblemKind.ModError, "", true)).Using<Notice>((a, b) => a.Crash == b.Crash && a.Mods.SequenceEqual(b.Mods)));
    }

    [Test]
    public void Crashed_Muted_StillNotices()
    {
        _d.Mute(new[] { "A" });
        _d.Crashed("A");
        Assert.That(_d.Pending is { Crash: true } n && n.Mods.SequenceEqual(new[] { "A" }), Is.True,
            "mute is about errors: the crash guard always says what it turned off");
    }

    [Test]
    public void Incompatible_Notices_UnlessMuted()
    {
        _d.Incompatible("A");
        Assert.That(_d.Pending is { Crash: false, Kind: ProblemKind.Incompatible } n && n.Mods.SequenceEqual(new[] { "A" }), Is.True);
        _d.Mute(new[] { "A" });
        _d.Dismiss();
        _d = Make(); // the next launch
        _d.Incompatible("A");
        Assert.That(_d.Pending, Is.Null, "Don't ask again");
    }

    [Test]
    public void ModErrors_Report_NoOpWithoutTarget_ElseForwards()
    {
        ModErrors.Target = null;
        Assert.DoesNotThrow(() => ModErrors.Report("A", "x", null));
        ModErrors.Target = _d;
        try
        {
            _starting = "A";
            ModErrors.Report("A", "x", null);
            _d.Pump();
            Assert.That(_d.Pending!.Mods, Is.EqualTo(new[] { "A" }));
        }
        finally { ModErrors.Target = null; }
    }
}
