using System;
using System.Collections.Generic;
using System.IO;
using HearthstoneAccess.Core;

namespace HearthstoneAccess
{
    class PlayHistory
    {
        private List<string> m_entries = new List<string>();

        private int m_entryBeingReadIndex;

        private bool m_readingHistory;

        private static PlayHistory s_instance;

        internal static PlayHistory Get()
        {
            if (s_instance == null)
            {
                s_instance = new PlayHistory();
            }

            return s_instance;
        }

        internal void AddEntry(string entry)
        {
            if (entry == null || entry.Length == 0)
            {
                return;
            }
            entry = entry.Replace("\n", " ");
            m_entries.Add(entry);
        }

        internal void SaveToFile(string filePath)
        {
            if (m_entries.Count == 0) return;
            string battleLogsPath = Path.Combine(Paths.IsSoloStone ? Paths.DataFolder : Paths.GameRoot, "battle logs"); // (Unity's own data path is inside Hearthstone.app on a Mac)
            var entries = new List<string>(m_entries);
            for (int i = 0; i < entries.Count; i++)
            {
                entries[i] = Ui.Curate(entries[i]);
            }
            try
            {
                if (!(Directory.Exists(battleLogsPath)))
                {
                    Directory.CreateDirectory(battleLogsPath);
                }
                File.WriteAllLines(Path.Combine(battleLogsPath, filePath), entries.ToArray(), new System.Text.UTF8Encoding(false)); // (the game's trimmed runtime has no overload without the encoding)
            }
            catch (Exception e)
            {
                Ui.Output(null, Text.Get("ACCESSIBILITY_REWRITE_HISTORY_SAVE_FAILED", "An error occurred when saving your battle log. {0} {1}", e.ToString(), e.Message));
            }
        }

        internal void Reset()
        {
            ModLog.Detail("HIST Reset");
            m_entries.Clear();
            Close();
        }

        // True when the key was the history's: while it's open, the keys it's read with aren't the match's
        internal bool HandlePopupInput()
        {
            if (!m_readingHistory)
            {
                if (!KeyBinding.SEE_HISTORY.IsPressed())
                {
                    return false;
                }
                StartReadingHistory();
            }
            else if (KeyBinding.BACK.IsPressed())
            {
                StopReadingHistory();
            }
            else if (KeyBinding.READ_NEXT_LINE.IsPressed() || KeyBinding.READ_NEXT_VALID_ITEM.IsPressed())
            {
                ReadEntry(m_entryBeingReadIndex + 1);
            }
            else if (KeyBinding.READ_PREV_LINE.IsPressed() || KeyBinding.READ_PREV_VALID_ITEM.IsPressed())
            {
                ReadEntry(m_entryBeingReadIndex - 1);
            }
            else if (KeyBinding.READ_CUR_LINE.IsPressed())
            {
                ReadEntry(m_entryBeingReadIndex);
            }
            else if (KeyBinding.READ_TO_END.IsPressed())
            {
                ReadToEnd();
            }
            else if (KeyBinding.READ_FIRST_ITEM.IsPressed())
            {
                ReadEntry(0);
            }
            else if (KeyBinding.READ_LAST_ITEM.IsPressed())
            {
                ReadEntry(m_entries.Count - 1);
            }
            else
            {
                return false;
            }
            return true;
        }

        internal static string NavigationHelp => Text.Get("ACCESSIBILITY_REWRITE_HISTORY_NAVIGATION_HELP", "{0} goes forward, {1} goes back, and {2} reads to the end without moving your selection", KeyBinding.READ_NEXT_VALID_ITEM, KeyBinding.READ_PREV_VALID_ITEM, KeyBinding.READ_TO_END);

        private void ReadToEnd()
        {
            // Like chat, queue the remaining lines without moving the selection ahead of the speech.
            for (int i = m_entryBeingReadIndex; i < m_entries.Count; i++)
            {
                SpeakEntry(i);
            }
        }

        private void StartReadingHistory()
        {
            if (m_entries.Count == 0)
            {
                Ui.Output(MatchPlay.Get(), Words.Get(WordKey.GAMEPLAY_HISTORY_LOG_EMPTY));
            }
            else
            {
                m_readingHistory = true;
                ReadEntry(m_entries.Count - 1);
            }
        }

        private void ReadEntry(int index)
        {
            if (index < 0 || index >= m_entries.Count)
            {
                return;
            }

            m_entryBeingReadIndex = index;
            SpeakEntry(index);
        }

        private void SpeakEntry(int index)
        {
            Ui.Output(MatchPlay.Get(), Words.Format(WordKey.GAMEPLAY_HISTORY_LOG_ENTRY_FORMAT, index + 1, m_entries.Count, m_entries[index]));
        }

        internal bool IsReadingHistory()
        {
            return m_readingHistory;
        }

        internal void StopReadingHistory()
        {
            if (m_readingHistory)
            {
                Ui.Output(MatchPlay.Get(), Words.Get(WordKey.GAMEPLAY_HISTORY_LOG_CLOSE));
                Close();
            }
        }

        // Without a word: a key for the match closes it, and that has something to say itself
        internal void Close()
        {
            m_entryBeingReadIndex = -1;
            m_readingHistory = false;
        }
    }
}
