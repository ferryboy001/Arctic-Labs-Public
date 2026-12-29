using System;
using HearthstoneAccess.Core;

namespace HearthstoneAccess
{
    // Optional interface for SoloStone's rendered menus. Its callbacks use the same actions as the visible controls.
    public static class SoloStoneMenu
    {
        private static MenuPopup s_popup;
        private static object s_owner;

        public static bool Show(object owner, string title, Func<string>[] labels, Action[] actions, Action back, int selection)
        {
            if (!Ui.IsAccessibilityEnabled()) return false;
            Close();
            s_owner = owner;
            s_popup = new MenuPopup(title, labels, actions, back, selection);
            return true;
        }

        public static int Selection(object owner) => ReferenceEquals(owner, s_owner) && s_popup != null ? s_popup.Selection : -1;

        public static void Hide(object owner)
        {
            if (ReferenceEquals(owner, s_owner)) Close();
        }

        public static void AllowTextInput() => Ui.AllowTextInput();

        private static void Close()
        {
            var popup = s_popup;
            s_owner = null;
            s_popup = null;
            if (popup != null) Ui.HideUI(popup);
        }

        internal sealed class MenuPopup : SpokenPopup
        {
            internal MenuPopup(string title, Func<string>[] labels, Action[] actions, Action back, int selection)
            {
                Menu = new UiMenu(this, title, back);
                for (int i = 0; i < labels.Length; i++)
                {
                    var label = labels[i];
                    Menu.AddOption(() => label(), actions[i]);
                }
                Menu.SelectForExternalMenu(selection);
                Open(title);
                Menu.StartReading(false);
            }

            internal int Selection => Menu.ExternalMenuSelection;
        }
    }
}
