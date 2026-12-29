using System;
using System.Collections.Generic;
using HearthstoneAccess.Core;
using HearthstoneAccess.Game;
using HearthstoneAccess.Platform;
using HearthstoneAccess.Screens;
using UnityEngine;

namespace HearthstoneAccess
{
    // The per-frame driver: speech pump, key routing, and choosing the active screen from game state.
    // F1 provides help. MacSpeech handles the voice controls.
    internal sealed class AccessBehaviour : MonoBehaviour
    {
        private readonly List<KeyPress> m_fallbackKeys = new List<KeyPress>();
        private readonly Speech m_speech = Speech.Instance;
        private MatchScreen m_match;
        private PlayScreen m_play;
        private DialogScreen m_dialogScreen;
        private Func<bool> m_silentKeysApply;
        private IScreen m_active;
        private string m_lastScene;
        private bool m_dialog;
        private bool m_greeted;
        private float m_nextScreenCheck;

        private void Awake()
        {
            try
            {
                MacSpeech.Load();
            }
            catch (Exception e)
            {
                ModLog.Error("speech load failed: " + e);
            }
            m_match = new MatchScreen(m_speech);
            m_play = new PlayScreen(m_speech);
            m_dialogScreen = new DialogScreen(m_speech);
            m_silentKeysApply = SilentKeysApply;
            // Each step on its own: one that fails (logged) doesn't stop the ones after it
            Step("self-test", SelfTest.LogAll);
            Step("hook handlers", () => Hooks.RegisterAll(m_speech));
            Step("hooks", Hooks.Connect);
            Step("screens", StartScreens);
        }

        private static void Step(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                ModLog.Error("start: " + what + " failed: " + e);
            }
        }

        // The screens run even when a game update has removed some of the names they use: a missing name costs only
        // what uses it (reading it gives nothing), and it's logged and said. Missing hooks cost more: without all of
        // the match's or the menus', the simple screens are used (Screens/MatchScreen, PlayScreen).
        private void StartScreens()
        {
            if (!SelfTest.ListOk(out var missingNames))
            {
                ModLog.Error("game names missing (what uses them won't work): " + missingNames);
                GameCheck.NoteMissingBindings();
            }
            if (!MatchHooks.AllInstalled(out var missingMatch))
            {
                ModLog.Info("match hooks missing: " + missingMatch + "; the simple match screen is used");
                GameCheck.NoteMissingBindings();
                return;
            }
            MatchHooks.Initialize(gameObject);
            if (MenuHooks.AllInstalled(out var missingMenus))
            {
                MenuHooks.Initialize();
            }
            else
            {
                ModLog.Info("menu hooks missing: " + missingMenus + "; the simple deck list is used");
                GameCheck.NoteMissingBindings();
            }
        }

        private void Update()
        {
            try
            {
                // Runs once per frame, including in text fields and on fallback screens.
                if (UnityKeys.SpeechInterruptPressed && Application.isFocused)
                {
                    Ui.StopSpeechFromKeyboard();
                }
                MacSpeech.Update();
            }
            catch (Exception e)
            {
                LogLimited("speech update", e);
            }
            try
            {
                Frame();
            }
            catch (Exception e)
            {
                LogLimited("frame", e);
            }
            // After everything that can say something this frame
            Ui.Tick();
            ModLog.Tick();
        }

        private void OnApplicationQuit()
        {
            try
            {
                Fallbacks.LogSummary();
                MacSpeech.Unload();
            }
            catch (Exception)
            {
                // Quitting
            }
            ModLog.Tick(true);
        }

        // Every failure is logged (ModLog counts repeats of the same one)
        private void LogLimited(string what, Exception e)
        {
            ModLog.Error(what + " failed: " + e);
        }

        // Each part of the frame on its own: one part failing, say the screen choice after a game update, mustn't keep
        // the ones after it from running (the keys above all, or the whole mod goes silent)
        private void Frame()
        {
            float now = Time.realtimeSinceStartup;
            try
            {
                // First: the names to leave out of the log, and whether a text box is being typed in
                LogPrivacy.Frame(now);
            }
            catch (Exception e)
            {
                LogLimited("log privacy", e);
            }
            try
            {
                Greeting(now);
            }
            catch (Exception e)
            {
                LogLimited("greeting", e);
            }
            try
            {
                // A Battlegrounds invite waiting for the lobby to open, and one you accepted
                PartyInvites.Frame(now);
            }
            catch (Exception e)
            {
                LogLimited("party invites", e);
            }

            if (now >= m_nextScreenCheck)
            {
                m_nextScreenCheck = now + 0.25f;
                try
                {
                    ChooseScreen();
                }
                catch (Exception e)
                {
                    LogLimited("choosing the screen", e);
                }
            }
            if (m_active != null)
            {
                try
                {
                    m_active.Tick(now);
                }
                catch (Exception e)
                {
                    LogLimited(m_active.Name + " screen tick", e);
                }
            }
            // Matches and menus read their own keys (KeyBinding), unless one of the simple screens has them
            UpdateKeyRouting();
            if (m_active == null)
            {
                try
                {
                    MatchHooks.Frame();
                }
                catch (Exception e)
                {
                    LogLimited("screens' frame", e);
                }
            }

            // The keyboard hook usually scanned Unity's key states already. The simple readers also
            // work when the game changed enough that the keyboard hook couldn't be initialized.
            var keys = KeyContext.Collect == null ? m_fallbackKeys : KeyContext.Down;
            if (keys == m_fallbackKeys)
            {
                UnityKeys.Collect(keys);
            }
            try
            {
                var warning = SilentKeys.Frame(m_silentKeysApply);
                if (warning != null)
                {
                    Unanswered(warning);
                }
            }
            catch (Exception e)
            {
                LogLimited("silent keys", e);
            }
            if (keys.Count == 0)
            {
                return;
            }
            if (GameBinding.IsTextInputActive())
            {
                return; // typing in a game text field: keys belong to it
            }
            foreach (var key in keys)
            {
                if (ModLog.Verbose)
                {
                    ModLog.Debug("key " + key);
                }
                try
                {
                    SilentKeys.Pressed(key);
                    if (HandleGlobal(key))
                    {
                        continue;
                    }
                    if (m_active != null)
                    {
                        m_active.Handle(key);
                    }
                }
                catch (Exception e)
                {
                    LogLimited("key " + key, e);
                }
            }
        }

        private void UpdateKeyRouting()
        {
            Ui.HasKeys = UiHasKeys;
            Ui.SwallowGameKeys = m_dialogScreen != null && m_active == m_dialogScreen && m_dialogScreen.ReadingPopup;
        }

        // Retain the reader and popup names for reports without scanning unrelated scenes.
        private void Unanswered(string warning)
        {
            m_speech.Say(warning, false);
            try
            {
                var dialog = GameBinding.CurrentDialog()?.Key;
                var popup = PopupWatch.TopPopup(out _);
                ModLog.Info("silent keys: scene " + GameBinding.SceneName() + ", screen " + (m_active?.Name ?? "the mod's own")
                    + " (" + Ui.FocusDescription() + "), dialog " + (dialog?.GetType().Name ?? "none")
                    + ", popup on top " + (popup != null ? popup.name : "none"));
            }
            catch (Exception e)
            {
                LogLimited("silent keys snapshot", e);
            }
        }

        private bool SilentKeysApply()
        {
            try
            {
                return GameBinding.CurrentScene() != GameBinding.Scene.Gameplay && !GameBinding.IsTransitioning()
                    && !GameBinding.IsTextInputActive() && !GameUi.FindingGame()
                    && Ui.IsAccessibilityEnabled();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Greeting(float now)
        {
            if (!m_greeted && now > 2f)
            {
                m_greeted = true;
                m_speech.Say(Text.Get("ACCESSIBILITY_REWRITE_LOADED", "Hearthstone Maccess {0} loaded", Entry.Version), false);
                SayNewName();
                var mismatch = GameCheck.Check(atStart: true);
                if (mismatch != null)
                {
                    m_speech.Say(mismatch, false);
                }
            }
            else if (m_greeted)
            {
                var mismatch = GameCheck.Check(atStart: false);
                if (mismatch != null)
                {
                    m_speech.Say(mismatch, false);
                }
            }
        }

        // Once, for a player who had the mod as Hearthstone Access (up to Rewrite 0.4.1): an update that installed itself
        // mustn't sound like another mod
        private void SayNewName()
        {
            const string said = "NEW_NAME_SAID";
            if (StoredOptions.GetBool(said, false))
            {
                return;
            }
            StoredOptions.Set(said, true);
            if (ModLog.RanBefore)
            {
                m_speech.Say(Text.Get("ACCESSIBILITY_REWRITE_NEW_NAME", "The mod has a new name: Hearthstone Maccess"), false);
            }
        }

        // Matches have the keys, and the menus everywhere else, unless one of the simple screens is up
        private bool UiHasKeys => m_active == null && (MatchHooks.Active || MenuHooks.Ready);

        private bool HandleGlobal(KeyPress key)
        {
            if (UiHasKeys)
            {
                return true; // The game's accessible screens handle their own keys, including F1.
            }
            if (key.Is("F1"))
            {
                m_speech.Say(Help(), true);
                return true;
            }
            if (key.Code == "F9" || key.Code == "F10" || key.Code == "F11" || key.Code == "F12")
            {
                return key.Shift; // MacSpeech handles the Shift ones itself
            }
            return false;
        }

        private string Help()
        {
            if (m_active != null)
            {
                return m_active.Help();
            }
            return Text.Get("ACCESSIBILITY_REWRITE_UNSUPPORTED", "Hearthstone Maccess can't read this screen yet ({0})", GameBinding.SceneName());
        }

        private void ChooseScreen()
        {
            var scene = GameBinding.CurrentScene();
            var sceneName = GameBinding.SceneName();
            if (sceneName != m_lastScene)
            {
                ModLog.Info($"scene {m_lastScene ?? "none"} -> {sceneName}");
                m_lastScene = sceneName;
            }

            // SoloStone boots directly into the offline hub without the retail Hub.RegisterEventListeners hook.
            if (Paths.IsSoloStone && MenuHooks.Ready && scene == GameBinding.Scene.Hub
                && Ui.CurrentScreen == null && !GameBinding.IsTransitioning() && Box.Get() != null)
                HubScreen.Get().OnHubOpened();

            // The general dialog reader, for the dialogs with no reader of their own (all of them without the menus'
            // hooks)
            bool dialog = SelfTest.PartOk("dialogs", out _) && m_dialogScreen.Wanted()
                && !(MenuHooks.Ready && DialogPopup.HasReader(GameBinding.CurrentDialog()?.Key as DialogBase));
            if (dialog != m_dialog)
            {
                m_dialog = dialog;
                ModLog.Info("dialog showing: " + dialog);
            }

            IScreen wanted = null;
            if (scene != GameBinding.Scene.Gameplay && MatchHooks.Active)
            {
                MatchHooks.Leave();
            }
            if ((MatchHooks.Active || MatchHooks.HasScreen) && !dialog)
            {
                wanted = null; // the mod's own screens have it
            }
            else if (dialog)
            {
                wanted = m_dialogScreen;
            }
            else if (scene == GameBinding.Scene.Gameplay && GameBinding.InMatch())
            {
                if (SelfTest.PartOk("match", out var missing))
                {
                    wanted = m_match;
                }
                else if (m_active != m_match && m_lastMissing != missing)
                {
                    m_lastMissing = missing;
                    m_speech.Say(Text.Get("ACCESSIBILITY_REWRITE_MATCH_UNAVAILABLE", "Match support is unavailable in this game version. Missing: {0}", missing), false);
                }
            }
            else if ((scene == GameBinding.Scene.Hub || scene == GameBinding.Scene.DeckPicker) && !GameBinding.IsTransitioning() && !MenuHooks.Ready)
            {
                wanted = SelfTest.PartOk("play", out _) ? m_play : null;
            }

            if (wanted != m_active)
            {
                ModLog.Info($"screen {m_active?.Name ?? "none"} -> {wanted?.Name ?? "none"}");
                if (wanted == m_match)
                {
                    Fallbacks.Used("simple match screen", "match", "the match hooks aren't all there");
                }
                else if (wanted == m_play)
                {
                    Fallbacks.Used("simple play screen", sceneName, "the menu hooks aren't all there");
                }
                m_active?.Leave();
                m_active = wanted;
                UpdateKeyRouting();
                m_active?.Enter();
            }
        }

        private string m_lastMissing;
    }
}
