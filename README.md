# Habit Trainer

For habits you keep putting off. It reminds you at the times you choose, more and more often, and in the end it locks the screen until you've done it. It can do the same with your [Anki](https://apps.ankiweb.net) cards: a jar fills while you use the PC, and when it's full, you study a few cards.

Windows 10 and 11 (64-bit). Free, no account, nothing leaves your PC.

## Install

1. Download `HabitTrainer.exe` from the [latest release](https://github.com/MaxDBerg/habit-trainer/releases/latest) and double-click it.
2. Click **Install**. The setup screen opens.
3. Add a habit, choose your Anki decks, or both.

No admin rights or .NET needed. Windows may say "Windows protected your PC", because the file has no paid signature: click **More info > Run anyway**.

To check your download, compare its SHA-256 with the one in the release notes. The second command needs the [GitHub CLI](https://cli.github.com) and proves that GitHub built the file from this code:

```powershell
Get-FileHash .\HabitTrainer.exe
gh attestation verify .\HabitTrainer.exe --repo MaxDBerg/habit-trainer
```

**Update:** download the new version and open it. **Uninstall:** Settings > Apps > Habit Trainer.

### For Anki cards

Install [Anki](https://apps.ankiweb.net), then in Anki: Tools > Add-ons > Get Add-ons, code `2055492159` (AnkiConnect), and restart Anki. After that Habit Trainer starts Anki itself, minimised, when it needs cards.

## Habits

- **Anything you tick off:** read a book, do the dishes, clean the floor, go for a walk, on the days you choose.
- **Your own screen for each habit:** start from a ready-made one or an empty one, and arrange text, questions, numbers, scales, checklists and timers on a grid. For example: which book, how many pages, and what you thought of it.
- **Read it back:** numbers become graphs in the overview, and what you write becomes a list by date. Half-written answers are kept until you finish them.
- Reminders come closer and closer, with your own texts. After a number you choose, the screen locks.
- For exercises there is an optional "It hurts, stop" button that always ends the session. This is a timer, not medical advice.

## Anki cards

- **When:** activity jar, every N minutes, or fixed times. Waits while you're away; missed breaks don't pile up.
- **How strict:** gentle (a reminder), normal (locks the screen, can be put off once), strict (locks, no putting off).
- **Several decks at once:** choose how many cards, and how many new ones, each deck gets per break.
- **Your cards stay in Anki.** Answers are saved as normal reviews.
- **Reading aloud** (optional): a Windows voice, or [VOICEVOX](https://voicevox.hiroshiba.jp) for Japanese if you install it yourself. VOICEVOX voices must be credited, for example "VOICEVOX:(voice name)".

## The lock

- There is always a way out: every lock has an emergency exit, Task Manager stays reachable, any error unlocks, and no lock lasts longer than 30 minutes.
- During games and fullscreen video it asks or reminds instead of locking. During calls and presentations it waits.

## Good to know

- Click the taskbar widget for the overview: what's next, which days you did, your decks and graphs. Right-click it or the tray icon for the menu.
- Keys: Space shows the answer and then means "knew it", 1 is "didn't know", 2 is "knew it", R reads aloud.
- After a pause of two months or more, one right answer brings a card back within 21 days instead of a year or more. Change or turn it off under Setup > Long gaps.
- Image occlusion cards are skipped: they only work inside Anki.
- Settings and log: `%LOCALAPPDATA%\HabitTrainer`. `--data <folder>` uses another folder.

## Build it yourself

With the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0): `powershell -ExecutionPolicy Bypass -File build.ps1` runs the tests and makes `release\HabitTrainer.exe`. Design notes: [NOTES.md](NOTES.md). Licence: [MIT](LICENSE); parts by others: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
