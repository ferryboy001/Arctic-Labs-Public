using Hearthstone.BlackMarket;
using PegasusShared;
using System;
using System.Collections.Generic;
using HearthstoneAccess.Core;

namespace HearthstoneAccess
{
    // The main menu (the box). An item is offered while the game has its button on the box switched on (GameUi.IsOn):
    // the game decides that in many places (the box's state, what a new player may see, downloads, the shop).
    partial class HubScreen : IUiScreen
    {
        private enum State { LOADING, MAIN_MENU, PLAY_RANKED_MENU_CHOOSE_FORMAT };

        private State m_curState = State.LOADING;

        private UiMenu m_mainMenu;

        // What the game has on offer here
        [Flags]
        private enum Offers { None = 0, Play = 1, Modes = 2, Arena = 4, Battlegrounds = 8, Collection = 16, Packs = 32, Shop = 64, Treasures = 128, BlackMarket = 256 }

        private Offers m_inMenu;

        private static HubScreen s_instance = new HubScreen();

        internal static HubScreen Get()
        {
            return s_instance;
        }

        public void OnHubOpened()
        {
            try
            {
                var before = m_mainMenu;
                SetupMainMenu(OnOffer());
                if (SceneMgr.Get().GetPrevMode() == SceneMgr.Mode.JOURNAL)
                {
                    m_mainMenu.KeepPlace(before); // back from the journal, which used to be a window over this menu
                }

                Ui.SetScreen(this);
            }
            catch (Exception e)
            {
                ModLog.Error(e);
            }
        }

        private static Offers OnOffer()
        {
            var box = Box.Get();
            return On(box.m_PlayButton, Offers.Play) | On(box.m_GameModesButton, Offers.Modes) | On(box.m_ArenaButton, Offers.Arena)
                | On(box.m_BattleGroundsButton, Offers.Battlegrounds) | On(box.m_CollectionButton, Offers.Collection)
                | On(box.m_OpenPacksButton, Offers.Packs) | On(box.m_StoreButton, Offers.Shop)
                | (LuckyDrawScreen.GetOpenTreasures().Count > 0 ? Offers.Treasures : Offers.None)
                | (MenuData.BlackMarketOnOffer != null ? Offers.BlackMarket : Offers.None);
        }

        private static Offers On(PegUIElement button, Offers offer) => GameUi.IsOn(button) ? offer : Offers.None;

        // The game has some of it ready only after the menu was made: the Treasures and the Black Market load several
        // seconds later, and Battlegrounds may still be downloading. It's put in at the next key, silently, and you stay
        // on your item. (Not at Enter, which goes to the item you heard. And what's switched off stays until the menu
        // opens again: the game does that to all of it for a moment now and then.)
        private void AddLateOffers()
        {
            if (!KeyContext.AnyKeyDown || KeyBinding.CONFIRM.IsPressed() || GameUi.Leaving(SceneMgr.Mode.HUB))
            {
                return;
            }
            var offers = OnOffer() | m_inMenu;
            if (offers != m_inMenu)
            {
                RemakeMainMenu(offers);
                m_mainMenu.ContinueSilently();
            }
        }

        // On the item you were on
        private void RemakeMainMenu(Offers offers)
        {
            var before = m_mainMenu;
            SetupMainMenu(offers);
            m_mainMenu.KeepPlace(before);
        }

        private void SetupMainMenu(Offers offers)
        {
            m_mainMenu = new UiMenu(this, CommonWords.HUB_MAIN_MENU_TITLE, null);
            m_inMenu = offers;
            var box = Box.Get();

            if (offers.HasFlag(Offers.Play))
            {
                if (Paths.IsSoloStone)
                {
                    m_mainMenu.AddOption(KeyBinding.HUB_RANKED,
                        () => ModeLabel(Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_HEARTHSTONE), box.m_PlayButton), ClickPlay);
                }
                else if (!GameUtils.HasCompletedApprentice())
                {
                    m_mainMenu.AddOption(Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_HEARTHSTONE), PlayCasual);
                }
                else
                {
                    m_mainMenu.AddOption(KeyBinding.HUB_RANKED, Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_RANKED), OnPlayRanked);
                    m_mainMenu.AddOption(KeyBinding.HUB_CASUAL, Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_CASUAL), PlayCasual);
                }
            }

            if (offers.HasFlag(Offers.Modes))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_MODES, () => WithBadge(ModeLabel(CommonWords.HUB_GAME_MODES_OPTION, box.m_GameModesButton),
                    GameModeDisplay.ShouldSeeNewSoloAdventureBanner() || GameModeDisplay.ShouldSeeNewTavernBrawlBanner()), OnClickModes);
            }

            if (offers.HasFlag(Offers.Arena))
            {
                m_mainMenu.AddOption(() => ModeLabel(Words.Get(WordKey.GLOBAL_ARENA), box.m_ArenaButton), OnClickArena);
            }
            if (offers.HasFlag(Offers.Battlegrounds))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_BATTLEGROUNDS, () => ModeLabel(CommonWords.HUB_BATTLEGROUNDS_OPTION, box.m_BattleGroundsButton), OnClickBattlegrounds);
            }
            if (offers.HasFlag(Offers.Collection))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_MY_COLLECTION, CommonWords.HUB_MY_COLLECTION_OPTION, OnClickMyCollection);
            }
            if (offers.HasFlag(Offers.Packs))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_OPEN_PACKS, $"{Words.Get(WordKey.GLOBAL_OPEN_PACKS)} {MenuData.PackCount()}", OnClickOpenPacks);
            }
            m_mainMenu.AddOption(KeyBinding.HUB_JOURNAL, JournalLabel, OnClickJournal);

            if (offers.HasFlag(Offers.Shop))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_SHOP, ShopLabel, OnClickShop);
            }

            if (offers.HasFlag(Offers.Treasures))
            {
                m_mainMenu.AddOption(KeyBinding.HUB_DARKMOON_FAIRE, TreasuresLabel, () => LuckyDrawScreen.OpenFromHub(this));
            }

            // The Black Market, while its event is on: what its button on the box does
            if (offers.HasFlag(Offers.BlackMarket))
            {
                // The name the box button's tooltip shows ("Black Market" in English), so it's in the game's language
                m_mainMenu.AddOption(GameStrings.Get("GLUE_TOOLTIP_BUTTON_BLACK_MARKET_HEADLINE"), OnClickBlackMarket);
            }
            m_mainMenu.AddOption(CommonWords.HUB_HELP_OPTION, OnClickHelp);
            m_mainMenu.AddOption(CommonWords.GAME_MENU_TITLE, () => BnetBar.Get()?.ToggleGameMenu()); // as Escape does
            m_mainMenu.AddOption(Words.Get(WordKey.UI_SOCIAL_MENU_NAME), Ui.PressSocialButton);

            m_curState = State.MAIN_MENU;
        }

        private void RereadMainMenu()
        {
            m_mainMenu?.StartReading();
            m_curState = State.MAIN_MENU;
        }

        private void OnClickHelp()
        {
            Ui.Output(this, Words.Format(WordKey.HUB_MAIN_MENU_OPTION_HELP, KeyBinding.HELP, KeyBinding.TOGGLE_ACCESSIBILITY));
        }

        private void ClickPlay()
        {
            Box.Get().m_PlayButton.TriggerRelease();
        }

        private void OnClickModes()
        {
            var box = Box.Get();
            var button = box?.m_GameModesButton;
            if (Paths.IsSoloStone && GameUi.IsOn(button) && box.IsInStateWithButtons() && !GameUi.Leaving(SceneMgr.Mode.HUB)
                && box.Field<HashSet<PegUIElement>>("OnPressDisabledButtons")?.Contains(button) != true)
            {
                // SoloStone handles this button through its local mode dispatcher while the retail box waits for net data.
                box.FireButtonPressEvent(Box.ButtonType.GAME_MODES, false);
                return;
            }
            if (CanPress(button)) button.TriggerRelease();
        }

        private void OnClickArena()
        {
            if (CanPress(Box.Get()?.m_ArenaButton)) Box.Get().m_ArenaButton.TriggerRelease();
        }

        private void OnClickBattlegrounds()
        {
            if (CanPress(Box.Get()?.m_BattleGroundsButton)) Box.Get().m_BattleGroundsButton.TriggerRelease();
        }

        private void OnClickMyCollection()
        {
            Box.Get().m_CollectionButton.TriggerRelease();
        }

        private void OnClickOpenPacks()
        {
            if (MenuGameExtensions.NumPacks < 1)
            {
                Ui.Output(this, Words.Get(WordKey.SCREEN_PACK_OPENING_NO_CARD_PACKS));
            }
            else
            {
                Box.Get().m_OpenPacksButton.TriggerRelease();
            }
        }

        private void OnClickJournal()
        {
            JournalScreen.Open(this);
        }

        private void OnClickShop()
        {
            Box.Get().m_StoreButton.TriggerRelease();
        }

        // Its button is off while the game asks the server about the event, which it does whenever the main menu or the
        // shop's been opened, and once the event is over
        private void OnClickBlackMarket()
        {
            var button = MenuData.BlackMarketOnOffer;
            if (button != null)
            {
                button.OpenBlackMarketShop();
                return;
            }
            var market = BlackMarketEventManager.Get();
            Ui.Output(this, market != null && market.IsBlackMarketAccessible && !market.IsShopClosedThisSession ? CommonWords.GLOBAL_PLEASE_WAIT
                : Text.Get("ACCESSIBILITY_REWRITE_QUESTS_PLACE_CLOSED", "That can't be opened right now"));
        }

        #region Ranked and Casual
        private UiMenu m_playRankedChooseFormatMenu;

        private void PlayCasual()
        {
            if (!CanPress(Box.Get()?.m_PlayButton)) return;
            if (!RankWords.PlayerHasCasualDecks())
            {
                NotifyNeedToBuildDeckFirst();
                return;
            }

            Options.SetInRankedPlayMode(false);
            Options.SetFormatType(FormatType.FT_STANDARD);
            ClickPlay();
        }

        private void OnPlayRanked()
        {
            if (!CanPress(Box.Get()?.m_PlayButton)) return;
            if (CollectionManager.Get().ShouldAccountSeeStandardWild())
            {
                ReadPlayRankedChooseFormatMenu();
            }
            else if (RankWords.PlayerHasStandardDecks())
            {
                PlayRankedStandard();
            }
            else
            {
                NotifyNeedToBuildDeckFirst();
            }
        }

        private void NotifyNeedToBuildDeckFirst()
        {
            Ui.Output(this, GameStrings.Get("GLOBAL_FRIENDLIST_CHALLENGE_CHALLENGER_NO_DECK"));
        }

        private void NotifyNoStandardDeck()
        {
            Ui.Output(this, GameStrings.Get("GLOBAL_FRIENDLIST_CHALLENGE_CHALLENGER_NO_STANDARD_DECK"));
        }

        private void EnterRankedMode(FormatType format)
        {
            Options.SetInRankedPlayMode(true);
            Options.SetFormatType(format);
            ClickPlay();
        }

        private void ReadPlayRankedChooseFormatMenu()
        {
            m_playRankedChooseFormatMenu = new UiMenu(this, "", RereadMainMenu);

            m_playRankedChooseFormatMenu.AddOption(Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_STANDARD), PlayRankedStandard);
            m_playRankedChooseFormatMenu.AddOption(Words.Get(WordKey.SCREEN_HEARTHSTONE_PLAY_WILD), PlayRankedWild);

            m_playRankedChooseFormatMenu.StartReading();
            m_curState = State.PLAY_RANKED_MENU_CHOOSE_FORMAT;
        }

        private void PlayRankedStandard()
        {
            if (!RankWords.PlayerHasStandardDecks())
            {
                NotifyNoStandardDeck();
                return;
            }

            EnterRankedMode(FormatType.FT_STANDARD);
        }

        private void PlayRankedWild()
        {
            if (!RankWords.PlayerCanPlayWild())
            {
                NotifyNeedToBuildDeckFirst();
                return;
            }

            EnterRankedMode(FormatType.FT_WILD);
        }

        #endregion

        public void HandleInput()
        {
            if (m_curState == State.MAIN_MENU && m_mainMenu != null)
            {
                AddLateOffers();
                m_mainMenu.HandlePopupInput();
            }
            else if (m_curState == State.PLAY_RANKED_MENU_CHOOSE_FORMAT)
            {
                m_playRankedChooseFormatMenu?.HandlePopupInput();
            }
        }

        public string GetHelp()
        {
            switch (m_curState)
            {
                case State.MAIN_MENU:
                    return m_mainMenu?.GetHelp();
                case State.PLAY_RANKED_MENU_CHOOSE_FORMAT:
                    return m_playRankedChooseFormatMenu?.GetHelp();
                default:
                    break;
            }

            return "";
        }

        public void OnGainedFocus()
        {
            if (m_curState == State.MAIN_MENU)
            {
                // Made anew, in case we're returning from the journal and box railroading was updated
                RemakeMainMenu(OnOffer());
                m_mainMenu.StartReading();
            }
            else if (m_curState == State.PLAY_RANKED_MENU_CHOOSE_FORMAT)
            {
                m_playRankedChooseFormatMenu?.StartReading();
            }
        }
    }
}
