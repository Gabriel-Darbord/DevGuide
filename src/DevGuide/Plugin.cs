using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using ImGuiNET;
using SharpPluginLoader.Core;

namespace DevGuide;

// An in-game checklist for testing mods with Claude without leaving the game.
// Claude writes guide.json in the guide folder; this window shows the steps,
// the hunter answers with keys or buttons, and every answer goes to
// events.log (and progress.json), which Claude and the workspace watcher read.
// Steps may finish by themselves (a menu opens, a quest starts or ends) and
// may draw a frame over part of the screen. Reads the game (menus on screen),
// never writes it. Settings: %APPDATA%\DevGuide\settings.json.
public sealed class Plugin : IPlugin
{
    public string Name => "DevGuide";
    public string Author => "DevGuide";
    private static readonly string Version = typeof(Plugin).Assembly.GetName().Version!.ToString(3);

    private static readonly Vector4 Accent = new(.95f, .62f, .25f, 1), Dim = new(.62f, .64f, .70f, 1), Faint = new(.45f, .47f, .52f, 1),
        OnColor = new(.45f, .88f, .50f, 1), ValueColor = new(.93f, .93f, .96f, 1);
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevGuide", "settings.json");

    private sealed record View(string Title, string Message, string Status, Step? Step, int Index, int Count, (string Mark, string Text, bool Current)[] Lines,
        string Error, string Menus, bool Fresh, bool AllDone, DateTime Updated, (DateTime At, string Text)[] Messages,
        bool List, int ReadyPosition, int Ready, int Waiting, string Next, bool Finished, int Browsed, string CurrentWait);

    private readonly object _settingsGate = new();
    private readonly GuideMenus _menus = new();
    private readonly FreeCursor _cursor = new();
    private readonly ConcurrentQueue<(string Kind, string Answer)> _actions = new();
    private readonly Dictionary<int, bool> _keys = new();
    private Settings _settings = new();
    private volatile View? _view;
    private volatile bool _visible = true, _resetWindow;
    private Guide _guide = new();
    private Progress _progress = new();
    private DateTime _guideTime;
    private string _error = "";
    private long _nextPoll, _freshUntil;
    private DateTime _updated;
    private readonly List<(DateTime At, string Text)> _messages = [];
    private volatile string _banner = "";
    private DateTime _bannerAt;
    private long _bannerUntil;
    private volatile bool _inQuest;
    private bool _wasInQuest;
    private string _note = "", _folderEdit = "";
    private string _selected = "";           // the item chosen with Ctrl+Up/Down ("" = automatic)
    private bool _restarted;                 // the game started after guide.json was written (AfterRestart items)
    private static readonly DateTime GameStart = System.Diagnostics.Process.GetCurrentProcess().StartTime;

    private GuideState State() => new(_restarted, _menus.Shown, _selected);
    private int CurrentIndex() => GuideRules.Current(_guide, _progress, State());

    public void OnLoad()
    {
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) is { } loaded)
                _settings = GuideRules.Sanitize(loaded);
        }
        catch (Exception error) { Log.Error($"[DevGuide] Settings not read, using defaults: {error.Message}"); }
        _visible = _settings.Visible;
        _folderEdit = _settings.Folder;
        Log.Info($"[DevGuide] {Version} loaded, guide folder {_settings.Folder}.");
    }

    public void OnUnload() { }
    public void OnQuestEnter(int questId) => _inQuest = true;
    public void OnQuestLeave(int questId) => _inQuest = false;

    // ------------------------------------------------------------ game thread
    public void OnUpdate(float deltaTime)
    {
        try
        {
            bool focused = GameFocused();
            _cursor.Poll(focused);
            if (focused) ReadKeys();
            long now = Environment.TickCount64;
            if (now >= _nextPoll)
            {
                _nextPoll = now + 250;
                PollGuide();
                try { _menus.Update(); } catch (Exception error) { Log.Error($"[DevGuide] Menus not read: {error.Message}"); }
                AutoFinish();
            }
            while (_actions.TryDequeue(out var action)) Act(action.Kind, action.Answer);
            Publish();
        }
        catch (Exception error) { _error = error.Message; Log.Error($"[DevGuide] {error}"); }
    }

    private void ReadKeys()
    {
        bool ctrl = Down(0x11);
        if (Pressed(0x2D) && ctrl) SetVisible(!_visible);           // Ctrl+Insert
        if (!ctrl) { for (int k = 0x30; k <= 0x39; k++) Pressed(k); Pressed(0x27); Pressed(0x25); Pressed(0x28); Pressed(0x26); return; }
        if (Pressed(0x26)) Act("previous", "");                     // Ctrl+Up: the item before, in priority order
        if (Pressed(0x28)) Act("next", "");                         // Ctrl+Down: the item after
        if (Pressed(0x27)) Act("done", "");                         // Ctrl+Right (Enter would open the chat)
        if (Pressed(0x25)) Act("back", "");                         // Ctrl+Left
        if (Pressed(0x30)) Act("problem", "");                      // Ctrl+0 (Ctrl+Down until 0.3.0)
        for (int k = 0x31; k <= 0x39; k++)                          // Ctrl+1..9 (top row; AZERTY gives the same keys)
            if (Pressed(k)) Act("choice", (k - 0x30).ToString());
    }

    private bool Pressed(int key)
    {
        bool down = Down(key), was = _keys.GetValueOrDefault(key);
        _keys[key] = down;
        return down && !was;
    }

    private void PollGuide()
    {
        var folder = _settings.Folder;
        var path = Path.Combine(folder, "guide.json");
        if (!File.Exists(path)) { _error = Directory.Exists(folder) ? "" : $"Guide folder not found: {folder}"; return; }
        var time = File.GetLastWriteTimeUtc(path);
        if (time == _guideTime) return;
        Guide guide;
        try { guide = GuideRules.Parse(File.ReadAllText(path)); }
        catch (IOException) { return; }                              // being written: next poll
        catch (Exception error) { _guideTime = time; _error = $"guide.json not read: {error.Message}"; return; }
        bool first = _guideTime == default;
        _guideTime = time; _error = "";
        bool newGuide = guide.Id != _guide.Id;
        var before = _guide;
        var written = File.GetLastWriteTime(path);
        _updated = written;
        if (guide.Message.Length > 0 && (_messages.Count == 0 || _messages[^1].Text != guide.Message))
        {
            _messages.Add((written, guide.Message));
            if (_messages.Count > 8) _messages.RemoveAt(0);
        }
        _guide = guide;
        _restarted = written < GameStart;
        if (newGuide)
        {
            _selected = "";
            _progress = ReadProgress(guide.Id);
            Event("", "loaded", guide.Title);
        }
        if (first && !GuideRules.Recent(written, DateTime.Now)) return;   // an old guide at game start: no notification
        _freshUntil = Environment.TickCount64 + 8000;
        if (!_visible) _visible = true;
        if (_settings.Banner)
        {
            _banner = GuideRules.Notice(before, guide, _progress.Steps.Count);
            _bannerAt = written;
            _bannerUntil = Environment.TickCount64 + 10000;
        }
        if (_settings.Sound) MessageBeep(0x40);
    }

    private Progress ReadProgress(string guideId)
    {
        try
        {
            var path = Path.Combine(_settings.Folder, "progress.json");
            if (File.Exists(path) && JsonSerializer.Deserialize<Progress>(File.ReadAllText(path), GuideRules.Json) is { } p && p.GuideId == guideId) return p;
        }
        catch (Exception error) { Log.Error($"[DevGuide] progress.json not read: {error.Message}"); }
        return new Progress { GuideId = guideId };
    }

    private void AutoFinish()
    {
        bool inQuest = _inQuest;
        if (_wasInQuest && !inQuest && _guide.Steps.Count > 0) QuestEnded();
        int index = CurrentIndex();
        if (index >= 0)
        {
            var step = _guide.Steps[index];
            if (GuideRules.MenuMatches(step, _menus.Shown)) Answer(step, "auto", "menu " + step.Menu);
            else if (GuideRules.QuestMatches(step, inQuest, _wasInQuest)) Answer(step, "auto", inQuest ? "quest started" : "quest ended");
        }
        _wasInQuest = inQuest;
    }

    // A quest ended: counted for AfterQuests and Every; items it makes ready are announced.
    private void QuestEnded()
    {
        var before = GuideRules.ReadyOrder(_guide, _progress, State()).ToHashSet();
        _progress.Quests++;
        SaveProgress();
        var now = GuideRules.ReadyOrder(_guide, _progress, State()).Where(i => !before.Contains(i)).Select(i => _guide.Steps[i].Text).ToList();
        Event("", "quest-end", $"{_progress.Quests} quests" + (now.Count > 0 ? "; ready: " + string.Join(" | ", now) : ""));
        if (now.Count == 0) return;
        _selected = "";
        if (!_visible) _visible = true;
        if (_settings.Banner)
        {
            _banner = now.Count == 1 ? $"Ready now: {now[0]}" : $"{now.Count} items ready now: {string.Join(", ", now)}";
            _bannerAt = DateTime.Now;
            _bannerUntil = Environment.TickCount64 + 10000;
        }
        if (_settings.Sound) MessageBeep(0x40);
    }

    private void Act(string kind, string answer)
    {
        int index = CurrentIndex();
        var step = index >= 0 ? _guide.Steps[index] : null;
        switch (kind)
        {
            case "done" when step is not null && step.Choices.Length == 0: Answer(step, "done", ""); break;
            case "choice" when step is not null && int.TryParse(answer, out var n) && n >= 1 && n <= step.Choices.Length:
                Answer(step, GuideRules.Postpones(_guide, step, step.Choices[n - 1]) ? "later" : "choice", step.Choices[n - 1]); break;
            case "problem" when step is not null: Answer(step, "problem", answer); break;
            case "next": _selected = GuideRules.Step(_guide, _progress, State(), 1); break;
            case "previous": _selected = GuideRules.Step(_guide, _progress, State(), -1); break;
            case "back":
                if (GuideRules.Back(_progress) is { } id) { SaveProgress(); Event(id, "back", ""); }
                break;
            case "note" when answer.Trim().Length > 0: Event(step?.Id ?? "", "note", answer.Trim()); break;
        }
    }

    private void Answer(Step step, string state, string answer)
    {
        GuideRules.Answer(_progress, step.Id, state, answer, DateTime.Now);
        SaveProgress();
        Event(step.Id, state, answer);
        _selected = "";
        if (CurrentIndex() < 0) Event("", GuideRules.Finished(_guide, _progress) ? "finished" : "waiting", "");
    }

    private void SaveProgress()
    {
        try
        {
            var path = Path.Combine(_settings.Folder, "progress.json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_progress, GuideRules.Json));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception error) { _error = $"progress not saved: {error.Message}"; }
    }

    private void Event(string stepId, string kind, string answer)
    {
        try
        {
            var line = GuideRules.EventLine(DateTime.Now, _guide.Id, stepId, kind, answer, string.Join(",", _menus.Shown), _inQuest);
            File.AppendAllText(Path.Combine(_settings.Folder, "events.log"), line + Environment.NewLine);
        }
        catch (Exception error) { _error = $"event not written: {error.Message}"; }
    }

    private void Publish()
    {
        var state = State();
        int index = GuideRules.Current(_guide, _progress, state);
        var ready = GuideRules.ReadyOrder(_guide, _progress, state);
        var reasons = _guide.Steps.Select(s => GuideRules.WaitReason(s, _progress, state)).ToArray();
        bool list = GuideRules.IsList(_guide);
        // Ready items first (in their order), then waiting ones, then done ones.
        var order = ready.Concat(Enumerable.Range(0, _guide.Steps.Count).Where(i => reasons[i] is not ("" or "done")))
            .Concat(Enumerable.Range(0, _guide.Steps.Count).Where(i => reasons[i] == "done"));
        var lines = (list ? order : Enumerable.Range(0, _guide.Steps.Count)).Select(i =>
        {
            var s = _guide.Steps[i];
            var r = _progress.Steps.GetValueOrDefault(s.Id);
            string reason = reasons[i];
            string mark = i == index ? ">" : reason == "" ? "o" : reason != "done" ? "-" : r?.State == "problem" ? "!" : "x";
            string text = s.Text + (r is { Answer.Length: > 0 } ? $"  ({r.Answer})" : "") + (reason is not ("" or "done") ? $"  [{reason}]" : "");
            return (mark, text, i == index);
        }).ToArray();
        int waiting = reasons.Count(r => r is not ("" or "done"));
        var next = Enumerable.Range(0, _guide.Steps.Count).Where(i => reasons[i] is not ("" or "done"))
            .Select(i => $"{_guide.Steps[i].Text} ({reasons[i]})").FirstOrDefault() ?? "";
        _view = new View(_guide.Title, _guide.Message, _guide.Status, index >= 0 ? _guide.Steps[index] : null, index, _guide.Steps.Count, lines,
            _error.Length > 0 ? _error : _menus.Error, string.Join(", ", _menus.Shown), Environment.TickCount64 < _freshUntil,
            _guide.Steps.Count > 0 && index < 0, _updated, _messages.ToArray(),
            list, GuideRules.Browse(_guide, _progress, state).IndexOf(index), ready.Count, waiting, next, GuideRules.Finished(_guide, _progress),
            GuideRules.Browse(_guide, _progress, state).Count, index >= 0 ? reasons[index] : "");
    }

    // ------------------------------------------------------------ render thread
    public void OnImGuiFreeRender()
    {
        _cursor.Render();
        var view = _view;
        var viewport = ImGui.GetMainViewport();
        if (Environment.TickCount64 < _bannerUntil && _banner is { Length: > 0 } banner) DrawBanner(viewport, banner, _bannerAt);
        if (view is null || !_visible) return;
        var settings = _settings;

        if (view.Step is { Highlight.Length: 4 } lit)
        {
            var h = lit.Highlight;
            var min = viewport.Pos + new Vector2(h[0], h[1]) * viewport.Size;
            var max = min + new Vector2(h[2], h[3]) * viewport.Size;
            float pulse = .55f + .45f * MathF.Sin((float)ImGui.GetTime() * 5);
            var draw = ImGui.GetForegroundDrawList();
            draw.AddRect(min, max, ImGui.GetColorU32(new Vector4(Accent.X, Accent.Y, Accent.Z, pulse)), 6, ImDrawFlags.None, 4);
            if (lit.HighlightLabel.Length > 0) draw.AddText(min + new Vector2(4, -22), ImGui.GetColorU32(Accent), lit.HighlightLabel);
        }

        var position = settings.X < 0 ? new Vector2(viewport.Pos.X + viewport.Size.X - 520, viewport.Pos.Y + settings.Y) : new Vector2(settings.X, settings.Y);
        ImGui.SetNextWindowPos(position, _resetWindow ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        _resetWindow = false;
        ImGui.SetNextWindowSizeConstraints(new Vector2(380, 0), new Vector2(500, viewport.Size.Y * .8f));
        ImGui.SetNextWindowBgAlpha(settings.Background);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, settings.Content);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 8));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(.06f, .065f, .08f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(Accent.X, Accent.Y, Accent.Z, view.Fresh ? .9f : .35f * settings.Background + .1f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(.16f, .11f, .06f, settings.Background));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(.24f, .15f, .07f, settings.Background));
        ImGui.PushStyleColor(ImGuiCol.Text, ValueColor);

        var open = true;
        var title = view.Title.Length > 0 ? $"Guide: {view.Title}" : "Guide";
        if (ImGui.Begin(title + "###DevGuideWindow", ref open, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 470);
            if (view.Updated != default)
                ImGui.TextColored(view.Fresh ? Accent : Faint, $"{(view.Fresh ? "New from Claude" : "From Claude")} at {view.Updated:HH:mm} ({GuideRules.Ago(DateTime.Now - view.Updated)})");
            if (view.Error.Length > 0) ImGui.TextColored(Accent, view.Error);
            if (view.Message.Length > 0) ImGui.TextColored(Dim, view.Message);

            if (view.Step is { } step)
            {
                ImGui.Dummy(new Vector2(0, 2));
                ImGui.TextColored(Accent, view.List
                    ? $"Item {view.ReadyPosition + 1} of {view.Browsed}   ({view.Ready} ready, {view.Waiting} waiting)"
                    : $"Step {view.Index + 1} of {view.Count}");
                if (view.CurrentWait.Length > 0) ImGui.TextColored(Faint, $"Not due yet ({view.CurrentWait}); you can still answer it.");
                ImGui.SetWindowFontScale(1.25f);
                ImGui.TextWrapped(step.Text);
                ImGui.SetWindowFontScale(1);
                if (step.Detail.Length > 0) ImGui.TextColored(Dim, step.Detail);
                if (step.Menu.Length > 0) ImGui.TextColored(Faint, $"Ticks itself when the menu \"{step.Menu}\" opens.");
                if (step.InQuest is { } q) ImGui.TextColored(Faint, q ? "Ticks itself when a quest starts." : "Ticks itself when you are back from the quest.");
                if (step.Every > 0) ImGui.TextColored(Faint, $"Comes back {GuideRules.Quests(step.Every)} after each answer.");
                ImGui.Dummy(new Vector2(0, 2));
                if (step.Choices.Length > 0)
                {
                    for (int i = 0; i < step.Choices.Length; i++)
                    {
                        if (ImGui.Button($"{i + 1}  {step.Choices[i]}##choice{i}")) _actions.Enqueue(("choice", (i + 1).ToString()));
                        if (i + 1 < step.Choices.Length && ImGui.GetItemRectMax().X < ImGui.GetWindowPos().X + 380) ImGui.SameLine();
                    }
                }
                else if (ImGui.Button("Done##done")) _actions.Enqueue(("done", ""));
                ImGui.SameLine();
                if (ImGui.Button("Problem##problem")) _actions.Enqueue(("problem", ""));
                ImGui.SameLine();
                if (ImGui.SmallButton("Back##back")) _actions.Enqueue(("back", ""));
                if (view.List && view.Browsed > 1)
                {
                    ImGui.SameLine(); if (ImGui.SmallButton("<##previous")) _actions.Enqueue(("previous", ""));
                    ImGui.SameLine(); if (ImGui.SmallButton(">##next")) _actions.Enqueue(("next", ""));
                }
                ImGui.TextColored(Faint, (step.Choices.Length > 0 ? "Ctrl+1..9 answer   Ctrl+0 problem   Ctrl+Left back" : "Ctrl+Right done   Ctrl+0 problem   Ctrl+Left back")
                    + (view.List && view.Browsed > 1 ? "   Ctrl+Up/Down other items" : ""));
            }
            else if (view.AllDone && !view.Finished && view.Waiting > 0)
            {
                ImGui.TextColored(OnColor, "Nothing to do right now.");
                ImGui.TextColored(Dim, $"Next: {view.Next}");
                ImGui.TextColored(Faint, "Ctrl+Up/Down shows the waiting items (you can answer one early).");
                ImGui.TextColored(Faint, "Ctrl+Left goes back one step.");
            }
            else if (view.AllDone)
            {
                ImGui.TextColored(OnColor, "All steps done. Claude has been told.");
                if (view.Status.Length > 0) ImGui.TextColored(Dim, view.Status);
                ImGui.TextColored(Faint, "Ctrl+Left goes back one step.");
            }
            else ImGui.TextColored(Dim, view.Status.Length > 0 ? view.Status : "No steps yet.");

            if (view.Lines.Length > 1 && ImGui.TreeNode((view.List ? $"All items ({view.Ready} ready, {view.Waiting} waiting, {view.Lines.Count(l => l.Mark is "x" or "!")} done)" : $"All steps ({view.Lines.Count(l => l.Mark is "x" or "!")}/{view.Lines.Length})") + "###DevGuideSteps"))
            {
                foreach (var (mark, text, current) in view.Lines)
                    ImGui.TextColored(current ? ValueColor : mark == "!" ? Accent : mark == "x" ? OnColor : mark == "o" ? Dim : Faint, $"[{mark}] {text}");
                ImGui.TreePop();
            }
            if (view.Messages.Length > 1 && ImGui.TreeNode($"Earlier messages ({view.Messages.Length - 1})###DevGuideMessages"))
            {
                foreach (var (at, text) in view.Messages.Reverse().Skip(1)) ImGui.TextColored(Dim, $"{at:HH:mm}  {text}");
                ImGui.TreePop();
            }
            if (view.Menus.Length > 0) ImGui.TextColored(Faint, "Menus on screen: " + view.Menus);
            ImGui.TextColored(Faint, "Ctrl+Insert hides   hold < for the mouse   F9: message to Claude");
            ImGui.PopTextWrapPos();

            var now = ImGui.GetWindowPos();
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && Vector2.Distance(now, position) > 1)
            {
                settings.X = now.X; settings.Y = now.Y;
                SaveSettings();
            }
        }
        ImGui.End();
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(4);
        if (!open) SetVisible(false);
    }

    // The notification: a banner at the top centre of the screen, drawn even when the window is hidden; it takes no input.
    private static void DrawBanner(ImGuiViewportPtr viewport, string text, DateTime at)
    {
        ImGui.SetNextWindowPos(new Vector2(viewport.Pos.X + viewport.Size.X / 2, viewport.Pos.Y + 24), ImGuiCond.Always, new Vector2(.5f, 0));
        ImGui.SetNextWindowBgAlpha(.92f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 2);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 10));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(.06f, .065f, .08f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, Accent);
        if (ImGui.Begin("###DevGuideBanner", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoInputs |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav))
        {
            ImGui.TextColored(Accent, $"Claude, {at:HH:mm}");
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 640);
            ImGui.TextColored(ValueColor, text);
            ImGui.PopTextWrapPos();
            ImGui.TextColored(Faint, "Guide window: Ctrl+Insert");
        }
        ImGui.End();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    // Section in SharpPluginLoader's F9 menu.
    public void OnImGuiRender()
    {
        var settings = _settings;
        if (!ImGui.CollapsingHeader($"Guide (DevGuide {Version})##DevGuide", ImGuiTreeNodeFlags.DefaultOpen)) return;

        ImGui.TextColored(Dim, "Message to Claude (goes to events.log):");
        ImGui.InputTextMultiline("##DevGuideNote", ref _note, 2000, new Vector2(440, 60));
        if (ImGui.Button("Send##DevGuideNote") && _note.Trim().Length > 0) { _actions.Enqueue(("note", _note)); _note = ""; }

        if (ImGui.TreeNode("Window##DevGuide"))
        {
            bool visible = _visible;
            if (ImGui.Checkbox("Show the guide window (Ctrl+Insert)##DevGuide", ref visible)) SetVisible(visible);
            bool banner = settings.Banner, sound = settings.Sound;
            bool done = false;
            if (ImGui.Checkbox("Banner when Claude sends something##DevGuide", ref banner)) { settings.Banner = banner; done = true; }
            if (ImGui.Checkbox("Sound too##DevGuide", ref sound)) { settings.Sound = sound; done = true; }
            float background = settings.Background, content = settings.Content;
            ImGui.SetNextItemWidth(220);
            if (Slider.Float("Background##DevGuide", ref background, 0, 1, "%.2f", .85f)) settings.Background = background;
            done |= Slider.Done;
            ImGui.SetNextItemWidth(220);
            if (Slider.Float("Text##DevGuide", ref content, GuideRules.MinContent, 1, "%.2f", 1)) settings.Content = content;
            done |= Slider.Done;
            if (ImGui.Button("Reset position##DevGuide")) { settings.X = -1; settings.Y = 80; _resetWindow = true; done = true; }
            ImGui.SetNextItemWidth(440);
            ImGui.InputText("##DevGuideFolder", ref _folderEdit, 400);
            ImGui.SameLine();
            if (ImGui.Button("Use folder##DevGuide") && _folderEdit.Trim().Length > 0) { settings.Folder = _folderEdit.Trim(); done = true; }
            ImGui.TextColored(Faint, Slider.Hint);
            if (done) SaveSettings();
            ImGui.TreePop();
        }
    }

    private void SetVisible(bool visible) { _visible = visible; _settings.Visible = visible; SaveSettings(); }

    private void SaveSettings()
    {
        lock (_settingsGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllText(SettingsPath + ".tmp", JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(SettingsPath + ".tmp", SettingsPath, true);
            }
            catch (Exception error) { Log.Error($"[DevGuide] Settings not saved: {error.Message}"); }
        }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    private static bool GameFocused() { GetWindowThreadProcessId(GetForegroundWindow(), out var pid); return pid == Environment.ProcessId; }
}
