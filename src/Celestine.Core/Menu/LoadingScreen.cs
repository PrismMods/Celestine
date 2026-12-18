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
        try
        {
            var path = LoadTimes.PathIn(Startup.Paths);
            _steps = LoadTimes.Expect(path, new[] { LoadTimes.MenuStep, LoadTimes.OpeningStep }).ToArray();
            times = LoadTimes.Expect(path, run.Plan.Select(x => x.Mod.Id).ToList()).Concat(_steps).ToList();
        }
        catch (Exception e) { Startup.Fail("reading the last load times", e); }
        _p = new LoadingProgress(run.Plan.Select(x => (x.Mod.Name, x.Mod.Shown)).ToList(), LoadingProgress.GameLabel(run.GameVersion, Release()),
            LoaderInfo.Version.ToString(), branch, isPublic, GameStartupLog.Current, times);
        try { _native = NativeScreen.Load(Startup.Paths.LoaderDir, log); }
        catch (Exception e) { Startup.Fail("loading the native loading screen", e); }
        _motion.Go(Now, 0f, _p.Fraction, 0.3f);
        if (_native) NativeScreen.Play(_motion);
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
        // Unity shows a frame only some frames after drawing it: with one, the first mod held the main thread before the
        // logo and the text were on the display. NativeScreen shows them at once.
        for (int i = 0; !_native && i < 3; i++) yield return null;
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
            if (!_native) yield return null; // one more, so that the new count is on the display while the next mod loads
            do yield return null; while (_t != (DetailsOpen ? 1f : 0f));
            frame.Restart();
        }

        var step = Stopwatch.StartNew();
        _p.Phase = LoadPhase.Preparing;
        MoveBar();
        yield return null; // show "Preparing menu" before the menu's build
        if (!_native) yield return null;
        FinishOnce();
        // The menu's offscreen first draw (one long frame) happens under the screen.
        for (int i = 0; i < 600 && MenuBehaviour.Current?.WarmingUp == true; i++) yield return null;
        _steps[0] = (float)step.Elapsed.TotalSeconds;

        step.Restart();
        _p.Phase = LoadPhase.Opening;
        MoveBar();
        SceneManager.sceneLoaded += OnSceneLoaded;
        _log.Info("loading screen: releasing the splash" + Startup.SinceStart());
        try { SplashGate.Release(GoToMenu); } catch (Exception e) { Startup.Fail("releasing the splash", e); }
        for (float t = 0; !_sceneLoaded && t < SceneWaitMax; t += Time.unscaledDeltaTime) { _p.Target = SplashGate.Target; yield return null; }
        SceneManager.sceneLoaded -= OnSceneLoaded;
        _log.Info("loading screen: next scene loaded" + Startup.SinceStart());
        _p.Target = SplashGate.Target;
        yield return null; // the next scene's first frame
        yield return null;
        _steps[1] = (float)step.Elapsed.TotalSeconds;
        SaveTimes();

        _p.Phase = _p.Problem ? LoadPhase.Waiting : LoadPhase.Done;
        MoveBar(); // the rest of the way
        if (_p.Problem)
        {
            _anyKey = false;
            for (_waitLeft = ProblemWait; _waitLeft > 0 && !_anyKey; _waitLeft -= Time.unscaledDeltaTime) yield return null;
        }
        _p.Phase = LoadPhase.Done;
        for (float t = 0; t < Fade; t += Time.unscaledDeltaTime) { _alpha = 1f - t / Fade; yield return null; }
        _log.Info("loading screen: faded out" + Startup.SinceStart());
    }

    readonly BarMotion _motion = new();
    bool _native; // macOS draws the screen (NativeScreen), also while a mod holds the main thread
    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // The bar sets off across the stretch of the step running now: the mod loading next, the menu, the opening.
    void MoveBar()
    {
        _motion.Go(Now, _p.Fraction, _p.FractionAt(_p.StepsDone + 1), _p.Expected);
        if (_native) NativeScreen.Play(_motion);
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
        SaveTimes(); // the steps' times from last launch until this one's are known
        try { Startup.Finish(_run); } catch (Exception e) { Startup.Fail("finishing the load", e); }
    }

    // Seconds the menu and the opening took (LoadTimes.MenuStep, OpeningStep); last launch's until measured.
    float[] _steps = { 0.4f, 0.4f };

    void SaveTimes()
    {
        try { LoadTimes.Write(LoadTimes.PathIn(Startup.Paths), _p.Outcomes, (LoadTimes.MenuStep, _steps[0]), (LoadTimes.OpeningStep, _steps[1])); }
        catch (Exception e) { Startup.Fail("writing the load times", e); }
    }

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, LoadSceneMode m) => _sceneLoaded = true;

    internal static void GoToMenu(object splash) => splash.GetType().GetMethod("GoToMenu",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.Invoke(splash, null);

    // Taken down (destroyed, or its object deactivated, which stops the coroutine) before the end: unless the game is
    // quitting, the rest of the mods load now, in one block, and the menu is built; then the splash goes on.
    void OnDisable()
    {
        _s?.Destroy(); _s = null;
        _native = false;
        try { NativeScreen.Hide(); } catch (Exception e) { Startup.Fail("hiding the native loading screen", e); }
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
        if (_native)
        {
            if (!_p.ForceDetails) open = _details = NativeScreen.DetailsOpen;
            _t = open ? 1f : 0f; // what is clicked and scrolled here; NativeScreen plays the motion
        }
        else _t = Step(_t, open, dt, _client.Time(Open));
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
            else if (e.keyCode == KeyCode.Tab && !_p.ForceDetails) 
            {
                if (!_tabHeld && _native) NativeScreen.Tab();
                else if (!_tabHeld) _details = !_details;
                _tabHeld = true;
                e.Use();
            }
        }
        if (e.type == EventType.KeyUp && e.keyCode == KeyCode.Tab) _tabHeld = false; // a held Tab repeats KeyDown: one flip per press
        // Draw for what is seen and what is clicked or scrolled (the startup row, the details); skip the rest.
        if (_drawFailed || e.type is not (EventType.Repaint or EventType.MouseDown or EventType.MouseUp or EventType.ScrollWheel)) return;
        try
        {
            if (_native && e.type == EventType.Repaint)
            {
                _native = NativeScreen.Show(BuildScene());
                if (_native) { NativeScreen.Alpha(_alpha); return; }
                NativeScreen.Hide(); // drawn here from now on
            }
            Draw();
        }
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
        var at = LayoutAt(s, t, W, H);
        if (s.Logo.normal.background is { } logo)
            GUI.DrawTexture(at.Logo, logo, ScaleMode.StretchToFill, true, 0, A(new Color(1, 1, 1, 0.95f)), 0, 0);
        var bar = at.Bar;
        float barW = bar.width, barH = bar.height;
        var tone = Tone;
        var shown = _motion.At(Now).At;
        Fill(bar, Track, barH / 2);
        if (shown > 0.001f)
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
        foreach (var (text, rect, lit) in LineAt(DetailsOpen, at.LineY, W, s.Px(26))) GUI.Label(rect, text, lit ? _lineLit : _line);

        if (t > 0.001f)
        {
            var view = at.View;
            float detW = view.width, content = DetailsHeight(s);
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

    Color Tone => _p.Tone switch { BarTone.Ok => MenuStyles.Ok, BarTone.Warn => MenuStyles.Warn, BarTone.Bad => MenuStyles.Bad, _ => MenuStyles.Acc };

    /// <summary>Where the column's parts are with the details open by <paramref name="t"/>. Whole pixels: text between two shimmers as it moves.</summary>
    (Rect Logo, Rect Bar, float LineY, Rect View) LayoutAt(MenuStyles s, float t, float W, float H)
    {
        float mark = s.Px(Mathf.Lerp(84, 56, t)), barW = Mathf.Min(W * 0.36f, s.Px(680)), barH = s.Px(5);
        float lineH = s.Px(26), gap1 = s.Px(Mathf.Lerp(48, 28, t)), gap2 = s.Px(20), gap3 = s.Px(26);
        float detW = Mathf.Min(W * 0.52f, s.Px(620)), detH = Mathf.Min(DetailsHeight(s), H * 0.55f) * t;
        float total = mark + gap1 + barH + gap2 + lineH + (t > 0 ? gap3 * t + detH : 0);
        float y = Mathf.Round((H - total) / 2), cx = W / 2;
        var logoW = s.Logo.normal.background is { } logo ? Mathf.Round(mark * logo.width / logo.height) : 0;
        var bar = new Rect(Mathf.Round(cx - barW / 2), y + mark + gap1, barW, barH);
        var line = bar.yMax + gap2;
        return (new Rect(Mathf.Round(cx - logoW / 2), y, logoW, mark), bar, Mathf.Round(line),
            new Rect(Mathf.Round(cx - detW / 2), Mathf.Round(line + lineH + gap3 * t), detW, Mathf.Round(detH)));
    }

    /// <summary><see cref="Line"/>'s runs side by side, centred.</summary>
    List<(string Text, Rect At, bool Lit)> LineAt(bool details, float y, float W, float h)
    {
        var (before, lit, after) = Line(_p, details);
        var runs = new[] { (before, false), (lit, true), (after, false) }.Where(r => r.Item1.Length > 0)
            .Select(r => (Text: r.Item1, Lit: r.Item2, W: (r.Item2 ? _lineLit : _line).CalcSize(new GUIContent(r.Item1)).x)).ToList();
        var x = Mathf.Round((W - runs.Sum(r => r.W)) / 2);
        var placed = new List<(string, Rect, bool)>();
        foreach (var r in runs) { placed.Add((r.Text, new Rect(x, y, r.W, h), r.Lit)); x += r.W; }
        return placed;
    }

    NativeScreen.Scene? _scene; // the details go here instead of the window

    /// <summary>The whole screen for <see cref="NativeScreen"/>, with the details closed and open. At Repaint: it measures text.</summary>
    string BuildScene()
    {
        Styles();
        var s = _s!;
        float W = Screen.width, H = Screen.height, lineH = s.Px(26);
        var (c, o) = (LayoutAt(s, 0, W, H), LayoutAt(s, 1, W, H));
        using var scene = new NativeScreen.Scene(W, _client.Time(Open) * 1000f, DetailsOpen, _p.ForceDetails, (c.Bar, o.Bar), Tone, (c.View, o.View));
        void Same(Rect r, string text, GUIStyle st) => scene.Text(r, r, text, st.fontSize, st.normal.textColor, false, st.alignment != TextAnchor.UpperLeft, st.alignment == TextAnchor.MiddleCenter ? 1 : 0);

        var cs = _corner.CalcSize(new GUIContent(_p.Corner));
        var bw = _p.Branch != null ? _branch.CalcSize(new GUIContent(_p.Branch)).x : 0;
        var cr = new Rect(Mathf.Round((W - cs.x - bw) / 2), Mathf.Round(H * 0.05f), cs.x, cs.y);
        Same(cr, _p.Corner, _corner);
        if (_p.Branch != null) Same(new Rect(cr.xMax, cr.y, bw, cs.y), _p.Branch, _branch);
        scene.Logo(c.Logo, o.Logo);

        var same = Line(_p, false) == Line(_p, true);
        foreach (var details in same ? new[] { false } : new[] { false, true })
            foreach (var (text, at, lit) in LineAt(details, 0, W, lineH))
                scene.Text(new Rect(at.x, c.LineY, at.width, at.height), new Rect(at.x, o.LineY, at.width, at.height), text, _line.fontSize, (lit ? _lineLit : _line).normal.textColor,
                    ca: details ? 0 : 1, oa: details || same ? 1 : 0);

        float hy = Mathf.Round(H * 0.95f - s.Px(20)), hh = s.Px(20);
        if (_p.Phase == LoadPhase.Waiting)
        {
            var left = WaitText;
            var w = _hint.CalcSize(new GUIContent(left)).x;
            Same(new Rect(Mathf.Round((W - w) / 2), hy, w, hh), left, _hint);
        }
        else if (!_p.ForceDetails && _p.Phase != LoadPhase.Done)
        {
            var (kc, wc) = HintAt(s, false, W, hy);
            var (ko, wo) = HintAt(s, true, W, hy);
            scene.Box(kc, ko, KbdLine, s.Px(4), s.Hair);
            scene.Text(kc, ko, "Tab", _kbd.fontSize, _kbd.normal.textColor, align: 1);
            scene.Text(wc, wo, MenuText.T("details"), _hint.fontSize, _hint.normal.textColor, ca: 1, oa: 0);
            scene.Text(wc, wo, MenuText.T("hide"), _hint.fontSize, _hint.normal.textColor, ca: 0, oa: 1);
        }

        _scene = scene;
        try { DrawDetails(s, o.View.width); }
        finally { _scene = null; }
        var (ty, th) = SmoothScroll.Thumb(o.View.height, DetailsHeight(s), _scroll.y, s.Px(24));
        if (th > 0)
        {
            var thumb = new Rect(o.View.width - s.Px(10), ty, s.Px(4), th);
            scene.Box(thumb, thumb, new Color(MenuStyles.Dim.r, MenuStyles.Dim.g, MenuStyles.Dim.b, 0.45f), s.Px(2), details: true);
        }
        return scene.Json();
    }

    // The details' parts, on the window or in the scene.
    void Put(Rect r, string text, GUIStyle st, bool right = false, bool cut = false)
    {
        if (_scene == null) { GUI.Label(r, text, st); return; }
        r.y -= _scroll.y;
        _scene.Text(r, r, text, st.fontSize, st.normal.textColor, st == _sec, st.alignment != TextAnchor.UpperLeft, right ? 2 : 0, details: true, cut: cut);
    }

    void PutDot(MenuStyles s, Rect r, MenuDot d)
    {
        if (_scene == null) { GUI.DrawTexture(r, s.DotTex(d)); return; }
        r.y -= _scroll.y;
        var c = d switch { MenuDot.Ok => MenuStyles.Ok, MenuDot.Attention => MenuStyles.Warn, MenuDot.Failed => MenuStyles.Bad, MenuDot.Update => MenuStyles.Acc, _ => MenuStyles.Dim };
        _scene.Box(r, r, c, r.width / 2, d == MenuDot.Off ? s.Px(1.5f) : 0, details: true);
    }

    string WaitText => MenuText.T("continuing in {0} s · any key to continue now", Mathf.CeilToInt(Mathf.Max(0, _waitLeft)));

    /// <summary>The hint's key and word.</summary>
    (Rect Key, Rect Word) HintAt(MenuStyles s, bool details, float W, float y)
    {
        float kw = _kbd.CalcSize(new GUIContent("Tab")).x + s.Px(12), ww = _hint.CalcSize(new GUIContent(MenuText.T(details ? "hide" : "details"))).x, gap = s.Px(6), h = s.Px(20);
        float x = Mathf.Round((W - kw - gap - ww) / 2);
        return (new Rect(x, y, kw, h), new Rect(x + kw + gap, y, ww, h));
    }

    void DrawHint(MenuStyles s, float W, float H)
    {
        float y = Mathf.Round(H * 0.95f - s.Px(20));
        if (_p.Phase == LoadPhase.Waiting)
        {
            var c = new GUIContent(WaitText);
            var w = _hint.CalcSize(c).x;
            GUI.Label(new Rect(Mathf.Round((W - w) / 2), y, w, s.Px(20)), c, _hint);
            return;
        }
        if (_p.ForceDetails || _p.Phase == LoadPhase.Done) return;
        var (key, word) = HintAt(s, _details, W, y);
        GUI.DrawTexture(key, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0, A(KbdLine), s.Hair, s.Px(4));
        GUI.Label(key, "Tab", _kbd);
        GUI.Label(word, MenuText.T(_details ? "hide" : "details"), _hint);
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

        void Section(string text) { Put(new Rect(0, y + s.Px(10), w, s.Px(14)), text, _sec); y += SecH(s); }
        void Row(MenuDot d, string name, string? version, string right, GUIStyle rightStyle)
        {
            float rh = RowH(s);
            PutDot(s, new Rect(0, y + Mathf.Round((rh - dot) / 2), dot, dot), d);
            var nc = new GUIContent(name);
            var nw = _row.CalcSize(nc).x;
            Put(new Rect(ind, y, nw, rh), name, _row);
            if (version != null) Put(new Rect(ind + nw + s.Px(8), y, w, rh), version, _rowDim);
            var rc = new GUIContent(right);
            var rw = rightStyle.CalcSize(rc).x;
            Put(new Rect(w - rw, y, rw, rh), right, rightStyle, right: true);
            y += rh;
        }
        void Sub(string text, GUIStyle st, string? right = null)
        {
            Put(new Rect(ind, y, w - ind - s.Px(70), SubH(s)), text, st, cut: true);
            if (right != null) { var rc = new GUIContent(right); var rw = _small.CalcSize(rc).x; Put(new Rect(w - rw, y, rw, SubH(s)), right, _small, right: true); }
            y += SubH(s);
        }

        Section(MenuText.T("GAME"));
        var gameRow = new Rect(0, y, w, RowH(s));
        Row(g.HadError ? MenuDot.Failed : MenuDot.Ok, MenuText.T("Startup"), null,
            MenuText.T("{0} steps · {1} s", g.Count, g.Total.ToString("0.00", CultureInfo.InvariantCulture)), _rowDim);
        if (_scene == null && GUI.Button(gameRow, GUIContent.none, GUIStyle.none)) _gameOpen = !_gameOpen;
        if (_gameOpen)
            foreach (var st in g.Steps)
                Sub(st.Line, st.Error ? _whyBad ??= Colored(_why, MenuStyles.Bad) : _small, $"{st.Took * 1000:0} ms");

        var n = _p.Planned.Count;
        Section(MenuText.T("MODS · {0} OF {1}", _p.Outcomes.Count, n));
        if (n == 0) { Put(new Rect(0, y, w, RowH(s)), MenuText.T("No mods"), _rowDim); return; }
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
    static string FirstLine(string text) { var k = text.IndexOf('\n'); return k < 0 ? text : text.Substring(0, k).TrimEnd(new[] { '\r' }); }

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
