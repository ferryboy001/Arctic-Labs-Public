# Hearthstone Maccess: the mod

An unofficial version of Hearthstone Access for the Mac, made without editing the game's code (the same mod file also
runs on Windows). It reads the whole game from the game's own data, with the words and keys of Hearthstone Access:
matches, Battlegrounds, the Arena, adventures, Mercenaries, the collection, the shop and the other menus. Up to version
0.4.1 it was called the Hearthstone Access rewrite, and its folders, its files and the code keep that name:
`HearthstoneAccess`, `hsa-rewrite.sh`, `ACCESSIBILITY_REWRITE_*`. The design it follows is in
[../ARCHITECTURE.md](../ARCHITECTURE.md); what changed in each version, in players' words, is in
[../changelog.md](../changelog.md). The player guides cover [installation](../docs/installation.md),
[features](../docs/features.md) and [key bindings by game mode](../docs/key-bindings.md).
Edit the Markdown in `../docs/`. Both packagers generate the HTML guides and `Quick-Install.txt` automatically.
To preview them in `dist/docs/`, run `python3 -I tools/make-docs.py` from this directory.

## How it works

- **One small change to the game.** `hsa-patcher` adds a class `HearthstoneAccessBootstrap` to a *clean* game
  assembly and calls it at the end of `Hearthstone.HearthstoneApplication.Awake`. It loads
  `Accessibility/HearthstoneAccess/HearthstoneAccess.dll` and calls `HearthstoneAccess.Entry.Start()`, all inside
  try/catch. Everything else lives in the mod's own file.
- **Install-time hooks instead of Harmony.** The game's mscorlib is trimmed by Unity (no `MethodBase.GetMethodBody`
  and ~130 other APIs Harmony needs), so runtime patching can't work. `hsa-patcher` applies the hooks listed in
  `Mod/hooks.txt` when it patches the game file (prefix that can skip the original, postfix that sees the result),
  checks them with Microsoft's IL verifier, and `Mod/Hooks/Hooks.cs` connects the mod's handlers at startup. Most features
  still use the game's own listener APIs and data snapshots; hooks are for what those can't see.
- **Every screen speaks from data.** What's read comes from the game's data (entities and tags, the managers, data
  models, its data tables and text keys) and from what the hooks are handed; it's never taken from what's drawn. A
  hook says when something opens, changes or closes, and the screen's reader (`Mod/Screens`, `Mod/Match`,
  `Mod/Battlegrounds`, `Mod/Mercenaries`) builds its menu or list from data then. `Mod/Ui` has what they share: which
  screen or popup has the keys and the voice (`Ui.cs`), the menus and lists, and private names read by reflection
  (`Reflect.cs`).
- **Unfamiliar popups.** The general popup reader (`Screens/DialogScreen.cs`) reads the text, cards and buttons
  inside a popup when no dedicated reader handles it. `tools/measure.py` checks each build for screen reads
  outside the general readers.
- **When a game update breaks a hook** the match or the menus can't do without, `Screens/MatchScreen.cs` (a match) and
  `Screens/PlayScreen.cs` (the play menu) take over, simple but playable, and the log says why. They touch game types
  only through `Game/GameBinding.cs`, which captures a `MatchSnapshot` (entities, zones, the server's options and
  choices) ten times a second; the screens build rows from it, and the narrator compares snapshots to say what happened.
- **Actions go through the game's own code.** In the menus, the method or event the game's button calls. In a match,
  cards are hovered, held and dropped with the game's own mouse (`Match/Pointer.cs`), because the game shows a card's
  keywords, targets and effects only for what's under the mouse; where a dropped card lands is answered from the
  player's choice (`Hooks/DropHooks.cs`), not from where the pointer is.
- **Speech** is the Mac port's tuned `MacSpeech` (VoiceOver announcements, system-voice fallback, Shift+F9–F12), or
  Windows speech, with the player's own wording from `macos-phrases.txt`. Messages use Hearthstone Access's
  `ACCESSIBILITY.txt` tags, so wording and translations carry over; the rewrite's own messages are
  `ACCESSIBILITY_REWRITE_*` keys with their English wording in the code (`app/make-rewrite-messages.py` lists them).

## Layout

| Path | What |
| --- | --- |
| `Core/` | Portable code, no Unity: the mod's keys (`KeyBinding`; each is bound once, as on Windows, and `KeyPress.OnMac` says what the Mac's own keys stand for), the menus, lists and texts screens are made of (`UiParts`, `UiMenu`, `UiList`, `UiItem`), the speech queue, spoken text (`SpokenText`, `SpeechOptimizer`), the message catalog, rows and navigation for dialogs and the simple screens, and small rules with tests (`AbilityChoice`, `DropAim`, `LogText`...). |
| `Mod/` | The mod itself: `Entry`, `AccessBehaviour` (what runs each frame), `SelfTest` (startup compatibility checks), `GameCheck` (does this mod still fit this game version), `ModLog` and `LogPrivacy` (the log, without other players' names), `LogReport` (bug reports), `hooks.txt` and `game-names.txt`. |
| `Mod/Ui/` | What every screen uses: who has the keys and the voice, words, private names, pressing the game's buttons, sounds, game speed, text boxes, tooltips. `Controls/`: check boxes, dropdown lists. (A slider is an item of a `UiMenu`: `AddSlider`.) |
| `Mod/Hooks/` | The handlers of the hooks in `hooks.txt`, one file per area. They tell the screens what the game does. |
| `Mod/Data/` | What menus and popups say, worked out the way the game works it out. |
| `Mod/Match/`, `Mod/Battlegrounds/`, `Mod/Mercenaries/` | Reading and playing a match, what's said about what happens in it, and the screens of the two modes. |
| `Mod/Screens/` | The menus, one folder per area (main menu, options, collection, packs, shop, journal, social, adventure, Arena, brawl, dialogs, popups, tutorial, the end of a game), and at the top the general popup reader and the simple screens. |
| `Mod/Game/` | What the general readers and the simple screens are built on: the binding, snapshots, the simple narrator, popup contents. |
| `Mod/Platform/` | Mac and Windows: speech, keys, the player's own wording, the message files. |
| `Patcher/` | `hsa-patcher`: `inspect`, `patch` (with hooks), `verify`, `ilcheck`, `refcheck`, `has`. |
| `Tests/` | Tests for `Core` and the narrator, with plain snapshots and a speech recorder (`dotnet run`, or `./build.sh`). |
| `install/hsa-rewrite.sh` | `status`, `install`, `clean` (the original game file), and `prepare` and `update-game` for the app and its background helper. |
| `app/` | The Mac apps (`make-app.sh`): the installer with its background helper and updater, and the GitHub release page (`release/`). |
| `windows/` | The Windows installer and app (`build-windows.sh` makes the package). |
| `tools/` | Developer tools: `check-names.py` and `measure.py` (both part of the build), `issue-logs.sh` (the GitHub issues with players' logs), and `make-docs.py` (the web pages of the documents in `../docs`). |
| `porting-checklist.md` | Every part of the game the mod reads, where it is in the code, and what still has to be tried in play. |
| `build.sh` | Builds everything, checks it against the game's own libraries, runs the tests, makes `dist/HearthstoneAccessRewrite`. |

## Build and install

You need a Mac with Hearthstone in `/Applications/Hearthstone` and Hearthstone Maccess installed: the build checks the
mod against the clean game file the installer keeps, and copies Hearthstone Access's sound cues and message catalog
from the game folder. Also the .NET 8 SDK and Python 3; the Mac apps need Xcode's command line tools.

```bash
./build.sh
```

Then, with Hearthstone closed:

```bash
dist/HearthstoneAccessRewrite/hsa-rewrite.sh install
```

To go back to the version you had, open the Hearthstone Maccess app you installed it with and choose Repair; `clean`
puts the original game file back.

After `./build.sh`, run `app/make-app.sh all` for the Mac app. For Windows, follow the next section.
The mod DLL and both packages take their version from `Mod/Entry.cs`.

The Mac build compiles `app/stub/stub.c` for Apple silicon and Intel. It uses that launcher for the
installer and the background helper, signs each app separately and creates `helper.tar` inside the installer.
The helper keeps its original name and bundle ID. If its signed contents change, macOS may ask you to
allow Hearthstone Access Helper in App Management again.

These scripts build the standalone installer. The [Arctic Labs Manager](https://store.arctic-labs.com/store/hearthstone-maccess)
and Glacier have their own installation and update menus. For standalone release files, run
`app/make-app.sh release` after the platform builds. It renders the two `.md.in` templates in `app/release/`
into `dist/release/`. Edit the templates when preparing a release.

The log is `/Applications/Hearthstone/Accessibility/HearthstoneAccess/HearthstoneAccess.log`. Debug logging in the mod
options (F3, Logs) adds step-by-step lines for one session; a `verbose-log.txt` in that folder does it every time.

## Windows speech libraries

Build the Windows package on the Mac after the mod passes `./build.sh`. The Windows build uses
[boz700908's Tolk release](https://github.com/boz700908/tolk/releases/tag/release-build), pinned to the
ZIP built from commit `add14ac4bcf6d13867c645b6535f14f65f39c3f2`. It verifies the ZIP and stages the
`x64/Release` copies of `Tolk.dll`, `SAAPI64.dll` and `nvdaControllerClient64.dll` in
`rewrite/windows/speech/`. Subsequent builds reuse the staged files when their checksums match.

To prepare the DLLs from a local copy of the pinned ZIP, run this from `rewrite/`.

```bash
python3 -I windows/prepare-speech.py /path/to/tolk.zip
./build-windows.sh
```

Both ZIPs in `dist/windows/` must contain byte-for-byte copies of the staged DLLs.
Run `bash Tests/test_windows_speech.sh` to exercise the missing-file checks without a Windows PC.
For a live test on Windows, check speech with a screen reader and again with the Windows voice.

See [component credits and licensing](../THIRD-PARTY-NOTICES.md) before distributing builds. If you maintain
a separate fork, review the update and bug report destinations in `app/update-repo.txt` and
`Mod/LogReport.cs`. The build checks that they agree.

## Keys

F1 reads the keys for the current screen. F3 opens mod options. On a Mac, Shift+F9 switches between VoiceOver
and the system voice, Shift+F10 restarts the system voice and Shift+F11/F12 adjust speech timing or speed.

The general popup reader and the simple screens, when they're up:

- Popups without a reader of their own: the text is read, Up/Down move between the text and the buttons, Enter presses, Backspace or Escape
  cancels.
- The simple play menu: Up/Down, Home/End, Enter. The first row switches the mode (practice against the computer
  or casual); the rows after it are your decks. Backspace cancels a search.
- The simple match screen: C hand, Shift+C count the opponent's hand, B your minions, G the opponent's minions,
  V your hero, F the opponent's hero, R / Shift+R hero powers, W / Shift+W weapons, S / Shift+S secrets,
  A / Shift+A mana, D / Shift+D decks. Left/Right move between cards, Up/Down read the card line by line
  (Shift+Down reads the rest), Home/End, Tab / Shift+Tab next card that can act (in a prompt: back to the prompt).
  Enter acts: plays a card (a minion asks where it goes: Left/Right, Enter), attacks with a minion or hero, uses the
  hero power, chooses a target or a choice. Space marks a mulligan card; Enter confirms the mulligan. Backspace
  cancels targeting or placement. Y opens the play history (Up/Down, Backspace closes). E ends the turn (asks first
  if you still have plays; Enter or E confirms, any other key cancels), Shift+E without asking. I reads the card's
  text. On the end screen, Enter continues.

## Adding or fixing a screen

1. Find what the game does: decompile the class (ARCHITECTURE.md section 22; the output is the game's code, so never
   share it) and look for the method that opens it, the data it draws from, and the method or event its buttons call.
2. Add a hook for the moment it opens, changes or closes (`Mod/hooks.txt`; the handler in `Mod/Hooks`), then a reader in
   the area's folder that builds a `UiMenu` or `UiList` from that data. Attach nothing to what's drawn.
3. Private names go through `Reflect` and into `Mod/game-names.txt`, under the part of the mod that needs them
   (`tools/check-names.py` says which are missing).
4. Messages: `Text.Get("KEY", "English", ...)` for a new one, `Words.Get(WordKey...)` for one in the catalog. Keep the
   words and keys players know.
5. `./build.sh`, then play it: "it builds" isn't "it works".

## Credits

What the mod says, its keys, how each screen behaves and much of the logic behind it (most of all what's said about a
match, and the collection) are Hearthstone Access's, by the Hearthstone Access team
(https://github.com/HearthstoneAccess/HearthstoneAccess). Up to version 0.3.8 the mod ran their code (build 54) as it
was; since 0.4.0 it's arranged differently and in large part rewritten, so that it speaks from the game's data. The
message catalog and the sound cues the build copies from your install are theirs too.
