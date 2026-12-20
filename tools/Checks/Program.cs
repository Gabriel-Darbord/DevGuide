using DevGuide;

int failures = 0;
void Require(bool condition, string message) { if (!condition) { failures++; Console.WriteLine("FAIL: " + message); } }

var guide = GuideRules.Parse("""
{ // comments and trailing commas are fine
  "id": "t1", "title": "Test", "message": "hi",
  "steps": [
    { "id": "a", "text": "Open the Argosy", "menu": "Argosy" },
    { "text": "Pick one", "choices": ["Yes", "No"], "highlight": [0.1, 0.1, 0.2, 0.2] },
    { "id": "a", "text": "Duplicate id", "highlight": [0.9, 0.9, 0.5, 0.5] },
    { "text": "" },
    { "id": "q", "text": "Start a quest", "inQuest": true },
  ],
}
""");
Require(guide.Id == "t1" && guide.Steps.Count == 4, "Parse keeps 4 steps");
Require(guide.Steps[1].Id == "2" && guide.Steps[2].Id == "3", "Missing and duplicate ids replaced");
Require(guide.Steps[1].Highlight.Length == 4 && guide.Steps[2].Highlight.Length == 0, "Highlight checked");
Require(!GuideRules.ValidHighlight([0, 0, 0, 1]) && !GuideRules.ValidHighlight([float.NaN, 0, .1f, .1f]) && GuideRules.ValidHighlight([0, 0, 1, 1]), "ValidHighlight");

var p = new Progress { GuideId = "t1" };
Require(GuideRules.Current(guide, p) == 0, "First step current");
GuideRules.Answer(p, "a", "auto", "menu Argosy", DateTime.Now);
Require(GuideRules.Current(guide, p) == 1, "Second step after an answer");
GuideRules.Answer(p, "2", "choice", "Yes", DateTime.Now);
Require(GuideRules.Back(p) == "2" && GuideRules.Current(guide, p) == 1, "Back forgets the last answer");
Require(GuideRules.Back(p) == "a" && GuideRules.Back(p) is null, "Back to the start");
foreach (var s in guide.Steps) GuideRules.Answer(p, s.Id, "done", "", DateTime.Now);
Require(GuideRules.Current(guide, p) == -1, "All done");

Require(GuideRules.MenuMatches(guide.Steps[0], ["QuestSelect", "ArgosyTrade"]) && !GuideRules.MenuMatches(guide.Steps[0], ["QuestSelect"]), "Menu match");
Require(!GuideRules.MenuMatches(guide.Steps[1], ["Anything"]), "No menu, no match");
Require(GuideRules.QuestMatches(guide.Steps[3], true, false) && !GuideRules.QuestMatches(guide.Steps[3], true, true) && !GuideRules.QuestMatches(guide.Steps[3], false, true), "Quest match on entering only");

var line = GuideRules.EventLine(new DateTime(2026, 12, 20, 18, 0, 0), "t1", "a", "done", "x \"y\"", "Argosy", false);
Require(line.Contains("\"event\":\"done\"") && line.Contains("\"t\":\"2026-12-20T18:00:00\"") && !line.Contains('\n'), "Event line");
// Timestamps and notifications.
Require(GuideRules.Ago(TimeSpan.FromSeconds(10)) == "just now" && GuideRules.Ago(TimeSpan.FromMinutes(4.2)) == "4 min ago" && GuideRules.Ago(TimeSpan.FromMinutes(65)) == "1 h 05 ago", "Ago");
var g1 = GuideRules.Parse("""{"id":"a","message":"m1","steps":[{"id":"s1","text":"one"}]}""");
var g2 = GuideRules.Parse("""{"id":"a","message":"m2","steps":[{"id":"s1","text":"one"}]}""");
var g3 = GuideRules.Parse("""{"id":"a","message":"m2","steps":[{"id":"s1","text":"one"},{"id":"s2","text":"two"}]}""");
var g4 = GuideRules.Parse("""{"id":"b","title":"T","steps":[{"id":"s1","text":"one"}]}""");
Require(GuideRules.Notice(g1, g2, 0) == "m2", "Notice: new message");
Require(GuideRules.Notice(g2, g3, 0) == "New step: two", "Notice: new step");
Require(GuideRules.Notice(g3, g4, 0) == "New checklist: T", "Notice: new checklist");
Require(GuideRules.Notice(g2, g2, 0) == "Steps updated", "Notice: other change");
Require(GuideRules.Recent(DateTime.Now.AddMinutes(-1), DateTime.Now) && !GuideRules.Recent(DateTime.Now.AddMinutes(-10), DateTime.Now), "Recent");
Require(GuideRules.StepOpacity(.95f, 1, 0) == 1 && GuideRules.StepOpacity(.3f, -1, .3f) == .3f, "Opacity steps");
var bad = GuideRules.Sanitize(new Settings { Background = float.NaN, Content = 0, X = float.PositiveInfinity, Folder = " " });
Require(bad.Background == .85f && bad.Content == GuideRules.MinContent && bad.X == -1 && bad.Folder == GuideRules.DefaultFolder, "Sanitize");

Console.WriteLine(failures == 0 ? "Checks PASS" : $"Checks FAILED: {failures}");
return failures == 0 ? 0 : 1;
