using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using HearthstoneAccess.Core;
using HearthstoneAccess.Platform;

namespace HearthstoneAccess
{
    // Mod options: in the game menu (Escape), after Options, and on F3 anywhere.
    //   Change what the mod says: opens the app's message editor
    //   Check for a newer version: through the app
    //   Repair Hearthstone Maccess: confirm in the installed app before closing the game
    //   Speech, a section: your screen reader or the mod's own voice, and how that one sounds (SpeechSection)
    //   Announcements, a section: what's said by itself, or not. Zone names (when you jump to a zone with its key), tips
    //   and hints (the game's tip bubbles and the innkeeper's), what your Duos teammate does, and what you missed while
    //   Hearthstone was in the background
    //   Keyboard layout, on a Mac: the Mac's own keys, or the ones of Windows (KeyPress.OnMac)
    //   Logs, a section: send a bug report with your log (the log on the clipboard and GitHub's new-issue page in the
    //   browser), and debug logging on or off for this session
    // The order of the friends list is in the social menu (FriendsPopup). Backspace or Escape goes back one level (to
    // the game menu, if that's where it was opened from).
    class ModOptionsPopup : IUiPopup
    {
        private static readonly ModOptionsPopup s_instance = new ModOptionsPopup();

        private UiMenu m_mainMenu;
        // The sections open on top of the main menu, the last one in front (a confirmation inside the Logs section), each
        // with what it does before a key (ShowSubMenu)
        private readonly List<KeyValuePair<UiMenu, Action>> m_subMenus = new List<KeyValuePair<UiMenu, Action>>();
        private Action m_onClose;
        private bool m_isOpen;

        internal static ModOptionsPopup Get()
        {
            return s_instance;
        }

        internal static bool IsOpen => s_instance.m_isOpen;

        // Saved as one word in a small file of its own in the Accessibility folder, where older versions look too
        private sealed class StoredWord
        {
            private readonly string m_file;
            private string m_word;

            internal StoredWord(string file)
            {
                m_file = file;
            }

            private string FilePath => Paths.Setting(m_file);

            internal string Value
            {
                get
                {
                    if (m_word == null)
                    {
                        try
                        {
                            m_word = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim().ToLowerInvariant() : "";
                        }
                        catch (Exception)
                        {
                            m_word = "";
                        }
                    }
                    return m_word;
                }
                set
                {
                    m_word = value;
                    try
                    {
                        File.WriteAllText(FilePath, value);
                    }
                    catch (Exception e)
                    {
                        ModLog.Detail($"mod options: couldn't save {m_file}: {e.Message}");
                    }
                }
            }
        }

        // "say", "zones" (but not whose board you switched to, in Duos and 2v2) or "skip"
        private static readonly StoredWord s_zoneNames = new StoredWord("macos-zone-names.txt");

        internal static bool SkipZoneNames => s_zoneNames.Value == "skip";
        internal static bool SkipBoardNames => SkipZoneNames || s_zoneNames.Value == "zones";

        // "say" or "skip": the game's tip bubbles and the innkeeper's hints (popups and quotes without a voice line),
        // which are often noise
        private static readonly StoredWord s_tips = new StoredWord("macos-tips.txt");

        internal static bool SkipTips => s_tips.Value == "skip";

        private const string TeammateNewsOption = "ACCESSIBILITY_TEAMMATE_NEWS";
        private const string LobbyUpdatesOption = "ACCESSIBILITY_BATTLEGROUNDS_LEADERBOARD_NEWS";
        internal static bool AnnounceLeaderboard => StoredOptions.GetBool(LobbyUpdatesOption, false);

        private static string LeaderboardOptionName() => AnnounceLeaderboard
            ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_BG_NEWS_ON", "Battlegrounds leaderboard announcements on")
            : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_BG_NEWS_OFF", "Battlegrounds leaderboard announcements off");
        private const string MissedLinesOption = "ACCESSIBILITY_MISSED_LINES";
        private const string LiveSpeechOption = "ACCESSIBILITY_BACKGROUND_SPEECH";

        internal static bool SkipTeammateNews => !StoredOptions.GetBool(TeammateNewsOption, true);
        // Keep the two saved settings from earlier builds. Live always takes
        // precedence, even if the old replay checkbox was also on.
        internal static bool SpeakLive => StoredOptions.GetBool(LiveSpeechOption, false);
        internal static bool SkipMissedLines => !StoredOptions.GetBool(MissedLinesOption, true);

        private static string BackgroundLabel()
        {
            if (SpeakLive) return Text.Get("ACCESSIBILITY_REWRITE_BACKGROUND_HEAR_LIVE", "Background speech, keep speaking");
            return SkipMissedLines
                ? Text.Get("ACCESSIBILITY_REWRITE_BACKGROUND_QUIET", "Background speech, skip missed lines")
                : Text.Get("ACCESSIBILITY_REWRITE_BACKGROUND_REPLAY", "Background speech, read missed lines on return");
        }

        private static string CycleBackground()
        {
            // On return → live → quiet → on return.
            bool live = SpeakLive;
            bool skip = SkipMissedLines;
            StoredOptions.Set(LiveSpeechOption, !live && !skip);
            StoredOptions.Set(MissedLinesOption, !live && skip);
            return BackgroundLabel();
        }

        private const string MacKeysOption = "ACCESSIBILITY_MAC_KEYS";

        internal static bool MacKeys => !OS.IsWindows && StoredOptions.GetBool(MacKeysOption, true);

        private static readonly KeyCode[] s_navigationKeys =
        {
            KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.Home, KeyCode.End,
            KeyCode.Tab, KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Space, KeyCode.Backspace, KeyCode.Escape,
        };

        // True when a key other than the navigation keys was pressed this frame: a zone's own key
        internal static bool ZoneKeyPressedThisFrame()
        {
            if (!UnityKeys.AnyKeyDown)
            {
                return false;
            }
            foreach (var key in s_navigationKeys)
            {
                if (Input.GetKeyDown(key))
                {
                    return false;
                }
            }
            return true;
        }

        // onClose: what to do after going back (for example, read the game menu again)
        internal static void Open(Action onClose)
        {
            s_instance.DoOpen(onClose);
        }

        private void DoOpen(Action onClose)
        {
            m_onClose = onClose;
            m_subMenus.Clear();
            BuildMainMenu();
            if (!m_isOpen)
            {
                m_isOpen = true;
                Ui.ShowUI(this);
            }
            m_mainMenu.StartReading();
        }

        internal void Close()
        {
            if (!m_isOpen)
            {
                return;
            }
            m_isOpen = false;
            m_subMenus.Clear();
            Ui.HideUI(this);
            var onClose = m_onClose;
            m_onClose = null;
            onClose?.Invoke();
        }

        // Backspace or Escape: out of a section (back to the one it was opened from), or out of the menu
        internal void GoBack()
        {
            if (CurrentMenu.CloseSlider())
            {
                return; // (Escape: Backspace is done with a slider in the menu itself)
            }
            if (m_subMenus.Count > 0)
            {
                m_subMenus.RemoveAt(m_subMenus.Count - 1);
                CurrentMenu.StartReading();
            }
            else
            {
                Close();
            }
        }

        private UiMenu CurrentMenu => m_subMenus.Count > 0 ? m_subMenus[m_subMenus.Count - 1].Key : m_mainMenu;

        private void BuildMainMenu()
        {
            m_mainMenu = new UiMenu(this, Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_MOD_OPTIONS", "Mod options"), GoBack, true)
            {
                LettersFindItems = true
            };
            // The first three commands open the installed app on both platforms.
            m_mainMenu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHANGE_MESSAGES", "Change what the mod says"), OpenPhraseEditor);
            if (!Paths.IsSoloStone)
                m_mainMenu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHECK_FOR_UPDATE", "Check for a newer version of Hearthstone Maccess"), CheckForUpdate);
            m_mainMenu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_REPAIR", "Repair Hearthstone Maccess"), OfferRepair);
            m_mainMenu.AddOption(SpeechSection.Name, () => SpeechSection.Open(this));
            m_mainMenu.AddOption(AnnouncementsName(), OpenAnnouncements);
            if (!OS.IsWindows)
            {
                m_mainMenu.AddOption(() => MacKeys ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_KEYS_MAC", "Keyboard layout: Mac") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_KEYS_WINDOWS", "Keyboard layout: Windows"), SwitchKeys);
            }
            m_mainMenu.AddOption(LogsName(), OpenLogs);
            m_mainMenu.AddOption(GameStrings.Get("GLOBAL_BACK"), GoBack);
        }

        private void SwitchKeys()
        {
            StoredOptions.Set(MacKeysOption, !MacKeys);
            ModLog.Info("keyboard layout: " + (MacKeys ? "Mac" : "Windows"));
            Ui.Output(this, MacKeys
                ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_KEYS_NOW_MAC", "Mac keyboard layout. Option+F searches. Option with the arrow keys is Home, End, Page Up and Page Down. Command+C copies. Control alone stops speech.")
                : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_KEYS_NOW_WINDOWS", "Windows keyboard layout. Control+F searches and Control+C copies. Option and Alt are reserved for the system."));
        }

        private static string AnnouncementsName() => Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ANNOUNCEMENTS", "Announcements");

        private static string LogsName() => Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_LOGS", "Logs");

        // What's said by itself, or not. Enter switches each one.
        private void OpenAnnouncements()
        {
            var menu = CreateSubMenu(AnnouncementsName());
            menu.AddOption(() => SkipZoneNames ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_SKIPPED", "Zone names when you jump to a zone: skipped")
                : SkipBoardNames ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_NOT_BOARDS", "Zone names when you jump to a zone: said, but not whose board")
                : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_SAID", "Zone names when you jump to a zone: said"), () =>
            {
                s_zoneNames.Value = SkipZoneNames ? "say" : SkipBoardNames ? "skip" : "zones";
                Ui.Output(this, SkipZoneNames
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_NOW_SKIPPED", "Zone names skipped when you jump to a zone with its key, and when you switch boards in Duos. Moving into a zone with the arrows still says it.")
                    : SkipBoardNames ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_NOW_NOT_BOARDS", "Zone names said, but not whose board it is when you switch boards in Duos")
                    : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_ZONE_NAMES_NOW_SAID", "Zone names said, and the board when you switch boards in Duos"));
            });
            menu.AddOption(() => SkipTips ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TIPS_SKIPPED", "Tips and hints: skipped") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TIPS_SAID", "Tips and hints: said"), () =>
            {
                s_tips.Value = SkipTips ? "say" : "skip";
                Ui.Output(this, SkipTips
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TIPS_NOW_SKIPPED", "Tips and hints skipped: the game's tip bubbles and the innkeeper's hints aren't read.")
                    : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TIPS_NOW_SAID", "Tips and hints said"));
            });
            menu.AddOption(() => SkipTeammateNews ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TEAMMATE_SKIPPED", "What your Duos teammate does: skipped") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TEAMMATE_SAID", "What your Duos teammate does: said"), () =>
            {
                StoredOptions.Set(TeammateNewsOption, SkipTeammateNews);
                Ui.Output(this, SkipTeammateNews
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TEAMMATE_NOW_SKIPPED", "While you're on your teammate's board, what they buy, play, sell and choose isn't said")
                    : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_TEAMMATE_NOW_SAID", "While you're on your teammate's board, what they buy, play, sell and choose is said"));
            });
            menu.AddOption(LeaderboardOptionName, () =>
            {
                StoredOptions.Set(LobbyUpdatesOption, !AnnounceLeaderboard);
                Ui.Output(this, LeaderboardOptionName());
            });
            menu.AddOption(MatchCues.Label, () => Ui.Output(this, MatchCues.Cycle()));
            menu.AddOption(FriendPresence.Label, () => Ui.Output(this, FriendPresence.Cycle()));
            menu.AddOption(BackgroundLabel, () => Ui.Output(this, CycleBackground()));
            menu.AddOption(GameStrings.Get("GLOBAL_BACK"), GoBack);
            ShowSubMenu(menu);
        }

        private void OpenLogs()
        {
            var menu = CreateSubMenu(LogsName());
            menu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG", "Send a bug report with your log"), OfferLogReport);
            menu.AddOption(() => ModLog.DebugLogging ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_DEBUG_LOGGING_ON", "Debug logging: on") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_DEBUG_LOGGING_OFF", "Debug logging: off"), () =>
            {
                ModLog.ToggleDebugLogging();
                Ui.Output(this, ModLog.DebugLogging
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_DEBUG_LOGGING_NOW_ON", "Debug logging on for this session") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_DEBUG_LOGGING_NOW_OFF", "Debug logging off for this session"));
            });
            menu.AddOption(GameStrings.Get("GLOBAL_BACK"), GoBack);
            ShowSubMenu(menu);
        }

        // For a section's own menu (Backspace goes back to where it was opened from)
        internal UiMenu CreateSubMenu(string name)
        {
            return new UiMenu(this, name, GoBack, true);
        }

        internal void ShowSubMenu(UiMenu menu) => ShowSubMenu(menu, null);

        // beforeKeys: called before each key while this menu is in front, for items that can change
        internal void ShowSubMenu(UiMenu menu, Action beforeKeys)
        {
            m_subMenus.Add(new KeyValuePair<UiMenu, Action>(menu, beforeKeys));
            menu.StartReading();
        }

        // Change what the mod says: the app's message editor, the same one as in the app
        private void OpenPhraseEditor()
        {
            if (GameUi.IsInPvPGame() || SceneMgr.Get()?.GetMode() == SceneMgr.Mode.GAMEPLAY)
            {
                var confirm = CreateSubMenu(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_EDITOR_IN_MATCH", "You're in a match, and your turn clock keeps running while the editor is open"));
                confirm.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_OPEN_EDITOR_ANYWAY", "Open the editor anyway"), LaunchPhraseEditor);
                confirm.AddOption(GameStrings.Get("GLOBAL_CANCEL"), GoBack);
                ShowSubMenu(confirm);
                return;
            }
            LaunchPhraseEditor();
        }

        // The app checks the project's release page; if there's a newer version and the player chooses Update, it downloads
        // it, quits Hearthstone, installs it and starts Hearthstone again. Otherwise it says so and goes back to the game.
        private void CheckForUpdate()
        {
            if (GameUi.IsInPvPGame() || SceneMgr.Get()?.GetMode() == SceneMgr.Mode.GAMEPLAY)
            {
                var confirm = CreateSubMenu(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_UPDATE_IN_MATCH", "You're in a match. If there's a newer version and you choose to update, Hearthstone restarts, and you may lose the match"));
                confirm.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHECK_ANYWAY", "Check anyway"), LaunchUpdateCheck);
                confirm.AddOption(GameStrings.Get("GLOBAL_CANCEL"), GoBack);
                ShowSubMenu(confirm);
                return;
            }
            LaunchUpdateCheck();
        }

        private void OfferRepair()
        {
            if (GameUi.GameStarting())
            {
                Ui.Output(this, Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_REPAIR_IN_MATCH", "You can repair Hearthstone Maccess after leaving the match or cancelling the search for a game."));
                return;
            }
            LaunchApp("repair-from-game", OS.IsWindows
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_OPEN_REPAIR_WINDOWS", "Opening the repair dialog. Windows asks for administrator rights first.")
                    : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_OPEN_REPAIR", "Opening the repair dialog."),
                Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_MISSING_REPAIR", "The Hearthstone Maccess app is missing. Quit Hearthstone, reopen the downloaded installer and choose Repair Hearthstone Maccess."));
        }

        // The copy of the app the installer keeps in the Accessibility folder, or null. Up to Rewrite 0.4.1 it was called
        // Hearthstone Access: that copy, while there's no other.
        private static string InstalledApp()
        {
            foreach (var name in new[] { "Hearthstone Maccess", "Hearthstone Access" })
            {
                var app = OS.IsWindows
                    ? Path.Combine(Path.Combine(Paths.Accessibility, name + " app"), name + ".exe")
                    : Path.Combine(Paths.Accessibility, name + ".app");
                if (OS.IsWindows ? File.Exists(app) : Directory.Exists(app))
                {
                    return app;
                }
            }
            return null;
        }

        // Opens the app with one of its arguments, and closes the options when it does
        private void LaunchApp(string argument, string opening, string missing)
        {
            var app = InstalledApp();
            if (app == null)
            {
                Ui.Output(this, missing);
                return;
            }
            var problem = OS.IsWindows ? OpenWindowsApp(app, argument) : OpenMacApp(app, argument);
            Ui.Output(this, problem ?? opening);
            if (problem == null)
            {
                m_subMenus.Clear();
            }
        }

        private static string OpenMacApp(string app, string argument) =>
            MacSpeech.Spawn("/usr/bin/open", "-n", "-a", app, "--args", argument) ? null : AppDidntOpen();

        // Windows' own ShellExecute, as Explorer does on a double-click: it brings up the administrator prompt the app
        // asks for (over the game), which Process.Start through the game's trimmed .NET doesn't. The game waits while
        // Windows shows it.
        private static string OpenWindowsApp(string exe, string argument)
        {
            try
            {
                var result = ShellExecuteW(IntPtr.Zero, "open", exe, argument, Path.GetDirectoryName(exe), 1).ToInt64();
                if (result > 32)
                {
                    return null;
                }
                ModLog.Error($"couldn't open the app {exe}: ShellExecute returned {result}");
                return result == 5
                    ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_NO_ADMIN", "The Hearthstone Maccess app didn't open: Windows didn't give it administrator rights")
                    : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_WINDOWS_ERROR", "Couldn't open the Hearthstone Maccess app (Windows error {0})", result);
            }
            catch (Exception e)
            {
                ModLog.Error("couldn't open the app: " + e);
                return AppDidntOpen();
            }
        }

        private static string AppDidntOpen() => Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_DIDNT_OPEN", "Couldn't open the Hearthstone Maccess app");

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr ShellExecuteW(IntPtr window, string verb, string file, string parameters, string directory, int show);

        // Glacier installed the mod: Glacier, in place of the app. Falls back to the app if Glacier has gone and the app is
        // there. True when that's done (or said).
        private bool LaunchGlacier(string page, string opening)
        {
            if (!Glacier.InstalledIt)
            {
                return false;
            }
            if (Glacier.Open(page))
            {
                Ui.Output(this, opening);
                m_subMenus.Clear();
                return true;
            }
            if (InstalledApp() != null)
            {
                return false;
            }
            Ui.Output(this, OS.IsWindows
                ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_GLACIER_DIDNT_OPEN_WINDOWS", "Glacier didn't open. Open Glacier from the Start menu: Hearthstone Maccess is in its library.")
                : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_GLACIER_DIDNT_OPEN", "Glacier didn't open. Open Glacier from the Applications folder: Hearthstone Maccess is in its library."));
            return true;
        }

        private void LaunchUpdateCheck()
        {
            if (LaunchGlacier("update", Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHECKING_GLACIER", "Checking for a newer version of Hearthstone Maccess in Glacier.")))
            {
                return;
            }
            if (OS.IsWindows)
            {
                LaunchApp("check-from-game",
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHECKING_WINDOWS", "Checking for a newer version of Hearthstone Maccess. Windows asks for administrator rights first."),
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_MISSING_CHECK_WINDOWS", "The Hearthstone Maccess app isn't in the Accessibility folder inside the Hearthstone folder. Open Hearthstone Maccess.exe from the folder you unzipped and choose Check for updates."));
            }
            else
            {
                LaunchApp("check-from-game",
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_CHECKING", "Checking for a newer version of Hearthstone Maccess."),
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_MISSING_CHECK", "The Hearthstone Maccess app isn't in the Accessibility folder inside the Hearthstone folder. Open it from wherever you keep it to check for a newer version."));
            }
        }

        // The end of the log goes on the clipboard, with other people's names, chat and typed text left out
        // (LogPrivacy), and the project's page for a new issue opens in the browser. The player writes what happened,
        // pastes the log and submits it with their own GitHub account; the mod sends nothing itself (LogReport).
        private void OfferLogReport()
        {
            var about = OS.IsWindows
                ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_ABOUT_WINDOWS", "Your log is copied, without other people's names, chat or what you typed, and a new bug report opens on GitHub in your browser. You need a GitHub account. Write what happened, paste the log after it with Control+V, and submit it.")
                : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_ABOUT", "Your log is copied, without other people's names, chat or what you typed, and a new bug report opens on GitHub in your browser. You need a GitHub account. Write what happened, paste the log after it with Command+V, and submit it.");
            if (GameUi.IsInPvPGame() || SceneMgr.Get()?.GetMode() == SceneMgr.Mode.GAMEPLAY)
            {
                about = SpokenText.CombineSentences(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_IN_MATCH", "You're in a match, and your turn clock keeps running while you're in the browser"), about);
            }
            var menu = CreateSubMenu(about);
            menu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_GO", "Copy the log and open GitHub"), SendLogReport);
            menu.AddOption(GameStrings.Get("GLOBAL_CANCEL"), GoBack);
            ShowSubMenu(menu);
        }

        private void SendLogReport()
        {
            int lines;
            try
            {
                var report = LogReport.Build(out lines);
                ClipboardUtils.CopyToClipboard(report);
                ModLog.Info($"bug report: the last {lines} lines of the log copied ({report.Length} characters)");
            }
            catch (Exception e)
            {
                ModLog.Error("bug report: couldn't copy the log: " + e);
                Ui.Output(this, Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_FAILED", "Couldn't copy the log"));
                return;
            }
            if (OpenInBrowser(LogReport.NewIssueAddress))
            {
                Ui.Output(this, Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_OPENING", "Log copied. Opening GitHub."));
                m_subMenus.Clear();
            }
            else
            {
                Ui.Output(this, Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SEND_LOG_NO_BROWSER", "Log copied, but the browser didn't open. Go to {0} and choose New issue.", LogReport.IssuesPage));
            }
        }

        // The default browser: Windows' own ShellExecute (as for the app), the Mac's open
        private static bool OpenInBrowser(string address)
        {
            if (OS.IsWindows)
            {
                try
                {
                    var result = ShellExecuteW(IntPtr.Zero, "open", address, null, null, 1).ToInt64();
                    if (result > 32)
                    {
                        return true;
                    }
                    ModLog.Error($"bug report: couldn't open the browser: ShellExecute returned {result}");
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("bug report: couldn't open the browser: " + e);
                    return false;
                }
            }
            return MacSpeech.Spawn("/usr/bin/open", address);
        }

        private void LaunchPhraseEditor()
        {
            if (OS.IsWindows)
            {
                LaunchApp("phrases",
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_OPENING_EDITOR_WINDOWS", "Opening the message editor. Windows asks for administrator rights first. Your changes apply in the game as you save them."),
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_MISSING_EDITOR_WINDOWS", "The Hearthstone Maccess app isn't in the Accessibility folder inside the Hearthstone folder. Open Hearthstone Maccess.exe from the folder you unzipped and choose Change what the mod says."));
            }
            else
            {
                LaunchApp("phrases",
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_OPENING_EDITOR", "Opening the message editor. Your changes apply in the game as you save them."),
                    Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_APP_MISSING_EDITOR", "The Hearthstone Maccess app isn't in the Accessibility folder inside the Hearthstone folder. Open it from wherever you keep it and choose Change what the mod says."));
            }
        }

        public void HandlePopupInput()
        {
            if (m_subMenus.Count > 0 && KeyContext.AnyKeyDown)
            {
                m_subMenus[m_subMenus.Count - 1].Value?.Invoke();
            }
            CurrentMenu?.HandlePopupInput();
        }

        public string GetPopupHelp()
        {
            return CurrentMenu?.GetHelp();
        }
    }
}
