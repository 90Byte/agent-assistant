using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AgentAssistant;

/// <summary>
/// UI strings. English and Korean are built in; more languages can be added as lang/&lt;code&gt;.json in the settings folder.
/// Format: { "name": "日本語", "strings": { "menu.quit": "終了", ... } }  (missing keys fall back to English)
/// Template: AgentAssistant --export-lang en en.json
/// </summary>
public static class L
{
    public const string Auto = "auto";

    private static readonly Dictionary<string, string> En = new()
    {
        ["lang.name"] = "English",
        ["lang.auto"] = "Automatic (system language)",
        ["menu.language"] = "Language",

        ["kind.permission"] = "Needs approval",
        ["kind.request"] = "Request",
        ["kind.question"] = "Question",
        ["kind.idle"] = "Waiting for input",
        ["kind.done"] = "Done",
        ["kind.error"] = "Error",
        ["kind.info"] = "Notice",

        ["title.permission"] = "{0} is waiting for approval",
        ["title.request"] = "{0} needs you",
        ["title.question"] = "{0} has a question",
        ["title.idle"] = "{0} is waiting for you",
        ["title.done"] = "{0} finished",
        ["title.error"] = "{0} ran into a problem",
        ["title.info"] = "Message from {0}",
        ["msg.done"] = "The turn is over. Waiting for your next instruction.",
        ["msg.default"] = "Please take a look.",
        ["agent.default"] = "Agent",

        ["footer.dismiss"] = "click to dismiss",
        ["footer.more"] = "{0} more waiting · click for next",

        ["menu.clearAll"] = "Clear all notifications ({0})",
        ["menu.test"] = "Test notification",
        ["menu.character"] = "Character",
        ["menu.size"] = "Size",
        ["menu.size.hint"] = "Fine-tune: Ctrl + mouse wheel over the character",
        ["menu.size.hint.mac"] = "Fine-tune: ⌘ + scroll over the character",
        ["menu.importAcs"] = "Import character file (.acs)…",
        ["menu.guide"] = "How to use the original characters",
        ["menu.sound"] = "Sound",
        ["menu.hideWhenIdle"] = "Hide when there is nothing to show",
        ["menu.hide"] = "Hide",
        ["menu.hideCharacter"] = "Hide the character",
        ["menu.showCharacter"] = "Show the character",
        ["menu.autostart.win"] = "Start with Windows",
        ["menu.autostart.mac"] = "Open at login",
        ["menu.openConfig"] = "Open settings folder",
        ["menu.openConfigIn"] = "Open settings folder ({0})",
        ["menu.quit"] = "Quit",
        ["char.builtin"] = "Clipper (built-in)",
        ["fm.win"] = "Explorer",
        ["fm.mac"] = "Finder",
        ["tray.pending"] = "Agent Assistant - {0} waiting",

        ["test.title"] = "Hi! I'm Clipper",
        ["test.message"] = "It looks like your agent needs a hand.\nWhen there is an approval or a request, I'll let you know like this.",

        ["guide.title"] = "Hi! I'm Clipper, your agent assistant",
        ["guide.message"] = "I can play the original Microsoft Agent characters too: Clippy, Merlin, Genie, Rover…\n" +
                            "They were distributed by Microsoft and with Office 97–2003, and Microsoft still owns them, " +
                            "so this app can't include them.\n" +
                            "If you have a character's .acs file (Clippy is CLIPPIT.ACS), just drag it onto me, " +
                            "or use [Choose .acs file].\n" +
                            "You can see this again from the {0} menu > \"How to use the original characters\".",
        ["guide.where.tray"] = "tray icon",
        ["guide.where.menubar"] = "menu bar icon",
        ["guide.btn.search"] = "Search the web",
        ["guide.btn.pick"] = "Choose .acs file",
        ["guide.btn.later"] = "Later",

        ["pick.title"] = "Choose character files",
        ["pick.filter"] = "MS Agent characters (*.acs)",

        ["err.pick"] = "Couldn't open the file picker",
        ["err.import"] = "Couldn't import the character",
        ["err.onlyAcs"] = "{0}: only .acs files can be imported",
        ["err.unzip"] = " (unzip it first)",
        ["err.load"] = "Couldn't load the character",
        ["err.notFound"] = "Character '{0}' was not found, so the built-in Clipper is used.",
        ["err.acsRead"] = "Couldn't read '{0}.acs': {1}",
        ["err.packLoad"] = "Couldn't load character '{0}': {1}",
        ["err.notAcs"] = "Not an ACS character file. (The Office 97 .act format is not supported.)",
        ["err.port.title"] = "Can't receive notifications",
        ["err.port.message"] = "Couldn't open port {0}: {1}\nIf another program uses it, change \"port\" in the settings.",
    };

    private static readonly Dictionary<string, string> Ko = new()
    {
        ["lang.name"] = "한국어",
        ["lang.auto"] = "자동 (시스템 언어)",
        ["menu.language"] = "언어 (Language)",

        ["kind.permission"] = "권한 승인 필요",
        ["kind.request"] = "요청",
        ["kind.question"] = "질문",
        ["kind.idle"] = "입력 대기 중",
        ["kind.done"] = "작업 완료",
        ["kind.error"] = "오류",
        ["kind.info"] = "알림",

        ["title.permission"] = "{0} 승인 대기 중",
        ["title.request"] = "{0} 요청이 있어요",
        ["title.question"] = "{0} 질문이 있어요",
        ["title.idle"] = "{0} 입력 대기 중",
        ["title.done"] = "{0} 작업이 끝났어요",
        ["title.error"] = "{0} 문제가 생겼어요",
        ["title.info"] = "{0} 알림",
        ["msg.done"] = "턴이 끝났어요. 다음 지시를 기다리고 있어요.",
        ["msg.default"] = "확인이 필요해요.",
        ["agent.default"] = "에이전트",

        ["footer.dismiss"] = "클릭하면 닫힘",
        ["footer.more"] = "대기 중 {0}건 더 · 클릭하면 다음",

        ["menu.clearAll"] = "알림 모두 지우기 ({0})",
        ["menu.test"] = "테스트 알림",
        ["menu.character"] = "캐릭터",
        ["menu.size"] = "크기",
        ["menu.size.hint"] = "미세 조절: 캐릭터 위에서 Ctrl + 마우스 휠",
        ["menu.size.hint.mac"] = "미세 조절: 캐릭터 위에서 ⌘ + 스크롤",
        ["menu.importAcs"] = "캐릭터 파일(.acs) 가져오기…",
        ["menu.guide"] = "원본 캐릭터 적용 안내",
        ["menu.sound"] = "소리",
        ["menu.hideWhenIdle"] = "알림 없을 때 숨기기",
        ["menu.hide"] = "숨기기",
        ["menu.hideCharacter"] = "캐릭터 숨기기",
        ["menu.showCharacter"] = "캐릭터 보이기",
        ["menu.autostart.win"] = "Windows 시작 시 실행",
        ["menu.autostart.mac"] = "로그인 시 실행",
        ["menu.openConfig"] = "설정 폴더 열기",
        ["menu.openConfigIn"] = "설정 폴더 열기 ({0})",
        ["menu.quit"] = "종료",
        ["char.builtin"] = "클리퍼 (내장)",
        ["fm.win"] = "탐색기",
        ["fm.mac"] = "Finder",
        ["tray.pending"] = "Agent Assistant - 대기 중 {0}건",

        ["test.title"] = "안녕하세요! 저는 클리퍼예요",
        ["test.message"] = "에이전트가 당신의 도움이 필요해 보이네요.\n권한 승인이나 요청이 오면 이렇게 알려드릴게요.",

        ["guide.title"] = "안녕하세요! 저는 에이전트 어시스턴트 클리퍼예요",
        ["guide.message"] = "저는 원조 Microsoft Agent 캐릭터(클리피, Merlin, Genie, Rover…)도 재생할 수 있어요.\n" +
                            "원래 Microsoft 와 Office 97–2003 이 배포한 캐릭터라 저작권이 Microsoft 에 있어서, " +
                            "이 앱에는 넣을 수 없어요.\n" +
                            "캐릭터의 .acs 파일(클리피는 CLIPPIT.ACS)이 있다면 저한테 끌어다 놓거나 " +
                            "[.acs 파일 선택] 으로 고르면 끝!\n" +
                            "이 안내는 {0} 메뉴 > '원본 캐릭터 적용 안내' 에서 다시 볼 수 있어요.",
        ["guide.where.tray"] = "트레이 아이콘",
        ["guide.where.menubar"] = "메뉴 막대 아이콘",
        ["guide.btn.search"] = "웹에서 검색",
        ["guide.btn.pick"] = ".acs 파일 선택",
        ["guide.btn.later"] = "다음에",

        ["pick.title"] = "캐릭터 파일 선택",
        ["pick.filter"] = "MS Agent 캐릭터 (*.acs)",

        ["err.pick"] = "파일 선택 창을 열지 못했어요",
        ["err.import"] = "캐릭터를 가져오지 못했어요",
        ["err.onlyAcs"] = "{0}: .acs 파일만 가져올 수 있어요",
        ["err.unzip"] = " (zip 은 먼저 압축을 풀어 주세요)",
        ["err.load"] = "캐릭터를 불러오지 못했어요",
        ["err.notFound"] = "캐릭터 '{0}' 를 찾을 수 없어 기본 클리퍼를 씁니다.",
        ["err.acsRead"] = "'{0}.acs' 를 읽지 못했습니다: {1}",
        ["err.packLoad"] = "캐릭터 '{0}' 로드 실패: {1}",
        ["err.notAcs"] = "ACS 캐릭터 파일이 아닙니다. (Office 97 의 .act 형식은 지원하지 않아요)",
        ["err.port.title"] = "알림을 받을 수 없어요",
        ["err.port.message"] = "포트 {0} 를 열지 못했습니다: {1}\n다른 프로그램이 쓰고 있다면 설정에서 port 를 바꾸세요.",
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Languages =
        new(StringComparer.OrdinalIgnoreCase) { ["en"] = En, ["ko"] = Ko };

    private static Dictionary<string, string> _current = En;

    /// <summary>The language code in effect.</summary>
    public static string Current { get; private set; } = "en";

    public static string LangDir => Path.Combine(AppConfig.Dir, "lang");

    /// <summary>Loads lang/*.json from the settings folder, adding languages or overriding built-in strings.</summary>
    public static void LoadExternal()
    {
        try
        {
            if (!Directory.Exists(LangDir)) return;
            foreach (var file in Directory.GetFiles(LangDir, "*.json"))
            {
                try
                {
                    var code = Path.GetFileNameWithoutExtension(file);
                    using var doc = JsonDocument.Parse(File.ReadAllText(file),
                        new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    var dict = Languages.TryGetValue(code, out var existing)
                        ? new Dictionary<string, string>(existing) : new Dictionary<string, string>();
                    if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                        dict["lang.name"] = n.GetString()!;
                    if (doc.RootElement.TryGetProperty("strings", out var strings))
                        foreach (var p in strings.EnumerateObject())
                            if (p.Value.ValueKind == JsonValueKind.String) dict[p.Name] = p.Value.GetString()!;
                    Languages[code] = dict;
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>Applies the config's language value ("auto" or a code).</summary>
    public static void Apply(string? setting)
    {
        string code = string.IsNullOrEmpty(setting) || setting == Auto ? SystemLanguage() : setting;
        if (!Languages.ContainsKey(code)) code = "en";
        Current = code;
        _current = Languages[code];
    }

    public static string SystemLanguage()
    {
        var c = CultureInfo.CurrentUICulture;
        // Prefer an exact match such as zh-Hant, otherwise the two-letter code
        if (Languages.ContainsKey(c.Name)) return c.Name;
        return c.TwoLetterISOLanguageName;
    }

    /// <summary>(code, display name) pairs.</summary>
    public static IEnumerable<(string Code, string Name)> Available() =>
        Languages.OrderBy(kv => kv.Key == "en" ? 0 : 1).ThenBy(kv => kv.Key)
                 .Select(kv => (kv.Key, kv.Value.TryGetValue("lang.name", out var n) ? n : kv.Key));

    /// <summary>A built-in dictionary (for tests and tooling).</summary>
    internal static IReadOnlyDictionary<string, string> Builtin(string code) => code == "ko" ? Ko : En;

    public static string T(string key) =>
        _current.TryGetValue(key, out var v) ? v : En.TryGetValue(key, out var e) ? e : key;

    public static string T(string key, params object?[] args)
    {
        try { return string.Format(T(key), args); }
        catch (FormatException) { return T(key); }
    }

    /// <summary>Writes a translation template: AgentAssistant --export-lang en en.json</summary>
    public static void Export(string code, string path)
    {
        var src = Languages.TryGetValue(code, out var d) ? d : En;
        var merged = En.Keys.ToDictionary(k => k, k => src.TryGetValue(k, out var v) ? v : En[k]);
        var json = JsonSerializer.Serialize(new { name = merged["lang.name"], strings = merged },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(path, json);
    }
}
