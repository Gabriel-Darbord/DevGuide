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

// 0.3.0 prioritized list
var list = GuideRules.Parse("""{"id":"l","steps":[{"id":"argosy","text":"Argosy","afterQuests":6,"priority":3},{"id":"safari","text":"Safari","afterQuests":1,"priority":2},{"id":"botany","text":"Botany","every":1,"priority":4},{"id":"poogie","text":"Poogie","afterRestart":true,"priority":1},{"id":"plant","text":"Plant menu","focusMenu":"Plant"}]}""");
var lp = new Progress { GuideId = "l" };
var cold = new GuideState(false, [], "");
Require(GuideRules.ReadyOrder(list, lp, cold).SequenceEqual([2, 4]) && GuideRules.Current(list, lp, cold) == 2, "Only ready items, by priority then file order");
Require(GuideRules.Current(list, lp, new GuideState(true, [], "")) == 3, "AfterRestart item ready after a restart, first by priority");
Require(GuideRules.Current(list, lp, new GuideState(false, ["Plant"], "")) == 4, "FocusMenu item first while its menu is shown");
Require(GuideRules.Browse(list, lp, cold).SequenceEqual([2, 4, 3, 1, 0]), "Browse: ready by priority, then waiting by priority");
Require(GuideRules.Step(list, lp, cold, 1) == "plant" && GuideRules.Step(list, lp, cold, -1) == "argosy", "Ctrl+Down/Up from the current item, wrapping");
Require(GuideRules.Current(list, lp, new GuideState(false, [], "argosy")) == 0 && GuideRules.Step(list, lp, new GuideState(false, [], "safari"), 1) == "argosy", "A waiting item can be chosen");
Require(GuideRules.WaitReason(list.Steps[0], lp, cold) == "in 6 quests" && GuideRules.WaitReason(list.Steps[3], lp, cold) == "after a game restart", "Wait reasons");
GuideRules.Answer(lp, "botany", "choice", "Works", DateTime.Now);
Require(GuideRules.WaitReason(list.Steps[2], lp, cold) == "again in 1 quest" && !GuideRules.Finished(list, lp), "Every: waits after an answer");
lp.Quests = 1;
Require(GuideRules.ReadyOrder(list, lp, cold).SequenceEqual([1, 2, 4]), "After a quest: safari ready, botany back");
lp.Quests = 6;
Require(GuideRules.WaitReason(list.Steps[0], lp, cold) == "", "Argosy ready after 6 quests");
foreach (var st in list.Steps) GuideRules.Answer(lp, st.Id, "done", "", DateTime.Now);
Require(!GuideRules.Finished(list, lp) && GuideRules.Current(list, lp, new GuideState(true, [], "")) == -1, "A repeating item never finishes the list");
Require(GuideRules.Current(list, lp, new GuideState(true, [], "argosy")) == -1, "A done item cannot be chosen");
Require(GuideRules.Finished(guide, p), "An ordered guide finishes");
var lp2 = new Progress { GuideId = "l" };
var argosyLater = new Step { Id = "a", Text = "Argosy", Later = ["Not back yet"] };
Require(GuideRules.Postpones(list, argosyLater, "not back yet") && !GuideRules.Postpones(list, argosyLater, "Works: bought") && !GuideRules.Postpones(guide, argosyLater, "Not back yet"), "Later answers postpone in lists");
Require(GuideRules.Postpones(list, "Not now") && !GuideRules.Postpones(guide, "Not now") && !GuideRules.Postpones(list, "Works: done"), "Not now postpones in lists only");
GuideRules.Answer(lp2, "plant", "later", "Not now", DateTime.Now);
Require(GuideRules.WaitReason(list.Steps[4], lp2, cold) == "again in 1 quest", "Not now: back after the next quest");
lp2.Quests = 1;
Require(GuideRules.WaitReason(list.Steps[4], lp2, cold) == "", "Not now: ready again after a quest");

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
