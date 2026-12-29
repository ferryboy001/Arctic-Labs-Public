using System;
using System.Collections.Generic;
using System.Linq;
using Hearthstone.DungeonCrawl;
using Hearthstone.UI;
using HearthstoneAccess.Core;
using OptionType = AdventureDungeonCrawlPlayMat.OptionType;
using PlayMatState = AdventureDungeonCrawlPlayMat.PlayMatState;

namespace HearthstoneAccess
{
    // A dungeon run (AdventureDungeonCrawlDisplay): what there is to choose before its first fight (a shrine, or a
    // treasure, a hero power and a deck), the treasures and loot between the fights, the next opponent with the deck so
    // far, and the run's end. Driven by the adv-crawl-* hooks (AdventureHooks.cs).
    internal class DungeonRunScreen : IUiScreen
    {
        private static readonly DungeonRunScreen s_instance = new DungeonRunScreen();

        internal static DungeonRunScreen Get() => s_instance;

        private AdventureDungeonCrawlDisplay m_target;

        // What's open: how it's read out (once it opens, again after a popup over it, and after a voice line if a key
        // was tried during it), its keys and its help. Nothing's open while the game gets ready what comes next.
        private Action m_read;
        private Action m_keys;
        private Func<string> m_help;

        private bool m_choosing; // what's open is a choice on the play mat, and over once the play mat moves on
        private bool m_onOpponent;
        private bool m_playRequested;

        private UiList<CollectionCardItem> m_deck; // read over what's open
        private readonly List<string> m_deckCardIds = new List<string>();

        private List<HorizontalMenu<DraftCardItem>> m_crates;
        private int m_crate;
        private bool m_crateUnread;

        private bool m_quotePlaying;
        private bool m_keyDuringQuote;

        // The screen's own keys, which wait while a voice line plays
        private static readonly KeyBinding[] s_waitingKeys =
        {
            KeyBinding.READ_NEXT_LINE, KeyBinding.READ_PREV_LINE, KeyBinding.READ_NEXT_ITEM, KeyBinding.READ_PREV_ITEM,
            KeyBinding.READ_FIRST_ITEM, KeyBinding.READ_LAST_ITEM, KeyBinding.READ_NEXT_VALID_ITEM, KeyBinding.CONFIRM, KeyBinding.BACK,
        };

        internal DungeonRunScreen Attach(AdventureDungeonCrawlDisplay target)
        {
            if (target != m_target)
            {
                GameUi.StartFresh(this);
                Close();
                m_quotePlaying = m_keyDuringQuote = false;
                m_target = target;
            }
            return this;
        }

        private AdventureDungeonCrawlPlayMat PlayMat => m_target.m_playMat;

        private List<AdventureDungeonCrawlRewardOption> Rewards => PlayMat.Field<List<AdventureDungeonCrawlRewardOption>>("m_rewardOptions");

        // AdventureDungeonCrawlDisplay.InitializeFromGameSaveData is done
        internal void OnInitialized()
        {
            Ui.SetScreen(this);
            if ((bool)(Reflect.Call(m_target, "ShouldShowRunCompletedScreen") ?? false))
            {
                Open(() => Ui.Output(this, FinishedWords()), FinishedKeys, FinishedWords);
            }
            else if (PlayMat.GetPlayMatState() == PlayMatState.SHOWING_NEXT_BOSS)
            {
                ReadOpponent();
            }
            else
            {
                SayOpponentNumber(); // there's something to choose first, which the game is about to show
            }
        }

        // ---- Parts

        private void Open(Action read, Action keys, Func<string> help)
        {
            Close();
            m_read = read;
            m_keys = keys;
            m_help = help;
            read();
        }

        private void Open(UiMenu menu) => Open(() => menu.StartReading(), () => menu.HandlePopupInput(), menu.GetHelp);

        private void Close()
        {
            m_read = null;
            m_keys = null;
            m_help = null;
            m_deck = null;
            m_choosing = false;
            m_onOpponent = false;
            m_playRequested = false;
        }

        private void GoBack()
        {
            if (Paths.IsSoloStone && AdventureScene.Get()?.Field<bool>("m_isLoading") == true)
            {
                Ui.Output(this, CommonWords.GLOBAL_PLEASE_WAIT);
                return;
            }
            m_target.m_BackButton.TriggerRelease();
        }

        // ---- The next opponent

        private void SayOpponentNumber()
        {
            Ui.Output(this, PlayMat.IsNextMissionASpecialEncounter ? GameStrings.Get("GLUE_ADVENTURE_DUNGEON_CRAWL_SPECIAL_ENCOUNTER")
                : Words.Format(WordKey.SCREEN_ADVENTURE_SCREEN_PROGRESS_MESSAGE, PlayMat.Field<int>("m_numBossesDefeated") + 1, m_target.Field<int>("m_numBossesInRun")));
        }

        private static string BossPower(EntityDef boss, AdventureModeDbId mode)
        {
            if (boss == null) return null;
            // The displayed hero may be a clone with adjusted health. Look up
            // the heroic power in the same card index as OnBossFullDefLoaded.
            string id = boss.GetCardId();
            if (string.IsNullOrEmpty(id)) return null;
            if (GameUtils.IsModeHeroic(mode))
            {
                int special = GameUtils.GetCardTagValue(id, GAME_TAG.HEROIC_HERO_POWER);
                if (special > 0 && GameUtils.TranslateDbIdToCardId(special) is { Length: > 0 } power) return power;
            }
            return GameUtils.GetHeroPowerCardIdFromHero(id);
        }

        private void DescribeOpponent()
        {
            SayOpponentNumber();
            var subtitle = m_target.m_bossKillCounter?.m_fullPanelText;
            if (subtitle != null && GameUi.IsOn(subtitle.gameObject)) Ui.Output(this, GameUi.FixedText(subtitle));
            var boss = PlayMat.Field<EntityDef>("m_bossEntityDef");
            if (string.IsNullOrEmpty(boss?.GetCardId())) return;
            Ui.Output(this, PlayMat.IsNextMissionASpecialEncounter || boss.GetHealth() <= 0 ? boss.GetName()
                : Text.Get("ACCESSIBILITY_REWRITE_DUNGEON_OPPONENT", "{0}, {1} health", boss.GetName(), boss.GetHealth()));
        }

        private void ReadOpponent()
        {
            DescribeOpponent();
            var menu = new UiMenu(this, Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_TITLE), GoBack);
            var encounter = PlayMat.IsNextMissionASpecialEncounter ? Reflect.Call(m_target, "GetPlayButtonTextForNextMission") as string : null;
            menu.AddOption(string.IsNullOrEmpty(encounter) ? Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_PLAY_OPTION) : GameStrings.Get(encounter), Play);
            menu.AddOption(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_READ_DECK_OPTION), ReadDeck);
            var data = m_target.Field<IDungeonCrawlData>("m_dungeonCrawlData");
            var boss = PlayMat.Field<EntityDef>("m_bossEntityDef");
            if (boss != null && data != null && !PlayMat.IsNextMissionASpecialEncounter)
            {
                string power = BossPower(boss, data.GetSelectedMode());
                if (!string.IsNullOrEmpty(power))
                    menu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_DUNGEON_POWER", "Read {0}'s hero power", boss.GetName()),
                        () => Ui.Output(this, SpokenText.CombineLines(AdventureDetails.Power(power))));
            }
            long health = m_target.Field<long>("m_heroHealth");
            if (health > 0) menu.AddOption(Text.Get("ACCESSIBILITY_REWRITE_DUNGEON_HEALTH", "Your hero, {0} health", health), null);
            var results = RunResults();
            if (results.Length > 0) menu.AddOption(results, null);
            // InitializeFromGameSaveData shows the game's button for it
            if (m_target.Field<bool>("m_isRunActive") && data?.GetSelectedAdventureDataRecord()?.DungeonCrawlIsRetireSupported == true)
            {
                menu.AddOption(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_RETIRE_OPTION), Retire);
            }
            Open(menu);
            m_onOpponent = true;
        }

        private void Play()
        {
            if (!PlayReady())
            {
                m_playRequested = true;
                Ui.Output(this, CommonWords.GLOBAL_PLEASE_WAIT);
                return;
            }
            m_playRequested = false;
            GameUi.PressOnce(this, PlayMat.PlayButton.TriggerRelease);
        }

        // After choosing loot the menu opens during the transition. The old
        // button can still be enabled for a frame. Wait for the matching state.
        private bool PlayReady() => GameUi.IsOn(PlayMat.PlayButton) &&
            PlayMat.GetPlayMatState() == (m_onOpponent ? PlayMatState.SHOWING_NEXT_BOSS : PlayMatState.SHOWING_OPTIONS);

        // The game asks whether you're sure
        private void Retire() => GameUi.Send(m_target.m_retireButtonReference.Object as Widget, "Button_Framed_Clicked");

        private void ReadDeck()
        {
            var slots = m_target.m_dungeonCrawlDeckTray?.Field<CollectionDeck>("m_deck")?.GetSlots();
            if (slots == null || slots.Count == 0)
            {
                Ui.Output(this, Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_CANT_READ_DECK));
                return;
            }
            var cards = new List<CollectionCardItem>();
            m_deckCardIds.Clear();
            foreach (var slot in slots)
            {
                var card = CardVariants.NewCard(GameUtils.GetCardRecord(slot.CardID), DefLoader.Get().GetEntityDef(slot.CardID), TAG_PREMIUM.NORMAL);
                if (card != null)
                {
                    card.OwnedCount = slot.Count;
                    cards.Add(new CollectionCardItem(this, card, true));
                    m_deckCardIds.Add(slot.CardID);
                }
            }
            m_deck = new UiList<CollectionCardItem>(this, cards);
            m_deck.StartReading();
        }

        private void DeckKeys()
        {
            if (KeyBinding.BACK.IsPressed())
            {
                m_deck = null;
                m_read();
                return;
            }
            m_deck.HandlePopupInput();
            int index = m_deck.GetItemBeingReadIndex();
            if (index >= 0 && index < m_deckCardIds.Count)
            {
                GameHover.Over(m_target.m_dungeonCrawlDeckTray.GetCardsContent().GetCardTileVisual(m_deckCardIds[index]));
            }
        }

        // ---- What there is to choose

        // The play mat has shown its choices (AdventureDungeonCrawlPlayMat.HandleOptionIntroAnimations)
        internal void OnOptionsShown()
        {
            Close();
            Ui.SetScreen(this);
            switch (PlayMat.GetPlayMatOptionType())
            {
                case OptionType.SHRINE_TREASURE:
                    ChooseReward("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_SHRINE");
                    break;
                case OptionType.TREASURE:
                    ChooseReward("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_TREASURE");
                    break;
                case OptionType.LOOT:
                    ChooseLoot();
                    break;
                case OptionType.TREASURE_SATCHEL:
                    ChooseToStartWith("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_TREASURE_SATCHEL", PlayMat.Field<List<AdventureDungeonCrawlTreasureOption>>("m_treasureSatchelOptions"), WordKey.DUELS_CHOOSE_STARTER_TREASURE_HELP);
                    break;
                case OptionType.HERO_POWER:
                    ChooseToStartWith("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_HERO_POWER", PlayMat.m_heroPowerOptions, WordKey.DUELS_CHOOSE_HERO_POWER_HELP);
                    break;
                case OptionType.DECK:
                    ChooseDeck();
                    break;
            }
        }

        private DraftCardItem CardItem(long databaseId)
        {
            var card = databaseId == 0L ? null : DefLoader.Get().GetEntityDef((int)databaseId);
            return card == null ? null : new DraftCardItem(this, card);
        }

        // A treasure after a fight, or Rastakhan's Rumble's shrine
        private void ChooseReward(string title)
        {
            var menu = new HorizontalMenu<DraftCardItem>(this, GameStrings.Get(title), GoBack);
            foreach (var reward in Rewards)
            {
                var card = CardItem(reward.GetTreasureDatabaseID());
                if (card != null)
                {
                    menu.AddOption(card, () => reward.m_chooseButton.TriggerRelease());
                }
            }
            Open(menu.StartReading, () =>
            {
                if (KeyBinding.READ_DECK.IsPressed())
                {
                    ReadDeck();
                }
                else
                {
                    menu.HandlePopupInput();
                }
            }, () => Words.Format(WordKey.DUELS_CHOOSE_TREASURE_REWARD_HELP, KeyBinding.CONFIRM, KeyBinding.READ_DECK));
            m_choosing = true;
        }

        // Up to three crates of cards: Tab goes through the crates, Left and Right through the cards of one
        private void ChooseLoot()
        {
            m_crates = new List<HorizontalMenu<DraftCardItem>>();
            m_crate = 0;
            int total = Rewards.Count(reward => reward.GetOptionData().options?.Count > 0);
            foreach (var reward in Rewards)
            {
                var loot = reward.GetOptionData();
                if (loot.options == null || loot.options.Count == 0)
                {
                    continue;
                }
                // The first one is the crate's own card, with its name
                var name = DefLoader.Get().GetEntityDef((int)loot.options[0])?.GetName();
                var title = Text.Get("ACCESSIBILITY_REWRITE_DUNGEON_LOOT_NUMBER", "{0}, crate {1} of {2}", name, m_crates.Count + 1, total);
                var crate = new HorizontalMenu<DraftCardItem>(this, title, GoBack);
                for (int i = 1; i < loot.options.Count; i++)
                {
                    var card = CardItem(loot.options[i]);
                    if (card != null)
                    {
                        crate.AddOption(card, () => Take(reward));
                    }
                }
                m_crates.Add(crate);
            }
            if (m_crates.Count == 0)
            {
                return;
            }
            Open(() =>
            {
                Ui.Output(this, GameStrings.Get("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_LOOT"));
                m_crateUnread = true; // after the voice line that may be about to start
            }, LootKeys, () => Words.Format(WordKey.DUELS_CHOOSE_LOOT_HELP, KeyBinding.READ_LOOT_FORWARDS, KeyBinding.READ_LOOT_BACKWARDS, KeyBinding.TAKE_LOOT, KeyBinding.READ_DECK));
            m_choosing = true;
        }

        private void LootKeys()
        {
            if (m_crateUnread)
            {
                m_crateUnread = false;
                m_crates[m_crate].StartReading();
            }
            else if (KeyBinding.READ_LOOT_BACKWARDS.IsPressed())
            {
                ReadCrate(m_crate - 1);
            }
            else if (KeyBinding.READ_LOOT_FORWARDS.IsPressed())
            {
                ReadCrate(m_crate + 1);
            }
            else if (KeyBinding.READ_DECK.IsPressed())
            {
                ReadDeck();
            }
            else
            {
                m_crates[m_crate].HandlePopupInput();
            }
        }

        private void ReadCrate(int crate)
        {
            m_crate = (crate + m_crates.Count) % m_crates.Count;
            m_crates[m_crate].StartReading();
        }

        private void Take(AdventureDungeonCrawlRewardOption loot)
        {
            loot.m_chooseButton.TriggerRelease();
            if (PlayMat.GetPlayMatState() != PlayMatState.SHOWING_OPTIONS)
            {
                ReadOpponent(); // always what comes after the loot, so it's read while the crates are cleared away
            }
        }

        // The later runs: a treasure, then a hero power, then a deck to start with
        private void ChooseToStartWith(string title, IEnumerable<AdventureOptionWidget> options, WordKey help)
        {
            var menu = new HorizontalMenu<DraftCardItem>(this, GameStrings.Get(title), GoBack);
            foreach (var option in options)
            {
                var card = CardItem(option.Field<long>("m_databaseId"));
                if (card != null)
                {
                    menu.AddOption(card, () => SelectUnlessLocked(option), () => ReadStatus(option));
                }
            }
            Open(menu.StartReading, () => menu.HandlePopupInput(), () => Words.Format(help, KeyBinding.CONFIRM));
            m_choosing = true;
        }

        // Choosing a deck shows its cards and turns the Play button on: then Play, Read Deck or another deck
        private void ChooseDeck()
        {
            var menu = new UiMenu(this, GameStrings.Get("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_DECK"), GoBack);
            foreach (var deck in PlayMat.m_deckOptions)
            {
                string name = deck.GetDataModel()?.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue; // more places than decks
                }
                menu.AddOption(name, () =>
                {
                    if (SelectUnlessLocked(deck))
                    {
                        OnDeckChosen(name);
                    }
                }, () => ReadStatus(deck));
            }
            Open(menu);
            m_choosing = true;
        }

        private void OnDeckChosen(string name)
        {
            var menu = new UiMenu(this, name, ChooseDeck);
            menu.AddOption(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_PLAY_OPTION), Play);
            menu.AddOption(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_MENU_READ_DECK_OPTION), ReadDeck);
            menu.AddOption(GameStrings.Get("GLUE_ADVENTURE_DUNGEON_CRAWL_CHOOSE_DECK"), ChooseDeck);
            Open(menu);
            m_choosing = true;
        }

        private void ReadStatus(AdventureOptionWidget option)
        {
            var model = option.GetDataModel();
            if (model == null) return;
            if (model.Locked) Ui.Output(this, string.IsNullOrWhiteSpace(model.LockedText)
                ? Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_MISSION_LOCKED)
                : Text.Get("ACCESSIBILITY_REWRITE_ADVENTURE_LOCKED_BECAUSE", "locked: {0}", model.LockedText));
            else if (model.Completed) Ui.Output(this, Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_MISSION_COMPLETED));
            if (model.NewlyUnlocked)
            {
                Ui.Output(this, Text.Get("ACCESSIBILITY_REWRITE_ADVENTURE_NEW", "New"));
                option.Field<AdventureOptionWidget.OptionAcknowledgedCallback>("m_acknowledgedCallback")?.Invoke();
            }
        }

        private bool SelectUnlessLocked(AdventureOptionWidget option)
        {
            var model = option.GetDataModel();
            if (model != null && model.Locked)
            {
                string locked = Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_MISSION_LOCKED);
                Ui.Output(this, string.IsNullOrEmpty(model.LockedText) ? locked + Words.GetPeriod() : SpokenText.CombineSentences(locked, model.LockedText));
                return false;
            }
            option.Select();
            return true;
        }

        // ---- The run's end

        private string RunResults()
        {
            var panel = m_target.m_bossKillCounter;
            if (panel == null) return "";
            bool wins = GameUi.IsOn(panel.m_runCompletedPanel);
            if (!wins && !GameUi.IsOn(panel.m_runNotCompletedPanel)) return "";
            // SetBossWins and SetRunWins keep the totals even when the
            // style changes the labels or the counter is still animating.
            long victories = panel.Field<long>("m_runWins");
            if (wins && victories <= 0) return ""; // Still waiting for the completed run's data.
            var fields = new List<string>();
            fields.Add(Text.Get("ACCESSIBILITY_REWRITE_ADVENTURE_BOSS_WINS", "Bosses defeated: {0}", panel.Field<long>("m_bossWins")));
            if (wins) fields.Add(Text.Get("ACCESSIBILITY_REWRITE_ADVENTURE_RUN_WINS", "Victories: {0}", victories));
            return SpokenText.CombineLines(fields);
        }

        // Won only with every opponent beaten (AdventureDungeonCrawlBossGraveyard.ShowRunEnd, which shows how many it was)
        private string FinishedWords()
        {
            int beaten = m_target.Field<List<long>>("m_defeatedBossIds")?.Count ?? 0;
            int all = m_target.Field<int>("m_numBossesInRun");
            string end = beaten < all ? Text.Get("ACCESSIBILITY_REWRITE_DUNGEON_RUN_OVER", "The run is over, {0} of {1} defeated", beaten, all) : Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_ADVENTURE_COMPLETE);
            return SpokenText.CombineSentences(SpokenText.CombineSentences(end, RunResults()), Words.Format(WordKey.PRESS_KEY_TO_FINISH, KeyBinding.CONFIRM));
        }

        private void FinishedKeys()
        {
            if (!KeyBinding.CONFIRM.IsPressed())
            {
                return;
            }
            if (GameUi.IsOn(m_target.m_BackButton))
            {
                GoBack();
            }
            else
            {
                Ui.Output(this, CommonWords.GLOBAL_PLEASE_WAIT); // off until the opponents have been shown
            }
        }

        // ---- Keys

        public void HandleInput()
        {
            var notifications = NotificationManager.Get();
            if (m_playRequested && ((!m_onOpponent && !m_choosing) || PlayMat.GetPlayMatState() == PlayMatState.SHOWING_BOSS_GRAVEYARD ||
                (KeyContext.Down.Any() && !KeyBinding.CONFIRM.IsPressed() &&
                 !(notifications?.IsQuotePlaying == true && KeyBinding.SKIP_NOTIFICATION.IsPressed()))))
                m_playRequested = false;
            if (notifications?.IsQuotePlaying == true)
            {
                // A voice line: Space skips it, and the screen's keys wait for it to end (they say so). What's open
                // was read when it opened, so it's read again after the line only if a key was tried during it.
                m_quotePlaying = true;
                if (KeyBinding.SKIP_NOTIFICATION.IsPressed())
                {
                    m_keyDuringQuote = true;
                    notifications.Field<Notification>("m_quote")?.clickOff?.TriggerPress();
                }
                else if (Array.Exists(s_waitingKeys, key => key.IsPressed()))
                {
                    if (!m_keyDuringQuote) Ui.Output(this, Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_WAITING_FOR_VO_HELP));
                    m_keyDuringQuote = true;
                }
                return;
            }
            if (m_quotePlaying)
            {
                m_quotePlaying = false;
                if (!m_keyDuringQuote)
                {
                    return;
                }
                m_keyDuringQuote = false;
                m_deck = null;
                if (m_onOpponent)
                {
                    DescribeOpponent();
                }
                m_read?.Invoke();
                return;
            }

            if (m_choosing && PlayMat.GetPlayMatState() != PlayMatState.SHOWING_OPTIONS)
            {
                Close(); // chosen
            }
            if (m_playRequested && PlayReady())
            {
                Play();
                return;
            }
            if (m_deck != null)
            {
                DeckKeys();
            }
            else if (m_keys != null)
            {
                m_keys();
            }
            else if (PlayMat.GetPlayMatState() == PlayMatState.SHOWING_NEXT_BOSS)
            {
                ReadOpponent();
            }
            else if (KeyBinding.BACK.IsPressed())
            {
                GoBack();
            }
        }

        public string GetHelp()
        {
            if (m_quotePlaying)
            {
                return Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_WAITING_FOR_VO_HELP);
            }
            if (m_deck != null)
            {
                return SpokenText.CombineSentences(Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_READING_DECK_HELP), Sayings.PRESS_BACK_ONCE_DONE);
            }
            return m_help?.Invoke() ?? "";
        }

        public void OnGainedFocus()
        {
            m_playRequested = false;
            if (m_read == null)
            {
                Ui.Output(this, Words.Get(WordKey.SCREEN_ADVENTURE_SCREEN_TITLE));
            }
            else if (m_deck != null)
            {
                m_deck.StartReading();
            }
            else
            {
                m_read();
            }
        }
    }
}
