using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Celestine;

internal sealed class CelestineSettings
{
    [Keybind("Menu key")] public KeyCode menuKey = KeyCode.F10;
    // Held with menuKey, saved as EventModifiers bits (Shift 1, Control 2, Alt 4, Command 8): the store saves attributed fields only.
    [Slider("Menu key modifiers", 0, 15, 1)] public int menuModBits = (int)EventModifiers.Control;
    public EventModifiers menuMods { get => (EventModifiers)menuModBits; set => menuModBits = (int)value; }
    // Where the window was left this run, in 1080p pixels (scaled with the screen); -1 means centred. Not stored (no
    // attribute), so each game start opens the menu centred.
    public float windowX = -1, windowY = -1;
    // Its size, kept across runs; a width of -1 means the default size.
    [Slider("Window width", -1, 100000, 1)] public float windowW = -1;
    [Slider("Window height", -1, 100000, 1)] public float windowH = -1;
    [Slider("Mod list width", 1, 100000, 1)] public float sidebarW = 220;
    // Logs a mod page's record (PageRecord.Format) each time the page changes; the mod pages' test fixtures come from it.
    [Toggle("Log mod page records")] public bool debugPageRecord;
    // The menu's size, 1 being MenuBehaviour.FullSize; the overview's slider sets it, in steps of 5%.
    // Was "menuSize", counted from the screen's own scale: its 1.25 is today's 1.
    [Slider("Menu size", 0.6f, 1.6f, 0.05f)] public float uiSize = 1f;
    // 0 the game's language, 1 English, 2 Korean, 3 Simplified Chinese (MenuText.Resolve).
    [Slider("Language", 0, 3, 1)] public int language;
}

/// <summary>
/// The Ctrl+F10 menu: a window you can drag by its bar and resize from its corner, the mods listed on the left and the
/// chosen one's settings on the right. Pure IMGUI with its own styles (<see cref="MenuStyles"/>); while it is open the
/// game gets no input (<see cref="InputBlock"/>).
/// It draws itself once offscreen right after startup, during the splash, so the first open does not pay for
/// JIT-compiling the IMGUI paths, building textures and rasterising glyphs.
/// </summary>
public sealed class MenuBehaviour : MonoBehaviour
{
    static readonly char[] Newlines = { '\r', '\n' };
    static readonly string[] StateNames = Enum.GetNames(typeof(ModState)); // Loaded, Failed, ... as Celestine Client's tags read
    static GUIContent? _close, _fieldOn, _fieldOff;

    enum Drag { None, Move, Resize, Split }
    [Flags] enum Edge { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }
    const string OverviewId = "\0overview"; // the Overview row's id: no mod id has a NUL in it

    IReadOnlyList<MenuRow> _rows = Array.Empty<MenuRow>();
    ILog _log = null!;
    SettingsStore? _store;
    GamePaths? _paths;
    OwnMenuKeys? _ownKeys;
    Behaviour? _openOwn;
    MenuRow? _openPrism; // the Prism mod whose Open was clicked; opened in the next Update
    MenuRow[] _prism = Array.Empty<MenuRow>(); // the Prism mods, for the overview
    MenuRow[] _attention = Array.Empty<MenuRow>(); // mods that didn't load, for the overview
    string _versions = "", _counts = "";
    int _countsOff = -1; // the off count _counts was built for
    CelestineSettings _cfg = new();
    ClientSettings _client = new(); // read again at each open: Celestine Client may have changed it meanwhile
    bool _visible, _warmup, _openLogged, _pageHooks, _openLater;

    internal static MenuBehaviour? Current { get; private set; }

    /// <summary>The offscreen first draw has not run yet: the loading screen waits for it.</summary>
    internal bool WarmingUp => _warmup;
    string? _pageRow; // the mod whose page record was last taken, in which frame, and that record (from a Layout pass)
    int _pageFrame;
    IReadOnlyList<PageItem> _pageRecord = Array.Empty<PageItem>();
    readonly Dictionary<string, (ModPage Page, Action Draw)> _pages = new(); // per mod with a custom section, for the session
    readonly SmoothScroll _listScroll = new(), _paneScroll = new();
    string? _selected;
    Rect _rect; // screen pixels; empty until first drawn
    Drag _drag;
    Vector2 _grab; // pointer offset from the window's corner while dragging; the pointer's start while resizing
    Edge _edges; // which sides a resize moves
    Rect _from; // the window when a resize started
    float _barH, _paneFree, _paneRight, _paneH; // measured on Repaint: the bar (the drag handle), and the pane's empty height under its content
    (string Row, string Field)? _capturing;
    readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    readonly MenuErrors _errors = new();
    Diagnosis? _diagnosis;
    ModSession? _session; // null in tests and when the session failed to start: no Reload buttons
    readonly Dictionary<string, ReloadState?> _reload = new(); // per mod the pane drew, until the next reload
    string? _reloadPending; // the mod whose Reload was clicked; reloaded at the next Layout event
    (string Id, bool On)? _switchPending; // the mod whose switch was flipped; switched at the next Layout event
    bool _switchFromCard; // _switchPending came from the notice card
    float _clientAt; // when the off list is next looked at for Celestine Client's switches
    (string Id, string? Line)? _also; // the selected mod's "Also turns off/on" line
    int _restarts; // how many switches wait for the restart, as of the last Refresh
    bool _restartPress, _restartCancel, _restartAsk; // Restart or Cancel clicked (acted on at the next Layout); the level editor's question up
    string? _restartError;
    readonly Dictionary<SettingField, string[]> _options = new();
    readonly Dictionary<SettingField, GUIContent> _labels = new();
    readonly Dictionary<SettingField, (string Text, Color For)> _hex = new(); // a Color field's hex text, and the value it was last in step with
    MenuStyles? _s;
    readonly Stopwatch _drawTime = new(); // draw work only, for the warm-up and first-open log lines
    string _summary = "", _hint = "";
    static readonly Vector2 MinSize = new(560, 360), DefaultSize = new(1000, 660); // 1080p pixels
    const float SidebarMin = 160, PaneMin = 320; // 1080p pixels

    /// <param name="session">Reloads mods in place; its <see cref="ModSession.Rows"/> is used when given.</param>
    internal void Init(IReadOnlyList<MenuRow> rows, SettingsStore store, ILog log, GamePaths? paths = null, string? gameVersion = null, ModSession? session = null, Diagnosis? diagnosis = null)
    {
        Current = this;
        _diagnosis = diagnosis;
        _session = session;
        _rows = session?.Rows ?? rows; _log = log; _store = store; _paths = paths;
        if (paths != null) _ownKeys = new OwnMenuKeys(Path.Combine(paths.SettingsDir, "own-menu-keys.txt"));
        if (paths != null) MenuStyles.LoadFonts(Path.Combine(paths.LoaderDir, "Fonts"), log);
        _selected = OverviewId; // the menu opens on the overview
        _gameVersion = gameVersion;
        try { _cfg = store.LoadOrCreate<CelestineSettings>("celestine"); }
        catch (Exception e) { log.Error("menu: could not load celestine settings", e); }
        ReadClient();
        Relang();
        _warmup = true;
        useGUILayout = true; // one Layout+Repaint for the warm-up, then only while open
    }

    void ReadClient()
    {
        try { _client = ClientSettings.Read(_log, _paths?.SettingsDir); }
        catch (Exception e) { _log.Error("menu: could not read the client's settings", e); }
    }

    static readonly string Version = "v" + LoaderInfo.Version.ToString();
    string? _gameVersion;
    MenuLang? _lang;
    bool _overviewNext; // the logo was clicked: the overview opens at the next Layout
    bool _relang; // the language may have changed (opened, or picked): checked at the next Layout, so a frame's passes match

    // The setting over the game's language; on a change, the cached text rebuilds. Chinese draws in SUIT: Unity falls back
    // to a system font for its characters (drawing in a system font itself repeated one string over every label).
    void Relang()
    {
        _relang = false;
        _gameLanguage = MenuText.GameLanguage();
        var lang = MenuText.Resolve(_cfg.language, _gameLanguage);
        if (lang == _lang) return;
        _lang = lang;
        MenuText.Current = lang;
        _close = _fieldOn = _fieldOff = null; _langNames = null;
        _problemViews.Clear(); _failKind.Clear(); _updateC = _turnOffC = _detailsC = _notifyC = _problemsC = null;
        _reload.Clear();
        _versions = $"{LoaderInfo.Name} {LoaderInfo.Version.ToString()} · ADOFAI {_gameVersion ?? MenuText.T("unknown")}";
        _hint = MenuText.T("{0} to toggle", MenuKeys.Name(_cfg.menuKey, _cfg.menuMods));
        Refresh();
    }

    // What the header, the overview and the restart bar show from the rows' states; again after a reload or switch changes them.
    void Refresh()
    {
        // A mod switched off needs nothing from the player, and one off through its own toggle is not counted as loaded.
        _attention = _rows.Where(r => r.State != ModState.Loaded && !r.Off).ToArray();
        _prism = _rows.Where(r => r.Prism != null).OrderBy(r => r.Prism!.Crystal).ToArray();
        var loaded = _rows.Count(r => r.State == ModState.Loaded && !r.Off);
        _summary = _rows.Count == 0 ? MenuText.T("No mods") : MenuText.T("{0} of {1} loaded", loaded, _rows.Count);
        _countsOff = -1;
        _restarts = _session?.NeedsRestart.Count ?? 0;
        _also = null; // what a switch takes along may have changed
    }

    /// <summary>
    /// The Reload clicked last frame, run at a Layout event so the frame's passes all draw the new rows. Pending edits
    /// are saved first, into the old copy, whose teardown saves them for the new one. The pane keeps the mod selected.
    /// </summary>
    void RunReload()
    {
        var id = _reloadPending!;
        _reloadPending = null;
        FlushDirty();
        ReloadOutcome outcome;
        try { outcome = _session!.Reload(id); }
        catch (Exception e) { _log.Error($"menu: reloading {id} failed", e); return; }
        _updates = null; _problemViews.Clear(); _failKind.Clear(); // Celestine Client may have rewritten updates.json since
        Changed(new HashSet<string>(outcome.Mods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The switch flipped last frame, at a Layout event as Reload is: switching live unloads or starts mods, replacing their rows.</summary>
    void RunSwitch()
    {
        var (id, on) = _switchPending!.Value;
        _switchPending = null;
        var fromCard = _switchFromCard;
        _switchFromCard = false;
        SwitchNow(id, on, fromCard);
    }

    void SwitchNow(string id, bool on, bool fromCard)
    {
        FlushDirty();
        var before = _rows.ToArray();
        SwitchPreview? done = null;
        try { done = _session!.Switch(id, on); }
        catch (Exception e) { _log.Error($"menu: switching {id} {(on ? "on" : "off")} failed", e); }
        Changed(new HashSet<string>(before.Where((r, i) => !ReferenceEquals(r, _rows[i])).Select(r => r.Id), StringComparer.OrdinalIgnoreCase));
        // The card's switch waits for the restart: open the menu, whose restart bar says so, or the click shows nothing.
        if (fromCard && done is { Live: false } && !_visible) Toggle();
    }

    // After a reload or switch replaced the rows of <ids>: what was kept for their old copies goes.
    void Changed(ISet<string> ids)
    {
        _reload.Clear(); // other mods' answers may have changed too
        foreach (var r in ids)
        {
            _pages.Remove(r); // its Draw is the old row's: it would keep drawing the old copy's GUI
            _errors.Forget(r);
        }
        if (_capturing is { } c && ids.Contains(c.Row)) _capturing = null;
        // The old UMM copies had OnShowGUI; the new ones get it too, so closing the menu sends them OnHideGUI/OnSaveGUI as a pair.
        if (_visible) MenuModel.Notify(_rows.Where(r => ids.Contains(r.Id)).ToList(), true, (row, ex) => Fail(row, "OnShowGUI", ex));
        Refresh();
    }

    /// <summary>
    /// Restart or Cancel clicked last frame. In the level editor the first Restart asks, since quitting skips the
    /// editor's own unsaved-level prompt. Restart saves pending edits; the quit path saves the rest.
    /// </summary>
    void RunRestart()
    {
        var press = _restartPress;
        _restartPress = _restartCancel = false;
        if (!press) { _restartAsk = false; return; }
        if (!_restartAsk && SceneManager.GetActiveScene().name == "scnEditor") { _restartAsk = true; return; }
        _restartAsk = false;
        FlushDirty();
        try { _restartError = Relaunch.Restart(_paths!); }
        catch (Exception e) { _restartError = e.Message; }
        if (_restartError != null) _log.Error("menu: couldn't restart: " + _restartError);
        else _log.Info("menu: restarting for " + string.Join(", ", _session!.NeedsRestart));
    }

    // ---- frame ----
    void OnGUI()
    {
        var e = Event.current;
        var repaint = e.type == EventType.Repaint;
        // An open dropdown's list is over everything: it sees input first and paints last.
        if (!repaint && _s != null) { Dropdown.Input(_s, e); if (e.type == EventType.Used) return; }
        // The notice card works with the menu open or closed. Its buttons see input before the window beneath; it paints after.
        if (!repaint)
        {
            DrawNotice(e);
            if (e.type == EventType.Used) return;
        }
        DrawGui();
        if (repaint) { DrawNotice(e); if (_s != null) Dropdown.Paint(_s, _client.animationMs / 1000f); }
    }

    void DrawGui()
    {
        var e = Event.current;
        var type = e.type; // controls Use() the event, so read it first
        if (type == EventType.Layout)
        {
            if (_reloadPending != null) RunReload();
            if (_switchPending != null) RunSwitch();
            if (_restartPress || _restartCancel) RunRestart();
            _errors.AtLayout();
        }

        // The hotkey wins over a capture in progress (Toggle cancels it), except while capturing the menu key itself.
        var menuKeyCapture = _capturing is { } mc && mc.Row == OverviewId;
        if (type == EventType.KeyDown && !menuKeyCapture && MenuKeys.Fires(e.keyCode, e.modifiers, _cfg.menuKey, _cfg.menuMods, typing: _visible && GUIUtility.keyboardControl != 0)) { Toggle(); e.Use(); return; }
        if (_capturing != null && type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape) { _capturing = null; e.Use(); return; }
            if (MenuKeys.IsCapturable(e.keyCode)) CaptureKey(e.keyCode, e.modifiers);
            e.Use(); return; // modifiers and None: keep waiting for a real key
        }
        // "Open on startup", once the loading screen is gone; on Layout, so the repaint after it has its layout.
        // A menu already opened with the hotkey stays open.
        if (_openLater && !LoadingScreen.Up && type == EventType.Layout) { _openLater = false; if (!_visible) Toggle(); }
        var closing = !_visible && _slide > 0;
        // The warm-up and a window sliding out are drawn only: they never handle input.
        if (!_visible && !((_warmup || closing) && (type == EventType.Layout || type == EventType.Repaint))) return;

        var timed = _visible ? !_openLogged : _warmup;
        // Edges before drawing, so a control along the border never takes the press; the corner grip after (see MoveOrResize).
        if (_visible && _s != null && type == EventType.MouseDown && e.button == 0 && EdgesAt(_s, e.mousePosition) is var ed and not Edge.None)
            StartResize(ed, e);
        if (timed) _drawTime.Start();
        var typing = _visible && type == EventType.KeyDown && e.character >= ' ' ? _s : null;
        typing?.TypingFont(true);
        if (type == EventType.Repaint) Cursors.Begin();
        var keepMatrix = GUI.matrix; var keepColor = GUI.color;
        if ((_visible || closing) && _slide < 1)
        {
            // Ease out both ways: fast at first, settling at the end.
            var k = _visible ? 1f - Mathf.Pow(1f - _slide, 3f) : Mathf.Pow(_slide, 3f);
            GUI.matrix = Matrix4x4.Translate(new Vector3(0, Mathf.Round((1f - k) * Screen.height * 0.04f), 0)) * keepMatrix;
            GUI.color = new Color(keepColor.r, keepColor.g, keepColor.b, keepColor.a * k);
        }
        try { DrawMenu(offscreen: !_visible && !closing); }
        // A mod's page may leave the pass (ExitGUI): a window drag still ends on its mouse-up.
        catch (ExitGUIException) { if (_visible && e.rawType == EventType.MouseUp) MoveOrResize(e); throw; }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            _log.Error("menu: drawing failed; closing the menu", ex);
            var shown = _visible || _hidePending;
            _visible = _warmup = false; _slide = 0; useGUILayout = false; InputBlock.On = false;
            if (shown) { FlushDirty(); NotifyHidden(); } // mods save in OnSaveGUI, as when it is closed by hand
            return;
        }
        finally { GUI.matrix = keepMatrix; GUI.color = keepColor; typing?.TypingFont(false); if (timed) _drawTime.Stop(); }
        if (_visible) MoveOrResize(e);
        if (type == EventType.Repaint && (_visible || !_warmup)) { if (_visible) WindowCursor(_s!, e.mousePosition); Cursors.Apply(_visible); }

        if (timed && type == EventType.Repaint) LogDrawTime();
        if (_visible && (type == EventType.MouseUp || type == EventType.KeyUp)) FlushDirty();
    }

    void LogDrawTime()
    {
        var ms = _drawTime.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture);
        if (_visible) { _openLogged = true; _log.Info($"menu: first open drawn in {ms} ms"); }
        else
        {
            _warmup = false; useGUILayout = false; _log.Info($"menu: warmed up in {ms} ms");
            // Patching IMGUI for mod pages takes a moment: during the splash, not on the first mod page opened.
            if (!_pageHooks) InstallPageHooks();
            // Deferred past the loading screen: the open waits for a Layout event, which Unity sends only with useGUILayout on.
            if (_client.openOnStart) { if (LoadingScreen.Up) { _openLater = true; useGUILayout = true; } else Toggle(); }
        }
        _drawTime.Reset();
    }

    // The window slides up into place as it opens and back down as it closes, fading with it.
    const float SlideIn = 0.22f, SlideOut = 0.16f;
    float _slide; // 0 hidden .. 1 in place

    void Toggle()
    {
        _visible = !_visible;
        useGUILayout = _visible || _warmup || _slide > 0; // a closing window still draws while it slides out
        _capturing = null; _drag = Drag.None;
        InputBlock.On = _visible;
        if (!_visible) { FlushDirty(); _hidePending = true; return; } // mods' pages still draw while it slides out: hidden after
        ReadClient();
        _relang = true; // the game's language may have changed while it was closed
        _also = null;
        if (_hidePending) _hidePending = false; // reopened mid-slide: never hidden, so not shown again
        else MenuModel.Notify(_rows, true, (row, ex) => Fail(row, "OnShowGUI", ex));
    }

    bool _hidePending;

    void NotifyHidden()
    {
        _hidePending = false;
        MenuModel.Notify(_rows, false, (row, ex) => Fail(row, "OnHideGUI/OnSaveGUI", ex));
    }

    /// <summary>On quit: saves pending changes, and closes the menu if open so UMM mods get OnHideGUI and OnSaveGUI.</summary>
    internal void FlushOnQuit()
    {
        if (_visible) Toggle();
        else FlushDirty();
        if (_hidePending) NotifyHidden();
    }

    internal void FlushDirty()
    {
        if (_dirty.Count == 0) return;
        MenuSave.Flush(_dirty.ToArray(), _rows, _log, (row, ex) => Fail(row, "OnSettingsChanged", ex));
        _dirty.Clear();
    }

    void Fail(MenuRow row, string what, Exception ex)
    {
        if (ex is ExitGUIException) throw ex;
        ex = LoadedMod.Unwrap(ex);
        if (_errors.Failed(row.Id)) _log.Error($"menu: {what} of {row.Id} failed (further errors counted; hidden if it keeps failing)", ex);
    }

    void Update()
    {
        _diagnosis?.Pump();
        if (_session != null && Time.unscaledTime >= _clientAt)
        {
            _clientAt = Time.unscaledTime + 1;
            FollowClient();
        }
        // A switch the notice card started with the menu closed: no Layout event comes then (useGUILayout is off), so here.
        if (_switchPending != null && !useGUILayout) RunSwitch();
        if (_slide > 0 || _visible)
        {
            _slide = _client.animationMs <= 0 ? (_visible ? 1f : 0f) : Mathf.MoveTowards(_slide, _visible ? 1f : 0f, Time.unscaledDeltaTime / _client.Time(_visible ? SlideIn : SlideOut));
            if (_slide <= 0 && !_visible) { useGUILayout = _warmup; if (_hidePending) NotifyHidden(); }
        }
        // A mod's own menu opened from its page: shown, and this menu closed so it takes the input.
        if (_openOwn != null)
        {
            try { OwnMenuKeys.Show(_openOwn); if (_visible) Toggle(); }
            catch (Exception e) { _log.Error("menu: could not open a mod's own menu", e); }
            _openOwn = null;
        }
        if (_openPrism is { } prism) { _openPrism = null; OpenPrism(prism); }
        try { _ownKeys?.Tick(_ownMenuMods ??= OwnMenuMods); }
        catch (Exception e) { _log.Error("menu: watching for mods' own menu keys failed; stopped", e); _ownKeys = null; }
    }

    /// <summary>
    /// Celestine Client switches mods while the game runs by editing the off list (only those switches.json says flip
    /// live): each change is switched here as the menu's own switch would, then switches.json is brought up to date.
    /// </summary>
    void FollowClient()
    {
        try
        {
            foreach (var (id, on) in _session!.OutsideSwitches())
            {
                if (_session.IsOn(id) == on) continue; // switched already, along with an earlier one
                _log.Info($"menu: Celestine Client switches {id} {(on ? "on" : "off")}");
                SwitchNow(id, on, false);
            }
            _session.WriteSwitches();
        }
        catch (Exception e) { _log.Error("menu: following Celestine Client's switches failed; stopped", e); _clientAt = float.PositiveInfinity; }
    }

    static Assembly? AssemblyOf(MenuRow r) => r.Foreign?.Assembly ?? r.Mod?.Instance.GetType().Assembly;

    // A Prism mod's own menu, and this one closed so it takes the input; a mod without a menu to open shows its page here.
    void OpenPrism(MenuRow row)
    {
        try
        {
            var open = AssemblyOf(row) is { } a ? row.Prism!.Opener(OwnMenuKeys.AssembliesOf(a)) : null;
            if (open == null && _ownKeys?.MenuOf(row.Id) is { } canvas) open = () => OwnMenuKeys.Show(canvas);
            if (open != null) { open(); if (_visible) Toggle(); return; }
        }
        catch (Exception e) { _log.Error($"menu: could not open {row.Id}'s own menu", LoadedMod.Unwrap(e)); }
        if (_s != null) Select(_s, row.Id);
    }

    Func<IReadOnlyDictionary<Assembly, string>>? _ownMenuMods; // kept: a new delegate every frame is garbage

    IReadOnlyDictionary<Assembly, string> OwnMenuMods()
    {
        var d = new Dictionary<Assembly, string>();
        foreach (var r in _session?.Rows ?? _rows)
            if (AssemblyOf(r) is { } a) d[a] = r.Id;
        return d;
    }

    void OnDestroy() { _s?.Destroy(); InputBlock.On = false; Cursors.Apply(false); }

    // ---- window: drag by the bar, resize from the corner (after drawing, so the bar's Close button wins its clicks) ----
    void MoveOrResize(Event e)
    {
        var s = _s!;
        var m = e.mousePosition;
        if (e.type == EventType.MouseDown && e.button == 0)
        {
            var grip = new Rect(_rect.xMax - s.Grip * 1.5f, _rect.yMax - s.Grip * 1.5f, s.Grip * 1.5f, s.Grip * 1.5f);
            // The divider: a few pixels either side of the list's right edge, below the bar.
            var edge = _rect.x + SidebarPx(s);
            var split = new Rect(edge - s.Px(4), _rect.y + _barH, s.Px(8), _rect.height - _barH);
            if (grip.Contains(m)) StartResize(Edge.Right | Edge.Bottom, e);
            else if (split.Contains(m)) { _drag = Drag.Split; _grab = new Vector2(_cfg.sidebarW * s.Scale - m.x, 0); e.Use(); }
            else if (new Rect(_rect.x, _rect.y, _rect.width, _barH).Contains(m)) { _drag = Drag.Move; _grab = _rect.position - m; e.Use(); }
        }
        else if (e.type == EventType.MouseDrag && _drag != Drag.None)
        {
            if (_drag == Drag.Move) _rect.position = m + _grab;
            else if (_drag == Drag.Split) _cfg.sidebarW = (m.x + _grab.x) / s.Scale;
            else
            {
                // The opposite sides stay put; a side stops where the window would get under its minimum size.
                var d = m - _grab;
                var min = MinSize * s.Scale;
                var r = _from;
                if ((_edges & Edge.Left) != 0) r.xMin = Mathf.Min(_from.xMin + d.x, _from.xMax - min.x);
                if ((_edges & Edge.Right) != 0) r.xMax = Mathf.Max(_from.xMax + d.x, _from.xMin + min.x);
                if ((_edges & Edge.Top) != 0) r.yMin = Mathf.Min(_from.yMin + d.y, _from.yMax - min.y);
                if ((_edges & Edge.Bottom) != 0) r.yMax = Mathf.Max(_from.yMax + d.y, _from.yMin + min.y);
                _rect = r;
            }
            _rect = Clamped(s);
            e.Use();
        }
        else if (e.rawType == EventType.MouseUp && _drag != Drag.None)
        {
            _drag = Drag.None;
            _cfg.windowX = _rect.x / s.Scale; _cfg.windowY = _rect.y / s.Scale;
            _cfg.windowW = _rect.width / s.Scale; _cfg.windowH = _rect.height / s.Scale;
            _cfg.sidebarW = SidebarPx(s) / s.Scale; // saved as it shows, after the window's own limits
            try { _store?.Save("celestine", _cfg); } catch (Exception ex) { _log.Error("menu: could not save the window's place", ex); }
            e.Use();
        }
    }

    // Over the edges, the corner grip and the divider, or while dragging them: their resize arrows, over any control.
    void WindowCursor(MenuStyles s, Vector2 m)
    {
        var edges = _drag == Drag.Resize ? _edges : _drag == Drag.None ? EdgesAt(s, m) : Edge.None;
        var grip = new Rect(_rect.xMax - s.Grip * 1.5f, _rect.yMax - s.Grip * 1.5f, s.Grip * 1.5f, s.Grip * 1.5f);
        if (_drag == Drag.None && grip.Contains(m)) edges = Edge.Right | Edge.Bottom;
        var split = new Rect(_rect.x + SidebarPx(s) - s.Px(4), _rect.y + _barH, s.Px(8), _rect.height - _barH);
        if (_drag == Drag.Split || _drag == Drag.None && edges == Edge.None && split.Contains(m)) Cursors.Want(CursorKind.ResizeX);
        else if (edges != Edge.None)
        {
            bool x = (edges & (Edge.Left | Edge.Right)) != 0, y = (edges & (Edge.Top | Edge.Bottom)) != 0;
            bool nwse = edges is (Edge.Left | Edge.Top) or (Edge.Right | Edge.Bottom);
            Cursors.Want(x && y ? (nwse ? CursorKind.ResizeNwSe : CursorKind.ResizeNeSw) : x ? CursorKind.ResizeX : CursorKind.ResizeY);
        }
    }

    // A band just inside each side of the window; a press there resizes from that side (two at a corner).
    Edge EdgesAt(MenuStyles s, Vector2 m)
    {
        if (!_rect.Contains(m)) return Edge.None;
        var b = s.Px(10);
        var e = Edge.None;
        // Narrower on the right, where the pane's scrollbar is (SmoothScroll.Strip).
        if (m.x < _rect.xMin + b) e |= Edge.Left; else if (m.x > _rect.xMax - s.Px(5)) e |= Edge.Right;
        if (m.y < _rect.yMin + b) e |= Edge.Top; else if (m.y > _rect.yMax - b) e |= Edge.Bottom;
        return e;
    }

    void StartResize(Edge edges, Event e) { _drag = Drag.Resize; _edges = edges; _from = _rect; _grab = e.mousePosition; e.Use(); }

    float SidebarPx(MenuStyles s) => MenuWindow.Sidebar(_cfg.sidebarW * s.Scale, _rect.width, s.Px(SidebarMin), s.Px(PaneMin));

    Rect Clamped(MenuStyles s) => MenuWindow.Clamp(_rect, new Vector2(Screen.width, Screen.height), MinSize * s.Scale);

    void PlaceWindow(MenuStyles s)
    {
        if (_rect.width <= 0)
        {
            var size = _cfg.windowW > 0 ? new Vector2(_cfg.windowW, _cfg.windowH) * s.Scale : DefaultSize * s.Scale;
            var pos = _cfg.windowX >= 0 ? new Vector2(_cfg.windowX, _cfg.windowY) * s.Scale
                : new Vector2((Screen.width - size.x) / 2f, (Screen.height - size.y) / 2f);
            _rect = new Rect(pos, size);
        }
        _rect = Clamped(s); // also after the game window shrinks
    }

    // ---- layout (Celestine Client's window: a bar; the mods on the left, the chosen one's pane on the right; a footer) ----
    void DrawMenu(bool offscreen)
    {
        if (_relang && Event.current.type == EventType.Layout) Relang();
        if (_overviewNext && Event.current.type == EventType.Layout && _s != null) { _overviewNext = false; Select(_s, OverviewId); }
        if (Event.current.type == EventType.Repaint) GUI.tooltip = ""; // IMGUI sets it only over a control and never clears it
        var scale = MenuStyles.ScaleFor(Screen.height) * FullSize * Mathf.Clamp(_cfg.uiSize, 0.6f, 1.6f);
        if (_s == null || _s.Scale != scale) { _s?.Destroy(); _s = new MenuStyles(scale); _rect = default; }
        var s = _s;
        _close ??= new GUIContent(MenuText.T("Close"));
        _fieldOn ??= new GUIContent(MenuText.T("On")); _fieldOff ??= new GUIContent(MenuText.T("Off"));

        PlaceWindow(s);
        var area = offscreen ? new Rect(-_rect.width - 1000f, 0, _rect.width, _rect.height) : _rect;
        float listW = SidebarPx(s);

        GUILayout.BeginArea(area);
        try
        {
            GUILayout.BeginVertical(s.Window, GUILayout.Height(area.height));
            try
            {
                DrawHeader(s);
                if (Event.current.type == EventType.Repaint) _barH = GUILayoutUtility.GetLastRect().yMax;
                DrawRestart(s);
                GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
                try
                {
                    GUILayout.BeginVertical(s.Side, GUILayout.Width(listW), GUILayout.ExpandHeight(true));
                    try
                    {
                        _listScroll.Before(s);
                        _listScroll.Got(GUILayout.BeginScrollView(_listScroll.Pos, false, false, GUIStyle.none, GUIStyle.none, GUIStyle.none));
                        float listH = 0;
                        try
                        {
                            if (_rows.Count == 0) GUILayout.Label(MenuText.T("Put mods in the game's Mods folder, each with a mod.json."), s.Note);
                            else
                            {
                                GUILayout.BeginVertical(s.List);
                                try { foreach (var row in _rows) if (row.Prism == null) DrawRow(s, row); }
                                finally { GUILayout.EndVertical(); }
                            }
                            if (Event.current.type == EventType.Repaint) listH = GUILayoutUtility.GetLastRect().yMax;
                            _listScroll.Wheel(s.Px(24));
                        }
                        finally { GUILayout.EndScrollView(); }
                        if (Event.current.type == EventType.Repaint) _listScroll.Measured(s, GUILayoutUtility.GetLastRect(), listH);
                    }
                    finally { GUILayout.EndVertical(); }
                    if (Event.current.type == EventType.Repaint)
                    {
                        // A faint line between the list and the pane, stopping short of both ends.
                        var side = GUILayoutUtility.GetLastRect();
                        float inset = s.Px(14);
                        GUI.DrawTexture(new Rect(side.xMax, side.y + inset, s.Hair, side.height - 2 * inset), s.Divider);
                    }

                    float contentH = 0;
                    _paneScroll.Before(s);
                    _paneScroll.Got(GUILayout.BeginScrollView(_paneScroll.Pos, false, false, GUIStyle.none, GUIStyle.none, GUIStyle.none));
                    try
                    {
                        // Bound the pane to the visible scroll view, even if a mod requests wider controls.
                        float paneWidth = Mathf.Max(1f, area.width - s.Window.padding.horizontal - listW);
                        GUILayout.BeginVertical(s.Pane, GUILayout.Width(paneWidth));
                        // Another mod chosen: its pane fades in, sliding from the side of the list it lies on (ModPage.Motion).
                        if (Event.current.type == EventType.Layout && _selected != _shownSel)
                        {
                            int Index(string? id) { for (int i = 0; i < _rows.Count; i++) if (_rows[i].Id == id) return i; return -1; }
                            if (_shownSel != null) { _selAt = Time.unscaledTime; _selDir = Index(_selected) >= Index(_shownSel) ? 1 : -1; }
                            _shownSel = _selected;
                        }
                        var (selAlpha, selDy) = ModPage.Motion(Time.unscaledTime - _selAt, _client.animationMs / 1000f, _selDir, s.Px(8));
                        var paneMatrix = GUI.matrix; var paneColor = GUI.color;
                        if (selAlpha < 1 && !offscreen)
                        {
                            GUI.matrix = Matrix4x4.Translate(new Vector3(0, Mathf.Round(selDy), 0)) * paneMatrix;
                            GUI.color = new Color(paneColor.r, paneColor.g, paneColor.b, paneColor.a * selAlpha);
                        }
                        try
                        {
                            // The warm-up draws the overview and every mod's settings, so each is compiled before the first open.
                            if (offscreen || _selected == OverviewId) DrawOverview(s);
                            foreach (var row in _rows)
                                if (offscreen || row.Id == _selected) DrawPane(s, row, paneWidth - s.Pane.padding.horizontal);
                        }
                        finally { GUI.matrix = paneMatrix; GUI.color = paneColor; GUILayout.EndVertical(); }
                        if (Event.current.type == EventType.Repaint)
                        {
                            var pr = GUILayoutUtility.GetLastRect();
                            contentH = _paneH = pr.height;
                        }
                        _paneScroll.Wheel(s.Px(24));
                    }
                    finally { GUILayout.EndScrollView(); }
                    if (Event.current.type == EventType.Repaint)
                    {
                        var view = GUILayoutUtility.GetLastRect();
                        _paneFree = view.height - contentH;
                        // Where a mod's button strip wraps: the visible width, not the content's, which an overflowing row widens.
                        _paneRight = view.width - s.Pane.padding.right;
                        _paneScroll.Measured(s, view, contentH);
                    }
                }
                finally { GUILayout.EndHorizontal(); }

                _tip = GUI.tooltip; // drawn as a card by the pointer, after the window
                GUILayout.BeginHorizontal(s.Foot);
                GUILayout.Label(_hint, s.Hint);
                GUILayout.Space(s.Grip);
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndVertical(); }
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(area.width - s.Grip - s.Px(3), area.height - s.Grip - s.Px(3), s.Grip, s.Grip), s.GripTex);
        }
        finally { GUILayout.EndArea(); }
        if (!offscreen && Event.current.type == EventType.Repaint && !string.IsNullOrEmpty(_tip)) DrawCard(s, _tip!);
    }

    string? _tip;

    // The hover note below-right of the pointer, kept on screen; wraps past a third of the window's width.
    static void DrawCard(MenuStyles s, string tip)
    {
        var c = new GUIContent(tip);
        s.Card.wordWrap = false;
        var size = s.Card.CalcSize(c);
        var max = s.Px(320);
        if (size.x > max) { s.Card.wordWrap = true; size = new Vector2(max, s.Card.CalcHeight(c, max)); }
        size.x = Mathf.Ceil(size.x) + 1; // a fraction short and the last word wraps under the card
        var m = Event.current.mousePosition;
        var x = Mathf.Min(m.x + s.Px(14), Screen.width - size.x - s.Px(4));
        var y = m.y + s.Px(20);
        if (y + size.y > Screen.height - s.Px(4)) y = m.y - size.y - s.Px(8);
        GUI.Label(new Rect(Mathf.Round(x), Mathf.Round(y), size.x, size.y), c, s.Card);
    }

    void DrawHeader(MenuStyles s)
    {
        GUILayout.BeginHorizontal(s.Bar);
        // The logo opens the overview and Celestine's settings.
        GUILayout.BeginHorizontal(GUILayout.ExpandWidth(false));
        if (s.Logo.normal.background != null) { GUILayout.Label(GUIContent.none, s.Logo, GUILayout.ExpandWidth(false)); GUILayout.Space(s.Px(4)); }
        else GUILayout.Label("Celestine", s.Title, GUILayout.ExpandWidth(false));
        GUILayout.Label(Version, s.TitleVersion, GUILayout.ExpandWidth(false));
        GUILayout.EndHorizontal();
        LogoClick(s);
        GUILayout.FlexibleSpace();
        GUILayout.Label(_summary, s.Summary, GUILayout.ExpandWidth(false));
        if (GUILayout.Button(_close, s.Button, GUILayout.ExpandWidth(false))) Toggle();
        GUILayout.EndHorizontal();
    }

    // Above the list while switches wait for the restart. Its text and lines change only at a Layout event (Refresh, RunRestart).
    void DrawRestart(MenuStyles s)
    {
        if (_restarts == 0 || _paths == null) return;
        GUILayout.BeginVertical(s.Foot);
        GUILayout.BeginHorizontal();
        GUILayout.Label(_restartAsk ? MenuText.T("Restart the game? Unsaved level changes are lost.")
            : MenuText.T(_restarts == 1 ? "{0} change needs a restart" : "{0} changes need a restart", _restarts), s.Label, GUILayout.ExpandWidth(false));
        if (GUILayout.Button(MenuText.T("Restart"), s.Primary, GUILayout.ExpandWidth(false))) _restartPress = true;
        if (_restartAsk && GUILayout.Button(MenuText.T("Cancel"), s.Button, GUILayout.ExpandWidth(false))) _restartCancel = true;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (_restartError != null) GUILayout.Label(MenuText.T("Couldn't restart: {0}. Restart the game yourself.", _restartError), s.Error);
        GUILayout.EndVertical();
    }

    // ---- the list: one row per mod (name and status); a click opens its pane, whose header has its switch ----
    void DrawRow(MenuStyles s, MenuRow row)
    {
        var chosen = row.Id == _selected;
        var off = row.Off;
        var rowStyle = chosen ? s.RowSel : s.Row;
        var (dot, tip) = Dot(row);
        var dotStyle = s.DotFor(dot, 0);
        GUILayout.BeginHorizontal(rowStyle);
        // Allow space for descenders in the clipped dynamic-font label without widening the sidebar.
        if (MenuStyles.UsesSystemFont) GUILayout.Label(row.Name, s.Name, GUILayout.Height(s.Px(18)));
        else GUILayout.Label(row.Name, s.Name);
        GUILayout.Space(dotStyle.fixedWidth);
        GUILayout.EndHorizontal();
        // The dot goes on the laid-out row's middle: measuring the name (lineHeight, CalcSize) reads the game skin's
        // font, not SUIT, and put it high.
        if (Event.current.type != EventType.Layout)
        {
            var r = GUILayoutUtility.GetLastRect();
            float w = dotStyle.fixedWidth, h = dotStyle.fixedHeight;
            GUI.Label(new Rect(r.xMax - rowStyle.padding.right - w, Mathf.Round(r.center.y - h / 2), w, h), new GUIContent("", dot == MenuDot.Ok ? "" : tip), dotStyle);
        }

        Selectable(s, row.Id, chosen);
    }

    /// <summary>The mod's status dot; hovering it names the status in the footer.</summary>
    void DrawDot(MenuStyles s, MenuRow row, float lineH)
    {
        var (dot, tip) = Dot(row);
        GUILayout.Label(new GUIContent("", dot == MenuDot.Ok ? "" : tip), s.DotFor(dot, lineH));
    }

    (MenuDot Dot, string Tip) Dot(MenuRow row)
    {
        int gui = _errors.Count(row.Id), problems = ProblemCount(row);
        var hint = Hint(row.Id);
        var dot = MenuModel.DotOf(row.State, row.Off, row.Error, gui + problems, hint?.Update is { } u && u != row.Version && u != row.Shown);
        return (dot, row.Off ? MenuText.T("Off") : dot == MenuDot.Update ? MenuText.T("Update {0} available in Celestine Client", hint!.Update!)
            : dot == MenuDot.Attention && gui > 0 ? MenuText.T("Its settings had an error; see celestine/Logs/latest.log")
            : dot == MenuDot.Attention && problems > 0 && row.Error == null && row.State == ModState.Loaded ? MenuText.T("Problems")
            : FirstLine(row.Error) ?? MenuText.T(StateNames[(int)row.State]));
    }

    int ProblemCount(MenuRow row) => _diagnosis?.ProblemCount(row.Id) ?? 0;

    // Celestine Client's updates.json: read on first use (the menu's first draw) and again after a reload, never per frame.
    IReadOnlyDictionary<string, UpdateHint>? _updates;
    string? _gameBuild; // Celestine Client's label for the running game, "3.4.0 r150"; "" when unknown

    UpdateHint? Hint(string id)
    {
        _updates ??= _paths == null ? new Dictionary<string, UpdateHint>() : UpdateFile.Read(_paths.UpdatesPath, m => _log.Warn(m));
        _gameBuild ??= _gameVersion != null && LoadingScreen.Release() is { } r ? $"{_gameVersion} r{r}" : "";
        return _updates.TryGetValue(id, out var h) ? UpdateFile.ForGame(h, _gameBuild) : null;
    }

    /// <summary>Makes the group just drawn open <paramref name="id"/>'s pane on a click.</summary>
    void Selectable(MenuStyles s, string id, bool chosen)
    {
        var r = GUILayoutUtility.GetLastRect();
        var e = Event.current;
        Cursors.Hover(r, CursorKind.Hand);
        // A control inside would Use() its own clicks, so a click that gets here is on the row.
        if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
        {
            // _paneFree was measured under the last pane: a mod page would size its scroll view by it for a frame.
            if (!chosen) Select(s, id);
            e.Use();
        }
    }

    void Select(MenuStyles s, string id) { _selected = id; _paneScroll.Reset(); s.SnapSwitches(); _paneFree = 0; _capturing = null; }

    Vector2? _logoPress;

    /// <summary>
    /// The logo and name just drawn open the overview on a click, and stay part of the bar's drag handle: the press is
    /// left for MoveOrResize, and only a release where it began counts as a click.
    /// </summary>
    void LogoClick(MenuStyles s)
    {
        var r = GUILayoutUtility.GetLastRect();
        var e = Event.current;
        Cursors.Hover(r, CursorKind.Hand);
        if (e.button != 0) return;
        if (e.type == EventType.MouseDown && r.Contains(e.mousePosition)) _logoPress = GUIUtility.GUIToScreenPoint(e.mousePosition);
        else if (e.type == EventType.MouseUp && _logoPress is { } p)
        {
            _logoPress = null;
            var slop = s.Px(4);
            // Measured on screen: in the window's own coordinates a drag moves the window with the mouse and never shows.
            var moved = GUIUtility.GUIToScreenPoint(e.mousePosition) - p;
            // At the next Layout: switched in this pass, the rest of it lays out the overview against the old page's layout
            // and Unity leaves the pass before the window's drag ends; used, the drag never sees its mouse-up. Either way
            // the window then followed the next click-and-move.
            if (r.Contains(e.mousePosition) && moved.sqrMagnitude <= slop * slop && _selected != OverviewId) _overviewNext = true;
        }
    }

    // ---- the overview: versions, counts, what needs attention, shortcuts, Celestine's own setting ----
    void DrawOverview(MenuStyles s)
    {
        GUILayout.Label(MenuText.T("Overview"), s.PaneTitle);
        GUILayout.Label(_versions, s.Note);
        var off = 0;
        foreach (var r in _rows) if (r.Off) off++;
        if (off != _countsOff) { _countsOff = off; _counts = MenuOverview.Counts(_rows.Select(r => (r.State, r.Off))); }
        GUILayout.Label(_counts, s.Note);

        DrawPrism(s);

        // Only when something needs it: every mod loaded says nothing the counts above don't.
        if (_attention.Length > 0)
        {
            GUILayout.Space(s.Px(22));
            GUILayout.Label(MenuText.T("Needs attention"), s.Section);
            GUILayout.BeginVertical(s.List);
            foreach (var row in _attention)
            {
                GUILayout.BeginHorizontal(s.Row);
                GUILayout.Label(row.Name, s.Name, GUILayout.ExpandWidth(false));
                GUILayout.Label(FirstLine(row.Error) ?? MenuText.T(StateNames[(int)row.State]), row.State == ModState.Failed ? s.Reason : s.ReasonDim);
                GUILayout.EndHorizontal();
                Selectable(s, row.Id, false);
            }
            GUILayout.EndVertical();
        }

        if (_paths != null)
        {
            GUILayout.Space(s.Px(22));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(MenuText.T("Open Mods folder"), s.Button, GUILayout.ExpandWidth(false))) Open(_paths.ModsDir);
            if (GUILayout.Button(MenuText.T("Open log"), s.Button, GUILayout.ExpandWidth(false))) Open(Path.Combine(_paths.LogsDir, "latest.log"));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(s.Px(30));
        GUILayout.Label(MenuText.T("Settings"), s.PaneTitle);
        GUILayout.BeginHorizontal();
        GUILayout.Label(MenuText.T("Menu key"), s.Label, GUILayout.Width(s.Px(160)));
        var capturing = _capturing is { } c && c.Row == OverviewId;
        if (GUILayout.Button(capturing ? MenuText.T("Press keys… (Esc cancels)") : MenuKeys.Name(_cfg.menuKey, _cfg.menuMods), capturing ? s.Primary : s.Button, GUILayout.Width(s.Px(220))))
            _capturing = (OverviewId, nameof(CelestineSettings.menuKey));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();


        GUILayout.Space(s.Px(8));
        GUILayout.BeginHorizontal();
        GUILayout.Label(MenuText.T("Menu size"), s.Label, GUILayout.Width(s.Px(160)));
        // The slider only picks a size: resizing the menu while dragging would move the slider under the mouse, so the
        // new size takes effect with Apply, which shows once it differs from the current one.
        var size = _pendingSize ?? _cfg.uiSize;
        var picked = Mathf.Round(GUILayout.HorizontalSlider(size, MinMenuSize, MaxMenuSize, s.Slider, s.Thumb, GUILayout.Width(s.Px(260))) * 20) / 20;
        if (Mathf.Abs(picked - size) > 0.001f) _pendingSize = picked;
        GUILayout.Label($"{(_pendingSize ?? _cfg.uiSize) * 100:0}%", s.Value, GUILayout.Width(s.Px(56)));
        if (_pendingSize is { } pending && Mathf.Abs(pending - _cfg.uiSize) > 0.001f)
        {
            if (GUILayout.Button(MenuText.T("Apply"), s.Primary, GUILayout.ExpandWidth(false)))
            {
                _cfg.uiSize = pending; // the next OnGUI rebuilds the styles at the new scale
                _pendingSize = null;
                try { _store?.Save("celestine", _cfg); } catch (Exception e) { _log.Error("menu: could not save the menu size", e); }
            }
        }
        else _pendingSize = null;
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();

        GUILayout.Space(s.Px(8));
        GUILayout.BeginHorizontal();
        GUILayout.Label(MenuText.T("Language"), s.Label, GUILayout.Width(s.Px(160)));
        _langNames ??= new[] { MenuText.T("Game language"), "English", "한국어", "简体中文*" };
        Dropdown.Draw(s, OverviewId, _langNames, _cfg.language, i =>
        {
            _cfg.language = i; _relang = true;
            try { _store?.Save("celestine", _cfg); } catch (Exception e) { _log.Error("menu: could not save the language", e); }
        });
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
    }

    // The Prism mods, which the list leaves out, the main ones side by side and the others smaller below: each one's crystal or icon, a button that opens its own menu, over
    // its name and version, a button that turns it on or off; the line under the name says which while the mouse is on one. A right click
    // opens its page, as does a click on a crystal that has no menu to open.
    void DrawPrism(MenuStyles s)
    {
        if (_prism.Length == 0) return;
        GUILayout.Space(s.Px(22));
        GUILayout.Label("Prism", s.Section);
        float cell = s.Px(108), line = s.Px(20);
        var across = _paneRight > 0 ? Mathf.Max(1, (int)((_paneRight - s.Pane.padding.left) / cell)) : _prism.Length;
        for (int i = 0, n = 0; i < _prism.Length; i++, n++)
        {
            var row = _prism[i];
            var main = row.Prism!.Main;
            if (i > 0 && main != _prism[i - 1].Prism!.Main) n = 0; // a new row
            if (n % across == 0)
            {
                if (i > 0) { GUILayout.EndHorizontal(); GUILayout.Space(s.Px(14)); }
                GUILayout.BeginHorizontal();
            }
            var box = s.Px(main ? 88 : 60);
            GUILayout.BeginVertical(GUILayout.Width(cell));
            var r = GUILayoutUtility.GetRect(cell, box + s.Px(12) + 2 * line, GUIStyle.none);
            var at = new Rect(r.x + (r.width - box) / 2, r.y, box, box);
            var text = new Rect(r.x + s.Px(4), at.yMax + s.Px(4), r.width - s.Px(8), 2 * line + s.Px(8));
            var opens = row.State == ModState.Loaded && !row.Off;
            var flips = _session != null || row.CanToggleNow;
            var on = IsOn(row);
            var e = Event.current;
            bool onCrystal = at.Contains(e.mousePosition), onText = flips && text.Contains(e.mousePosition);
            if (onCrystal || onText) Cursors.Hover(onCrystal ? at : text, CursorKind.Hand);
            // Before the buttons, which take any mouse button.
            if (e.type == EventType.MouseDown && r.Contains(e.mousePosition) && (e.button == 1 || (onCrystal && !opens))) { Select(s, row.Id); e.Use(); }
            if (s.DrawCrystal(at, row.Prism.Crystal, opens)) _openPrism = row;
            var enabled = GUI.enabled;
            GUI.enabled = enabled && flips;
            if (GUI.Button(text, GUIContent.none, s.CrystalBox)) Flip(row, on);
            GUI.enabled = enabled;
            var was = GUI.color;
            if (!on) GUI.color = was * new Color(1, 1, 1, 0.5f);
            GUI.Label(new Rect(text.x, text.y + s.Px(4), text.width, line), row.Name, s.CrystalName);
            GUI.color = was;
            var under = new Rect(text.x, text.y + s.Px(4) + line, text.width, line);
            if (onCrystal || onText) GUI.Label(under, MenuText.T(onText ? on ? "Turn off" : "Turn on" : opens ? "Settings" : "Details"), s.CrystalHint);
            else
            {
                // Why it didn't load is under Needs attention, and all else on its page: the dot says there is something.
                var dot = Dot(row).Dot;
                var note = new GUIContent(!on ? MenuText.T("Off") : row.State == ModState.Loaded || row.Off ? row.Shown : MenuText.T(StateNames[(int)row.State]));
                GUI.Label(under, note, dot == MenuDot.Failed ? s.CrystalBad : s.CrystalNote);
                if (dot is not (MenuDot.Ok or MenuDot.Off) && e.type == EventType.Repaint)
                {
                    float d = s.Px(8), w = Mathf.Min(under.width - 2 * d, s.CrystalNote.CalcSize(note).x);
                    GUI.DrawTexture(new Rect(under.center.x - w / 2 - d - s.Px(6), under.center.y - d / 2, d, d), s.DotTex(dot));
                }
            }
            GUILayout.EndVertical();
        }
        GUILayout.EndHorizontal();
    }

    // ---- what went wrong, in plain words ----
    readonly Dictionary<string, (string? Error, string? Line)> _failKind = new(); // per failed row: its kind line, for the error it was made from

    /// <summary>
    /// A failed row's kind line ("Made for a different game version"), when the error is one Triage recognises; a plain
    /// loader reason says enough itself, so ModError gets none.
    /// </summary>
    string? FailKind(MenuRow row)
    {
        if (_failKind.TryGetValue(row.Id, out var k) && ReferenceEquals(k.Error, row.Error)) return k.Line;
        string? line = null;
        try
        {
            if (!string.IsNullOrEmpty(row.Error) && Triage.Classify(row.Error!) is { Kind: not ProblemKind.ModError } p) line = NoticeText.KindLine(p.Kind, p.Detail, Hint(row.Id));
        }
        catch (Exception e) { _log.Error($"menu: reading {row.Id}'s error failed", e); }
        _failKind[row.Id] = (row.Error, line);
        return line;
    }

    sealed class ProblemView
    {
        public int Stamp;
        public int[] Line = null!;  // per problem: its line (same words merged)
        public int[] Counts = null!; // per line: the count its label says
        public int[] Sums = null!;   // per line: this frame's count (reused, no allocation)
        public GUIContent[] Kind = null!, Advice = null!;
        public GUIContent?[] Count = null!; // null: a line without a count (a conflict)
        public GUIContent Details = null!;
    }

    readonly Dictionary<string, ProblemView> _problemViews = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _detailsOpen = new(StringComparer.OrdinalIgnoreCase);
    GUIContent? _updateC, _turnOffC, _detailsC, _notifyC, _problemsC;

    // The pane's Problems section: per kind of problem (same words merged) its line, count and advice; then Update (when
    // the mod names a page), Turn off, Details. Its text changes only when the problems do, which happens in Pump between
    // frames, so a frame's passes match. A new problem or language rebuilds it; a count that rose only re-labels that count.
    void DrawProblems(MenuStyles s, MenuRow row)
    {
        var ps = _diagnosis?.ProblemsOf(row.Id);
        if (ps == null || ps.Count == 0)
        {
            // Muted in an earlier session, nothing recorded now: the way back must still be here.
            if (_diagnosis?.IsMuted(row.Id) == true)
            {
                _notifyC ??= new GUIContent(MenuText.T("Notify me about this mod"));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_notifyC, s.Button, GUILayout.ExpandWidth(false))) _diagnosis.Unmute(row.Id);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            return;
        }
        var stamp = NoticeText.Stamp(ps);
        if (!_problemViews.TryGetValue(row.Id, out var v) || v.Stamp != stamp || v.Line.Length != ps.Count) _problemViews[row.Id] = v = BuildProblems(ps, stamp, NameOf, Hint(row.Id));
        Array.Clear(v.Sums, 0, v.Sums.Length);
        for (var i = 0; i < ps.Count; i++) v.Sums[v.Line[i]] += ps[i].Count;
        for (var j = 0; j < v.Sums.Length; j++)
            if (v.Count[j] is { } c && v.Counts[j] != v.Sums[j]) c.text = NoticeText.Errors(v.Counts[j] = v.Sums[j]);
        _problemsC ??= new GUIContent(MenuText.T("Problems"));
        _updateC ??= new GUIContent(MenuText.T("Update"));
        _turnOffC ??= new GUIContent(MenuText.T("Turn off")); _detailsC ??= new GUIContent(MenuText.T("Details"));
        _notifyC ??= new GUIContent(MenuText.T("Notify me about this mod"));

        GUILayout.Space(s.Px(14));
        GUILayout.Label(_problemsC, s.Section);
        for (var j = 0; j < v.Kind.Length; j++)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(v.Kind[j], s.Problem, GUILayout.ExpandWidth(false));
            if (v.Count[j] is { } count) GUILayout.Label(count, s.ProblemCount, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(v.Advice[j], s.ProblemAdvice);
        }
        var url = LinkOf(row.Foreign?.UpdateUrl);
        var open = _detailsOpen.Contains(row.Id);
        var muted = _diagnosis!.IsMuted(row.Id);
        GUILayout.BeginHorizontal();
        if (url != null && GUILayout.Button(_updateC, s.Primary, GUILayout.ExpandWidth(false))) OpenLink(url);
        if (_session != null && _session.IsOn(row.Id) && GUILayout.Button(_turnOffC, s.Button, GUILayout.ExpandWidth(false))) _switchPending = (row.Id, false);
        if (GUILayout.Toggle(open, _detailsC, s.Button, GUILayout.ExpandWidth(false)) != open)
        {
            if (open) _detailsOpen.Remove(row.Id); else _detailsOpen.Add(row.Id);
        }
        if (muted && GUILayout.Button(_notifyC, s.Button, GUILayout.ExpandWidth(false))) _diagnosis.Unmute(row.Id);
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (open) GUILayout.Label(v.Details, s.Note);
        GUILayout.Space(s.Px(10));
    }

    static ProblemView BuildProblems(IReadOnlyList<ModProblem> ps, int stamp, Func<string, string> nameOf, UpdateHint? hint)
    {
        var lines = NoticeText.Lines(ps, nameOf, hint);
        var words = lines.Select(l => l.Kind).ToList();
        var v = new ProblemView
        {
            Stamp = stamp,
            Line = ps.Select(p => words.IndexOf(NoticeText.Line(p, nameOf, hint))).ToArray(),
            Kind = lines.Select(l => new GUIContent(l.Kind)).ToArray(),
            Advice = lines.Select(l => new GUIContent(l.Advice)).ToArray(),
            Count = lines.Select(l => NoticeText.Count(l.Problem, l.Count) is { } c ? new GUIContent(c) : null).ToArray(),
            Counts = lines.Select(l => l.Count).ToArray(),
            Sums = new int[lines.Count],
        };
        v.Details = new GUIContent(NoticeText.Details(ps, nameOf));
        return v;
    }

    // A mod's own metadata names the link: only web pages open, never a file or another program's scheme.
    static string? LinkOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : null;

    void OpenLink(string url)
    {
        try { Application.OpenURL(url); }
        catch (Exception e) { _log.Error($"menu: could not open {url}", e); }
    }

    // ---- the notice card: bottom-right, menu open or closed; the game gets no mouse input while the pointer is over it ----
    sealed class NoticeView
    {
        public Notice For = null!;
        public MenuStyles S = null!;
        public MenuLang Lang;
        public GUIContent Title = null!;
        public GUIContent? Body;
        public GUIContent[] Buttons = null!, Names = null!; // Buttons: TurnOff, Ignore, Mute, TurnOn, KeepOff
        public float[] ButtonW = null!;
        public GUIContent?[] Also = null!; // per candidate: what its Turn off also turns off, as the switch says
        public float[] AlsoH = null!;
        public float W, H, TitleH, BodyH;
        public bool Inline; // one mod: its Turn off shares a row with Ignore and Mute
    }

    const int BTurnOff = 0, BIgnore = 1, BMute = 2, BTurnOn = 3, BKeepOff = 4;
    NoticeView? _nv;
    int _noticePress = -1; // the card button the pointer went down on
    bool _noticeOff; // drawing it failed once: off for the session, the mods' pages still list the problems

    string NameOf(string id)
    {
        foreach (var r in _rows) if (string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)) return r.Name;
        return id;
    }

    NoticeView BuildNotice(MenuStyles s, Notice n)
    {
        var v = new NoticeView { For = n, S = s, Lang = MenuText.Current };
        var (title, body) = NoticeText.Of(n, NameOf, n.Mods.Count == 1 ? Hint(n.Mods[0]) : null);
        v.Title = new GUIContent(title);
        if (body.Length > 0) v.Body = new GUIContent(body);
        v.Buttons = new[] { "Turn off", "Ignore", "Don't ask again", "Turn back on", "Keep off" }.Select(t => new GUIContent(MenuText.T(t))).ToArray();
        v.ButtonW = v.Buttons.Select(c => s.Button.CalcSize(c).x).ToArray();
        v.Names = n.Mods.Select(id => new GUIContent(NameOf(id))).ToArray();
        float p = s.Px(14), g = s.Px(8);
        v.Inline = !n.Crash && _session != null && n.Mods.Count == 1;
        var row = n.Crash ? v.ButtonW[BTurnOn] + g + v.ButtonW[BKeepOff]
            : (v.Inline ? v.ButtonW[BTurnOff] + g : 0) + v.ButtonW[BIgnore] + g + v.ButtonW[BMute];
        v.W = Mathf.Max(s.Px(340), Mathf.Ceil(row) + 2 * p);
        var inner = v.W - 2 * p;
        v.TitleH = s.NoticeTitle.CalcHeight(v.Title, inner);
        v.BodyH = v.Body == null ? 0 : s.Note.CalcHeight(v.Body, inner);
        var rows = n.Crash || v.Inline ? 1 : (_session != null ? n.Mods.Count : 0) + 1;
        v.Also = n.Mods.Select(id => n.Crash || _session == null ? null : AlsoTurnsOff(id)).ToArray();
        v.AlsoH = v.Also.Select(a => a == null ? 0 : s.Note.CalcHeight(a, inner)).ToArray();
        v.H = 2 * p + v.TitleH + (v.Body == null ? 0 : g / 2 + v.BodyH) + g + rows * s.ControlH + (rows - 1) * g
            + v.Also.Select((a, i) => a == null ? 0 : g / 2 + v.AlsoH[i]).Sum();
        return v;
    }

    GUIContent? AlsoTurnsOff(string id)
    {
        try
        {
            return _session!.Preview(id, false).Also is { Count: > 0 } also
                ? new GUIContent(MenuText.T("Also turns off: {0}", string.Join(", ", also))) : null;
        }
        catch (Exception e) { _log.Error($"menu: checking what switching {id} changes failed", e); return null; }
    }

    void DrawNotice(Event e)
    {
        try
        {
            var n = _noticeOff ? null : _diagnosis?.Pending;
            if (n == null || _s == null) { InputBlock.Card = false; _nv = null; return; }
            var s = _s;
            if (_nv == null || _nv.For != n || _nv.S != s || _nv.Lang != MenuText.Current) _nv = BuildNotice(s, n);
            var v = _nv;
            float p = s.Px(14), g = s.Px(8), h = s.ControlH, inner = v.W - 2 * p;
            var r = new Rect(Mathf.Round(Screen.width - v.W - s.Px(16)), Mathf.Round(Screen.height - v.H - s.Px(16)), v.W, v.H);
            var type = e.type;
            var paint = type == EventType.Repaint;
            if (paint) { InputBlock.Card = r.Contains(e.mousePosition); s.NoticeCard.Draw(r, GUIContent.none, false, false, false, false); }

            float x = r.x + p, y = r.y + p;
            if (paint) s.NoticeTitle.Draw(new Rect(x, y, inner, v.TitleH), v.Title, false, false, false, false);
            y += v.TitleH;
            if (v.Body != null)
            {
                y += g / 2;
                if (paint) s.Note.Draw(new Rect(x, y, inner, v.BodyH), v.Body, false, false, false, false);
                y += v.BodyH;
            }
            y += g;

            var id = 0;
            if (n.Crash)
            {
                var bx = x;
                if (_session != null)
                {
                    if (NoticeButton(e, new Rect(bx, y, v.ButtonW[BTurnOn], h), v.Buttons[BTurnOn], s.Primary, id++)) { _switchPending = (n.Mods[0], true); _switchFromCard = true; _diagnosis!.Dismiss(); return; }
                    bx += v.ButtonW[BTurnOn] + g;
                }
                if (NoticeButton(e, new Rect(bx, y, v.ButtonW[BKeepOff], h), v.Buttons[BKeepOff], s.Button, id++)) { _diagnosis!.Dismiss(); return; }
            }
            else
            {
                var multi = n.Mods.Count > 1;
                for (var i = 0; _session != null && i < n.Mods.Count; i++)
                {
                    var bw = v.ButtonW[BTurnOff];
                    if (multi && paint) s.Name.Draw(new Rect(x, y, inner - bw - g, h), v.Names[i], false, false, false, false);
                    if (NoticeButton(e, new Rect(multi ? x + inner - bw : x, y, bw, h), v.Buttons[BTurnOff], s.Primary, id++))
                    {
                        _switchPending = (n.Mods[i], false); _switchFromCard = true; _diagnosis!.Dismiss(); return;
                    }
                    if (v.Also[i] is { } also)
                    {
                        if (paint) s.Note.Draw(new Rect(x, y + h + g / 2, inner, v.AlsoH[i]), also, false, false, false, false);
                        if (!v.Inline) y += g / 2 + v.AlsoH[i];
                    }
                    if (!v.Inline) y += h + g;
                }
                var ix = v.Inline ? x + v.ButtonW[BTurnOff] + g : x;
                if (NoticeButton(e, new Rect(ix, y, v.ButtonW[BIgnore], h), v.Buttons[BIgnore], s.Button, id++)) { _diagnosis!.Ignore(n); _diagnosis.Dismiss(); return; }
                if (NoticeButton(e, new Rect(ix + v.ButtonW[BIgnore] + g, y, v.ButtonW[BMute], h), v.Buttons[BMute], s.Button, id++)) { _diagnosis!.Mute(n.Mods); _diagnosis.Dismiss(); return; }
            }

            // Anything else pressed on the card is not for the window beneath it.
            if (r.Contains(e.mousePosition) && type is EventType.MouseDown or EventType.MouseUp or EventType.ScrollWheel) e.Use();
        }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            _log.Error("menu: drawing the notice failed; it stays off", ex);
            _noticeOff = true; InputBlock.Card = false;
        }
    }

    // A button without IMGUI control ids, so the card never shifts the window's ids between a frame's passes. Fires on the release.
    bool NoticeButton(Event e, Rect b, GUIContent c, GUIStyle st, int id)
    {
        switch (e.type)
        {
            case EventType.Repaint:
                st.Draw(b, c, b.Contains(e.mousePosition), _noticePress == id, false, false);
                break;
            case EventType.MouseDown when e.button == 0 && b.Contains(e.mousePosition):
                _noticePress = id; e.Use();
                break;
            case EventType.MouseUp when e.button == 0 && _noticePress == id:
                _noticePress = -1; e.Use();
                return b.Contains(e.mousePosition);
        }
        return false;
    }

    // The pane last drawn, and when another was chosen; for its fade-in.
    string? _shownSel;
    float _selAt = float.NegativeInfinity;
    int _selDir = 1;
    // The mod page whose path last changed, and when; for its slide-in.
    string? _movedRow;
    PagePath? _movedPath;
    float _movedAt = float.NegativeInfinity;
    int _moveDir = 1;
    string[]? _langNames; // the Language dropdown's options; "简体中文*": machine translated
    // The language row's choices after "Game language", in their own languages; the Chinese is machine translated.

    const float FullSize = 1.25f; // the 100% menu, over the screen's own scale
    // The overview's menu size slider: its range, and the size it shows before Apply.
    const float MinMenuSize = 0.6f, MaxMenuSize = 1.6f;
    float? _pendingSize;

    static string? FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var nl = text!.IndexOfAny(Newlines);
        return nl < 0 ? text : text.Substring(0, nl);
    }

    void Open(string path)
    {
        try { Application.OpenURL(new Uri(path).AbsoluteUri); }
        catch (Exception e) { _log.Error($"menu: could not open {path}", e); }
    }

    // ---- the pane: the chosen mod's name, what happened to it, and its settings ----
    void DrawPane(MenuStyles s, MenuRow row, float width)
    {
        // Anchor the power button to the viewport independently of the mod's content width.
        GUILayout.BeginHorizontal(GUILayout.Width(Mathf.Max(1f, width)));
        // One height for the row, so the text sits level with the power button.
        var h = GUILayout.Height(s.ControlH);
        var deep = DrawPath(s, row, h);
        // The version beside the mod's name on its top page only; on a sub-page an empty label, so the controls stay the same.
        GUILayout.Label(deep ? "" : row.Shown, s.Version, GUILayout.ExpandWidth(false), h);
        var reload = ReloadOf(row);
        if (reload != null)
        {
            var was = GUI.enabled;
            GUI.enabled = was && reload.Enabled;
            GUILayout.Space(s.Px(12));
            if (GUILayout.Button(MenuText.T("Reload"), s.Button, GUILayout.ExpandWidth(false), h)) _reloadPending = row.Id;
            GUI.enabled = was;
        }
        GUILayout.FlexibleSpace();
        // The mod's power button; on the mod's top page only. With the session every mod has
        // one and it lasts (the off list); without, a loaded mod's own toggle, for this session.
        if (!deep && (_session != null || row.CanToggleNow)) ModSwitch(s, row);
        else GUILayout.Space(0); // CanToggleNow and the path are read live: the same control count in every pass
        // Green says nothing next to the power button; yellow and red do (the list shows every dot).
        if (MenuModel.DotOf(row.State, row.Off, row.Error, ProblemCount(row)) is not (MenuDot.Ok or MenuDot.Off)) DrawDot(s, row, s.ControlH);
        GUILayout.EndHorizontal();
        if (AlsoLine(row) is { } also) GUILayout.Label(also, s.Note);
        if (reload != null)
        {
            if ((reload.Reason ?? reload.AlsoReloads) is { } line) GUILayout.Label(line, reload.Enabled ? s.Note : s.Error);
            GUILayout.Label(MenuText.T(MenuReload.Note), s.Note);
        }
        DrawProblems(s, row);
        DrawDetails(s, row);
    }

    void ModSwitch(MenuStyles s, MenuRow row)
    {
        var on = IsOn(row);
        if (s.DrawPower(on)) Flip(row, on);
    }

    bool IsOn(MenuRow row) => _session?.IsOn(row.Id) ?? !row.Off;

    void Flip(MenuRow row, bool on)
    {
        if (_session != null) { _switchPending = (row.Id, !on); return; }
        try { row.SetEnabled(!on); }
        catch (Exception ex) { Fail(row, "enable/disable", ex); }
        Refresh();
    }

    // Cached per mod: it changes only with a reload, which runs at a Layout event and clears the cache, so every pass of a
    // frame draws the same controls. Not during the offscreen warm-up: asking about a UMM mod reads its types.
    ReloadState? ReloadOf(MenuRow row)
    {
        if (_session == null || !_visible) return null;
        if (!_reload.TryGetValue(row.Id, out var st))
        {
            try { st = MenuReload.State(_session.Answer(row.Id), _session.AlsoReloads(row.Id)); }
            catch (Exception e) { _log.Error($"menu: checking whether {row.Id} can reload failed", e); st = null; }
            _reload[row.Id] = st;
        }
        return st;
    }

    // What flipping the switch also turns off or on. Cached for the selected mod, as Preview may read a DLL with Cecil or
    // start the UMM layer; cleared at a Layout event (Refresh) or between frames (opening), so a frame's passes match.
    // Not during the warm-up.
    string? AlsoLine(MenuRow row)
    {
        if (_session == null || !_visible) return null;
        if (_also?.Id != row.Id)
        {
            string? line = null;
            try
            {
                var on = !_session.IsOn(row.Id);
                if (_session.Preview(row.Id, on).Also is { Count: > 0 } also)
                    line = MenuText.T(on ? "Also turns on: {0}" : "Also turns off: {0}", string.Join(", ", also));
            }
            catch (Exception e) { _log.Error($"menu: checking what switching {row.Id} changes failed", e); }
            _also = (row.Id, line);
        }
        return _also.Value.Line;
    }

    void DrawDetails(MenuStyles s, MenuRow row)
    {
        // Switched off: its settings go with it, as under UMM (a mod still running until the restart, or never loaded, alike). IsOn
        // changes only at a Layout event (RunSwitch), so a frame's passes match.
        if (_session != null && !_session.IsOn(row.Id)) { GUILayout.Space(s.Px(14)); GUILayout.Label(MenuText.T("Turned off. Turn it on to change its settings."), s.Note); return; }
        if (row.Mod == null && row.Foreign == null)
        {
            var err = row.Error ?? "";
            if (row.State == ModState.Failed && FailKind(row) is { } kind) GUILayout.Label(kind, s.Note);
            var nl = err.IndexOfAny(Newlines);
            GUILayout.Label(err.Length == 0 ? MenuText.T("Not loaded.") : nl < 0 ? err : err.Substring(0, nl), row.State == ModState.Failed ? s.Error : s.Note);
            return;
        }

        if (_errors.Hidden.Contains(row.Id)) { GUILayout.Label(MenuText.T("Settings hidden after an error; see celestine/Logs/latest.log"), s.Error); return; }
        var obj = SettingsTarget(row);
        var hasFields = obj != null && row.Fields.Count > 0;
        var own = _ownKeys?.For(row.Id);
        if (own != null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(MenuText.T("Opens its own menu with {0}.", own), s.Note, GUILayout.ExpandWidth(false));
            if (_ownKeys!.MenuOf(row.Id) is { } menu)
            {
                GUILayout.Space(s.Px(10));
                if (GUILayout.Button(MenuText.T("Open menu"), s.Button, GUILayout.ExpandWidth(false))) _openOwn = menu;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }
        if (!hasFields && !row.HasCustomSection)
        {
            if (row.Foreign is ISettingsBootstrap bootstrap && bootstrap.SettingsStatus is { } status)
                GUILayout.Label(MenuText.T(status), s.Note);
            else if (own == null) GUILayout.Label(MenuText.T("No settings here. If it has its own menu, open and close that menu with its shortcut; the shortcut then shows here."), s.Note);
            return;
        }
        GUILayout.Space(s.Px(14));

        // Our own group around the mod's code. A mod that leaves its own groups open on throw can still upset Unity's layout stack for that frame.
        if (hasFields)
        {
            GUILayout.BeginVertical();
            try
            {
                for (var i = 0; i < row.Fields.Count; i++)
                {
                    if (i > 0) GUILayout.Space(s.Px(8));
                    DrawField(s, row, obj!, row.Fields[i]);
                }
            }
            catch (Exception ex) { Fail(row, "settings", ex); }
            finally { GUILayout.EndVertical(); }
        }
        // Not during the offscreen warm-up: mods may read game state that doesn't exist yet at the splash.
        if (row.HasCustomSection && _visible)
        {
            if (hasFields) GUILayout.Space(s.Px(14));
            GUILayout.BeginVertical();
            var skin = GUI.skin;
            GUI.skin = s.ModSkin(skin, row.Id);
            if (!_pageHooks) InstallPageHooks();
            var layout = Event.current.type == EventType.Layout;
            var page = Page(row);
            // A sub-page that just opened slides in and fades in (ModPage.Motion); the matrix moves input with it.
            var (alpha, dx) = ModPage.Motion(Time.unscaledTime - _movedAt, _client.animationMs / 1000f, _moveDir, s.Px(12));
            var keepMatrix = GUI.matrix; var keepColor = GUI.color;
            if (alpha < 1)
            {
                GUI.matrix = Matrix4x4.Translate(new Vector3(Mathf.Round(dx), 0, 0)) * keepMatrix;
                GUI.color = new Color(keepColor.r, keepColor.g, keepColor.b, keepColor.a * alpha);
            }
            page.Page.MotionSeconds = _client.animationMs / 1000f;
            // ModPage ends the page session and closes its own groups before this finally.
            try { page.Page.Draw(s, page.Draw, _paneFree, _paneRight); _errors.Succeeded(row.Id); }
            catch (Exception ex) { Fail(row, row.Foreign != null ? "OnGUI" : "OnCustomGUI", ex); }
            finally
            {
                GUI.matrix = keepMatrix; GUI.color = keepColor;
                GUI.skin = skin; GUILayout.EndVertical();
                if (layout)
                {
                    TookPageRecord(row.Id, page.Page.Last);
                    AutoLanguage(row.Id, page.Page);
                    // The path after this Layout's plan (a one-section page opens itself there, unseen: no motion).
                    var path = page.Page.Path;
                    if (row.Id == _movedRow && !Equals(path, _movedPath))
                    {
                        _movedAt = Time.unscaledTime;
                        _moveDir = (path?.Depth ?? 0) >= (_movedPath?.Depth ?? 0) ? 1 : -1;
                    }
                    _movedRow = row.Id; _movedPath = path;
                }
            }
            // The frame a mod's page changes shape (a foldout opens) still follows the old plan, which hides the rest:
            // the pane would come up short for that frame and IMGUI would clamp the scroll to the top.
            // Decided at the Layout pass: a page that goes off the plan only at a later pass must not add a control then.
            if (layout) _padPane = PageSession.Current.Mismatch;
            if (_padPane) GUILayout.Space(_paneH);
        }
    }

    (ModPage Page, Action Draw) Page(MenuRow row)
    {
        if (!_pages.TryGetValue(row.Id, out var p))
        {
            // Kept in the same file shape as mods-off.json: "id\ttitle" per loose toggle, "id\t+\ttitle" per gated one,
            // "id\t>\ttitle" per one with a page of settings.
            var hints = _hints ??= _paths == null ? new HashSet<string>() : OffList.Read(_paths.PageHintsPath, _log);
            var prefix = row.Id + "\t";
            var gp = prefix + "+\t"; var op = prefix + ">\t";
            var mine = hints.Where(h => h.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            var gated = new HashSet<string>(mine.Where(h => h.StartsWith(gp, StringComparison.Ordinal)).Select(h => h.Substring(gp.Length)));
            var owns = new HashSet<string>(mine.Where(h => h.StartsWith(op, StringComparison.Ordinal)).Select(h => h.Substring(op.Length)));
            var loose = new HashSet<string>(mine.Where(h => !h.StartsWith(gp, StringComparison.Ordinal) && !h.StartsWith(op, StringComparison.Ordinal) && !h.StartsWith(prefix + "@", StringComparison.Ordinal)).Select(h => h.Substring(prefix.Length)));
            void Learned()
            {
                foreach (var t in loose) hints.Add(prefix + t);
                foreach (var t in gated) hints.Add(gp + t);
                foreach (var t in owns) hints.Add(op + t);
                if (_paths == null) return;
                try { OffList.Write(_paths.PageHintsPath, hints); } catch (Exception e) { _log.Error("menu: could not save " + _paths.PageHintsPath, e); }
            }
            _pages[row.Id] = p = (new ModPage(ex => _log.Error($"menu: mod page drawing failed for {row.Id} (a Celestine error; the page now draws as the mod does)", ex), loose, Learned, gated, owns), row.DrawCustom);
        }
        return p;
    }
    HashSet<string>? _hints;
    bool _padPane; // this frame's Layout pass found the page off its plan
    int? _gameLanguage; // ADOFAI's (RDString.language), read with the menu's own (Relang)

    // A mod's language strip takes the game's language, once per game language and strip ("id\t@language\toptions" in
    // page-hints.json), so a language the player picks after stays. A strip on a default (BetterCalibration's 기본값)
    // follows the game already.
    void AutoLanguage(string id, ModPage page)
    {
        if (page.Picks.Count == 0 || _gameLanguage is not { } g || _hints == null) return;
        for (int k = 0; k < page.Picks.Count; k++)
        {
            var p = page.Picks[k];
            var key = id + "\t@" + g + "\t" + string.Join("|", p.Options);
            if (!_hints.Add(key)) continue;
            var want = ModPage.GameOption(p.Options, g);
            if (want >= 0 && p.Chosen >= 0 && want != p.Chosen && ModPage.IsLanguageName(p.Options[p.Chosen])) page.Press(k, want);
            if (_paths == null) continue;
            try { OffList.Write(_paths.PageHintsPath, _hints); } catch (Exception e) { _log.Error("menu: could not save " + _paths.PageHintsPath, e); }
        }
    }

    /// <summary>
    /// The pane title: the path bar on a mod page ("JipperResourcePack › 상태창 › 진행도 색"; the mod's name goes back to the root), the
    /// mod's name elsewhere. Always three controls, so a path that changes during a frame keeps every pass's count.
    /// </summary>
    /// <returns>Whether a sub-page is open (the path goes past the mod's name).</returns>
    bool DrawPath(MenuStyles s, MenuRow row, GUILayoutOption h)
    {
        var page = row.HasCustomSection ? Page(row).Page : null;
        var crumbs = page?.Crumbs(row.Name);
        var deep = crumbs is { Count: > 1 };
        var noExpand = GUILayout.ExpandWidth(false);
        // A sub-page's back button. On the root a zero-width button instead, so every pass has the same controls.
        var back = deep ? GUILayout.Button(GUIContent.none, s.PathBack) : GUILayout.Button(GUIContent.none, GUIStyle.none, GUILayout.Width(0), h);
        // ‹ goes up one level, the mod's name to the root.
        if (deep && back) { page!.Open(page.Path?.Parent); _paneScroll.Reset(); }
        if (GUILayout.Button(row.Name, deep ? s.PathDim : s.PathLast, noExpand, h) && deep) { page!.Open(null); _paneScroll.Reset(); }
        GUILayout.Label(deep ? " › " : "", s.PathDim, noExpand, h);
        // The crumbs after the name: one rect, so the control count holds; each but the last a button back to its level.
        float w = 0;
        if (deep)
            for (int k = 1; k < crumbs!.Count; k++)
                w += (k < crumbs.Count - 1 ? s.PathDim.CalcSize(new GUIContent(crumbs[k] + " › ")) : s.PathLast.CalcSize(new GUIContent(crumbs[k]))).x;
        var r = GUILayoutUtility.GetRect(w, s.ControlH, s.PathLast, noExpand, h);
        if (deep && Event.current.type != EventType.Layout)
        {
            float x = r.x;
            for (int k = 1; k < crumbs!.Count; k++)
            {
                bool last = k == crumbs.Count - 1;
                var c = new GUIContent(last ? crumbs[k] : crumbs[k] + " › ");
                var cw = (last ? s.PathLast : s.PathDim).CalcSize(c).x;
                var cr = new Rect(x, r.y, cw, r.height);
                if (last) GUI.Label(cr, c, s.PathLast);
                else
                {
                    Cursors.Hover(cr, CursorKind.Hand);
                    if (GUI.Button(cr, c, s.PathDim)) { page!.OpenCrumb(k); _paneScroll.Reset(); }
                }
                x += cw;
            }
        }
        return deep;
    }

    // Before the first mod page draws, so the mod's GUI code compiles against the patched methods.
    void InstallPageHooks()
    {
        _pageHooks = true;
        var clock = Stopwatch.StartNew();
        double Lap() { var ms = clock.Elapsed.TotalMilliseconds; clock.Restart(); return ms; }
        try { PageHooks.Install(new HarmonyLib.Harmony("celestine.pages")); }
        catch (Exception e) { _log.Error("menu: could not hook IMGUI for mod pages", e); }
        var pages = Lap();
        SettingsWhileOff.Install(new HarmonyLib.Harmony("celestine.settings-while-off"), _log);
        var off = Lap();
        KeyNames.Install(new HarmonyLib.Harmony("celestine.key-names"), _log);
        var keys = Lap();
        Cursors.Install(new HarmonyLib.Harmony("celestine.cursors"), _log);
        var cursors = Lap();
        _log.Info(FormattableString.Invariant($"menu: hooks in {pages + off + keys + cursors:0} ms (pages {pages:0}, settings while off {off:0}, key names {keys:0}, cursors {cursors:0})"));
    }


    void TookPageRecord(string rowId, IReadOnlyList<PageItem> record)
    {
        var frame = Time.frameCount;
        var changed = rowId != _pageRow || frame - _pageFrame > 1 || record.Count != _pageRecord.Count;
        for (var i = 0; !changed && i < record.Count; i++) changed = record[i].Kind != _pageRecord[i].Kind;
        _pageRow = rowId; _pageFrame = frame; _pageRecord = record;
        if (changed && _cfg.debugPageRecord) _log.Info($"page-record {rowId}\n{PageRecord.Format(record)}");
    }

    // A foreign mod's fields read and write through their own accessors (ML preferences), so any target does; its saves come with OnMenuHidden.
    static object? SettingsTarget(MenuRow row) => row.Foreign ?? row.Mod?.Context.SettingsObject;

    void Apply(MenuRow row, object obj, SettingField f, object? value)
    {
        try { f.Set(obj, value); _dirty.Add(row.Id); }
        catch (Exception ex) { Fail(row, $"setting '{f.Name}'", ex); }
    }

    void CaptureKey(KeyCode k, EventModifiers mods)
    {
        var (id, name) = _capturing!.Value;
        _capturing = null;
        if (id == OverviewId)
        {
            _cfg.menuKey = k;
            _cfg.menuMods = mods & (EventModifiers.Control | EventModifiers.Alt | EventModifiers.Shift | EventModifiers.Command);
            _hint = MenuText.T("{0} to toggle", MenuKeys.Name(_cfg.menuKey, _cfg.menuMods));
            try { _store?.Save("celestine", _cfg); } catch (Exception e) { _log.Error("menu: could not save the menu key", e); }
            return;
        }
        var row = _rows.FirstOrDefault(r => r.Id == id);
        var obj = row == null ? null : SettingsTarget(row);
        var f = row?.Fields.FirstOrDefault(x => x.Name == name);
        if (row != null && obj != null && f != null) { Apply(row, obj, f, k); FlushDirty(); }
    }

    void DrawField(MenuStyles s, MenuRow row, object obj, SettingField f)
    {
        var cur = f.Get(obj);
        GUILayout.BeginHorizontal();
        try
        {
            if (!_labels.TryGetValue(f, out var label)) _labels[f] = label = new GUIContent(f.Label, f.Tooltip ?? "");
            GUILayout.Label(label, s.Label, GUILayout.Width(s.Px(160)));
            switch (f.Kind)
            {
                case SettingKind.Toggle:
                    var b = s.DrawSwitch(cur is true);
                    GUILayout.Label(cur is true ? _fieldOn : _fieldOff, s.Value, GUILayout.ExpandWidth(false));
                    GUILayout.FlexibleSpace();
                    if (b != (cur is true)) Apply(row, obj, f, b);
                    break;
                case SettingKind.Slider:
                    var cv = Convert.ToSingle(cur, CultureInfo.InvariantCulture);
                    var nv = GUILayout.HorizontalSlider(cv, f.Min, f.Max, s.Slider, s.Thumb);
                    GUILayout.Label(cv.ToString("0.##", CultureInfo.InvariantCulture), s.Value, GUILayout.Width(s.Px(48)));
                    if (nv != cv) Apply(row, obj, f, nv);
                    break;
                case SettingKind.Dropdown:
                    if (!_options.TryGetValue(f, out var opts)) _options[f] = opts = f.Options.ToArray();
                    var idx = Array.IndexOf(opts, cur?.ToString());
                    var ni = GUILayout.SelectionGrid(idx, opts, Mathf.Clamp(opts.Length, 1, 4), s.Button);
                    if (ni != idx && ni >= 0) Apply(row, obj, f, ni);
                    break;
                case SettingKind.Keybind:
                    var capturing = _capturing is { } c && c.Row == row.Id && c.Field == f.Name;
                    if (GUILayout.Button(capturing ? MenuText.T("Press a key… (Esc cancels)") : cur?.ToString() ?? "", capturing ? s.Primary : s.Button, GUILayout.Width(s.Px(220))))
                        _capturing = (row.Id, f.Name);
                    GUILayout.FlexibleSpace();
                    break;
                case SettingKind.Text:
                    var str = cur as string ?? "";
                    var ns = GUILayout.TextField(str, f.MaxLength, s.Field);
                    if (ns != str) Apply(row, obj, f, ns);
                    break;
                case SettingKind.Color:
                    var col = cur is Color cc ? cc : Color.white;
                    // The hex text is re-read from the value only when the value changed elsewhere, so partial typing stays.
                    if (!_hex.TryGetValue(f, out var hex) || hex.For != col) hex = (ColorControl.Hex(col, true, true, true), col);
                    var text = hex.Text;
                    var nc = ColorControl.Draw(s, col, true, ref text).Color;
                    _hex[f] = (text, nc);
                    if (nc != col) Apply(row, obj, f, nc);
                    break;
            }
        }
        finally { GUILayout.EndHorizontal(); }
    }
}
