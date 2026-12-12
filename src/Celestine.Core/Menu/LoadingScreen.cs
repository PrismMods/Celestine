using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Celestine;

/// <summary>
/// Covers ADOFAI's startup while mods load across frames (docs/superpowers/specs/2026-12-11-loading-screen-design.md):
/// holds the splash, loads, builds the menu, lets the splash go on, and fades once the next scene has drawn.
/// </summary>
internal sealed class LoadingScreen : MonoBehaviour
{
    internal static bool Up { get; private set; }

    const float ProblemWait = 3f, Fade = 0.4f, SceneWaitMax = 20f, Open = 0.25f;

    LoadingProgress _p = null!;
    ClientSettings _client = new();
    ILog _log = null!;
    float _alpha = 1f, _waitLeft;
    bool _anyKey, _sceneLoaded, _drawFailed;
    // Loading's state, kept so a screen taken down mid-load can still finish it (OnDisable).
    Startup.LoadRun _run = null!;
    IEnumerator<ModOutcome>? _each;
    bool _loadedAll, _finished;
    static bool _quitting;

    internal void Run(Startup.LoadRun run, ILog log)
    {
        _log = log;
        _run = run;
        try { _client = ClientSettings.Read(log); }
        catch (Exception e) { Startup.Fail("reading the client's settings", e); }
        if (_client.detailedLoading) { _details = true; _t = _shownT = 1f; } // open from the first frame, not opening
        useGUILayout = false; // drawn with GUI only: no Layout pass
        Application.quitting += () => _quitting = true;
        Up = true;
        SplashGate.Holding = true;
        InputBlock.Screen = true;
        var (branch, isPublic) = Branch();
        IReadOnlyList<float>? times = null;
        try { times = LoadTimes.Expect(LoadTimes.PathIn(Startup.Paths), run.Plan.Select(x => x.Mod.Id).ToList()); }
        catch (Exception e) { Startup.Fail("reading the last load times", e); }
        _p = new LoadingProgress(run.Plan.Select(x => (x.Mod.Name, x.Mod.Version)).ToList(), LoadingProgress.GameLabel(run.GameVersion, Release()),
            LoaderInfo.Version.ToString(3), branch, isPublic, GameStartupLog.Current, times);
        try { _native = NativeBar.Load(Startup.Paths.LoaderDir, log); }
        catch (Exception e) { Startup.Fail("loading the native loading bar", e); }
        _motion.Go(Now, 0f, _p.Fraction, 0.3f);
        if (_native) NativeBar.Play(_motion);
        StartCoroutine(Sequence(run));
    }

    // Any throw out of a stage ends the screen at once (finally): OnDestroy lets the splash go and gives input back.
    IEnumerator Sequence(Startup.LoadRun run)
    {
        try
        {
            foreach (var step in Stages(run)) yield return step;
        }
        finally { Destroy(gameObject); }
    }

    IEnumerable<object?> Stages(Startup.LoadRun run)
    {
        // StartCoroutine runs to the first yield inside scnSplash.Start: draw the screen before the first mod loads.
        // Unity shows a frame only some frames after drawing it. With one frame, the first mod held the main thread
        // before the logo and the text were on the display, and only the bar (NativeBar) was.
        for (int i = 0; i < 4; i++) yield return null;
        // Splits the wait since "loading starts": up to here the game's own frame, from here the mods' and their layers.
        _log.Info("loading screen drawn" + Startup.SinceStart());

        // Loading: mods start until the frame has taken 50 ms, so quick ones don't each wait for the screen's next
        // refresh. A throw ends loading; what loaded stays loaded.
        // The next mod waits while the details open or close: a mod can hold its frame for over a second, which
        // would be the whole motion. A press costs that one motion.
        _each = Startup.Each(run);
        var frame = Stopwatch.StartNew();
        while (LoadNext())
        {
            if (frame.ElapsedMilliseconds < 50 && _t == (DetailsOpen ? 1f : 0f)) continue;
            yield return null; // one more, so that the new count is on the display while the next mod loads
            do yield return null; while (_t != (DetailsOpen ? 1f : 0f));
            frame.Restart();
        }

        _p.Phase = LoadPhase.Preparing;
        yield return null; // show "Preparing menu" before the menu's build
        yield return null;
        FinishOnce();
        // The menu's offscreen first draw (one long frame) happens under the screen.
        for (int i = 0; i < 600 && MenuBehaviour.Current?.WarmingUp == true; i++) yield return null;

        _p.Phase = LoadPhase.Opening;
        SceneManager.sceneLoaded += OnSceneLoaded;
        try { SplashGate.Release(GoToMenu); } catch (Exception e) { Startup.Fail("releasing the splash", e); }
        for (float t = 0; !_sceneLoaded && t < SceneWaitMax; t += Time.unscaledDeltaTime) { _p.Target = SplashGate.Target; yield return null; }
        SceneManager.sceneLoaded -= OnSceneLoaded;
        _p.Target = SplashGate.Target;
        yield return null; // the next scene's first frame
        yield return null;

        if (_p.Problem)
        {
            _p.Phase = LoadPhase.Waiting;
            _anyKey = false;
            for (_waitLeft = ProblemWait; _waitLeft > 0 && !_anyKey; _waitLeft -= Time.unscaledDeltaTime) yield return null;
        }
        _p.Phase = LoadPhase.Done;
        for (float t = 0; t < Fade; t += Time.unscaledDeltaTime) { _alpha = 1f - t / Fade; yield return null; }
    }

    readonly BarMotion _motion = new();
    bool _native; // macOS draws the bar (NativeBar), also while a mod holds the main thread
    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // The bar sets off across the stretch of the mod loading next, or to the end after the last.
    void MoveBar()
    {
        var n = _p.Outcomes.Count;
        _motion.Go(Now, _p.Fraction, _p.FractionAt(n + 1), _p.Expected);
        if (_native) NativeBar.Play(_motion);
    }

    bool LoadNext()
    {
        if (_loadedAll || _each == null) return false;
        MoveBar();
        try { if (_each.MoveNext()) { _p.Done(_each.Current); return true; } }
        catch (Exception e) { Startup.Fail("loading mods", e); }
        _loadedAll = true;
        _each.Dispose();
        return false;
    }

    void FinishOnce()
    {
        if (_finished) return;
        _finished = true;
        try { LoadTimes.Write(LoadTimes.PathIn(Startup.Paths), _p.Outcomes); } catch (Exception e) { Startup.Fail("writing the load times", e); }
        try { Startup.Finish(_run); } catch (Exception e) { Startup.Fail("finishing the load", e); }
    }

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, LoadSceneMode m) => _sceneLoaded = true;

    static void GoToMenu(object splash) => splash.GetType().GetMethod("GoToMenu",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.Invoke(splash, null);

    // Taken down (destroyed, or its object deactivated, which stops the coroutine) before the end: unless the game is
    // quitting, the rest of the mods load now, in one block, and the menu is built; then the splash goes on.
    void OnDisable()
    {
        _s?.Destroy(); _s = null;
        _native = false;
        try { NativeBar.Hide(); } catch (Exception e) { Startup.Fail("hiding the native loading bar", e); }
        if (_quitting) { Up = false; InputBlock.Screen = false; return; }
        if (_p != null) while (LoadNext()) { }
        if (_run != null) FinishOnce();
        Up = false;
        InputBlock.Screen = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (SplashGate.Holding) try { SplashGate.Release(GoToMenu); } catch (Exception e) { Startup.Fail("releasing the splash", e); }
    }

    // ---- drawing: direction C, minimal; details on Tab ----
    MenuStyles? _s;
    GUIStyle _lineLit = null!, _line = null!, _corner = null!, _branch = null!, _hint = null!, _kbd = null!, _sec = null!, _row = null!, _rowDim = null!, _small = null!, _why = null!;
    float _t, _shownT; // details 0..1 (eased in _shownT)
    bool _details, _gameOpen, _gameOpenSet, _tabHeld;
    Vector2 _scroll;
    static readonly Color Track = new(0x2c / 255f, 0x2c / 255f, 0x2c / 255f), Faint = new(0x6a / 255f, 0x6a / 255f, 0x6a / 255f),
        Faint2 = new(0x66 / 255f, 0x66 / 255f, 0x66 / 255f), SecC = new(0x77 / 255f, 0x77 / 255f, 0x77 / 255f), KbdLine = new(0x44 / 255f, 0x44 / 255f, 0x44 / 255f);

    bool DetailsOpen => _details || _p.ForceDetails;

    /// <summary>
    /// The details' opening (0..1) a frame later. A frame a mod's load held counts as one short one: counted whole, it
    /// would end the motion before any of it was drawn. 0 <paramref name="seconds"/>: at once.
    /// </summary>
    internal static float Step(float t, bool open, float dt, float seconds)
        => seconds <= 0 ? open ? 1f : 0f : Mathf.MoveTowards(t, open ? 1f : 0f, Mathf.Min(dt, 1 / 30f) / seconds);

    void Update()
    {
        if (_p == null) return;
        var dt = Time.unscaledDeltaTime;
        var open = DetailsOpen;
        _t = Step(_t, open, dt, _client.Time(Open));
        _shownT = open ? 1f - Mathf.Pow(1f - _t, 3f) : Mathf.Pow(_t, 3f); // ease-out both ways
        if (!_gameOpenSet && GameStartupLog.Current.HadError) { _gameOpen = _gameOpenSet = true; }
    }

    void Styles()
    {
        var scale = MenuStyles.ScaleFor(Screen.height);
        if (_s != null && _s.Scale == scale) return;
        _s?.Destroy();
        _whyBad = null;
        var s = _s = new MenuStyles(scale);
        _line = s.TextOf(17, MenuStyles.Dim); _line.alignment = TextAnchor.MiddleLeft;
        _lineLit = s.TextOf(17, MenuStyles.Text); _lineLit.alignment = TextAnchor.MiddleLeft;
        _corner = s.TextOf(12, Faint);
        _branch = s.TextOf(12, MenuStyles.Warn);
        _hint = s.TextOf(12, Faint2); _hint.alignment = TextAnchor.MiddleLeft;
        _kbd = s.TextOf(12, MenuStyles.Dim); _kbd.alignment = TextAnchor.MiddleCenter;
        _sec = s.TextOf(11, SecC, true);
        _row = s.TextOf(13, MenuStyles.Text); _row.alignment = TextAnchor.MiddleLeft;
        _rowDim = s.TextOf(13, MenuStyles.Dim); _rowDim.alignment = TextAnchor.MiddleLeft;
        _small = s.TextOf(12, MenuStyles.Dim); _small.alignment = TextAnchor.MiddleLeft;
        _why = s.TextOf(12, MenuStyles.Warn); _why.alignment = TextAnchor.MiddleLeft; _why.wordWrap = true;
    }


    static readonly (float, float)[] Glow = { (10, 0.035f), (6, 0.06f), (3, 0.1f), (1.5f, 0.16f) };

    Color A(Color c) { c.a *= _alpha; return c; }
    void Fill(Rect r, Color c, float radius = 0) =>
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, A(c), 0, radius);

    void OnGUI()
    {
        if (_p == null) return;
        var e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None)
        {
            if (_p.Phase == LoadPhase.Waiting) { _anyKey = true; e.Use(); }
            else if (e.keyCode == KeyCode.Tab && !_p.ForceDetails) { if (!_tabHeld) _details = !_details; _tabHeld = true; e.Use(); }
        }
        if (e.type == EventType.KeyUp && e.keyCode == KeyCode.Tab) _tabHeld = false; // a held Tab repeats KeyDown: one flip per press
        // Draw for what is seen and what is clicked or scrolled (the startup row, the details); skip the rest.
        if (_drawFailed || e.type is not (EventType.Repaint or EventType.MouseDown or EventType.MouseUp or EventType.ScrollWheel)) return;
        try { Draw(); }
        catch (Exception x) { Startup.Fail("drawing the loading screen", x); _drawFailed = true; } // loading goes on undrawn
    }

    void Draw()
    {
        Styles();
        var s = _s!;
        GUI.depth = -1000;
        float W = Screen.width, H = Screen.height;
        var keep = GUI.color;
        GUI.color = new Color(1, 1, 1, _alpha);
        Fill(new Rect(0, 0, W, H), Color.black);

        // Top centre: versions, and a beta branch in yellow.
        var corner = new GUIContent(_p.Corner);
        var cs = _corner.CalcSize(corner);
        var bw = _p.Branch != null ? _branch.CalcSize(new GUIContent(_p.Branch)).x : 0;
        var cr = new Rect(Mathf.Round((W - cs.x - bw) / 2), Mathf.Round(H * 0.05f), cs.x, cs.y);
        GUI.Label(cr, corner, _corner);
        if (_p.Branch != null) GUI.Label(new Rect(cr.xMax, cr.y, bw, cs.y), _p.Branch, _branch);

        // The column: logo, bar, line, then the details as they open.
        float t = _shownT;
        float mark = s.Px(Mathf.Lerp(84, 56, t)), barW = Mathf.Min(W * 0.36f, s.Px(680)), barH = s.Px(5);
        float lineH = s.Px(26), gap1 = s.Px(Mathf.Lerp(48, 28, t)), gap2 = s.Px(20), gap3 = s.Px(26);
        float detW = Mathf.Min(W * 0.52f, s.Px(620));
        float content = DetailsHeight(s), maxDet = H * 0.55f;
        float detH = Mathf.Min(content, maxDet) * t;
        float total = mark + gap1 + barH + gap2 + lineH + (t > 0 ? gap3 * t + detH : 0);
        float y = Mathf.Round((H - total) / 2), cx = W / 2;

        if (s.Logo.normal.background is { } logo)
            {
            var logoW = Mathf.Round(mark * logo.width / logo.height);
            GUI.DrawTexture(new Rect(Mathf.Round(cx - logoW / 2), y, logoW, mark), logo, ScaleMode.StretchToFill, true, 0, A(new Color(1, 1, 1, 0.95f)), 0, 0);
        }
        y += mark + gap1;
        var bar = new Rect(Mathf.Round(cx - barW / 2), y, barW, barH);
        var tone = _p.Tone switch { BarTone.Ok => MenuStyles.Ok, BarTone.Warn => MenuStyles.Warn, BarTone.Bad => MenuStyles.Bad, _ => MenuStyles.Acc };
        if (_native && Event.current.type == EventType.Repaint)
            _native = NativeBar.Place(new Rect(bar.x / W, bar.y / H, bar.width / W, bar.height / H), tone, _alpha);
        var shown = _motion.At(Now).At;
        if (!_native) Fill(bar, Track, barH / 2);
        if (!_native && shown > 0.001f)
        {
            var fill = new Rect(bar.x, bar.y, barW * Mathf.Clamp01(shown), barH);
            // A soft glow: wider, fainter copies of the fill under it.
            foreach (var (grow, a) in Glow)
            {
                var g = s.Px(grow);
                Fill(new Rect(fill.x - g, fill.y - g, fill.width + 2 * g, fill.height + 2 * g), new Color(tone.r, tone.g, tone.b, a), barH / 2 + g);
            }
            Fill(fill, tone, barH / 2);
        }
        y += barH + gap2;
        DrawLine(Mathf.Round(y), W, lineH);
        y += lineH;

        if (t > 0.001f)
        {
            y += gap3 * t;
            var view = new Rect(Mathf.Round(cx - detW / 2), Mathf.Round(y), detW, Mathf.Round(detH)); // whole pixels: text between two shimmers as it moves
            var keepC = GUI.color;
            GUI.color = new Color(1, 1, 1, _alpha * t);
            _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0, 0, detW, content), false, false, GUIStyle.none, GUIStyle.none);
            try { DrawDetails(s, detW); }
            finally { GUI.EndScrollView(); if (Event.current.type == EventType.Repaint) SmoothScroll.DrawBar(s, view, content, _scroll.y, false); GUI.color = keepC; }
        }

        DrawHint(s, W, H);
        GUI.color = keep;
    }

    /// <summary>The line under the bar: the step loading is on, with how many mods are done; with the details open, also the mod loading and the result.</summary>
    internal static (string Before, string Lit, string After) Line(LoadingProgress p, bool details)
        => details || p.Planned.Count == 0 || p.Phase == LoadPhase.Preparing ? p.LineParts
            : p.Phase == LoadPhase.Loading ? (MenuText.T("Loading mods") + " ", $"{p.Outcomes.Count}/{p.Planned.Count}", "")
            : ("", p.LineParts.Lit, "");

    void DrawLine(float y, float W, float h)
    {
        var (before, lit, after) = Line(_p, DetailsOpen);
        GUIContent b = new(before), l = new(lit), a = new(after);
        float bw = _line.CalcSize(b).x, lw = lit.Length > 0 ? _lineLit.CalcSize(l).x : 0, aw = after.Length > 0 ? _line.CalcSize(a).x : 0;
        var x = Mathf.Round((W - bw - lw - aw) / 2);
        GUI.Label(new Rect(x, y, bw, h), b, _line);
        if (lw > 0) GUI.Label(new Rect(x + bw, y, lw, h), l, _lineLit);
        if (aw > 0) GUI.Label(new Rect(x + bw + lw, y, aw, h), a, _line);
    }

    void DrawHint(MenuStyles s, float W, float H)
    {
        float y = Mathf.Round(H * 0.95f - s.Px(20));
        if (_p.Phase == LoadPhase.Waiting)
        {
            var c = new GUIContent(MenuText.T("continuing in {0} s · any key to continue now", Mathf.CeilToInt(Mathf.Max(0, _waitLeft))));
            var w = _hint.CalcSize(c).x;
            GUI.Label(new Rect(Mathf.Round((W - w) / 2), y, w, s.Px(20)), c, _hint);
            return;
        }
        if (_p.ForceDetails || _p.Phase == LoadPhase.Done) return;
        var key = new GUIContent("Tab");
        var word = new GUIContent(MenuText.T(_details ? "hide" : "details"));
        float kw = _kbd.CalcSize(key).x + s.Px(12), ww = _hint.CalcSize(word).x, gap = s.Px(6), h = s.Px(20);
        float x = Mathf.Round((W - kw - gap - ww) / 2);
        GUI.DrawTexture(new Rect(x, y, kw, h), Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, A(KbdLine), s.Hair, s.Px(4));
        GUI.Label(new Rect(x, y, kw, h), key, _kbd);
        GUI.Label(new Rect(x + kw + gap, y, ww, h), word, _hint);
    }

    // ---- details: GAME (ADOFAI's startup, a finished list) and MODS (one row each, a reason under a problem) ----
    float SecH(MenuStyles s) => s.Px(26);
    float RowH(MenuStyles s) => s.Px(24);
    float SubH(MenuStyles s) => s.Px(18);

    float DetailsHeight(MenuStyles s)
    {
        var g = GameStartupLog.Current;
        float h = SecH(s) + RowH(s) + (_gameOpen ? g.Count * SubH(s) : 0) + SecH(s);
        var n = _p.Planned.Count;
        if (n == 0) return h + RowH(s);
        h += n * RowH(s);
        foreach (var o in _p.Outcomes) if (o.State != ModState.Loaded && !string.IsNullOrEmpty(o.Error)) h += SubH(s);
        return h;
    }

    void DrawDetails(MenuStyles s, float w)
    {
        float y = 0, ind = s.Px(17), dot = s.Px(8);
        var g = GameStartupLog.Current;

        void Section(string text) { GUI.Label(new Rect(0, y + s.Px(10), w, s.Px(14)), text, _sec); y += SecH(s); }
        void Row(MenuDot d, string name, string? version, string right, GUIStyle rightStyle)
        {
            float rh = RowH(s);
            GUI.DrawTexture(new Rect(0, y + Mathf.Round((rh - dot) / 2), dot, dot), s.DotTex(d));
            var nc = new GUIContent(name);
            var nw = _row.CalcSize(nc).x;
            GUI.Label(new Rect(ind, y, nw, rh), nc, _row);
            if (version != null) GUI.Label(new Rect(ind + nw + s.Px(8), y, w, rh), version, _rowDim);
            var rc = new GUIContent(right);
            var rw = rightStyle.CalcSize(rc).x;
            GUI.Label(new Rect(w - rw, y, rw, rh), rc, rightStyle);
            y += rh;
        }
        void Sub(string text, GUIStyle st, string? right = null)
        {
            GUI.Label(new Rect(ind, y, w - ind - s.Px(70), SubH(s)), text, st);
            if (right != null) { var rc = new GUIContent(right); var rw = _small.CalcSize(rc).x; GUI.Label(new Rect(w - rw, y, rw, SubH(s)), rc, _small); }
            y += SubH(s);
        }

        Section(MenuText.T("GAME"));
        var gameRow = new Rect(0, y, w, RowH(s));
        Row(g.HadError ? MenuDot.Failed : MenuDot.Ok, MenuText.T("Startup"), null,
            MenuText.T("{0} steps · {1} s", g.Count, g.Total.ToString("0.00", CultureInfo.InvariantCulture)), _rowDim);
        if (GUI.Button(gameRow, GUIContent.none, GUIStyle.none)) _gameOpen = !_gameOpen;
        if (_gameOpen)
            foreach (var st in g.Steps)
                Sub(st.Line, st.Error ? _whyBad ??= Colored(_why, MenuStyles.Bad) : _small, $"{st.Took * 1000:0} ms");

        var n = _p.Planned.Count;
        Section(MenuText.T("MODS · {0} OF {1}", _p.Outcomes.Count, n));
        if (n == 0) { GUI.Label(new Rect(0, y, w, RowH(s)), MenuText.T("No mods"), _rowDim); return; }
        for (int i = 0; i < n; i++)
        {
            var (name, version) = _p.Planned[i];
            if (i < _p.Outcomes.Count)
            {
                var o = _p.Outcomes[i];
                var (d, right) = o.State switch
                {
                    ModState.Loaded => (MenuDot.Ok, $"{o.Seconds.ToString("0.00", CultureInfo.InvariantCulture)} s"),
                    ModState.Failed => (MenuDot.Failed, MenuText.T("failed")),
                    ModState.Off => (MenuDot.Off, MenuText.T("off")),
                    _ => (MenuDot.Attention, MenuText.T("skipped")),
                };
                Row(d, name, version, right, _rowDim);
                if (o.State != ModState.Loaded && !string.IsNullOrEmpty(o.Error))
                    Sub(FirstLine(o.Error!), o.State == ModState.Failed ? _whyBad ??= Colored(_why, MenuStyles.Bad) : _why);
            }
            else if (i == _p.Outcomes.Count && _p.Phase == LoadPhase.Loading) Row(MenuDot.Update, name, version, "…", _rowDim);
            else Row(MenuDot.Off, name, version, "", _rowDim);
        }
    }

    GUIStyle? _whyBad;
    static GUIStyle Colored(GUIStyle from, Color c) { var st = new GUIStyle(from); st.normal.textColor = c; return st; }
    static string FirstLine(string text) { var k = text.IndexOf('\n'); return k < 0 ? text : text.Substring(0, k).TrimEnd('\r'); }

    // "150": the game's release number (Releases.releaseNumber, a constant); null if not found.
    internal static string? Release()
    {
        try { return Type.GetType("Releases, Assembly-CSharp")?.GetField("releaseNumber")?.GetRawConstantValue()?.ToString(); }
        catch { return null; }
    }

    // Steam's branch (GCS.steamBranchName) and whether it is one of GCNS.publicBranches; null when Steam isn't up.
    static (string?, bool) Branch()
    {
        try
        {
            var name = Type.GetType("GCS, Assembly-CSharp")?.GetField("steamBranchName")?.GetValue(null) as string;
            var pub = Type.GetType("GCNS, Assembly-CSharp")?.GetField("publicBranches")?.GetValue(null) as string[];
            return (name, name == null || pub == null || pub.Contains(name));
        }
        catch { return (null, true); }
    }
}
