using System.Collections.Generic;
using System.Linq;
using Hearthstone.DataModels;
using Hearthstone.UI;
using HearthstoneAccess.Core;

// The reward chests, the summary after opening many packs, and choosing a free deck. PopupHooks.cs drives them.
namespace HearthstoneAccess
{
    // ChestRewardDisplay: the chest after quests, a Tavern Brawl run or the new players' ranks, with the words the game
    // writes on it. Enter opens it.
    internal class ChestRewardPopup : SpokenPopup
    {
        private static readonly ChestRewardPopup s_instance = new ChestRewardPopup();

        internal static ChestRewardPopup For(ChestRewardDisplay target)
        {
            s_instance.m_target = target;
            return s_instance;
        }

        private ChestRewardDisplay m_target;

        // ShowRewardChest_TavernBrawl
        internal void ReadBrawl()
        {
            int wins = m_target.Field<int>("m_wins");
            Read(wins != 0 ? GameStrings.Format("GLUE_BRAWLISEUM_REWARDS_WIN_BANNER_TEXT", wins, wins) : GameStrings.Get("GLUE_BRAWLISEUM_NO_WINS_REWARD_PACK_TEXT"));
        }

        // ShowRewardChest_LeaguePromotion
        internal void ReadPromotion()
        {
            Read(GameStrings.Get("GLUE_NEW_PLAYER_PROMOTION_CHEST_TITLE"), GameStrings.Get("GLUE_NEW_PLAYER_PROMOTION_CHEST_DESC"));
        }

        internal void Read(params string[] texts)
        {
            Open(Words.Get(WordKey.UI_CHEST_REWARD_DISPLAY_TITLE));
            foreach (var text in texts)
            {
                Say(text);
            }
            Say(GetPopupHelp());
        }

        public override void HandlePopupInput()
        {
            if (KeyBinding.CONFIRM.IsPressed())
            {
                m_target.m_rewardChest.TriggerRelease();
            }
        }

        public override string GetPopupHelp() => Words.Format(WordKey.UI_CHEST_REWARD_DISPLAY_HELP, KeyBinding.CONFIRM);
    }

    // MassPackOpeningSummary: how many of each rarity, with the legendaries' names when there aren't too many
    internal class MassOpenSummaryPopup : IUiPopup
    {
        private static readonly MassOpenSummaryPopup s_instance = new MassOpenSummaryPopup();

        internal static MassOpenSummaryPopup For(MassPackOpeningSummary target)
        {
            s_instance.m_target = target;
            return s_instance;
        }

        private MassPackOpeningSummary m_target;
        private UiList<UiTextLines> m_entries;

        // MassPackOpeningSummary.LEGENDARY_FALLBACK_THRESHOLD: above it, the game too counts them by class
        private const int MostLegendariesNamed = 12;

        internal void ReadSummary()
        {
            var data = m_target.GetDataModel();
            // The final summary replaces the highlights. Closing it must not put focus back on disposed cards.
            Ui.DropUI(OpenedPackPopup.Get());
            Ui.ShowUI(this);
            m_entries = new UiList<UiTextLines>(this, new List<UiTextLines>(4));

            if (data.NumLegendariesOpened > 0 && data.NumLegendariesOpened <= MostLegendariesNamed)
            {
                m_entries.Items.Add(new UiTextLines(this, Words.Format(WordKey.MASS_PACK_OPENING_SUMMARY_LEGENDARY_COUNT, data.LegendariesOpened.Count),
                    SpokenText.HumanizeList(data.LegendariesOpened.Select(card => card.Name).ToList())));
            }
            else
            {
                AddCounts(data.LegendariesOpenedFallback, WordKey.MASS_PACK_OPENING_SUMMARY_LEGENDARY_COUNT);
            }
            AddCounts(data.EpicsOpened, WordKey.MASS_PACK_OPENING_SUMMARY_EPIC_COUNT);
            AddCounts(data.RaresOpened, WordKey.MASS_PACK_OPENING_SUMMARY_RARE_COUNT);
            AddCounts(data.CommonsOpened, WordKey.MASS_PACK_OPENING_SUMMARY_COMMON_COUNT);

            Ui.Output(this, GameStrings.Get("GLUE_MASS_PACK_OPEN_SUMMARY"));
            m_entries.StartReading();
        }

        // One rarity: how many, then how many for each class
        private void AddCounts(DataModelList<ClassCardCountDataModel> counts, WordKey key)
        {
            if (counts.Count == 0)
            {
                return;
            }
            var classes = counts.Select(c => Words.Format(WordKey.MASS_PACK_OPENING_SUMMARY_CLASS_COUNT, c.CardCount, c.ClassName)).ToList();
            m_entries.Items.Add(new UiTextLines(this, Words.Format(key, counts.Select(c => c.CardCount).Sum()), SpokenText.HumanizeList(classes)));
        }

        public void HandlePopupInput()
        {
            if (KeyBinding.CONFIRM.IsPressed())
            {
                m_target.PressDoneButton();
            }
            else
            {
                m_entries?.HandlePopupInput();
            }
        }

        public string GetPopupHelp() => Words.Format(WordKey.MASS_PACK_OPENING_SUMMARY_HELP, KeyBinding.CONFIRM);
    }

    // ChooseDeckReward: a free deck, chosen by its class. Read once the game has set every class button up.
    internal class ChooseDeckPopup : IUiPopup
    {
        private static readonly ChooseDeckPopup s_instance = new ChooseDeckPopup();

        internal static ChooseDeckPopup For(ChooseDeckReward target)
        {
            if (s_instance.m_target != target)
            {
                s_instance.m_target = target;
                s_instance.m_classes = null;
            }
            return s_instance;
        }

        private ChooseDeckReward m_target;
        private UiMenu m_classes; // null until it's ready

        // The class buttons the game still has to set up (counted from its Start, down with each
        // SetupDataModelForButton)
        internal int m_numButtonsLoading;

        internal void ReadChoices()
        {
            m_classes = new UiMenu(this, Words.Get(WordKey.UI_CHOOSE_FREE_DECK_TITLE), null);
            int count = m_target.Field<object[]>("m_buttonDataModels").Length;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                m_classes.AddOption(GameStrings.GetClassName(GameUtils.ORDERED_HERO_CLASSES[i]), () => Choose(index));
            }
            Ui.ShowUI(this);
            Ui.Output(this, CommonWords.UI_POPUP, true);
            m_classes.StartReading();
        }

        private void Choose(int index)
        {
            m_target.SetSelectedButtonIndex(index);
            m_target.ChoiceConfirmed();
        }

        public void HandlePopupInput() => m_classes?.HandlePopupInput();

        public string GetPopupHelp() => m_classes?.GetHelp() ?? "";
    }
}
