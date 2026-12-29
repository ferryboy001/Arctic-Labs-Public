using System;
using System.Collections.Generic;
using Hearthstone;
using HearthstoneAccess.Core;
using HearthstoneAccess.Platform;
using UnityEngine;

namespace HearthstoneAccess
{
    // Which part of the mod has the keys and the voice: one screen, and the popups above it. The top popup (or the
    // screen, when there's none) gets the keys, and only it is heard: what another part says while it isn't on top is
    // dropped. The keys arrive inside the game's own input update
    // (the keyboard hook), so while a part has them the game's shortcuts don't run. Every key down in the frame is
    // looked at once (KeyContext), and speech goes out one line at a time through the speech queue, which also makes
    // the game wait for match narration.
    internal static class Ui
    {
        private static KeyBinding s_forcedKey; // comes before everything else, e.g. "press Enter to continue"
        private static Action s_forcedAction;

        private static readonly List<IUiPopup> s_popups = new List<IUiPopup>();
        private static IUiScreen s_screen;

        private static string s_helpOverride;

        private static GameObject s_soundGameObject;
        private static bool s_enabled;
        private static bool s_textInputAllowed;
        private static bool s_textBoxSeen; // the game's text box has been open since the keys were given to it
        private static int s_framesWithoutTextBox; // frames the keys have been with a text box that isn't there any more

        internal static readonly SpeechQueue Speech = new SpeechQueue();

        internal static void Initialize(GameObject rootGameObject)
        {
            try
            {
                ConnectEngine();
                s_enabled = true;
                // The mod's sound cues (Battlegrounds pairs and triples, Duos pings), from Accessibility/Sounds
                s_soundGameObject = new GameObject("Hearthstone Maccess sounds");
                s_soundGameObject.AddComponent<Sounds>();
                s_soundGameObject.transform.parent = rootGameObject.transform;
                ModLog.Info("the screens' manager is ready");
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // The game-independent engine (rewrite/Core) gets its keys, speech, words and clock here
        private static void ConnectEngine()
        {
            KeyContext.Frame = () => Time.frameCount;
            KeyContext.Collect = UnityKeys.Collect;
            KeyContext.AnyKey = () => UnityKeys.AnyKeyDown;
            KeyContext.Log = ModLog.Detail;
            KeyBinding.NameOf = Words.KeyName;
            KeyBinding.WithCtrl = name => Words.Format(WordKey.INPUT_COMMAND_WITH_CTRL_FORMAT, name);
            KeyBinding.WithShift = name => Words.Format(WordKey.INPUT_COMMAND_WITH_MODIFIER_FORMAT, name);
            KeyBinding.WithOption = name => Text.Get("ACCESSIBILITY_REWRITE_KEY_WITH_OPTION", "Option + {0}", name);
            KeyBinding.WithCommand = name => Text.Get("ACCESSIBILITY_REWRITE_KEY_WITH_COMMAND", "Command + {0}", name);
            KeyBinding.MacKeys = () => ModOptionsPopup.MacKeys;

            UiOutput.Say = Output;
            UiOutput.AtEdge = SilentKeys.AtEdge;
            UiOutput.Error = ModLog.Error;
            UiOutput.MenuOption = Sayings.MENU_OPTION;
            UiOutput.NoItems = () => CommonWords.MENU_NO_ITEMS;
            UiOutput.NoItemsHelp = () => Sayings.MENU_NO_ITEMS_HELP;
            UiOutput.MenuHelp = Sayings.MENU_HELP;
            UiOutput.ListHelp = Sayings.MENU_HORIZONTAL_HELP;

            Speech.Output = Platform.Speech.Instance.Output;
            Speech.CharsPerSecond = GameSpeed.CharsPerSecond;
            Speech.Curate = Curate;
            Speech.Shorten = SpeechOptimizer.Shorten;
            SpeechOptimizer.IsOrdinal = Words.IsOrdinalNumber;
            SpokenText.Period = Words.GetPeriod;
            SpokenText.SentenceEnds = Words.GetSentenceEndingCharacters;
            SpokenText.ListSeparator = () => Words.Get(WordKey.FORMATTING_LIST_SEPARATOR);
            SpokenText.ListFinalSeparator = () => Words.Get(WordKey.FORMATTING_LIST_FINAL_SEPARATOR);
            Speech.Now = () => Time.realtimeSinceStartup;
            Speech.Frame = () => Time.frameCount;
            Speech.Error = ModLog.Error;
        }

        // A text of the game's or the mod's, made ready to be said; nothing at all when that fails
        internal static string Curate(string text)
        {
            try
            {
                return SpokenText.Curate(text);
            }
            catch (Exception e)
            {
                ModLog.Error(e);
                return "";
            }
        }

        // Every frame, whatever has the keys: the speech queue
        internal static void Tick()
        {
            if (s_soundGameObject == null)
            {
                return; // not started
            }
            try
            {
                // The input hook can run on either side of this tick. Preserve the whole rank
                // announcement in both orders, including lines still waiting in the mod's queue.
                Speech.Tick(KeyContext.AnyKeyDown && !KeepRevealSpeech && s_keepSpeechFrame != Time.frameCount &&
                    Time.realtimeSinceStartup >= s_keepSpeechUntil);
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // ---- The screen and its popups

        // Set each frame by AccessBehaviour: the keys are for the screens and popups here, not for one of the simple
        // screens (Mod/Screens: the general dialog reader, the ones for a game update that took hooks
        // away)
        internal static bool HasKeys;
        // A simple screen on a game popup has the keys: the game's own shortcuts stay off as they do under the mod's
        // other screens, so Escape doesn't also go back in the game
        internal static bool SwallowGameKeys;

        internal static IUiScreen CurrentScreen => s_screen;
        internal static bool HasFocusedUI => s_popups.Count > 0;

        // For the log when keys get no answer (SilentKeys): the screen and its popups, top last
        internal static string FocusDescription()
        {
            var text = s_screen?.GetType().Name ?? "no screen";
            if (s_popups.Count == 0)
            {
                return text;
            }
            var names = new List<string>();
            foreach (var popup in s_popups)
            {
                names.Add(popup?.GetType().Name ?? "null");
            }
            return text + ", popups " + string.Join(" > ", names.ToArray());
        }

        internal static void ClearScreen(IUiScreen screen)
        {
            if (s_screen == screen)
            {
                ModLog.Info("screen: none (was " + screen?.GetType().Name + ")");
                LeaveMatch(null);
                s_screen = null;
            }
        }

        // The game's mouse is the match's (Pointer), and the match moves it only while a game is being played. When the
        // match gives way to another screen (the end screen, or a menu), it goes back out of the way, where it is after
        // a game that ended with no card being read. Otherwise the game goes on seeing it where the last card was, and
        // hovers whatever comes there next: a main menu button made its sound over and over.
        private static void LeaveMatch(IUiScreen next)
        {
            if (s_screen is MatchPlay && !(next is MatchPlay))
            {
                if (TutorialFights.InGarroshIntro) TutorialFights.FinishGarroshIntro();
                Pointer.Hide();
            }
        }

        internal static bool IsCurrentScreen(IUiScreen screen)
        {
            return s_screen == screen;
        }

        // There is no playable screen to return to after a fatal error. Do not
        // invoke actions attached to the old dialogs or the tutorial's forced key.
        internal static void ShowFatalError(ErrorScreen screen)
        {
            s_popups.Clear();
            s_missed.Clear();
            s_forcedKey = null;
            s_forcedAction = null;
            DisallowTextInput();
            SetScreen(screen);
            ModOptionsPopup.Get().Close();
        }

        internal static void SetScreen(IUiScreen screen)
        {
            if (screen != s_screen)
            {
                ModLog.Info("screen: " + (screen?.GetType().Name ?? "none"));
                LeaveMatch(screen);
                if (screen is MatchPlay)
                {
                    ChatHistory.CloseSilently(); // a match that starts while it's open has the keys
                }
            }
            var previous = s_screen;
            s_screen = screen;
            if (s_screen != previous && s_popups.Count == 0 && QueuedDialogs() == 0)
            {
                NotifyScreenFocused();
            }
        }

        // Makes it the screen and has it read itself, even when it already was the screen: now, or once the popup or
        // dialog over it closes
        internal static void ReadScreen(IUiScreen screen)
        {
            bool already = s_screen == screen;
            SetScreen(screen);
            if (already && s_popups.Count == 0 && QueuedDialogs() == 0)
            {
                NotifyScreenFocused();
            }
        }

        private static int QueuedDialogs() => DialogManager.Get()?.GetNumQueuedDialogs() ?? 0;

        private static void NotifyScreenFocused()
        {
            try
            {
                s_screen.OnGainedFocus();
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // The game is moving to another screen: nothing has the keys until the new one opens
        internal static void TransitioningScreens()
        {
            s_screen = null;
        }

        public static void ShowUI(IUiPopup popup)
        {
            try
            {
                ModLog.Info("popup shown: " + popup?.GetType().Name);
                if (FocusedPopup() != popup)
                {
                    if (s_screen is MatchPlay match && (popup is GameMenuPopup || popup is TutorialSkipPopup))
                    {
                        match.StopFaceAttacks();
                    }
                    s_popups.Add(popup);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        public static void HideUI(IUiPopup popup)
        {
            if (popup == null)
            {
                return;
            }
            try
            {
                var onTop = FocusedPopup();
                if (s_popups.RemoveAll(p => p == popup) > 0)
                {
                    OnPopupClosed(popup, onTop);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // The same, but what was under it doesn't read itself
        internal static void DropUI(IUiPopup popup) => s_popups.RemoveAll(p => p == popup);

        // The game closed it: the player went back (what was under it reads itself), or the game is leaving what's under it
        // too, for another screen
        internal static void CloseWithGame(IUiPopup popup)
        {
            if (GameUi.SceneChanging())
            {
                DropUI(popup);
            }
            else
            {
                HideUI(popup);
            }
        }

        // What was under it reads itself again, unless it wasn't on top or a dialog is waiting
        private static void OnPopupClosed(IUiPopup popup, IUiPopup onTopWhenClosed)
        {
            var now = FocusedPopup();
            if (now == null)
            {
                if (s_screen != null && onTopWhenClosed == popup && QueuedDialogs() == 0)
                {
                    NotifyScreenFocused();
                }
            }
            else if (now is IUiRefocusable refocusable && onTopWhenClosed == popup && QueuedDialogs() == 0)
            {
                refocusable.OnGainedFocus();
            }
        }

        private static IUiPopup FocusedPopup()
        {
            return s_popups.Count == 0 ? null : s_popups[s_popups.Count - 1];
        }

        internal static bool IsCurrentlyFocused(IUiComponent component)
        {
            var popup = FocusedPopup();
            return popup != null ? popup == component : s_screen == component;
        }

        // ---- Speech


        private static bool Heard()
        {
            if (!HearthstoneApplication.Get().HasFocus()) return ModOptionsPopup.SpeakLive;
            // A combat event can arrive before the first frame back. Replay first so the
            // interrupt at the start of the replay can't discard that new event.
            if (s_missed.Count != 0) ReplayMissed();
            return true;
        }

        // Match narration: the game waits until it's been heard (or at once when Hearthstone isn't in front)
        internal static void OutputAndWait(string text, Action onStart, Action onEnd)
        {
            if (Heard())
            {
                Speech.OutputTextAndWait(text, onStart, onEnd);
            }
            else
            {
                NoteMissed(text, interrupt: false, speaker: null);
                onStart?.Invoke();
                onEnd?.Invoke();
            }
        }

        public static void OutputNotification(string text, bool interrupt = false)
        {
            OutputNow(text, interrupt);
        }

        // A focused popup can temporarily delegate a status key to the current
        // screen. Keep the focus check for all other (including later) speech.
        private static IUiComponent s_statusSpeaker;
        private static IUiComponent s_statusPopup;

        internal static void ReadScreenStatus(IUiComponent popup, IUiComponent screen, Action read)
        {
            if (screen == null || screen != s_screen || popup != FocusedPopup()) return;
            var previous = (s_statusSpeaker, s_statusPopup);
            try
            {
                s_statusSpeaker = screen;
                s_statusPopup = popup;
                read();
            }
            finally
            {
                (s_statusSpeaker, s_statusPopup) = previous;
            }
        }

        // Says it for speaker, if speaker is the screen or popup on top (or no one: something not accessible yet, or
        // meant to be heard whatever has the keys)
        public static void Output(IUiComponent speaker, string text, bool interrupt = false)
        {
            try
            {
                if (speaker == null || IsCurrentlyFocused(speaker) ||
                    (speaker == s_statusSpeaker && s_statusPopup == FocusedPopup() && s_statusSpeaker == s_screen))
                {
                    if (!string.IsNullOrEmpty(text))
                    {
                        s_said++;
                    }
                    OutputNow(text, interrupt, speaker);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        private static void OutputNow(string text, bool interrupt, IUiComponent speaker = null)
        {
            try
            {
                if (!Heard())
                {
                    NoteMissed(text, interrupt, speaker);
                }
                else if (interrupt)
                {
                    Speech.OutputTextImmediately(text);
                }
                else
                {
                    Speech.OutputText(text);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        public static void InterruptTexts()
        {
            try
            {
                Speech.InterruptTexts();
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // Tutorial lines that once were recorded narration (the game no longer has the recordings): said as text,
        // waited for and never skipped by a key
        public static void NarrateAndWait(Saying speech)
        {
            try
            {
                var text = speech.GetLocalizedText();
                if (Heard()) Speech.OutputNarration(text);
                else NoteMissed(text, interrupt: false, speaker: null);
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        // What the mod would have said while Hearthstone was in the background is said when you come back to it: the
        // newest lines only, from the last time something cut in. (After 30 minutes without a key the game disconnects
        // you and shows its reconnect dialog: without this you came back to a dialog nobody had read.) The mod options
        // can turn it off: then only a popup that's still waiting for you is read.
        private static readonly List<KeyValuePair<IUiComponent, string>> s_missed = new List<KeyValuePair<IUiComponent, string>>();

        private static void NoteMissed(string text, bool interrupt, IUiComponent speaker)
        {
            if (string.IsNullOrEmpty(text) || (ModOptionsPopup.SkipMissedLines && !(speaker is IUiPopup)))
            {
                return;
            }
            if (s_missed.Count == 0) ModLog.Detail("speech: Hearthstone lost focus, saving missed lines");
            if (interrupt)
            {
                s_missed.Clear();
            }
            s_missed.Add(new KeyValuePair<IUiComponent, string>(speaker, text));
            if (s_missed.Count > 12)
            {
                s_missed.RemoveAt(0);
            }
        }

        internal static void SayMissedOnReturn()
        {
            // Focus can leave and return between two frames. A saved line already tells us it left.
            if (s_missed.Count != 0 && HearthstoneApplication.Get().HasFocus()) ReplayMissed();
        }

        private static void ReplayMissed()
        {
            if (ModOptionsPopup.SkipMissedLines)
            {
                s_missed.RemoveAll(missed => missed.Key != FocusedPopup());
            }
            if (s_missed.Count == 0) return;
            // Interrupting speech can run callbacks. Detach this batch before any callback speaks.
            var missed = s_missed.ToArray();
            s_missed.Clear();
            if (ModLog.DiagnosticsEnabled)
                ModLog.Info($"speech: back in Hearthstone, replaying {missed.Length} missed line(s)");
            Speech.OutputTextImmediately(missed[0].Value);
            for (int i = 1; i < missed.Length; i++)
            {
                Speech.OutputText(missed[i].Value);
            }
        }

        private static float s_keepSpeechUntil;
        private static int s_keepSpeechFrame = -1;

        internal static bool KeepRevealSpeech => FocusedPopup() is OpenedPackPopup pack && pack.KeepRevealSpeech;

        // An explicit stop also ends the grace period for a rank announcement.
        internal static void StopSpeechFromKeyboard()
        {
            s_keepSpeechUntil = 0f;
            s_keepSpeechFrame = -1;
            InterruptTexts();
            MacSpeech.Interrupt();
        }

        // With the system voice any key press stops the speech. After a ranked game, "You've earned 1 star" sounds
        // finished, so Enter would cut off the rank and star count that follow it: messages said just before this keep
        // going through the next key press (within 10 seconds).
        internal static void KeepSpeechThroughNextKey()
        {
            s_keepSpeechUntil = Time.realtimeSinceStartup + 10f;
            MacSpeech.KeepThroughNextKey();
        }

        // ---- Keys

        // The frame's keys, inside the game's own input update: to the game's text box, the keys that work
        // everywhere, then help, a forced key, a message's OK, the top popup, or the screen
        public static void HandleKeyboardInput()
        {
            try
            {
                if (ModLog.Verbose) LogSlowFrames();
            }
            catch (Exception)
            {
            }
            if (HandleTextBoxFrame())
            {
                return;
            }
            if (IsTextInputAllowed())
            {
                var input = UniversalInputManager.Get();
                // The keys come back when the text box closes: at once when it was open (a chat message sent, say:
                // waiting left the mod deaf for about two seconds), and after 60 frames when it never opened, which
                // gives one that opens a little later (adding a friend) the time to
                if (input != null && !input.IsTextInputActive())
                {
                    if (s_textBoxSeen || ++s_framesWithoutTextBox > 60)
                    {
                        ModLog.Detail(s_textBoxSeen ? "the text box closed: the keys are the mod's again" : "keys were left with a text box that never opened; taking them back");
                        s_framesWithoutTextBox = 0;
                        DisallowTextInput();
                    }
                }
                else
                {
                    s_framesWithoutTextBox = 0;
                }
                return; // (not this frame's keys: the Enter that sent a message would be the mod's too)
            }
            s_framesWithoutTextBox = 0;

            try
            {
                if (KeyContext.AnyKeyDown)
                {
                    if (KeyBinding.READ_TO_END.IsPressed()) Speech.BeginReadToEnd();
                    if (Time.realtimeSinceStartup < s_keepSpeechUntil)
                    {
                        s_keepSpeechUntil = 0f; // the first key after KeepSpeechThroughNextKey
                        s_keepSpeechFrame = Time.frameCount;
                    }
                    else if (!KeepRevealSpeech && MacSpeech.IsUsingSystemVoice())
                    {
                        Speech.InterruptTexts();
                        MacSpeech.Interrupt();
                    }
                }
                if (FocusedPopup() is TutorialSkipPopup skip && KeyBinding.OPEN_GAME_MENU.IsPressed())
                {
                    skip.Cancel();
                    return;
                }
                if (FocusedPopup() is SoloStoneMenu.MenuPopup && KeyBinding.OPEN_GAME_MENU.IsPressed())
                {
                    // SoloStone's native Escape handlers own this key. Backspace is handled by the spoken menu.
                    return;
                }
                HandleGlobalInput();

                var popup = FocusedPopup();
                if (KeyBinding.HELP.IsPressed())
                {
                    SayHelp(popup);
                    return;
                }
                if (s_forcedKey != null && !OverTutorial(popup))
                {
                    if (s_forcedKey.IsPressed())
                    {
                        s_forcedKey = null;
                        s_forcedAction();
                    }
                }
                else if (popup != null)
                {
                    HandlePopupKeys(popup);
                }
                else
                {
                    s_screen?.HandleInput();
                }

                if (KeyContext.AnyKeyDown)
                {
                    s_keyErrors = 0; // a key went through fine
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
                NoteKeyHandlingFailed();
            }
        }

        private static int s_said; // texts said by the screens and popups so far: whether a key got an answer

        private static void HandlePopupKeys(IUiPopup popup)
        {
            int said = s_said;
            if (popup is DialogPopup dialog)
            {
                dialog.HandleInputSafely();
            }
            else
            {
                popup.HandlePopupInput();
            }
            // Up with nothing above where you are: a dialog or message says itself again
            if (s_said == said && popup is SpokenPopup spoken && spoken.HasWords && IsCurrentlyFocused(popup)
                && (KeyBinding.READ_PREV_LINE.IsPressed() || KeyBinding.READ_PREV_VALID_ITEM.IsPressed()))
            {
                spoken.SayAgain();
            }
        }

        // The tutorial's "press Enter to continue" must wait for the menu or confirmation to close.
        private static bool OverTutorial(IUiPopup popup) =>
            popup is TutorialSkipPopup || (popup != null && TutorialFights.InGarroshIntro);

        private static void SayHelp(IUiPopup popup)
        {
            if (OverTutorial(popup))
            {
                OutputNow(popup.GetPopupHelp(), false);
            }
            else if (s_helpOverride != null)
            {
                OutputNow(s_helpOverride, false);
            }
            else if (s_forcedKey != null)
            {
                OutputNow(Words.Format(WordKey.PRESS_KEY_TO_CONTINUE, s_forcedKey), false);
            }
            else if (popup != null)
            {
                var help = popup.GetPopupHelp();
                OutputNow(popup is SpokenPopup spoken && spoken.HasWords ? SpokenText.CombineSentences(help ?? "", UiOutput.AgainHelp()) : help, false);
            }
            else if (s_screen != null)
            {
                OutputNow(s_screen.GetHelp(), false);
            }
            else
            {
                OutputNow(CommonWords.GLOBAL_LOADING, false);
                OutputNow(CommonWords.GLOBAL_PLEASE_WAIT, false);
            }
        }

        // A bug that throws on every key press would leave the screen stuck until you left it: three failures within 10
        // seconds cancel what you were doing in a match (as Escape does), or say the screen had a problem
        private static int s_keyErrors;
        private static float s_firstKeyErrorAt;

        // One that fails on every frame, with no key pressed, is told once in a while, not over and over
        private static object s_problemWith;
        private static float s_problemToldAt;

        private static void NoteKeyHandlingFailed()
        {
            float now = Time.realtimeSinceStartup;
            if (s_keyErrors == 0 || now - s_firstKeyErrorAt > 10f)
            {
                s_keyErrors = 0;
                s_firstKeyErrorAt = now;
            }
            if (++s_keyErrors < 3)
            {
                return;
            }
            s_keyErrors = 0;
            try
            {
                var popup = FocusedPopup();
                object failing = (object)popup ?? s_screen;
                if (failing == s_problemWith && now - s_problemToldAt < 30f && !KeyContext.AnyKeyDown)
                {
                    return;
                }
                s_problemWith = failing;
                s_problemToldAt = now;
                if (popup == null && s_screen is MatchPlay gameplay)
                {
                    ModLog.Error("repeated errors in the match: cancelling the current action");
                    gameplay.RecoverAfterErrors();
                    OutputNow(Text.Get("ACCESSIBILITY_REWRITE_GLOBAL_PROBLEM_CANCELLED", "Hearthstone Maccess had a problem, so it cancelled what you were doing"), true);
                }
                else if (popup != null && !(popup is DialogPopup) && PopupWatch.GamePopupUp())
                {
                    // A popup reader that fails key after key while the game shows a popup: it steps aside, and the
                    // general popup reader reads the popup from what it shows (PopupWatch). Not for the mod's big
                    // screens (shop, journal, options), which the general reader couldn't stand in for. Dialog readers
                    // hand themselves over on their own (DialogPopup).
                    ModLog.Error("repeated errors on " + popup.GetType().Name + ": its reader steps aside for the general popup reader");
                    HideUI(popup);
                    PopupWatch.ReadSoon();
                    OutputNow(Text.Get("ACCESSIBILITY_REWRITE_GLOBAL_PROBLEM_POPUP", "Hearthstone Maccess had a problem reading this popup, so it stopped reading it"), true);
                }
                else
                {
                    ModLog.Error("repeated errors on " + (popup?.GetType().Name ?? s_screen?.GetType().Name ?? "no screen"));
                    OutputNow(Text.Get("ACCESSIBILITY_REWRITE_GLOBAL_PROBLEM_SCREEN", "Hearthstone Maccess had a problem with this screen. If it's stuck, go back and open it again"), true);
                }
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        internal static void SetForcedKey(KeyBinding key, Action action)
        {
            s_forcedKey = key;
            s_forcedAction = action;
        }

        // Takes the forced key away only if it's still this one's
        internal static void ClearForcedKey(Action action)
        {
            if (s_forcedAction == action)
            {
                s_forcedKey = null;
                s_forcedAction = null;
            }
        }

        public static void WaitForForcedKey(KeyBinding key, Action action) => SetForcedKey(key, action);

        // ---- Text boxes

        internal static void AllowTextInput()
        {
            s_textInputAllowed = true;
            s_textBoxSeen = false;
        }

        internal static void DisallowTextInput() => s_textInputAllowed = false;
        internal static bool IsTextInputAllowed() => s_textInputAllowed;

        // Every frame, also while a game text box has the keys (the keyboard hook): says what's typed, reads the keys
        // macOS keeps from the game, gives help with F1, and lets F4 leave a text box for the social menu. True when it
        // handled the key.
        internal static bool HandleTextBoxFrame()
        {
            TextBoxEcho.Frame();
            NativeKeys.Frame();
            if (Input.anyKeyDown && UnityKeys.SystemModifier) return false;
            var input = UniversalInputManager.Get();
            bool boxActive = input?.IsTextInputActive() ?? false;
            if (boxActive)
            {
                s_textBoxSeen = true; // (it has the keys now, so HandleKeyboardInput doesn't run until it closes)
            }
            if (boxActive && KeyBinding.HELP.IsPressed())
            {
                Output(null, TextBoxKeys.GetHelp(), true);
                return true;
            }
            if (!InputCollection.GetKeyDown(KeyCode.F4) || !KeyBinding.OPEN_SOCIAL_MENU.IsPressed())
            {
                return false;
            }
            // Logged so a press that opens nothing still shows up in the log
            ModLog.Info($"F4 down (text box has the keys: {IsTextInputAllowed()}, game text box active: {boxActive})");
            if (!(IsTextInputAllowed() || boxActive) || BnetBarFriendButton.Get() == null || (input?.IsTextInputPassword() ?? false))
            {
                return false;
            }
            // F4 still opens or closes the social menu while a text box has the keys (it leaves the text box, as
            // clicking the social button does)
            if (boxActive)
            {
                input.CancelTextInput(null, true);
            }
            DisallowTextInput();
            HandleGlobalInput();
            return true;
        }

        // ---- Keys that work everywhere

        private static void HandleGlobalInput()
        {
            var bnetBar = BnetBar.Get();
            if (ChatHistory.HasKeys && KeyBinding.OPEN_GAME_MENU.IsPressed())
            {
                ChatHistory.Close();
                return;
            }
            if (ModOptionsPopup.IsOpen && IsCurrentlyFocused(ModOptionsPopup.Get()) && KeyBinding.OPEN_GAME_MENU.IsPressed())
            {
                // Escape in the mod options goes back, like Backspace, instead of closing the game menu under it
                ModOptionsPopup.Get().GoBack();
            }
            else if (!ModOptionsPopup.IsOpen && InputCollection.GetKeyDown(KeyCode.F3) && !UnityKeys.SystemModifier)
            {
                // F3: the mod options from anywhere
                ModOptionsPopup.Open(null);
            }
            else if (KeyBinding.CHAT_HISTORY.IsPressed() && s_forcedKey == null)
            {
                ChatHistory.Open();
            }
            else if (bnetBar != null && KeyBinding.OPEN_GAME_MENU.IsPressed())
            {
                if (ChatMgr.Get().IsFriendListShowing())
                {
                    bnetBar.HideFriendList();
                }
                else if (IsSomeOptionsMenuShown())
                {
                    bnetBar.HandleEscapeKey();
                }
                else
                {
                    bnetBar.ToggleGameMenu();
                }
            }
            else if (KeyBinding.OPEN_SOCIAL_MENU.IsPressed() && !IsSomeOptionsMenuShown())
            {
                PressSocialButton();
            }
            else if (KeyBinding.INCREASE_GAME_SPEED.IsPressed())
            {
                GameSpeed.Change(1);
            }
            else if (KeyBinding.DECREASE_GAME_SPEED.IsPressed())
            {
                GameSpeed.Change(-1);
            }
        }


        // F4, and the main menu's Social menu. The game turns its button off at times (while finding an opponent, say).
        internal static void PressSocialButton()
        {
            var button = BnetBarFriendButton.Get();
            if (button == null)
            {
                return;
            }
            if (!GameUi.IsOn(button) && !(ChatMgr.Get()?.IsFriendListShowing() ?? false))
            {
                ModLog.Info("social menu: the game's button is turned off");
                OutputNow(Text.Get("ACCESSIBILITY_REWRITE_FRIENDS_SOCIAL_MENU_UNAVAILABLE", "The social menu isn't available right now."), false);
                return;
            }
            button.TriggerRelease();
        }

        private static bool IsSomeOptionsMenuShown()
        {
            return (BnetBar.Get()?.IsGameMenuShown() ?? false) || (OptionsMenu.Get()?.IsShown() ?? false)
                || (MiscellaneousMenu.Get()?.IsShown() ?? false) || (SoundOptionsMenu.Get()?.IsShown() ?? false)
                || (PrivacyMenu.Get()?.IsShown() ?? false) || (PrivacySettingsMenu.Get()?.IsShown() ?? false);
        }

        // ---- The tutorial's own help (what to do right now), instead of the screen's

        public static void OverrideHelpSpeech(string helpSpeech)
        {
            s_helpOverride = helpSpeech;
        }

        public static void ResetHelpSpeech()
        {
            s_helpOverride = null;
        }

        // ---- The mod switched on and off (F8)

        public static bool IsAccessibilityEnabled() => s_enabled;

        internal static void ToggleEnabled()
        {
            s_enabled = !s_enabled;
            OutputNow(Words.Get(s_enabled ? WordKey.GLOBAL_ACCESSIBILITY_ON : WordKey.GLOBAL_ACCESSIBILITY_OFF), false);
        }

        internal static void SetEnabled() => s_enabled = true; // without saying so
        internal static void SetDisabled() => s_enabled = false;

        // ---- Timing in the log: frames that took long right around a key press (the delay between a key and its
        // speech), and freezes of a quarter of a second or more in a match with no key near them, at most once a
        // second, with what the game was doing

        private static float s_lastKeyTime = -10f;
        private static float s_lastFreezeLog = -10f;
        // Frames' real length, smoothed. Not Time.smoothDeltaTime: that's game time, which follows Time.timeScale.
        private static float s_smoothFrame = 1f / 60;

        private static void LogSlowFrames()
        {
            float now = Time.realtimeSinceStartup;
            if (KeyContext.AnyKeyDown)
            {
                s_lastKeyTime = now;
            }
            float frame = Time.unscaledDeltaTime;
            s_smoothFrame += (frame - s_smoothFrame) * 0.1f;
            if (frame > 0.08f && now - s_lastKeyTime < 1.5f)
            {
                ModLog.Debug($"[timing] a frame took {Mathf.RoundToInt(frame * 1000)} ms, {Mathf.RoundToInt((now - s_lastKeyTime) * 1000)} ms after a key ({Mathf.RoundToInt(1f / Mathf.Max(s_smoothFrame, 0.001f))} frames per second lately)");
            }
            else if (frame >= 0.25f && now - s_lastFreezeLog > 1f && SceneMgr.Get()?.GetMode() == SceneMgr.Mode.GAMEPLAY)
            {
                s_lastFreezeLog = now;
                var state = GameState.Get();
                string doing = state == null ? "no game" : $"step {state.GetGameEntity()?.GetTag<TAG_STEP>(GAME_TAG.STEP)}, {(state.IsFriendlySidePlayerTurn() ? "your turn" : "not your turn")}, {(state.IsBusy() ? "busy" : "not busy")}";
                ModLog.Debug($"[timing] the game froze for {Mathf.RoundToInt(frame * 1000)} ms ({doing})");
            }
        }
    }
}
