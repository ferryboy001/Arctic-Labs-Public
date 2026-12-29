using System.Collections.Generic;
using System.Linq;
using HearthstoneAccess.Core;
using Subscene = Assets.AdventureData.Adventuresubscene;

namespace HearthstoneAccess
{
    // The adventure scene (AdventureScene): the list of adventures, then the decks and, in practice, the opponents.
    // What comes after the list in the other kinds has a screen of its own: AdventureMissionScreen (a boss list),
    // ClassChallengeScreen, BonusChallengeScreen, AdventureBookScreen and DungeonRunScreen.
    internal class AdventureScreen : IUiScreen
    {
        private static readonly AdventureScreen s_instance = new AdventureScreen();

        internal static AdventureScreen Get() => s_instance;

        // An adventure's modes, in the order they're listed
        private static readonly AdventureModeDbId[] s_modes =
        {
            AdventureModeDbId.DUNGEON_CRAWL, AdventureModeDbId.LINEAR, AdventureModeDbId.DUNGEON_CRAWL_HEROIC, AdventureModeDbId.EXPERT,
            AdventureModeDbId.LINEAR_HEROIC, AdventureModeDbId.CLASS_CHALLENGE, AdventureModeDbId.BONUS_CHALLENGE,
        };

        private enum State { LOADING, ADVENTURES, DECKS, OPPONENTS }

        private State m_state;
        private AdventureChooserTray m_chooser;
        private UiMenu m_adventures;
        private int m_blackrockOption = -1;
        private string m_blackrockDescription;
        private DeckPickerTrayDisplay m_tray;
        private HorizontalMenu<DeckBoxItem> m_decks;
        private HorizontalMenu<PracticeOpponentItem> m_opponents;

        // The player has chosen a deck. The game also chooses one by itself as the picker opens, and that mustn't go on
        // to the next step.
        private bool m_deckChosen;

        internal void OnSceneShown()
        {
            m_state = State.LOADING;
            Ui.SetScreen(this);
        }

        internal void OnChooserMade(AdventureChooserTray chooser) => m_chooser = chooser;

        internal void OnSubSceneLoaded(Subscene subscene)
        {
            ModLog.Detail($"adventures: {subscene} loaded");
            if (subscene == Subscene.CHOOSER)
            {
                m_state = State.LOADING;
                Ui.SetScreen(this);
                ReadAdventures();
            }
            else if (subscene == Subscene.MISSION_DECK_PICKER && ChoosingRunHero())
            {
                m_state = State.LOADING; // DeckPickerScreen reads the heroes once the picker is ready
            }
            else if (subscene == Subscene.PRACTICE || subscene == Subscene.MISSION_DECK_PICKER)
            {
                // The decks are read when they're ready (OnDecksReady), which may have been before this
                if (m_state != State.DECKS)
                {
                    m_state = State.LOADING;
                }
                Ui.SetScreen(this);
            }
            else
            {
                m_state = State.LOADING;
                if (subscene == Subscene.CLASS_CHALLENGE)
                {
                    ClassChallengeScreen.Get().Open(Live.Newest<AdventureClassChallenge>());
                }
                else if (subscene == Subscene.BONUS_CHALLENGE)
                {
                    BonusChallengeScreen.Get().Open(Live.Newest<AdventureBonusChallengeDisplay>());
                }
            }
        }

        // ---- The adventures

        private void ReadAdventures()
        {
            m_adventures = new UiMenu(this, Words.Get(WordKey.SCREEN_CHOOSE_ADVENTURE_SCREEN_MENU_TITLE), LeaveAdventures) { LettersFindItems = true };
            m_blackrockOption = -1;
            m_blackrockDescription = null;
            // Every one the game lists, as AdventureChooserTray.InitTrayWhenReady does: one the game nests under another
            // (Ashes of Outland's Story and Challenges, under its Prologue) comes after that one's modes, by its sort order
            var defs = AdventureScene.Get().GetSortedAdventureDefs();
            foreach (var def in defs)
            {
                if (!AdventureConfig.ShouldDisplayAdventure(def.GetAdventureId()) || def.IsNestedUnderAnotherAdventureOnChooserScreen)
                {
                    continue;
                }
                AddModes(def);
                foreach (var nested in defs.Where(other => other.m_AdventureToNestUnder == def.GetAdventureId()).OrderBy(other => other.GetSortOrder()))
                {
                    AddModes(nested);
                }
            }
            m_adventures.AddOption(CommonWords.SCREEN_GO_BACK, LeaveAdventures);
            m_state = State.ADVENTURES;
            m_adventures.StartReading();
        }

        private void AddModes(AdventureDef def)
        {
            var adventure = def.GetAdventureId();
            foreach (var mode in s_modes)
            {
                var part = def.GetSubDef(mode);
                if (part == null)
                {
                    continue;
                }
                var selected = AdventureConfig.Get();
                if (selected != null && selected.GetSelectedAdventure() == adventure && selected.GetSelectedMode() == mode)
                    m_adventures.SetIndex(m_adventures.GetNumItems());
                string reason = Unavailable(adventure, mode, part);
                string name = def.GetAdventureName();
                string label;
                if (Paths.IsSoloStone && adventure == AdventureDbId.BLACKROCK_CRASH && mode == AdventureModeDbId.DUNGEON_CRAWL
                    && string.IsNullOrEmpty(reason))
                {
                    m_blackrockOption = m_adventures.GetNumItems();
                    m_blackrockDescription = part.GetDescription();
                    label = name;
                }
                else
                {
                    label = SpokenText.CombineWordsWithColon(name, string.IsNullOrEmpty(reason) ? part.GetDescription() : reason);
                }
                m_adventures.AddOption(label, () => Choose(adventure, mode, part));
            }
        }

        private void LeaveAdventures()
        {
            if (m_chooser == null)
            {
                return;
            }
            if (Paths.IsSoloStone)
            {
                // The run and guest picker can remove their navigation handlers as the chooser takes focus.
                Reflect.Call(m_chooser, "OnNavigateBack");
                return;
            }
            m_chooser.m_BackButton.TriggerRelease();
        }

        private static string Unavailable(AdventureDbId adventure, AdventureModeDbId mode, AdventureSubDef part)
        {
            bool future = AdventureConfig.IsAdventureComingSoon(adventure);
            if (!future && AdventureConfig.CanPlayMode(adventure, mode) && AdventureConfig.IsAdventureEventActive(adventure)) return null;
            var lines = new List<string>();
            if (future && GameDbf.Adventure.GetRecord((int)adventure) is { } record)
            {
                CardWords.AddLineIfExists(record.ComingSoonText?.GetString(), lines);
                CardWords.AddLineIfExists(TimeUtils.GetComingSoonText(record.ComingSoonEvent), lines);
            }
            else lines.Add(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_MISSION_LOCKED));
            CardWords.AddLineIfExists(part.GetRequirementsDescription(), lines);
            var locked = part.GetLockedDescription();
            CardWords.AddLineIfExists(string.IsNullOrWhiteSpace(locked) ? part.GetDescription() : locked, lines);
            return SpokenText.CombineLines(lines.Distinct().ToList());
        }

        private void Choose(AdventureDbId adventure, AdventureModeDbId mode, AdventureSubDef part)
        {
            var config = AdventureConfig.Get();
            if (config == null || m_chooser == null || m_chooser.m_ChooseButton == null)
            {
                Ui.Output(this, GameStrings.Get("GLUE_LOADING"));
                return;
            }
            if (config.GetSelectedAdventure() != adventure || config.GetSelectedMode() != mode)
            {
                config.SetSelectedAdventureMode(adventure, mode);
            }
            // AdventureChooserTray.UpdateChooseButton and ChangeSubScene: what the button says when it's off
            if (m_chooser.Field<bool>("m_AttemptedLoad"))
            {
                Ui.Output(this, GameStrings.Get("GLUE_LOADING"));
            }
            else if (Unavailable(adventure, mode, part) is string reason)
            {
                Ui.Output(this, reason);
            }
            else
            {
                m_chooser.m_ChooseButton.TriggerRelease();
            }
        }

        // ---- The decks

        // In a dungeon run the picker chooses the run's hero instead (AbsDeckPickerTrayDisplay.IsChoosingHero):
        // DeckPickerScreen reads the heroes, as it does for a new deck
        private static bool ChoosingRunHero() => GameUtils.DoesAdventureModeUseDungeonCrawlFormat(AdventureConfig.Get().GetSelectedMode());

        internal void OnDecksReady(DeckPickerTrayDisplay tray)
        {
            if (ChoosingRunHero())
            {
                return;
            }
            m_state = State.LOADING;
            m_tray = tray;
            Ui.SetScreen(this);
            ReadDecks();
        }

        private void ReadDecks()
        {
            m_deckChosen = false;
            m_decks = DeckMenu.Of(m_tray, this, deck =>
            {
                m_deckChosen = true;
                deck.TriggerRelease();
            }, () => m_tray.m_backButton.TriggerRelease());
            if (GameUi.IsOn(m_tray.m_collectionButton))
            {
                Ui.Output(this, Words.Format(WordKey.SCREEN_CHOOSE_DECK_COLLECTION_AVAILABLE));
            }
            m_state = State.DECKS;
            m_decks.StartReading();
        }

        // The game has chosen a deck: if that's the player's choice, go on
        internal void OnSelectedDeck()
        {
            if (m_deckChosen && Ui.IsAccessibilityEnabled())
            {
                m_deckChosen = false;
                m_tray.PlayButton().TriggerRelease();
            }
        }

        // ---- Practice: the opponents

        internal void OnOpponentsShown(PracticePickerTrayDisplay tray)
        {
            m_opponents = new HorizontalMenu<PracticeOpponentItem>(this, Words.Get(WordKey.SCREEN_CHOOSE_OPPONENT_MENU_TITLE), () =>
            {
                tray.m_backButton.TriggerRelease();
                ReadDecks();
            });
            foreach (var opponent in tray.Field<List<PracticeAIButton>>("m_practiceAIButtons"))
            {
                m_opponents.AddOption(new PracticeOpponentItem(this, opponent), () =>
                {
                    opponent.TriggerRelease();
                    tray.m_playButton.TriggerRelease();
                });
            }
            m_state = State.OPPONENTS;
            m_opponents.StartReading();
        }

        // ---- Reading

        // A match is starting: nothing to choose, unless the game gives up on it
        private State Now => GameUi.GameStarting() ? State.LOADING : m_state;

        public void HandleInput()
        {
            switch (Now)
            {
                case State.ADVENTURES:
                    m_adventures.HandlePopupInput();
                    break;
                case State.DECKS:
                    if (KeyBinding.HUB_MY_COLLECTION.IsPressed() && GameUi.IsOn(m_tray.m_collectionButton))
                    {
                        m_tray.m_collectionButton.TriggerRelease();
                    }
                    else
                    {
                        m_decks.HandlePopupInput();
                    }
                    break;
                case State.OPPONENTS:
                    m_opponents.HandlePopupInput();
                    break;
            }
        }

        public string GetHelp()
        {
            switch (Now)
            {
                case State.ADVENTURES:
                    string help = m_adventures.GetHelp();
                    return m_adventures.ExternalMenuSelection == m_blackrockOption && !string.IsNullOrWhiteSpace(m_blackrockDescription)
                        ? SpokenText.CombineSentences(m_blackrockDescription, help)
                        : help;
                case State.DECKS:
                    return m_decks.GetHelp();
                case State.OPPONENTS:
                    return m_opponents.GetHelp();
                default:
                    return "";
            }
        }

        public void OnGainedFocus()
        {
            switch (Now)
            {
                case State.ADVENTURES:
                    m_adventures.StartReading();
                    break;
                case State.DECKS:
                    m_decks.StartReading();
                    break;
                case State.OPPONENTS:
                    m_opponents.StartReading();
                    break;
            }
        }
    }
}
