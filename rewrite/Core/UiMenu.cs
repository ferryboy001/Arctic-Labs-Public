using System;
using System.Collections.Generic;

namespace HearthstoneAccess.Core
{
    // A vertical menu: Up/Down (or Tab, Shift+Tab) move, Shift+Up says the item again, Home/End the first and last,
    // Enter chooses (Space too when asked), Backspace goes back, and an item can have its own key. Nothing is said past
    // either end. A global menu (one that keeps working while the other keys are blocked) uses the global keys;
    // Shift+Home and Shift+End, which were its only keys for the first and last item before, still work there too.
    // A long list can let a letter go to the next item that starts with it (LettersFindItems), and a question says
    // itself again with Up on its first answer (IsQuestion). An item can be a slider (AddSlider).
    public class UiMenu : UiPart
    {
        public delegate string GetTextDelegate();

        private class MenuOption
        {
            internal string Text;
            internal GetTextDelegate GetText;
            internal Action OnClick;
            internal Action OnRead;
        }

        private readonly string m_menuName;
        private readonly List<MenuOption> m_options = new List<MenuOption>();
        private readonly Dictionary<KeyBinding, MenuOption> m_hotkeys = new Dictionary<KeyBinding, MenuOption>();
        private readonly Action m_goBackAction;
        private readonly bool m_isGlobalMenu;
        private readonly bool m_canConfirmWithSpace; // only for local menus (e.g. emotes)
        private int m_curOptionIdx;
        private bool m_isReading;
        private Action<int> m_slider; // the one that's open: it moves so many steps
        private string m_sliderHelp;

        // For a long list of names: a letter goes to the next one that starts with it, and round to the top
        public bool LettersFindItems;

        // Its name is a question or a message: Up on the first item says it again, and then the item
        public bool IsQuestion;

        public UiMenu(IUiComponent parent, string menuName, Action goBackAction, bool globalMenu = false, bool canConfirmWithSpace = false) : base(parent)
        {
            m_menuName = menuName;
            m_goBackAction = goBackAction;
            m_isGlobalMenu = globalMenu;
            m_canConfirmWithSpace = canConfirmWithSpace;
        }

        public void AddOption(KeyBinding hotkey, string option, Action onClickAction)
        {
            AddOption(hotkey, option, onClickAction, null);
        }

        public void AddOption(KeyBinding hotkey, string option, Action onClickAction, Action onReadAction)
        {
            var newOption = new MenuOption { Text = option, OnClick = onClickAction, OnRead = onReadAction };
            m_options.Add(newOption);
            m_hotkeys.Add(hotkey, newOption);
        }

        public void AddOption(KeyBinding hotkey, GetTextDelegate option, Action onClickAction)
        {
            var item = new MenuOption { GetText = option, OnClick = onClickAction };
            m_options.Add(item);
            m_hotkeys.Add(hotkey, item);
        }

        public void AddOption(string option, Action onClickAction)
        {
            m_options.Add(new MenuOption { Text = option, OnClick = onClickAction });
        }

        // The item's text is asked for each time it's read (a count that changes, say)
        public void AddOption(GetTextDelegate option, Action onClickAction)
        {
            m_options.Add(new MenuOption { GetText = option, OnClick = onClickAction });
        }

        public void AddOption(string option, Action onClickAction, Action onReadAction)
        {
            m_options.Add(new MenuOption { Text = option, OnClick = onClickAction, OnRead = onReadAction });
        }

        // A slider's Home and End: more steps than any has
        public const int AllTheWay = 1000;

        // An amount to set. The item says what it is now. Enter opens it (help tells the keys, and is F1's text too): Left
        // and Right move it a step, Home and End all the way, and Enter or Backspace is done with it.
        // move: so many steps less or more, never past its ends. It says what it is then.
        public void AddSlider(GetTextDelegate option, string help, Action<int> move)
        {
            AddOption(option, () =>
            {
                m_slider = move;
                m_sliderHelp = help;
                Output(help);
            });
        }

        // Done with the slider that's open, if one is: back on its item
        public bool CloseSlider()
        {
            if (m_slider == null)
            {
                return false;
            }
            m_slider = null;
            ReadCurrentOption();
            return true;
        }

        private bool HandleSlider()
        {
            if (KeyBinding.GLOBAL_BACK.IsPressed() || KeyBinding.GLOBAL_CONFIRM.IsPressed())
            {
                return CloseSlider();
            }
            int steps = KeyBinding.GLOBAL_LEFT.IsPressed() ? -1 : KeyBinding.GLOBAL_RIGHT.IsPressed() ? 1
                : KeyBinding.READ_FIRST_ITEM.IsPressed() ? -AllTheWay : KeyBinding.READ_LAST_ITEM.IsPressed() ? AllTheWay : 0;
            if (steps != 0)
            {
                m_slider(steps);
            }
            return steps != 0;
        }

        public bool HandlePopupInput()
        {
            try
            {
                if (m_slider != null)
                {
                    return HandleSlider();
                }
                if (ReadNextIsPressed())
                {
                    return ReadNextOption(1);
                }
                if (ReadPrevIsPressed())
                {
                    if (IsQuestion && m_curOptionIdx == 0)
                    {
                        StartReading();
                        return true;
                    }
                    return ReadNextOption(-1);
                }
                if (ReadCurIsPressed())
                {
                    return ReadNextOption(0);
                }
                if (ReadFirstIsPressed())
                {
                    return ReadOption(0);
                }
                if (ReadLastIsPressed())
                {
                    return ReadOption(m_options.Count - 1);
                }
                if (ConfirmIsPressed())
                {
                    return SelectOption();
                }
                if (BackIsPressed())
                {
                    return GoBack();
                }
                return (LettersFindItems && HandleLetter()) || HandleHotkeys();
            }
            catch (Exception e)
            {
                UiOutput.Error(e);
            }
            return false;
        }

        private bool HandleHotkeys()
        {
            foreach (var hotkey in m_hotkeys)
            {
                if (hotkey.Key.IsPressed())
                {
                    hotkey.Value.OnClick();
                    return true;
                }
            }
            return false;
        }

        private bool HandleLetter()
        {
            int index = Letters.Find(m_options.Count, m_curOptionIdx, i => TextOf(m_options[i]));
            return index >= 0 && ReadOption(index);
        }

        private static string TextOf(MenuOption option) => option.Text ?? option.GetText?.Invoke() ?? "";

        private bool BackIsPressed() => m_isGlobalMenu ? KeyBinding.GLOBAL_BACK.IsPressed() : KeyBinding.BACK.IsPressed();

        private bool ConfirmIsPressed()
        {
            if (m_isGlobalMenu)
            {
                return KeyBinding.GLOBAL_CONFIRM.IsPressed();
            }
            if (m_canConfirmWithSpace && KeyBinding.SPACE.IsPressed())
            {
                return true;
            }
            return KeyBinding.CONFIRM.IsPressed();
        }

        private bool ReadPrevIsPressed() => m_isGlobalMenu
            ? KeyBinding.READ_PREV_GLOBAL_MENU_OPTION.IsPressed() || KeyBinding.READ_PREV_GLOBAL_VALID_MENU_OPTION.IsPressed()
            : KeyBinding.READ_PREV_MENU_OPTION.IsPressed() || KeyBinding.READ_PREV_VALID_MENU_OPTION.IsPressed();

        private bool ReadNextIsPressed() => m_isGlobalMenu
            ? KeyBinding.READ_NEXT_GLOBAL_MENU_OPTION.IsPressed() || KeyBinding.READ_NEXT_GLOBAL_VALID_MENU_OPTION.IsPressed()
            : KeyBinding.READ_NEXT_MENU_OPTION.IsPressed() || KeyBinding.READ_NEXT_VALID_MENU_OPTION.IsPressed();

        private bool ReadCurIsPressed() => m_isGlobalMenu
            ? KeyBinding.READ_CUR_GLOBAL_MENU_OPTION.IsPressed()
            : KeyBinding.READ_CUR_MENU_OPTION.IsPressed();

        private bool ReadFirstIsPressed() => KeyBinding.READ_FIRST_ITEM.IsPressed()
            || (m_isGlobalMenu && KeyBinding.READ_FIRST_ITEM_GLOBAL.IsPressed());

        private bool ReadLastIsPressed() => KeyBinding.READ_LAST_ITEM.IsPressed()
            || (m_isGlobalMenu && KeyBinding.READ_LAST_ITEM_GLOBAL.IsPressed());

        private bool ReadNextOption(int inc) => ReadOption(m_curOptionIdx + inc);

        private bool ReadOption(int optionIdx)
        {
            if (optionIdx < 0 || optionIdx >= m_options.Count)
            {
                UiOutput.AtEdge();
                return false;
            }
            m_curOptionIdx = optionIdx;
            var option = m_options[m_curOptionIdx];
            Output(UiOutput.MenuOption(TextOf(option), m_curOptionIdx + 1, m_options.Count));
            option.OnRead?.Invoke();
            return true;
        }

        private bool SelectOption()
        {
            if (!m_isReading || m_curOptionIdx < 0 || m_curOptionIdx >= m_options.Count)
            {
                return false;
            }
            m_options[m_curOptionIdx].OnClick?.Invoke();
            return true;
        }

        public bool GoBack()
        {
            if (m_goBackAction == null)
            {
                return false;
            }
            m_goBackAction();
            return true;
        }

        internal int ExternalMenuSelection => m_curOptionIdx;

        internal void SelectForExternalMenu(int index)
        {
            if (index >= 0 && index < m_options.Count) m_curOptionIdx = index;
        }

        public void StartReading(bool readMenuName = true)
        {
            if (readMenuName)
            {
                Output(m_menuName);
            }
            ReadCurrentOption();
        }

        public void ReadCurrentOption()
        {
            ContinueSilently();
            if (!m_isReading)
            {
                Output(UiOutput.NoItems());
            }
            else
            {
                ReadNextOption(0);
            }
        }

        // For a menu rebuilt in place while it's being used: arrows and Return work on it without reading it out
        public void ContinueSilently()
        {
            // Clamp only after the options have been added. Some menus set the index while building.
            m_curOptionIdx = Math.Max(0, Math.Min(m_curOptionIdx, m_options.Count - 1));
            m_isReading = m_options.Count > 0;
        }

        // For a menu made anew: on the item you were on in the one before, found by its name because items may have come or
        // gone above it. If it's gone, in the same place. Reads nothing.
        public void KeepPlace(UiMenu before)
        {
            m_curOptionIdx = before == null ? 0 : before.m_curOptionIdx;
            if (before == null || m_curOptionIdx < 0 || m_curOptionIdx >= before.m_options.Count)
            {
                return;
            }
            var name = TextOf(before.m_options[m_curOptionIdx]);
            if (m_curOptionIdx < m_options.Count && TextOf(m_options[m_curOptionIdx]) == name)
            {
                return;
            }
            int now = m_options.FindIndex(option => TextOf(option) == name);
            if (now >= 0)
            {
                m_curOptionIdx = now;
            }
        }

        public void SetIndex(int index)
        {
            m_curOptionIdx = index;
        }

        public int GetIndex()
        {
            return m_curOptionIdx;
        }

        internal string GetHelp()
        {
            if (m_slider != null)
            {
                return m_sliderHelp;
            }
            if (m_options.Count == 0)
            {
                return UiOutput.NoItemsHelp();
            }
            var help = UiOutput.MenuHelp(m_goBackAction != null);
            if (IsQuestion)
            {
                help = SpokenText.CombineSentences(help, UiOutput.AgainHelp());
            }
            return LettersFindItems ? SpokenText.CombineSentences(help, UiOutput.LettersHelp()) : help;
        }

        public int GetNumItems()
        {
            return m_options.Count;
        }

        public void Clear()
        {
            m_options.Clear();
            m_hotkeys.Clear();
            m_isReading = false;
            m_curOptionIdx = 0;
            m_slider = null;
        }
    }
}
