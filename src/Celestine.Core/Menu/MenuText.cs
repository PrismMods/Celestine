using System;
using System.Collections.Generic;
using System.Globalization;

namespace Celestine;

/// <summary>The menu's language: English, Korean (owner-checked) or Simplified Chinese (machine translated).</summary>
public enum MenuLang { En, Ko, Zh }

/// <summary>
/// The menu's and the loading screen's text, keyed by the English. A key the table lacks shows as written, so a missed
/// string reads English rather than failing. Log lines, loader error reasons and mods' own text are not translated.
/// </summary>
public static class MenuText
{
    public static MenuLang Current { get; set; }

    public static string T(string en) =>
        Current == MenuLang.En || !Table.TryGetValue(en, out var t) ? en : Current == MenuLang.Ko ? t.Ko : t.Zh;

    public static string T(string en, params object[] args) => string.Format(CultureInfo.InvariantCulture, T(en), args);

    /// <summary>The menu language for ADOFAI's own (a UnityEngine.SystemLanguage value): Korean, Chinese or English.</summary>
    public static MenuLang FromGame(int systemLanguage) => systemLanguage switch
    {
        23 => MenuLang.Ko,     // Korean
        40 or 6 => MenuLang.Zh, // ChineseSimplified, Chinese
        _ => MenuLang.En,
    };

    /// <summary>The setting (0 the game's language, 1 English, 2 Korean, 3 Chinese) over the game's language, if read.</summary>
    public static MenuLang Resolve(int setting, int? gameLanguage) => setting switch
    {
        1 => MenuLang.En,
        2 => MenuLang.Ko,
        3 => MenuLang.Zh,
        _ => gameLanguage is { } g ? FromGame(g) : MenuLang.En,
    };

    /// <summary>ADOFAI's language (RDString.language), or null when it can't be read.</summary>
    public static int? GameLanguage()
    {
        try { return Type.GetType("RDString, Assembly-CSharp")?.GetField("language")?.GetValue(null) is Enum e ? Convert.ToInt32(e) : null; }
        catch { return null; }
    }

    public static readonly IReadOnlyDictionary<string, (string Ko, string Zh)> Table = new Dictionary<string, (string, string)>
    {
        // Menu
        ["{0} to toggle"] = ("{0}(으)로 열고 닫기", "按 {0} 打开/关闭"),
        ["No mods"] = ("모드 없음", "没有模组"),
        ["{0} of {1} loaded"] = ("{1}개 중 {0}개 로드됨", "已加载 {0}/{1}"),
        ["Close"] = ("닫기", "关闭"),
        ["On"] = ("켬", "开"),
        ["Off"] = ("끔", "关"),
        ["Put mods in the game's Mods folder, each with a mod.json."] = ("게임의 Mods 폴더에 모드를 넣으세요. 모드마다 mod.json이 있어야 합니다.", "请将模组放入游戏的 Mods 文件夹，每个模组需附带 mod.json。"),
        ["Its settings had an error; see celestine/Logs/latest.log"] = ("설정에서 오류가 났습니다. celestine/Logs/latest.log를 확인하세요", "其设置出错；请查看 celestine/Logs/latest.log"),
        ["Loaded"] = ("로드됨", "已加载"),
        ["Failed"] = ("실패", "失败"),
        ["Skipped"] = ("건너뜀", "已跳过"),
        ["Unsupported"] = ("지원 안 됨", "不支持"),
        ["Overview"] = ("개요", "概览"),
        ["Needs attention"] = ("확인 필요", "需要处理"),
        ["Every mod loaded."] = ("모든 모드가 로드되었습니다.", "所有模组均已加载。"),
        ["Open Mods folder"] = ("Mods 폴더 열기", "打开 Mods 文件夹"),
        ["Open log"] = ("로그 열기", "打开日志"),
        ["Settings"] = ("설정", "设置"),
        ["Menu key"] = ("메뉴 키", "菜单键"),
        ["Press keys… (Esc cancels)"] = ("키를 누르세요… (Esc로 취소)", "请按键…（Esc 取消）"),
        ["Press a key… (Esc cancels)"] = ("키를 누르세요… (Esc로 취소)", "请按键…（Esc 取消）"),
        ["Menu size"] = ("메뉴 크기", "菜单大小"),
        ["Apply"] = ("적용", "应用"),
        ["Language"] = ("언어", "语言"),
        ["Game language"] = ("게임 언어", "跟随游戏"),
        ["Reload"] = ("다시 불러오기", "重新加载"),
        ["Not loaded."] = ("로드되지 않았습니다.", "未加载。"),
        ["Settings hidden after an error; see celestine/Logs/latest.log"] = ("오류로 설정을 숨겼습니다. celestine/Logs/latest.log를 확인하세요", "设置出错后已隐藏；请查看 celestine/Logs/latest.log"),
        ["Opens its own menu with {0}."] = ("{0}(으)로 자체 메뉴를 엽니다.", "按 {0} 打开其自带菜单。"),
        ["Open menu"] = ("메뉴 열기", "打开菜单"),
        ["Settings unavailable. Install or enable JALib and restart the game."] =
            ("설정을 불러올 수 없습니다. JALib을 설치하거나 활성화한 후 게임을 다시 시작하세요.", "无法加载设置。请安装或启用 JALib，然后重新启动游戏。"),
        ["Waiting for JALib to finish loading settings."] =
            ("JALib이 설정을 불러오는 중입니다.", "正在等待 JALib 加载设置。"),
        ["No settings here. If it has its own menu, open and close that menu with its shortcut; the shortcut then shows here."] =
            ("여기에는 설정이 없습니다. 자체 메뉴가 있다면 단축키로 한 번 열었다 닫아 주세요. 그러면 단축키가 여기에 표시됩니다.", "此处没有设置。如果它有自带菜单，请用快捷键打开再关闭一次，快捷键随后会显示在这里。"),
        ["The old copy stays in memory until the game quits."] = ("이전 버전은 게임을 끌 때까지 메모리에 남습니다.", "旧版本会留在内存中，直到游戏退出。"),
        ["Also reloads: {0}"] = ("함께 다시 불러옴: {0}", "同时重新加载：{0}"),
        ["Also turns off: {0}"] = ("함께 꺼짐: {0}", "同时关闭：{0}"),
        ["Also turns on: {0}"] = ("함께 켜짐: {0}", "同时开启：{0}"),
        ["{0} change needs a restart"] = ("재시작해야 적용되는 변경 {0}개", "{0} 项更改需要重启"),
        ["{0} changes need a restart"] = ("재시작해야 적용되는 변경 {0}개", "{0} 项更改需要重启"),
        ["Restart"] = ("재시작", "重启"),
        ["Cancel"] = ("취소", "取消"),
        ["Restart the game? Unsaved level changes are lost."] = ("게임을 재시작할까요? 저장하지 않은 레벨 변경 사항은 사라집니다.", "要重启游戏吗？未保存的关卡更改将会丢失。"),
        ["Couldn't restart: {0}. Restart the game yourself."] = ("재시작하지 못했습니다: {0}. 게임을 직접 다시 시작하세요.", "无法重启：{0}。请手动重启游戏。"),
        ["unknown"] = ("알 수 없음", "未知"),
        // Compatibility diagnosis
        ["{0} is causing errors"] = ("{0} 모드에서 오류가 나고 있습니다", "{0} 正在导致错误"),
        ["One of these mods is causing errors: {0}"] = ("이 중 한 모드에서 오류가 나고 있습니다: {0}", "其中一个模组正在导致错误：{0}"),
        ["{0} doesn't work with Celestine"] = ("{0} 모드는 Celestine에서 작동하지 않습니다", "{0} 无法在 Celestine 中使用"),
        ["It only accepts official UnityModManager, so Celestine didn't start it."] =
            ("공식 UnityModManager만 허용하는 모드라 Celestine이 시작하지 않았습니다.", "它只接受官方 UnityModManager，因此 Celestine 没有启动它。"),
        ["Made for a different game version"] = ("다른 게임 버전용으로 만들어졌습니다", "是为其他游戏版本制作的"),
        // Celestine Client's updates.json
        ["Update {0} available in Celestine Client"] = ("Celestine Client에서 {0} 업데이트 가능", "可在 Celestine Client 中更新到 {0}"),
        ["Made for game {0}"] = ("게임 {0}용으로 만들어졌습니다", "为游戏 {0} 制作"),
        ["Switch the game to the {0} branch"] = ("게임을 {0} 브랜치로 바꾸세요", "请将游戏切换到 {0} 分支"),
        ["Update the game in Steam"] = ("Steam에서 게임을 업데이트하세요", "请在 Steam 中更新游戏"),
        ["Wait for a mod update"] = ("모드 업데이트를 기다리세요", "请等待模组更新"),
        ["Missing something it needs: {0}"] = ("필요한 것이 없습니다: {0}", "缺少所需的内容：{0}"),
        ["Error in the mod"] = ("모드 자체의 오류", "模组自身出错"),
        ["Turn it off, or update it if a newer version exists"] = ("끄거나, 새 버전이 있다면 업데이트하세요", "请将其关闭，或在有新版本时更新"),
        ["Turn it off and tell its author"] = ("끄고 제작자에게 알려 주세요", "请将其关闭并告知作者"),
        ["{0} and {1} change the same game code ({2})"] = ("{0}, {1}: 같은 게임 코드를 바꿉니다 ({2})", "{0} 与 {1} 修改了同一段游戏代码（{2}）"),
        ["These two mods change the same game code; turn one of them off."] = ("두 모드가 같은 게임 코드를 바꿉니다. 하나를 꺼 주세요", "这两个模组修改了同一段游戏代码，请关闭其中一个"),
        ["Turn off"] = ("끄기", "关闭"),
        ["Turn on"] = ("켜기", "开启"),
        ["Ignore"] = ("무시", "忽略"),
        ["Don't ask again"] = ("다시 묻지 않기", "不再提示"),
        ["Update"] = ("업데이트", "更新"),
        ["{0} was turned off because the game closed while it was starting"] = ("{0} 시작 중에 게임이 종료되어 이 모드를 껐습니다", "游戏在启动 {0} 时关闭了，因此已将其关闭"),
        ["Turn back on"] = ("다시 켜기", "重新开启"),
        ["Keep off"] = ("계속 끄기", "保持关闭"),
        ["Problems"] = ("문제", "问题"),
        ["Details"] = ("자세히", "详情"),
        ["{0} errors"] = ("오류 {0}회", "{0} 次错误"),
        ["1 error"] = ("오류 1회", "1 次错误"),
        ["Animation"] = ("애니메이션", "动画"),
        ["Turned off. Turn it on to change its settings."] = ("꺼져 있습니다. 설정을 바꾸려면 켜세요.", "已关闭。打开后可更改设置。"),
        ["{0} ms"] = ("{0}ms", "{0} 毫秒"),
        ["Notify me about this mod"] = ("이 모드 알림 받기", "接收此模组的提醒"),
        // Overview counts
        ["{0} loaded"] = ("{0}개 로드됨", "{0} 个已加载"),
        ["{0} off"] = ("{0}개 꺼짐", "{0} 个已关闭"),
        ["{0} failed"] = ("{0}개 실패", "{0} 个失败"),
        ["{0} skipped"] = ("{0}개 건너뜀", "{0} 个已跳过"),
        ["{0} unsupported"] = ("{0}개 지원 안 됨", "{0} 个不支持"),
        // Loading screen
        ["Loading {0} · {1} of {2} mods"] = ("{0} 로드 중 · {2}개 중 {1}번째", "正在加载 {0} · 第 {1}/{2} 个模组"),
        ["Loading mods"] = ("모드 로드 중", "正在加载模组"),
        ["Preparing menu"] = ("메뉴 준비 중", "正在准备菜单"),
        ["{0} mods loaded"] = ("모드 {0}개 로드됨", "已加载 {0} 个模组"),
        ["{0} of {1} mods loaded"] = ("모드 {1}개 중 {0}개 로드됨", "已加载 {0}/{1} 个模组"),
        ["Opening level select"] = ("레벨 선택 여는 중", "正在打开关卡选择"),
        ["Opening calibration"] = ("보정 화면 여는 중", "正在打开校准"),
        ["Starting ADOFAI"] = ("ADOFAI 시작 중", "正在启动 ADOFAI"),
        ["beta branch \"{0}\""] = ("베타 브랜치 \"{0}\"", "测试分支 \"{0}\""),
        ["continuing in {0} s · any key to continue now"] = ("{0}초 후 계속 · 아무 키나 누르면 바로 계속", "{0} 秒后继续 · 按任意键立即继续"),
        ["hide"] = ("숨기기", "隐藏"),
        ["details"] = ("자세히", "详情"),
        ["GAME"] = ("게임", "游戏"),
        ["Startup"] = ("시작", "启动"),
        ["{0} steps · {1} s"] = ("{0}단계 · {1}초", "{0} 步 · {1} 秒"),
        ["MODS · {0} OF {1}"] = ("모드 · {1}개 중 {0}개", "模组 · {0}/{1}"),
        ["failed"] = ("실패", "失败"),
        ["skipped"] = ("건너뜀", "已跳过"),
        ["off"] = ("꺼짐", "已关闭"),
    };
}
