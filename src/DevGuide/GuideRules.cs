using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevGuide;

// The guide file Claude writes (guide.json), the progress the mod keeps
// (progress.json) and the events it appends (events.log, one JSON object per
// line). Pure code, compiled into the offline checks too (tools/Checks).

public sealed class Guide
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";       // a note from Claude, shown above the steps
    public string Status { get; set; } = "";        // e.g. "Claude is working on it": shown when there is no step to do
    public List<Step> Steps { get; set; } = [];
}

public sealed class Step
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Detail { get; set; } = "";
    public string[] Choices { get; set; } = [];     // answers instead of "Done"
    public string Menu { get; set; } = "";          // done by itself when a menu whose class contains this is on screen
    public bool? InQuest { get; set; }              // done by itself when the hunter enters (true) or leaves (false) a quest
    public float[] Highlight { get; set; } = [];    // x, y, width, height as screen fractions: a frame drawn over the game
    public string HighlightLabel { get; set; } = "";
}

public sealed class StepResult
{
    public string State { get; set; } = "";         // done, auto, choice, problem
    public string Answer { get; set; } = "";
    public string At { get; set; } = "";
}

public sealed class Progress
{
    public string GuideId { get; set; } = "";
    public Dictionary<string, StepResult> Steps { get; set; } = new();
    public List<string> Order { get; set; } = [];   // step ids in the order they were answered (for Back)
}

public sealed class Settings
{
    public bool Visible { get; set; } = true;
    public bool Banner { get; set; } = true;    // a banner at the top of the screen when Claude sends something, even with the window hidden
    public bool Sound { get; set; } = true;     // and a sound
    public float X { get; set; } = -1;   // < 0: placed at the top right on first use
    public float Y { get; set; } = 80;
    public float Background { get; set; } = .85f;
    public float Content { get; set; } = 1;
    public string Folder { get; set; } = GuideRules.DefaultFolder;
}

public static class GuideRules
{
    public const float MinContent = .3f;
    public static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AgentWorkspace", "MonsterHunterWorld-Mods", "tools", "guide");

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    // Parses guide.json; steps without an id get "1", "2"...; empty text steps are dropped.
    public static Guide Parse(string text)
    {
        var guide = JsonSerializer.Deserialize<Guide>(text, Json) ?? new Guide();
        guide.Steps = (guide.Steps ?? []).Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Text)).ToList();
        var used = new HashSet<string>();
        for (int i = 0; i < guide.Steps.Count; i++)
        {
            var step = guide.Steps[i];
            step.Choices ??= [];
            step.Highlight = ValidHighlight(step.Highlight) ? step.Highlight : [];
            if (string.IsNullOrWhiteSpace(step.Id) || !used.Add(step.Id)) { step.Id = (i + 1).ToString(); used.Add(step.Id); }
        }
        return guide;
    }

    public static bool ValidHighlight(float[]? box) =>
        box is { Length: 4 } && box.All(float.IsFinite) && box[0] >= 0 && box[1] >= 0 && box[2] > 0 && box[3] > 0 && box[0] + box[2] <= 1.001f && box[1] + box[3] <= 1.001f;

    // The first step not answered yet, or -1 when all are.
    public static int Current(Guide guide, Progress progress)
    {
        for (int i = 0; i < guide.Steps.Count; i++)
            if (!progress.Steps.ContainsKey(guide.Steps[i].Id)) return i;
        return -1;
    }

    public static Progress Answer(Progress progress, string stepId, string state, string answer, DateTime now)
    {
        progress.Steps[stepId] = new StepResult { State = state, Answer = answer, At = now.ToString("s") };
        progress.Order.Remove(stepId);
        progress.Order.Add(stepId);
        return progress;
    }

    // Back: forgets the last answer. Returns its step id, or null.
    public static string? Back(Progress progress)
    {
        if (progress.Order.Count == 0) return null;
        var last = progress.Order[^1];
        progress.Order.RemoveAt(progress.Order.Count - 1);
        progress.Steps.Remove(last);
        return last;
    }

    public static bool MenuMatches(Step step, IEnumerable<string> shownMenus) =>
        step.Menu.Length > 0 && shownMenus.Any(m => m.Contains(step.Menu, StringComparison.OrdinalIgnoreCase));

    public static bool QuestMatches(Step step, bool inQuest, bool wasInQuest) =>
        step.InQuest is { } wanted && inQuest == wanted && wasInQuest != wanted;

    // One line of events.log.
    public static string EventLine(DateTime now, string guideId, string stepId, string kind, string answer, string menus, bool inQuest) =>
        JsonSerializer.Serialize(new { t = now.ToString("s"), guide = guideId, step = stepId, @event = kind, answer, menus, inQuest });

    // "just now", "4 min ago", "1 h 05 ago".
    public static string Ago(TimeSpan span) =>
        span.TotalSeconds < 45 ? "just now" : span.TotalMinutes < 60 ? $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} min ago" : $"{(int)span.TotalHours} h {span.Minutes:00} ago";

    // What the notification says when guide.json changes: the new message, else what changed in the steps.
    public static string Notice(Guide before, Guide after, int answered)
    {
        if (after.Id != before.Id) return after.Message.Length > 0 ? after.Message : $"New checklist: {after.Title}";
        if (after.Message != before.Message && after.Message.Length > 0) return after.Message;
        int added = after.Steps.Count(s => before.Steps.All(b => b.Id != s.Id));
        if (added > 0) return added == 1 ? $"New step: {after.Steps.First(s => before.Steps.All(b => b.Id != s.Id)).Text}" : $"{added} new steps";
        if (after.Status != before.Status && after.Status.Length > 0 && answered >= after.Steps.Count) return after.Status;
        return "Steps updated";
    }

    // At game start an old guide is shown without a notification.
    public static bool Recent(DateTime written, DateTime now) => now - written < TimeSpan.FromMinutes(3);

    public static float StepOpacity(float value, int direction, float min) => Math.Clamp(MathF.Round((value + direction * .1f) * 10) / 10, min, 1);

    public static Settings Sanitize(Settings settings)
    {
        settings.Background = float.IsFinite(settings.Background) ? Math.Clamp(settings.Background, 0, 1) : .85f;
        settings.Content = float.IsFinite(settings.Content) ? Math.Clamp(settings.Content, MinContent, 1) : 1;
        if (!float.IsFinite(settings.X)) settings.X = -1;
        if (!float.IsFinite(settings.Y)) settings.Y = 80;
        if (string.IsNullOrWhiteSpace(settings.Folder)) settings.Folder = DefaultFolder;
        return settings;
    }

    // "uGUIQuestSelect" -> "QuestSelect".
    public static string ShortName(string className) => className.StartsWith("uGUI", StringComparison.Ordinal) ? className[4..] : className;
}
