# Notes

## How it fits together

| File | What it does |
|---|---|
| `App.cs` | The 2-second loop: is a break due, is now a good moment, remind or lock |
| `BreakClock.cs` | When a break is due (jar, interval, times). Pure logic, covered by `tests/` |
| `Activity.cs` | Idle time, games, fullscreen, calls. Never reads keys, window titles or the screen |
| `Anki.cs` | Starts Anki, picks cards, saves answers, limits long gaps |
| `LockWindow.cs`, `ui/leave.js` | The lock and the emergency exit, shared by all study and habit windows |
| `BreakWindow.cs`, `ui/break.*` | The cards |
| `Habits.cs`, `HabitWindow.cs`, `ui/habit.*`, `ui/parts.*`, `ui/builder.js` | Habits: when to remind, their screens and timers |
| `HomeWindow.cs`, `ui/home.*` | The overview: habits, calendars, decks, graphs. Opens from the widget and the tray icon |
| `Installer.cs`, `Signal.cs` | Install, update, uninstall; a second start talks to the running copy |
| `SetupWindow.cs`, `ui/setup.*` | The setup screen |
| `Voice.cs` | Reading aloud and VOICEVOX recordings |
| `Questions.cs` | Questions asked while studying, and their answers |
| `TaskbarWidget.cs`, `Popup.cs`, `JarIcon.cs` | Taskbar widget, reminder box, tray icon |

## Decisions

- One file: `build.ps1` publishes a single exe with .NET inside. The pages in `ui/` are embedded and answered by `Web.cs`.
- Everything works without Anki when only habits are used; the Anki parts of the setup, overview, menu and widget then stay hidden.
- Release: raise `Version` in `HabitTrainer.csproj`, commit, push a tag like `v1.0.1`. GitHub builds and publishes it.
- Anki does the scheduling. We only cap the gap after a long pause, and overall if the user sets it.
- Every chosen deck has its own number of cards per break and its own limit for new ones. A break goes through the decks in order (for example 10 words, then 4 grammar cards). In each deck: due cards first, then new ones, within Anki's daily limits, with one place kept for a new card. One card per note per break. Missed cards come back before the next deck starts.
- Anki and an empty browser are started ahead of time (`KeepAnkiReady`): the first card then shows about 0.25 s after the click instead of several seconds.
- No cards, no Anki or any error means no lock.
- Cards run in a sandboxed frame: shared decks can contain any script.
- Video counts as being at the PC (`countVideo`): programs that show video ask Windows to keep the screen on (ES_DISPLAY_REQUIRED). Tested: on while a video plays, off when it is paused and for sound only.
- For automated tests: `HABITTRAINER_DEBUG_PORT` opens the browser's debug port, `HABITTRAINER_TEST=1` pretends someone is at the PC and nothing is in the way, `away` that nobody touches it.

## What the Anki test showed (Anki 26.05, AnkiConnect, 2026-12-22)

- Reading 10 rendered cards takes about 25 ms. Templates with their own scripts, fonts, furigana and sounds work.
- Answering through `answerCards` is saved like a normal review.
- Shared decks can contain any script, so cards run in a sandboxed frame.
- AnkiConnect's web server doesn't read chunked requests: send a Content-Length.
- AnkiConnect closes connections after answering: reusing them failed 2 times in 648 calls, new ones 0 in 652. Every call takes about 30 ms, so the next card is fetched early and answers are saved in the background (170-490 ms between cards became about 20).
- `cardsInfo` doesn't name the sound files behind the play buttons; `break.js` works them out from the template.
- `guiExitAnki` did nothing here, and an "update available" popup can sit on top of Anki. Neither blocked reading or answering.
- `addNotes` is slow with many notes (about 90 s for 470 notes and 550 files). Only matters for imports.
- **After a long pause Anki makes huge jumps**: one right answer on a word last seen months ago can schedule it more than a year away. Needs our own limit on the first comeback (tested: 21 days, set after the answer).
- Rotating example sentences work in a normal note: numbered sentence fields plus a small template script that picks one by date (day starts 04:00, same sentence front and back).
- Tested later in the app: cloze, type-in and `{{tts}}` cards. Not tested: syncing while a break is open, more than one screen, other DPI settings, Windows 10.

## Many short sessions a day (2026-12-23)

- A share of a deck is filled with due cards first, then new ones (at most `new`). With `studyAhead`, a deck with less than half its share is topped up with the cards due next, never ones already studied today.
- Learning steps belong in Anki's deck options. For several breaks a day: new 10m 1h 4h, missed 10m 4h. The button texts show our own limit (`maxGapDays`) when that is shorter than Anki's.
- A card's interval field can be far larger than its real distance to the due date (imported cards). Never work out a new due date from the interval of a card that hasn't just been answered.

## Habits

- `screen` is a list of parts in reading order on a two-column grid (`wide` = both columns); an empty list is just a Done button. `ui/parts.js` draws the parts, both on the habit's screen and in the builder (`ui/builder.js`).
- A part's `key` is its name in `habits.json`: set from the first label and then kept, so changing a label keeps the history. Settings from before 1.1 (`kind` done/reps/holds) are converted in `HabitRule.Convert`, with the old names as keys.
- `drafts.json` holds what is typed but not finished. After 12 hours only long texts come back: yesterday's numbers would be wrong today.
- `days` limits a habit to weekdays (0 = Sunday, empty = every day). `pain` adds the "It hurts, stop" button.
- Sessions have set times and stay open for `lastsHours`. Reminders come after 0, 10, 15 and 20 minutes, then every 3. After `lockAfter` reminders the next one locks. During a game it only reminds, during a call it waits.
- Starting a timer gives the screen back: it becomes a small box in the corner, and paused media goes on. When it ends, the box grows if there is still something to fill in, and the lock does not come back. Closing the box early means it asks again after 5 minutes.
- `bothHands`: right, `switchSeconds`, left, `restSeconds`, and again.
- One window at a time: cards and habits never lock on top of each other, and cards wait 5 minutes after a habit.
- "It hurts, stop" and the emergency exit end the session without more reminders. Everything is in `habits.json`: done, hurts, skipped, missed. Sessions while the program is off are not logged.
- The taskbar widget has a column per habit: next time (or "now"), sessions done today, the last ten days. Clicking the widget opens the overview.
- A new habit starts at its next set time (`since`), not in the middle of a session.

## Questions

- `questions.json` in the data folder: id, asked, text, answer, read, note, deck, screen. The app adds questions; whoever answers fills in `answer`. New answers show at the end of a break (then `read` becomes true) and always on the back of the card.
- The card's frame reports its visible text (`seen`), so the question holds what was on screen.
- `Questions.cs` reads the file every time and never overwrites one it can't read.
