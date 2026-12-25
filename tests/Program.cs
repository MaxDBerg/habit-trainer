// Run: dotnet run --project tests
using HabitTrainer;

Settings.Dir = Path.Combine(Path.GetTempPath(), "habittrainer-tests");
var failed = 0;
void Check(string what, bool ok) { if (!ok) failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
DateTime At(string s) => DateTime.Parse("2026-01-10 " + s);
BreakClock Clock(Settings s, string start, DateTime? lastBreak = null) => new(s.Clean(), new ClockState { LastBreak = lastBreak }, At(start));

// activity jar
var jar = Clock(new Settings { Trigger = "jar", JarMinutes = 60 }, "09:00");
for (var i = 0; i < 1799; i++) jar.Tick(2, true);
Check("jar: not due just before 60 minutes of use", !jar.Due(At("10:00"), true));
for (var i = 0; i < 1000; i++) jar.Tick(2, false);
Check("jar: being away doesn't fill it", !jar.Due(At("10:30"), true) && jar.Label(At("10:30")) == "59/60");
jar.Tick(2, true);
Check("jar: due at 60", jar.Due(At("10:31"), true));
Check("jar: waits while nobody is there", !jar.Due(At("10:31"), false));
for (var i = 0; i < 5000; i++) jar.Tick(2, true);
Check("jar: never fuller than full", jar.Label(At("12:00")) == "60/60");
jar.Done(At("12:00"));
Check("jar: empty after a break", !jar.Due(At("12:00"), true) && jar.Fraction(At("12:00")) == 0);

// button texts never promise more than our own limit
Check("limit: long texts are cut", Anki.Capped("\u20683.6\u2069mo", 30) == "30d" && Anki.Capped("1.3y", 30) == "30d" && Anki.Capped("\u206845\u2069d", 30) == "30d");
Check("limit: short ones stay", Anki.Capped("<10m", 30) == "<10m" && Anki.Capped("4h", 30) == "4h" && Anki.Capped("12d", 30) == "12d" && Anki.Capped("2y", 0) == "2y");

// questions
if (File.Exists(Questions.PathOnDisk)) File.Delete(Questions.PathOnDisk);
Directory.CreateDirectory(Settings.Dir);
Questions.Add(new Question { Text = "why?", Note = 7 }); Questions.Add(new Question { Text = "how?", Note = 8 });
Check("questions: kept per note", Questions.About(7).Single().Text == "why?" && Questions.TakeNew().Count == 0);
File.WriteAllText(Questions.PathOnDisk, File.ReadAllText(Questions.PathOnDisk).Replace("\"answer\": \"\"", "\"answer\": \"so\""));
Check("questions: a new answer shows once", Questions.TakeNew().Count == 2 && Questions.TakeNew().Count == 0 && Questions.About(8).Single().Answer == "so");
File.WriteAllText(Questions.PathOnDisk, "broken");
try { Questions.Add(new Question()); Check("questions: a broken file is not overwritten", false); } catch (System.Text.Json.JsonException) { Check("questions: a broken file is not overwritten", File.ReadAllText(Questions.PathOnDisk) == "broken"); }

// habits
var rule = new HabitRule { Name = "Holds", Times = ["09:30", "19:00"], Reminders = ["a", "b", "c"], LockAfter = 3 };
HabitClock Habit(params HabitEntry[] past) => new(rule, past);
var hc = Habit(); hc.Tick(At("09:29"));
Check("habit: not before its time", !hc.Due(At("09:29")));
hc.Tick(At("09:30"));
var said = new List<string>(); var when = new List<string>();
for (var t = At("09:30"); t < At("10:30"); t = t.AddMinutes(1)) { hc.Tick(t); if (!hc.Due(t)) continue; when.Add(t.ToString("mm") + (hc.ShouldLock ? "!" : "")); said.Add(hc.Remind(t)); }
Check("habit: reminders get closer, then lock: " + string.Join(" ", when.Take(6)), when.Take(5).SequenceEqual(["30", "40", "45", "50!", "53!"]) && said.Take(4).SequenceEqual(["a", "b", "c", "c"]));
hc.Ended(At("10:30"), true);
Check("habit: quiet once done", !hc.Due(At("10:31")) && hc.Tick(At("13:30")) == null);
hc.Tick(At("19:00"));
Check("habit: starts friendly again in the evening", hc.Due(At("19:00")) && hc.Reminders == 0 && !hc.ShouldLock);
Check("habit: an evening nobody did is missed", hc.Tick(At("23:00")) == At("19:00") && !hc.Due(At("23:01")));
var late = Habit(new HabitEntry { Habit = "Holds", At = At("13:20"), Result = "done" }); late.Tick(At("19:00"));
Check("habit: six hours between sessions", !late.Due(At("19:00")) && late.Due(At("19:20")));
var hurt = Habit(new HabitEntry { Habit = "Holds", At = At("09:40"), Result = "hurts" }); hurt.Tick(At("09:45"));
Check("habit: 'it hurts' ends the nagging for this session", !hurt.Due(At("10:30")));
hurt.Tick(At("19:00")); Check("habit: and the next one comes as usual", hurt.Due(At("19:00")));
var early = Habit(new HabitEntry { Habit = "Holds", At = At("09:00"), Result = "done" }); early.Tick(At("09:30"));
Check("habit: done a bit early is not missed", !early.Due(At("09:30")) && early.Tick(At("13:30")) == null);
var fresh = new HabitClock(new HabitRule { Name = "n", Times = ["09:30", "19:00"], Since = At("12:00") }, []); fresh.Tick(At("12:00"));
Check("habit: a new one waits for its next time", !fresh.Due(At("12:00")) && fresh.Tick(At("19:00")) == null && fresh.Due(At("19:00")));
var show = Habit(); show.Tick(At("08:00"));
Check("habit next: morning, then waiting", show.Next(At("08:00")) == At("09:30") && show.Next(At("10:00")) <= At("10:00"));
show.Tick(At("10:00")); show.Ended(At("10:00"), true);
Check("habit next: evening after the morning is done", show.Next(At("10:01")) == At("19:00") && show.LastDays(10, At("10:01")).SequenceEqual([0, 0, 0, 0, 0, 0, 0, 0, 0, 1]));
show.Tick(At("19:00")); show.Ended(At("19:10"), true);
Check("habit next: tomorrow after both", show.Next(At("19:11")) == At("09:30").AddDays(1) && show.LastDays(10, At("19:11"))[^1] == 2);
Check("habit next: later when the last one was late", late.Next(At("18:00")) == At("19:20"));
Check("habit next: skipped by an early session", early.Next(At("09:31")) == At("19:00"));
Check("habit next: hurts goes to the next time", Habit(new HabitEntry { Habit = "Holds", At = At("09:40"), Result = "hurts" }).Next(At("09:45")) == At("19:00"));
// At() is one fixed day; the rule below only runs on the day after it
var weekly = new HabitClock(new HabitRule { Name = "w", Times = ["11:00"], Days = [(int)At("11:00").AddDays(1).DayOfWeek] }, []);
weekly.Tick(At("11:00")); Check("habit days: quiet on other days", !weekly.Due(At("11:00")) && weekly.Next(At("11:00")) == At("11:00").AddDays(1));
weekly.Tick(At("11:00").AddDays(1)); Check("habit days: reminds on its day", weekly.Due(At("11:00").AddDays(1)));
weekly.Ended(At("11:30").AddDays(1), true); Check("habit days: then a week later", weekly.Next(At("11:31").AddDays(1)) == At("11:00").AddDays(8));
var off = new HabitClock(new HabitRule { Name = "x", On = false }, []); off.Tick(At("09:30")); Check("habit: off is off", !off.Due(At("09:30")));

// screens
Settings From(string habit) => System.Text.Json.JsonSerializer.Deserialize<Settings>($"{{\"habits\":[{habit}]}}", Settings.Json)!.Clean();
string Parts(HabitRule r) => string.Join(" ", r.Screen!.Select(p => $"{p.Type}:{p.Key}"));
var oldHolds = From("""{"name":"H","kind":"holds","times":["09:30"],"holds":7,"holdSeconds":12,"restSeconds":20,"bothHands":true,"switchSeconds":5,"measure":"Effort","note":"Easy."}""").Habits[0];
Check("screen: holds from before 1.1", Parts(oldHolds) == "text: number:Effort holds:holds scale:pain" && oldHolds.Pain == true && oldHolds.HasTimer && oldHolds.Screen![2] is { Rounds: 7, HoldSeconds: 12, RestSeconds: 20, BothHands: true, SwitchSeconds: 5 });
var oldReps = From("""{"name":"R","kind":"reps","times":["09:30"],"exercises":["Push-ups","Squats"],"holds":10}""").Habits[0];
Check("screen: reps from before 1.1", Parts(oldReps) == "number:Push-ups number:Squats" && oldReps is { NeedAnswer: true, Pain: true, HasTimer: false });
var again = System.Text.Json.JsonSerializer.Serialize(oldHolds, Settings.Json);
Check("screen: converted once, old fields gone", !again.Contains("\"kind\"") && !again.Contains("\"measure\"") && Parts(From(again).Habits[0]) == Parts(oldHolds) && From(again).Habits[0].Pain == true);
var made = From("""{"name":"B","screen":[{"type":"short","label":"Book?"},{"type":"short","label":"Book?"},{"type":"number","label":"Now pages","key":"Pages"},{"type":"timer"},{"type":"nonsense"},{"type":"holds","rounds":999}]}""").Habits[0];
Check("screen: every answer has its own name, and keeps it", Parts(made) == "short:Book? short:Book? 2 number:Pages timer:timer holds:holds" && made.Screen![4].Rounds == 60 && made.Pain == false);
Check("screen: none is fine", From("""{"name":"D","screen":[]}""").Habits[0].Screen!.Count == 0);
if (File.Exists(HabitDrafts.PathOnDisk)) File.Delete(HabitDrafts.PathOnDisk);
HabitDrafts.Set("B", new HabitEntry { Texts = new() { ["Book?"] = "half a sent" } }); HabitDrafts.Set("C", new HabitEntry());
HabitDrafts.Set("C", null);
Check("draft: kept until finished", HabitDrafts.Get("B")!.Texts!["Book?"] == "half a sent" && HabitDrafts.Get("C") == null);

// every N minutes
var every = Clock(new Settings { Trigger = "interval", IntervalMinutes = 90 }, "09:00");
Check("interval: counts from the start of the program", !every.Due(At("10:29"), true) && every.Due(At("10:30"), true));
Check("interval: waits for someone to be there", !every.Due(At("14:00"), false) && every.Due(At("14:00"), true));
every.Done(At("14:05"));
Check("interval: missed breaks don't pile up", !every.Due(At("15:34"), true) && every.Due(At("15:35"), true));
Check("interval: label", every.Label(At("15:10")) == "in 25 min");

// fixed times
var fixedTimes = new Settings { Trigger = "times", Times = ["19:00", "9:00", "13:00", "nonsense"] };
var times = Clock(fixedTimes, "08:00");
Check("times: cleaned and sorted", string.Join(",", fixedTimes.Times) == "09:00,13:00,19:00");
Check("times: not before", !times.Due(At("08:59"), true) && times.Label(At("08:59")) == "09:00");
Check("times: due", times.Due(At("09:00"), true));
Check("times: two missed, still due", times.Due(At("15:00"), true));
times.Done(At("15:01"));
Check("times: but only once", !times.Due(At("18:59"), true) && times.Due(At("19:00"), true));
times.Done(At("19:05"));
Check("times: next one is tomorrow", times.Label(At("20:00")) == "09:00" && !times.Due(At("23:59"), true) && times.Due(At("09:00").AddDays(1), true));
Check("times: starting late doesn't bring back earlier ones", !Clock(fixedTimes, "14:00").Due(At("14:01"), true));
Check("times: none set is never due", !Clock(new Settings { Trigger = "times", Times = [] }, "08:00").Due(At("20:00"), true));

// settings
var odd = new Settings { Decks = [new() { Name = "A", Cards = 0, New = -1 }, new()], JarMinutes = 0, Trigger = "?", Strictness = "?", Voice = "?" }.Clean();
Check("settings: bad values become usable", odd is { Decks: [{ Cards: 1, New: 0 }], JarMinutes: 5, Trigger: "jar", Strictness: "normal", Voice: "off" });
new Settings { Decks = [new() { Name = "日本語::Core \"2k\"", Cards = 4, New = 1 }], ReadAloud = { ["Basic"] = new ReadRule { From = "Front" } } }.Save();
Check("settings: saved and read back", Settings.Load() is { Decks: [{ Name: "日本語::Core \"2k\"", Cards: 4, New: 1 }] } l && l.ReadAloud["Basic"].From == "Front");

// progress remembered while Anki is closed
var remembered = new ClockState { Days = { ["2026-01-09"] = 7, ["2026-01-10"] = 3 } };
Check("days: today last, day starts at 04:00", remembered.LastDays(3, At("12:00")) is [0, 7, 3] && remembered.LastDays(3, At("03:00")) is [0, 0, 7]);

// longest gap
var caps = new Settings { ComebackDays = 21, MaxGapDays = 90 };
Check("gap: long pause", Anki.Limit(caps, 400) == 21);
Check("gap: normal review", Anki.Limit(caps, 10) == 90 && Anki.Limit(new Settings(), 10) == 0);
Check("gap: turned off", Anki.Limit(new Settings { ComebackDays = 0 }, 400) == 0);

// text to read aloud
Check("voice: html, sound, entities", Voice.Plain("<b>Hello</b>&nbsp;you<br>[sound:x.mp3]") == "Hello you");
Check("voice: furigana", Voice.Plain(" 漢字[かんじ]を 読[よ]む") == "漢字を読む" && Voice.Plain("<ruby>水<rt>みず</rt></ruby>") == "水");
Check("voice: cloze", Voice.Plain("The {{c1::cat::animal}} sat {{c2::down}}") == "The cat sat down");

Directory.Delete(Settings.Dir, true);
Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
return failed;
