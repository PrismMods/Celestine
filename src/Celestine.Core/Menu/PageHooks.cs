using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Celestine;

/// <summary>
/// Harmony prefixes on IMGUI that feed <see cref="PageSession.Current"/> while a mod's page draws, and apply its
/// decisions. Inactive (the session is off everywhere but around a mod's <c>DrawCustom</c>), every prefix returns at
/// its first check.
/// <para>Patched where all public overloads meet, in UnityEngine.IMGUIModule (Unity 6000.3):</para>
/// <list type="bullet">
/// <item>GUILayout.DoToggle, DoButton, DoTextField (TextArea too), DoHorizontalSlider, Space, the
///   (GUIContent, GUIStyle, options) BeginHorizontal/BeginVertical, EndHorizontal, EndVertical.</item>
/// <item>Every public GUILayout.Label: DoLabel is 18 IL bytes, so Mono inlines it into the Label overloads the menu
///   compiled before these hooks went in.</item>
/// <item>Not recorded, skipped inside a hidden group so they take no space there: FlexibleSpace, every Box, the
///   BeginScrollView all overloads reach, EndScrollView(bool). A mod's scroll views are counted: a skin button inside
///   one draws as <see cref="ListButton"/>, and the first one's fixed height can grow to <see cref="PageSession.ScrollTarget"/>.</item>
/// <item>Fixed-rect draws, recorded as <see cref="PageControl.FixedRect"/>: GUI.DoLabel, GUI.Button(rect, id, ...),
///   GUI.DoToggle, the public rect GUI.TextField and GUI.HorizontalSlider overloads (not GUI.Slider: scrollbars use it).
///   GUILayout's own controls reach the first three through their inner GUI call; <see cref="_inLayout"/> skips those.</item>
/// </list>
/// A decision other than Show skips the original: no GetRect, no GetControlID, nothing drawn. Hide returns the
/// incoming value, ForceBool and Override the planned one, and set GUI.changed when it differs (as the control would).
/// </summary>
// ponytail: controls not listed above (GUILayout.Toolbar, SelectionGrid, VerticalSlider, RepeatButton, PasswordField,
// and a Box, FlexibleSpace or scroll view at the page's top level) are neither recorded nor hidden, so they can show
// outside their section. Upgrade path: hook those controls like the rest, or, while a page hides, hand every
// GUILayoutUtility.GetRect a zero rect.
internal static class PageHooks
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    // A shown GUILayout control is running: its inner GUI.* call is not a fixed-rect draw.
    static bool _inLayout;

    static PageSession S => PageSession.Current;
    /// <summary>The style a mod's skin button takes inside the mod's scroll view; set by <see cref="ModPage"/>.</summary>
    internal static GUIStyle? ListButton;
    /// <summary>The menu's styles while a mod page draws, for <see cref="MenuStyles.ChosenButton"/>; set by <see cref="ModPage"/>.</summary>
    internal static MenuStyles? Styles;

    /// <summary>
    /// A mod button that marks the chosen option of a row: JALib's enum buttons wrap it in &lt;b&gt;, AdofaiTweaks' language
    /// buttons pass their own copy of the skin button, bold (or in NanumGothic-Bold for CJK languages; the others get
    /// NanumGothic-Regular, so a font of its own alone marks nothing).
    /// </summary>
    internal static bool Chosen(string? text, bool skinButton, bool bold, bool boldFont)
        => text != null && text.Contains("<b>") || !skinButton && (bold || boldFont);
    static readonly FieldInfo OptionType = AccessTools.Field(typeof(GUILayoutOption), "type"), OptionValue = AccessTools.Field(typeof(GUILayoutOption), "value");
    const int FixedHeight = 1; // GUILayoutOption.Type.fixedHeight

    /// <summary>All or nothing: a half-patched group pair would unbalance Unity's layout stack.</summary>
    public static void Install(Harmony h)
    {
        var L = typeof(GUILayout);
        var G = typeof(GUI);
        var opts = typeof(GUILayoutOption[]);
        var content = typeof(GUIContent);
        var style = typeof(GUIStyle);
        var rect = typeof(Rect);
        MethodInfo One(Type t, string name, params Type[] args)
            => AccessTools.DeclaredMethod(t, name, args) ?? throw new MissingMethodException(t.Name, name);
        IEnumerable<MethodInfo> All(Type t, string name, Func<MethodInfo, bool>? where = null)
            => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name && (where == null || where(m)));
        bool RectFirst(MethodInfo m) { var p = m.GetParameters(); return p.Length > 0 && p[0].ParameterType == rect; }

        var patches = new List<(MethodInfo Target, string Prefix, bool Done, bool Recorded)>
        {
            (One(L, "DoToggle", typeof(bool), content, style, opts), nameof(Toggle), true, true),
            (One(L, "DoButton", content, style, opts), nameof(Button), true, true),
            (One(L, "DoTextField", typeof(string), typeof(int), typeof(bool), style, opts), nameof(TextField), false, true),
            (One(L, "DoHorizontalSlider", typeof(float), typeof(float), typeof(float), style, style, opts), nameof(Slider), true, true),
            (One(L, "Space", typeof(float)), nameof(Space), false, true),
            (One(L, "BeginHorizontal", content, style, opts), nameof(BeginHorizontal), false, true),
            (One(L, "EndHorizontal"), nameof(EndHorizontal), false, true),
            (One(L, "BeginVertical", content, style, opts), nameof(BeginVertical), false, true),
            (One(L, "EndVertical"), nameof(EndVertical), false, true),
            (One(L, "FlexibleSpace"), nameof(Unhidden), false, false),
            (One(L, "BeginScrollView", typeof(Vector2), typeof(bool), typeof(bool), style, style, style, opts), nameof(ScrollView), false, false),
            (One(L, "EndScrollView", typeof(bool)), nameof(EndScrollView), false, false),
            (One(G, "DoLabel", rect, content, style), nameof(FixedLabel), false, false),
            (One(G, "Button", rect, typeof(int), content, style), nameof(FixedButton), false, false),
            (One(G, "DoToggle", rect, typeof(int), typeof(bool), content, style), nameof(FixedToggle), false, false),
        };
        patches.AddRange(All(L, "Label").Select(m => (m, nameof(Label), true, true)));
        patches.AddRange(All(L, "Box").Select(m => (m, nameof(Unhidden), false, false)));
        patches.AddRange(All(G, "TextField", RectFirst).Select(m => (m, nameof(FixedTextField), false, false)));
        patches.AddRange(All(G, "HorizontalSlider", RectFirst).Select(m => (m, nameof(FixedSlider), false, false)));

        var done = new HarmonyMethod(typeof(PageHooks), nameof(Done));
        var after = new HarmonyMethod(typeof(PageHooks), nameof(After));
        try
        {
            foreach (var (target, prefix, hasDone, recorded) in patches)
                h.Patch(target, prefix: new HarmonyMethod(typeof(PageHooks), prefix),
                    postfix: recorded ? after : prefix == nameof(EndScrollView) ? new HarmonyMethod(typeof(PageHooks), nameof(EndedScrollView)) : null,
                    finalizer: hasDone ? done : null);
        }
        catch { h.UnpatchSelf(); throw; }
    }

    // Runs whether the prefix skipped the original or not: the item is done (Celestine closes a row after its header's End).
    static void After() => S.After();
    static bool Shown(PageDecision d) => _inLayout = d.Act == PageAct.Show;
    // A finalizer, so a control that throws can't leave the flag set.
    static void Done() => _inLayout = false;
    // A skipped control whose returned value differs from the incoming one: GUI.changed, as the control would set it.
    // Its own method so the tests (off Unity, where GUI.changed is native) can patch it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Changed() => GUI.changed = true;
    static PageItem Item(PageControl k, string? text, string value = "", float min = 0, float max = 0) => new(k, text ?? "", value, 0, 0, min, max);

    // ---- GUILayout controls ----
    static bool Toggle(bool value, GUIContent content, ref bool __result, ref GUILayoutOption[]? options)
    {
        if (!S.Active) return true;
        var d = S.Next(Item(PageControl.Toggle, content?.text, value ? "1" : "0"));
        if (Shown(d)) { options = Scaled(options); return true; }
        __result = d.Act == PageAct.Hide ? value : d.Value == "1";
        if (__result != value) Changed();
        return false;
    }

    static bool Button(GUIContent content, ref GUIStyle style, ref bool __result, ref GUILayoutOption[]? options)
    {
        if (!S.Active) return true;
        var d = S.Next(Item(PageControl.Button, content?.text));
        if (Shown(d))
        {
            options = Scaled(options);
            // In a scroll view (JRP's font list, each button in its own font) nothing is "chosen": a list row instead.
            if (S.Scrolls > 0) { if (ListButton != null && style == GUI.skin.button) style = ListButton; }
            else if (Styles != null && style != null)
            {
                var skin = GUI.skin.button;
                if (style != skin) style = Styles.ModSized(style, skin);
                if (Chosen(content?.text, style == skin, style.fontStyle is FontStyle.Bold or FontStyle.BoldAndItalic, style.font != null && style.font.name.IndexOf("bold", StringComparison.OrdinalIgnoreCase) >= 0)) style = Styles.ChosenButton(style);
            }
            return true;
        }
        __result = d.Act != PageAct.Hide && d.Value == "1";
        if (__result) Changed();
        return false;
    }

    // __0: the text, GUIContent or Texture the overload takes.
    static bool Label(object __0, ref GUILayoutOption[]? options)
    {
        if (!S.Active) return true;
        if (!Shown(S.Next(Item(PageControl.Label, __0 as string ?? (__0 as GUIContent)?.text)))) return false;
        options = Scaled(options);
        return true;
    }

    static bool TextField(string? text, ref string? __result, ref GUILayoutOption[]? options)
    {
        if (!S.Active) return true;
        var d = S.Next(Item(PageControl.TextField, "", text ?? ""));
        if (d.Act == PageAct.Show) { options = Scaled(options); return true; }
        __result = d.Act == PageAct.Override ? d.Value : text;
        if (__result != text) Changed();
        return false;
    }

    static bool Slider(float value, float leftValue, float rightValue, ref float __result, ref GUILayoutOption[]? options)
    {
        if (!S.Active) return true;
        var d = S.Next(Item(PageControl.Slider, "", value.ToString("R", Inv), leftValue, rightValue));
        if (Shown(d)) { options = Scaled(options); return true; }
        __result = d.Act == PageAct.Override && float.TryParse(d.Value, NumberStyles.Float, Inv, out var v) ? v : value;
        if (__result != value) Changed();
        return false;
    }

    static bool Space(ref float pixels)
    {
        if (!S.Active) return true;
        if (S.Next(Item(PageControl.Space, "", pixels.ToString("R", Inv))).Act != PageAct.Show) return false;
        if (Styles != null) pixels *= Styles.Scale; // recorded unscaled, drawn at the menu's scale
        return true;
    }

    // A hidden Begin opens no layout group and its End (hidden by PageSession) closes none, in every pass alike.
    static bool Group(PageControl k) => !S.Active || S.Next(Item(k, "")).Act == PageAct.Show;
    static bool BeginHorizontal() => Group(PageControl.BeginHorizontal);
    static bool EndHorizontal() => Group(PageControl.EndHorizontal);
    static bool BeginVertical() => Group(PageControl.BeginVertical);
    static bool EndVertical() => Group(PageControl.EndVertical);

    // ---- not recorded: skipped inside a hidden group ----
    static bool Unhidden() => !S.InHiddenGroup;

    static bool ScrollView(Vector2 scrollPosition, ref Vector2 __result, ref GUILayoutOption[]? options)
    {
        if (S.InHiddenGroup) { __result = scrollPosition; return false; }
        if (!S.Active) return true;
        if (S.Scrolls++ == 0 && S.ScrollViews++ == 0 && S.ScrollTarget > 0) options = Taller(options, S.ScrollTarget);
        return true;
    }

    // __state: the mod's first outermost scroll view closes, so the postfix may measure it.
    static bool EndScrollView(out bool __state)
    {
        __state = false;
        if (S.InHiddenGroup) return false;
        if (S.Active && S.Scrolls > 0) __state = --S.Scrolls == 0 && S.ScrollViews == 1;
        return true;
    }

    static void EndedScrollView(bool __state)
    {
        if (__state && Event.current.type == EventType.Repaint) S.ScrollHeight = GUILayoutUtility.GetLastRect().height;
    }

    /// <summary>The options with a fixed Height under <paramref name="height"/> raised to it: a copy, the mod's array untouched.</summary>
    /// <summary>
    /// A mod's width and height options (fixed, min, max) at the menu's scale, in a copy: mods size them in unscaled
    /// pixels, as under UMM, while Celestine scales their text, so a GUILayout.Width(120) button clipped its label.
    /// </summary>
    internal static GUILayoutOption[]? Scaled(GUILayoutOption[]? options)
    {
        var k = Styles?.Scale ?? 1f;
        if (options == null || options.Length == 0 || k == 1f) return options;
        GUILayoutOption[]? o = null;
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i] == null || OptionValue.GetValue(options[i]) is not float v) continue;
            var scaled = (int)OptionType.GetValue(options[i]) switch
            {
                0 => GUILayout.Width(v * k), 1 => GUILayout.Height(v * k), 2 => GUILayout.MinWidth(v * k),
                3 => GUILayout.MaxWidth(v * k), 4 => GUILayout.MinHeight(v * k), 5 => GUILayout.MaxHeight(v * k), _ => null,
            };
            if (scaled == null) continue;
            o ??= (GUILayoutOption[])options.Clone();
            o[i] = scaled;
        }
        return o ?? options;
    }

    internal static GUILayoutOption[]? Taller(GUILayoutOption[]? options, float height)
    {
        if (options == null) return null;
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i] == null || (int)OptionType.GetValue(options[i]) != FixedHeight || OptionValue.GetValue(options[i]) is not float h || h >= height) continue;
            var o = (GUILayoutOption[])options.Clone();
            o[i] = GUILayout.Height(height);
            return o;
        }
        return options;
    }

    // ---- fixed-rect GUI.* draws ----
    static bool Fixed(string? text) => !S.Active || _inLayout || S.Next(Item(PageControl.FixedRect, text)).Act == PageAct.Show;
    static bool FixedLabel(GUIContent content) => Fixed(content?.text);
    static bool FixedButton(GUIContent content, ref bool __result) { __result = false; return Fixed(content?.text); }
    static bool FixedToggle(bool value, GUIContent content, ref bool __result) { __result = value; return Fixed(content?.text); }
    static bool FixedTextField(string? text, ref string? __result) { __result = text; return Fixed(""); }
    static bool FixedSlider(float value, ref float __result) { __result = value; return Fixed(""); }
}
