using System.Collections.Generic;
using HearthstoneAccess.Core;

namespace HearthstoneAccess
{
    // The game's options (OptionsMenu), with the mod's speech in the background, battle logs, auto-attack speed and
    // debug logging among them (kept in StoredOptions). Its Other and Privacy menus are OtherMenus.cs. Driven by the
    // menu-options-* hooks.
    internal class OptionsPopup : IUiPopup
    {
        private static readonly OptionsPopup s_instance = new OptionsPopup();

        internal static OptionsPopup Get() => s_instance;

        private const string SaveBattleLogs = "ACCESSIBILITY_SAVE_BATTLE_LOGS";
        private const string AutoAttackSpeed = "ACCESSIBILITY_AUTO_ATTACK_SPEED";

        // The seconds from one attack to the next (MatchPlay)
        private static readonly Dictionary<float, WordKey> s_autoAttackSpeeds = new Dictionary<float, WordKey>
        {
            { 1.0f, WordKey.OPTIONS_MENU_AUTO_ATTACK_SPEED_SLOW },
            { 0.8f, WordKey.OPTIONS_MENU_AUTO_ATTACK_SPEED_MEDIUM },
            { 0.5f, WordKey.OPTIONS_MENU_AUTO_ATTACK_SPEED_FAST },
            { 0.1f, WordKey.OPTIONS_MENU_AUTO_ATTACK_SPEED_FASTEST },
        };

        private OptionsMenu m_game;
        private UiMenu m_menu;

        // What's open over the menu: one of the game's lists, or the auto-attack speeds
        private DropdownList m_list;
        private UiMenu m_speeds;

        internal void OnShown(OptionsMenu game)
        {
            m_game = game;
            m_list = null;
            m_speeds = null;
            Ui.ShowUI(this);

            m_menu = new UiMenu(this, Words.Get(WordKey.OPTIONS_MENU_TITLE), () => m_game.Hide(), true);
            m_menu.AddOption(Words.Get(WordKey.SOUND_OPTIONS_MENU_TITLE), m_game.Field<UIBButton>("m_soundOptionsButton").TriggerRelease);
            m_menu.AddOption(AutoAttackSpeedWords, ReadAutoAttackSpeeds);
            AddModOption(WordKey.OPTIONS_MENU_SAVE_BATTLE_LOGS, SaveBattleLogs);
            AddList(WordKey.OPTIONS_MENU_GRAPHICS_RESOLUTION_OPTION, m_game.Field<DropdownControl>("m_graphicsRes"));
            AddList(WordKey.OPTIONS_MENU_GRAPHICS_QUALITY_OPTION, m_game.Field<DropdownControl>("m_graphicsQuality"));
            AddList(WordKey.OPTIONS_MENU_FRAME_RATE_OPTION, m_game.Field<DropdownControl>("m_graphicsFps"));
            AddCheckBox(WordKey.OPTIONS_MENU_FULLSCREEN_OPTION, m_game.Field<CheckBox>("m_fullScreenCheckbox"));
            AddCheckBox(WordKey.OPTIONS_MENU_ALLOW_SPECTATORS_OPTION, m_game.Field<CheckBox>("m_spectatorOpenJoinCheckbox"));
            AddCheckBox(WordKey.OPTIONS_MENU_ENABLE_SCREEN_SHAKE_OPTION, m_game.Field<CheckBox>("m_screenShakeCheckbox"));
            if (m_game.m_signatureTextDisplayDropdown != null)
            {
                AddList(GameStrings.Get("GLOBAL_OPTIONS_ADVANCED_SIGNATURE"), m_game.m_signatureTextDisplayDropdown);
            }
            // The game's Other menu (only Credits on a computer) when it offers it there (OptionsMenu.UpdateOtherUI),
            // and its Privacy menu
            if (Reflect.Call(m_game, "CanShowOtherMenuOptions") is bool other && other)
            {
                AddButton(m_game.m_miscellaneousButton, "GLOBAL_OPTIONS_OTHER_LABEL");
            }
            AddButton(m_game.m_privacyButton, "GLOBAL_AADC_BUTTON_PRIVACY");
            foreach (var button in m_game.GetComponentsInChildren<UIBButton>(true))
            {
                string name = button.gameObject.name;
                if (name == "SoloStoneOptionsButton" || name == "SoloStoneTrackerOptionsButton")
                    m_menu.AddOption(button.GetText(), () => { if (GameUi.IsOn(button)) button.TriggerRelease(); });
            }
            Add(new CheckBoxControl(this, Words.Get(WordKey.OPTIONS_MENU_DEBUG_LOGGING_OPTION), ModLog.ToggleDebugLogging, () => ModLog.DebugLogging));
            m_menu.StartReading();
        }

        internal void OnHidden()
        {
            Ui.HideUI(this);
        }

        private void Add(CheckBoxControl box) => m_menu.AddOption(box.GetText, box.Toggle);

        private void AddCheckBox(WordKey label, CheckBox box) => Add(new CheckBoxControl(this, Words.Get(label), box));

        private void AddModOption(WordKey label, string option) =>
            Add(new CheckBoxControl(this, Words.Get(label), () => StoredOptions.Set(option, !StoredOptions.GetBool(option, false)), () => StoredOptions.GetBool(option, false)));

        // One of the game's buttons, with its own label (or the game's word for it)
        private void AddButton(UIBButton button, string fallbackKey)
        {
            if (button == null)
            {
                return;
            }
            var label = button.GetText();
            m_menu.AddOption(string.IsNullOrEmpty(label) ? GameStrings.Get(fallbackKey) : label, button.TriggerRelease);
        }

        private void AddList(WordKey label, DropdownControl dropdown) => AddList(Words.Get(label), dropdown);

        private void AddList(string label, DropdownControl dropdown)
        {
            var list = new DropdownList(this, label, dropdown, BackToMenu);
            m_menu.AddOption(list.GetText, () =>
            {
                m_list = list;
                list.StartReading();
            });
        }

        private static string AutoAttackSpeedWords()
        {
            bool known = s_autoAttackSpeeds.TryGetValue(StoredOptions.GetFloat(AutoAttackSpeed, 1.0f), out var speed);
            return Words.Format(WordKey.OPTIONS_MENU_AUTO_ATTACK_SPEED, known ? Words.Get(speed) : "");
        }

        private void ReadAutoAttackSpeeds()
        {
            m_speeds = new UiMenu(this, "", BackToMenu);
            foreach (var speed in s_autoAttackSpeeds)
            {
                m_speeds.AddOption(Words.Get(speed.Value), () =>
                {
                    StoredOptions.Set(AutoAttackSpeed, speed.Key);
                    BackToMenu();
                });
            }
            m_speeds.StartReading();
        }

        private void BackToMenu()
        {
            m_list = null;
            m_speeds = null;
            m_menu.ReadCurrentOption();
        }

        public void HandlePopupInput()
        {
            if (m_list != null)
            {
                m_list.HandleInput();
            }
            else
            {
                (m_speeds ?? m_menu)?.HandlePopupInput();
            }
        }

        public string GetPopupHelp() => m_list != null ? m_list.GetHelp() : (m_speeds ?? m_menu)?.GetHelp();
    }
}
