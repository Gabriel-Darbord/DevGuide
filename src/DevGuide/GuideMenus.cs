using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Memory;

namespace DevGuide;

// Which game menus are on screen, read only: for steps that finish by
// themselves when a menu opens, and to name menus in events.log. The game's
// GUI units sit on one of the 32 move lines of the sMhUnit singleton (sUnit.mMoveLine
// at +0x38, 0xF8 apart; the line's first unit at +0x48, the next at +0x30;
// unit flags at +0x14, bit 4 set while shown: seen live on 2026-12-19 for
// MenuTools). The line type is checked by name; a mismatch turns this off.
internal sealed class GuideMenus
{
    private const int Lines = 32, LinesOffset = 0x38, LineSize = 0xF8, LineTop = 0x48, UnitNext = 0x30, UnitFlags = 0x14, MaxUnits = 5000;
    private const uint ShownBit = 0x10;
    private static readonly HashSet<string> NotMenus = new(StringComparer.Ordinal)
    {
        "uGUIChat", "uGUIChatSimplicity", "uGUICommonTimer", "uGUICollaboQuestProcess", "uGUICommonSaving",
        "uGUICommonSaveLoad", "uGUICommonLoading", "uGUICommonSubtitle", "uGUITypewriterSaving",
    };

    private nint _system;
    private int _guiLine = -1;
    private long _nextSearch;
    private readonly Dictionary<nint, string> _classes = new();

    public string Error { get; private set; } = "";
    public string[] Shown { get; private set; } = [];

    public void Update()
    {
        if (Error.Length > 0) return;
        if (_guiLine < 0 && !Find()) { Shown = []; return; }
        var shown = new List<string>();
        int gui = 0;
        foreach (var unit in Units(_guiLine))
        {
            var name = ClassOf(unit);
            if (!name.StartsWith("uGUI", StringComparison.Ordinal)) continue;
            gui++;
            if (name.StartsWith("uGUIHud", StringComparison.Ordinal) || name.StartsWith("uGUIAnnounce", StringComparison.Ordinal) || NotMenus.Contains(name)) continue;
            if ((MemoryUtil.Read<uint>(unit + UnitFlags) & ShownBit) != 0) shown.Add(GuideRules.ShortName(name));
        }
        if (gui == 0) _guiLine = -1;   // the game rebuilt its lines: search again
        Shown = shown.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    private bool Find()
    {
        if (Environment.TickCount64 < _nextSearch) return false;
        _nextSearch = Environment.TickCount64 + 2000;
        var system = SingletonManager.GetSingleton("sMhUnit");
        if (system is null || system.Instance == 0) return false;
        _system = system.Instance;
        var lineType = new MtObject(Line(0)).GetDti()?.Name;
        if (lineType != "sUnit::MoveLine")
        {
            Error = $"unexpected game layout (line type {lineType ?? "none"}), menus not read";
            Log.Error($"[DevGuide] {Error}");
            return false;
        }
        int best = 0;
        for (int line = 0; line < Lines; line++)
        {
            int gui = Units(line).Count(u => ClassOf(u).StartsWith("uGUI", StringComparison.Ordinal));
            if (gui > best) { best = gui; _guiLine = line; }
        }
        return _guiLine >= 0;
    }

    private nint Line(int index) => _system + LinesOffset + index * LineSize;

    private IEnumerable<nint> Units(int line)
    {
        nint unit = MemoryUtil.Read<nint>(Line(line) + LineTop);
        for (int count = 0; unit != 0 && count < MaxUnits; count++)
        {
            yield return unit;
            unit = MemoryUtil.Read<nint>(unit + UnitNext);
        }
    }

    private string ClassOf(nint unit)
    {
        nint vtable = MemoryUtil.Read<nint>(unit);
        if (_classes.TryGetValue(vtable, out var name)) return name;
        name = new MtObject(unit).GetDti()?.Name ?? "";
        _classes[vtable] = name;
        return name;
    }
}
