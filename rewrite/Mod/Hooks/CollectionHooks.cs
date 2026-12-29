using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HearthstoneAccess.Core;
using static HearthstoneAccess.Hooks;

namespace HearthstoneAccess
{
    // The collection (Screens/Collection), packs, the friends list, the shop and the season's end, driven by the cm-*,
    // pack-*, fl-*, shop-* and season-* hooks. They're optional: one a game update breaks only loses that action, and
    // the rest of the menus keep working. What happens inside the game's coroutines is detected each frame (Frame).
    internal static class CollectionHooks
    {
        private static CollectionScreen CM => CollectionScreen.Get();

        private static CollectionUtils.ViewMode s_viewModeBefore;
        private static bool s_craftAnimating;
        private static bool s_craftAnimIsCreate;
        private static bool s_autoAdding;

        internal static void Register()
        {
            After("cm-opened", (i, a, r) =>
            {
                CM.OnCollectionManagerOpened();
                // BaconCollectionDisplay.WaitUntilReady (a coroutine) ends with OnCollectibleDisplayReady (Frame)
                s_baconDisplay = i as BaconCollectionDisplay;
            });
            After("cm-closed-display", (i, a, r) =>
            {
                s_baconDisplay = null;
                CM.OnCollectionManagerClosed();
            });
            Before("cm-closed-scene", (i, a) => CM.OnCollectionManagerClosed());
            Before("cm-view-mode", (i, a) => s_viewModeBefore = (i as CollectibleDisplay)?.GetViewMode() ?? CollectionUtils.ViewMode.CARDS);
            After("cm-view-mode", (i, a, r) => CM.OnChangeViewMode(s_viewModeBefore, (CollectionUtils.ViewMode)a[0]));
            After("cm-sideboard-closed", (i, a, r) => CM.OnSideboardOpenedOrClosed());
            After("cm-sideboard-opened", (i, a, r) => CM.OnSideboardOpenedOrClosed());
            Before("cm-brawl-edit", (i, a) => CM.PrepareToEditDeck());
            After("cm-brawl-exit", (i, a, r) => CM.OnDoneEditingDeck());
            After("cm-hero-pickers", (i, a, r) =>
            {
                if (i is CollectionHeroPickerButtons pickers)
                {
                    CM.OnBrowsingHeroSkinClasses(pickers);
                }
            });
            After("cm-fav-hero", (i, a, r) => CM.OnFavoriteHeroSkinChanged((bool)a[3]));
            After("cm-fav-cardback", (i, a, r) => CM.OnFavoriteCardBackChanged((bool)a[1]));
            After("cm-start-editing", (i, a, r) =>
            {
                bool isNewDeck = a[1] is bool b && b;
                if (CM.m_willEditDeck)
                {
                    CM.OnStartEditingDeck(isNewDeck);
                }
            });
            Before("cm-done-editing", (i, a) => CM.OnDoneEditingDeck());
            After("cm-page", (i, a, r) => OnPageChanged(i, a[0]));
            After("cm-display-ready", (i, a, r) => CM.OnCollectibleDisplayReady());
            After("cm-bacon-page", (i, a, r) => OnPageChanged(i, a[0]));
            After("cm-bacon-no-matches", (i, a, r) =>
            {
                if (a[0] is bool show && show)
                {
                    CM.OnShowNoMatchesFound(MenuData.NothingFound(null, false));
                }
            });
            // In Battlegrounds the game says which one changed, not how: by then it's among the favorites or it isn't.
            // For a strike that was taken away it names none (NetCache).
            After("cm-bacon-fav-hero", (i, a, r) => CM.OnFavoriteHeroSkinChanged(
                NetCache.Get().GetNetObject<NetCache.NetCacheBattlegroundsHeroSkins>()?.BattlegroundsFavoriteHeroSkins.TryGetValue((int)a[0], out var skins) == true && skins.Contains((int)a[1])));
            After("cm-bacon-fav-guide", (i, a, r) => CM.OnFavoriteBattlegroundsGuideSkinChanged(
                a[0] is Hearthstone.BattlegroundsGuideSkinId guide && CollectionManager.Get().IsFavoriteBattlegroundsGuideSkin(guide)));
            After("cm-bacon-fav-finisher", (i, a, r) => CM.OnFavoriteBattlegroundsFinisherChanged(a[0] != null));
            After("cm-bacon-fav-board", (i, a, r) => CM.OnFavoriteBattlegroundsBoardChanged(
                a[0] is Hearthstone.BattlegroundsBoardSkinId board && CollectionManager.Get().IsFavoriteBattlegroundsBoardSkin(board)));
            // At the end of ShowDeck, only for a new deck without the template page (an existing
            // deck's menu comes from OnStartEditingDeck; calling it here too said the deck name and menu twice)
            After("cm-show-deck", (i, a, r) =>
            {
                if (a[1] is bool isNewDeck && isNewDeck && a[2] is bool showTemplate && !showTemplate
                    && CollectionManager.Get()?.GetDeck((long)a[0]) != null)
                {
                    CM.OnEditDeckScreen();
                }
            });
            After("cm-clipboard", (i, a, r) => CM.OnCreateDeckFromClipboard());
            After("cm-rename-spinner", (i, a, r) => CM.OnFinishRenamingDeck(null, forceReread: true));
            After("cm-no-matches", (i, a, r) =>
            {
                if (a[0] is bool show && show)
                {
                    CM.OnShowNoMatchesFound(MenuData.NothingFound(a[1] as CollectionManager.FindCardsResult, a[2] is bool hints && hints));
                }
            });
            // Said before the game applies the search, so the words come before the results
            Before("cm-search", (i, a) => Ui.Output(CM, a[0] as string));
            After("cm-coin-request", (i, a, r) => CM.WaitingForServerResponse());
            After("cm-coin-changed", (i, a, r) => CM.OnFavoriteCoinChanged((bool)a[1]));
            After("coin-preview", (i, a, r) => CoinPreviewPopup.Get().OnShown(i as Hearthstone.Progression.CoinPreview, a[0] as Hearthstone.DataModels.CardDataModel, (int)a[1]));
            After("coin-preview-hidden", (i, a, r) => CoinPreviewPopup.Get().OnHidden());
            After("cm-craft-enter", (i, a, r) =>
            {
                var actor = i.Field<Actor>("m_collectionCardActor");
                if (actor != null)
                {
                    CM.OnEnterCraftMode(actor.GetEntityDef(), actor.GetPremium(), i.Field<CraftingUI>("m_craftingUI"));
                }
            });
            After("cm-craft-cancel", (i, a, r) =>
            {
                // False closes only the upgrade picker. The card stays open.
                if (!(r is false)) CM.OnCancelCraftMode();
            });
            After("cm-golden-open", (i, a, r) => GoldenChoice.Show(i as UpgradeToGoldenPopup));
            After("cm-golden-close", (i, a, r) => GoldenChoice.Hide(i as UpgradeToGoldenPopup));
            After("cm-upgraded", (i, a, r) => CM.OnCardUpgraded());
            After("cm-disenchanted", (i, a, r) => CM.OnCardDisenchanted());
            After("cm-created", (i, a, r) => CM.OnCardCreated());
            foreach (var id in new[] { "cm-refused-generic", "cm-refused-permission", "cm-refused-soulbound", "cm-refused-count", "cm-refused-event", "cm-refused-unknown", "cm-refused-price" })
            {
                After(id, (i, a, r) => CM.OnCraftRefused());
            }
            After("cm-tray-shown", (i, a, r) => CM.OnCraftingTrayOpened());
            After("cm-tray-hidden", (i, a, r) => CM.OnCraftingTrayClosed());
            // CraftingUI.DoDisenchantAnims / DoCreateAnims are coroutines: started here, finished when the crafting
            // screen stops animating (Frame)
            Before("cm-disenchant-anim", (i, a) =>
            {
                CM.OnDisenchantAnimStarted();
                s_craftAnimating = true;
                s_craftAnimIsCreate = false;
                s_craftUI = i as CraftingUI;
            });
            Before("cm-create-anim", (i, a) =>
            {
                CM.OnCreateAnimStarted();
                s_craftAnimating = true;
                s_craftAnimIsCreate = true;
                s_craftUI = i as CraftingUI;
            });
            Action<object, object[], object> deleteCancelled = (i, a, r) =>
            {
                if (a[0] is AlertPopup.Response response && response == AlertPopup.Response.CANCEL)
                {
                    CM.OnDeleteDeckCanceled();
                }
            };
            After("cm-delete-cancel-options", deleteCancelled);
            After("cm-delete-cancel-box", deleteCancelled);
            After("cm-template", (i, a, r) => CM.OnEditDeckScreen());
            After("cm-rename", (i, a, r) => CM.OnFinishRenamingDeck(a[0] as string));
            Before("cm-new-deck", (i, a) => CM.PrepareToEditDeck());
            After("cm-deeplink", (i, a, r) => CM.OpenFromDeeplink());
            After("cm-disenchant-cancel", (i, a, r) =>
            {
                if (a[0] is AlertPopup.Response response && response == AlertPopup.Response.CANCEL)
                {
                    CM.OnCancelDisenchantPopup();
                }
            });
            foreach (var id in new[] { "cm-fav-wait-hero", "cm-fav-wait-bacon-hero", "cm-fav-wait-bacon-guide", "cm-fav-wait-finisher", "cm-fav-wait-board", "cm-fav-wait-cardback" })
            {
                After(id, (i, a, r) => CM.WaitingForServerResponse());
            }
            // Shown, it's read; hidden, the collection gets the keys back. A hide that the game ignored (the tray still
            // sliding in) changes nothing.
            After("cm-filter-shown", (i, a, r) =>
            {
                if (i is SetFilterTray tray && a[0] is bool show && (show || !tray.IsShown()))
                {
                    SetFilterPopup.Get().Attach(tray).Read();
                }
            });
            After("cm-mass-shown", (i, a, r) =>
            {
                if (i is MassDisenchant mass)
                {
                    MassDisenchantPopup.Get().Attach(mass).ReadScreen();
                }
            });
            Before("cm-mass-hidden", (i, a) => MassDisenchantPopup.Get().HideThis());
            Before("cm-mass-destroyed", (i, a) => MassDisenchantPopup.Get().HideThis());
            // MassDisenchant.DoDisenchantAnims is a coroutine: said at its start, and at its end (closes the mass
            // disenchant screen, says it's done, back to crafting)
            DetailHooks.WrapCoroutine("cm-mass-anim", typeof(MassDisenchant), "DoDisenchantAnims", null,
                (i, a) =>
                {
                    MassDisenchantPopup.Get().OnAnimStarted();
                    Guard("mass disenchant started", CM.OnMassDisenchantAnimStarted);
                },
                (i, a) => MassDisenchantDone(),
                (i, a) => Guard("mass disenchant started", CM.OnMassDisenchantAnimStarted));
        }

        // The end of the mass disenchant animation: waits (up to 5 seconds) for the collection's pages to stop turning,
        // since the game ignores the mass disenchant button while they turn, then the screen closes
        private static IEnumerator MassDisenchantDone()
        {
            float until = UnityEngine.Time.realtimeSinceStartup + 5f;
            while (UnityEngine.Time.realtimeSinceStartup < until)
            {
                bool turning = false;
                try
                {
                    turning = CollectionManager.Get()?.GetCollectibleDisplay()?.GetPageManager()?.ArePagesTurning() ?? false;
                }
                catch (Exception)
                {
                }
                if (!turning)
                {
                    break;
                }
                yield return null;
            }
            Guard("mass disenchant done", CM.OnMassDisenchantAnimDone);
        }

        // Opening many packs, the highlights come once the game's burst animation is over
        // (PackOpeningDirector.DoMassPackOpeningInitialAnimations waits for its PlayMaker to reach "Play Looping FX"),
        // and that animation can stall. If the highlights haven't come 8 seconds after the burst should have started,
        // the log says where the burst stands, for a bug report. Nothing is said or changed.
        private static int s_massReveals;
        private static PackOpeningDirector s_watchedOpening;
        // The opening whose highlights have come. They can come before the burst's spell says it's finished.
        private static PackOpeningDirector s_revealedOpening;

        private static IEnumerator WatchMassOpening(PackOpeningDirector director, int revealsBefore)
        {
            var start = UnityEngine.Time.realtimeSinceStartup;
            while (UnityEngine.Time.realtimeSinceStartup - start < 8f)
            {
                if (director == null || s_massReveals != revealsBefore)
                {
                    yield break;
                }
                yield return null;
            }
            Guard("mass opening check", () => ModLog.Info("pack opening: no highlights 8 seconds after the packs burst open; " + DescribeBurst(director)));
        }

        private static string DescribeBurst(PackOpeningDirector director)
        {
            var text = new System.Text.StringBuilder();
            text.Append($"{director.NumPacksOpened} packs, burst started {director.Field<bool>("m_massPackOpeningExplosionPlayed")}");
            var fsm = director.Field<MassPackOpeningHighlights>("m_massPackOpeningHighlights")?.Field<PlayMakerFSM>("m_explosionAnimationPlayMaker");
            if (fsm == null)
            {
                return text.Append(", no burst animation").ToString();
            }
            text.Append($", burst animation {fsm.gameObject.name} at '{fsm.ActiveStateName}'");
            var states = new List<string>();
            foreach (var state in fsm.FsmStates)
            {
                states.Add(state.Name);
            }
            text.Append(", its states ").Append(string.Join("|", states));
            text.Append(director.Field<object>("m_highlightCardsWidget") != null ? ", highlight cards made" : ", no highlight cards");
            return text.ToString();
        }

        // Pack opening (Screens/Packs)
        internal static void RegisterPacks()
        {
            After("pack-ui-events", (i, a, r) =>
            {
                if (i is PackOpening packs)
                {
                    PackOpeningScreen.Get().Attach(packs).OnOpened();
                }
            });
            After("pack-director-finished", (i, a, r) =>
            {
                if (i is PackOpening packs)
                {
                    Ui.DropUI(OpenedPackPopup.Get());
                    PackOpeningScreen.Get().Attach(packs).ReadChoosePack();
                }
            });
            // The hint over unopened packs is only visual: not shown
            Hooks.Prefix("pack-hint", (i, a) => Ui.IsAccessibilityEnabled());
            Before("pack-finish", (i, a) => Ui.HideUI(OpenedPackPopup.Get()));
            After("pack-spell-finished", (i, a, r) =>
            {
                // The cards are read here only for a single pack: opening many at once, OnSpellFinished starts the
                // highlights animation instead, and they're read when ready (pack-mass-reveal)
                if (i is PackOpeningDirector director && !director.Field<bool>("m_useCatchupPackOpeningFlow")
                    && !(director.Field<bool>("m_useMassPackOpeningFlow") && director.Field<object>("m_massPackOpeningHighlights") != null))
                {
                    OpenedPackPopup.Get().Attach(director).ReadCards();
                }
                else if (i is PackOpeningDirector mass && mass.Field<bool>("m_useMassPackOpeningFlow") && s_watchedOpening != mass && s_revealedOpening != mass)
                {
                    s_watchedOpening = mass;
                    mass.StartCoroutine(WatchMassOpening(mass, s_massReveals));
                }
            });
            After("pack-done-shown", (i, a, r) =>
            {
                if (i is PackOpeningDirector director)
                {
                    OpenedPackPopup.Get().Attach(director).OnDoneShown();
                }
            });
            After("pack-card-revealed", (i, a, r) =>
            {
                // Read the moment it's turned over
                if (i is PackOpeningDirector revealing && a[0] is PackOpeningCard revealed)
                {
                    OpenedPackPopup.Get().Attach(revealing).OnTurnedOver(revealed);
                }
                if (i is PackOpeningDirector director && director.Field<int>("m_cardsPendingReveal") <= 0 && director.Field<bool>("m_useMassPackOpeningFlow"))
                {
                    var highlights = director.Field<object>("m_massPackOpeningHighlights");
                    var hidden = director.Field<global::Game.PackOpening.MassPackOpeningHiddenCards>("m_massPackOpeningHiddenCards");
                    if (highlights != null && hidden != null && hidden.AreAllCardsRevealed())
                    {
                        Ui.Output(OpenedPackPopup.Get().Attach(director), Words.Format(WordKey.PRESS_KEY_TO_CONTINUE, KeyBinding.CONFIRM));
                    }
                }
            });
            // PackOpeningDirector.NewHighlightsReadyImpl (a coroutine) ends by enabling the mass-opening reveal:
            // then the cards are read
            After("pack-mass-reveal", (i, a, r) =>
            {
                if (i is global::Game.PackOpening.MassPackOpeningHiddenCards hidden)
                {
                    s_massReveals++;
                    var director = PackOpening.Get()?.Field<PackOpeningDirector>("m_director");
                    if (director != null && director.Field<global::Game.PackOpening.MassPackOpeningHiddenCards>("m_massPackOpeningHiddenCards") == hidden)
                    {
                        s_revealedOpening = director;
                        OpenedPackPopup.Get().Attach(director).ReadCards();
                    }
                }
            });
        }

        // The friends list (Screens/Social)
        internal static void RegisterFriends()
        {
            After("fl-start", (i, a, r) => FriendsPopup.Get().Open(i as FriendListFrame));
            Before("fl-destroy", (i, a) => Ui.HideUI(FriendsPopup.Get()));
            // Adding a friend: the box for their name, and every way it closes
            After("fl-add-friend", (i, a, r) =>
            {
                Ui.AllowTextInput();
                AddFriendPopup.Get().ReadFrame();
            });
            Before("fl-close-add", (i, a) =>
            {
                if (i is FriendListFrame frame && frame.ShowingAddFriendFrame)
                {
                    Ui.HideUI(AddFriendPopup.Get());
                    FriendsPopup.Get().OnAddFriendClosed(frame);
                }
            });
            // Only when something changed: the change list says so
            After("fl-friends-changed", (i, a, r) =>
            {
                if (i is FriendListFrame frame && a[0] is BnetFriendChangelist changes)
                {
                    bool requestsChanged = Count(changes.GetAddedReceivedInvites()) + Count(changes.GetRemovedReceivedInvites()) > 0;
                    bool friendsChanged = Count(changes.GetAddedFriends()) + Count(changes.GetRemovedFriends()) > 0;
                    FriendsPopup.Get().OnFriendsChanged(frame, requestsChanged, friendsChanged);
                }
            });
            // First: the game then clears m_removeFriendPopup
            Before("fl-remove-response", (i, a) =>
            {
                if (i is FriendListFrame frame && a[0] is AlertPopup.Response response && response == AlertPopup.Response.CANCEL)
                {
                    DialogPopup.OnHide(frame.Field<DialogBase>("m_removeFriendPopup"));
                    FriendsPopup.Get().OnRemovingCanceled(frame);
                }
            });
            // Recruit A Friend (RecruitFriendPopup): the frame, and the link and the info over it
            After("raf-shown", (i, a, r) =>
            {
                if (i is RAFFrame frame && frame.IsShown())
                {
                    RecruitFriendPopup.Get().OnShown(frame);
                }
            });
            Before("raf-hidden", (i, a) => RecruitFriendPopup.Get().OnHidden(i as RAFFrame));
            After("raf-link-shown", (i, a, r) => RecruitFriendPopup.Get().OnLinkShown(i as RAFLinkFrame));
            After("raf-info-shown", (i, a, r) => RecruitFriendPopup.Get().OnInfoShown(i as RAFInfo));
            After("raf-link-hidden", (i, a, r) => RecruitFriendPopup.Get().OnPartHidden());
            After("raf-info-hidden", (i, a, r) => RecruitFriendPopup.Get().OnPartHidden());
        }

        private static int Count(System.Collections.ICollection list) => list?.Count ?? 0;

        // The shop (Screens/Shop). Purchase safety: only products priced in gold, Runestones or Arcane Orbs are listed,
        // and a purchase only starts when the balance covers it.
        internal static void RegisterShop()
        {
            After("shop-open", (i, a, r) =>
            {
                if (i is Shop shop && shop.IsOpen() && !Shop.DontFullyOpenShop)
                {
                    shop.StartCoroutine(ShopPopup.Get().Attach(shop).OnShopOpened());
                }
            });
            After("shop-page-opened", (i, a, r) =>
            {
                ShopPopup.Get().m_productPageOpened = true;
                if (a[0] is ChainOfferPage chain) ChainMenu.Open(chain);
            });
            After("shop-chain-close", (i, a, r) => ChainMenu.Closed(i as ChainOfferPage));
            After("shop-reward-list", (i, a, r) => ShopRewardChoice.Show(i as RewardListChooseOneItemPopup));
            Before("shop-reward-close", (i, a) => ShopRewardChoice.Hide(i as RewardListChooseOneItemPopup));
            Before("shop-reward-destroy", (i, a) => ShopRewardChoice.Hide(i as RewardListChooseOneItemPopup));
            After("shop-tab-changed", (i, a, r) =>
            {
                if (i is Shop shop)
                {
                    shop.StartCoroutine(ShopPopup.Get().Attach(shop).OnTabChanged((int)a[0], (int)a[1]));
                }
            });
            After("shop-container-open", (i, a, r) => ProductPopup.For(i as ProductPageContainer)?.OnOpenProductPage());
            Before("shop-container-close", (i, a) =>
            {
                bool regenerate = ProductPopup.s_regenerateOnClose;
                ProductPopup.s_regenerateOnClose = false;
                ProductPopup.For(i as ProductPageContainer)?.HideThis(regenerate);
            });
            Before("shop-container-destroy", (i, a) => ProductPopup.For(i as ProductPageContainer)?.HideThis());
            After("shop-container-shop-closed", (i, a, r) => ProductPopup.For(i as ProductPageContainer)?.HideThis());
            After("shop-page-ready", (i, a, r) => ProductPopup.For(i as ProductPageContainer)?.ReadProductPage());
            After("shop-quantity", (i, a, r) => ShopProductPage.For(i as ProductPage)?.ReadMenuAgain());
            After("shop-quantity-cancel", (i, a, r) => ShopProductPage.For(Shop.Get()?.ProductPageController?.CurrentProductPage)?.ReadMenuAgain());
            After("shop-quantity-shown", (i, a, r) =>
            {
                Ui.AllowTextInput();
                Ui.Output(null, GameStrings.Format("GLUE_STORE_PACK_QUANTITY_BODY", i.Field<int>("m_currentMaxQuantity")));
            });
            // What was typed in its box is said
            After("shop-quantity-typed", (i, a, r) => Ui.Output(null, a[0] as string));
            Before("shop-auth-transaction", (i, a) =>
            {
                if (i is StorePurchaseAuth auth && a[1] is bool free)
                {
                    PurchasePopup.Get().Attach(auth).OnTransaction(free);
                }
            });
            After("shop-auth-shown", (i, a, r) =>
            {
                if (i is StorePurchaseAuth auth)
                {
                    PurchasePopup.Get().Attach(auth).ReadPopup();
                }
            });
            Before("shop-auth-hidden", (i, a) =>
            {
                if (i is StorePurchaseAuth auth)
                {
                    PurchasePopup.Get().Attach(auth).HideThis();
                }
            });
            After("shop-auth-success", (i, a, r) =>
            {
                if (i is StorePurchaseAuth auth)
                {
                    PurchasePopup.Get().Attach(auth).ReadPurchaseSuccess();
                }
            });
            After("shop-auth-failure", (i, a, r) =>
            {
                if (i is StorePurchaseAuth auth)
                {
                    PurchasePopup.Get().Attach(auth).ReadPurchaseFailure(a[1] as string);
                }
            });
        }

        // SeasonEndDialog: read as it moves to each page
        internal static void RegisterSeasonEnd()
        {
            foreach (var id in new[] { "season-star", "season-reduced", "season-chest-reminder", "season-cardback-reminder", "season-welcome" })
            {
                After(id, (i, a, r) => DialogPopup.OnShown(i as DialogBase));
            }
            // MedalAnimationFinished: only the reward chest page is read here; the other pages it moves to are read
            // by their own hooks above, so it's read only when the page changed and hasn't been read
            After("season-medal-done", (i, a, r) => DialogPopup.Do<SeasonEndReader>(i as DialogBase, season =>
            {
                if (season.Page != season.LastReadPage)
                {
                    season.Read();
                }
            }));
        }

        // The season popup's first page is shown from a coroutine (ShowWhenReady): read once it's shown
        internal static void WatchSeasonEnd()
        {
            var dialog = DialogManager.Get()?.Field<DialogBase>("m_currentDialog") as SeasonEndDialog;
            if (dialog == null || !dialog.IsShown())
            {
                return;
            }
            // The first page is read as the dialog appears (the end of ShowWhenReady), "Rank earned" included: its OK
            // button is what moves on to the medal animation, so a page that isn't read leaves Enter doing nothing and
            // the dialog blocking the menus
            DialogPopup.Do<SeasonEndReader>(dialog, season =>
            {
                if (season.LastReadPage == null)
                {
                    ModLog.Info($"season end dialog shown, page {season.Page}");
                    season.Read();
                }
            });
        }

        private static readonly MethodInfo s_onPageChanged = typeof(CollectionScreen).GetMethod("OnPageChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        // CollectionManagerDisplay.CollectionPageContentsChanged<TCollectible>: the page's cards, once their actors
        // exist
        private static void OnPageChanged(object display, object collectibles)
        {
            if (!(collectibles is ICollection collection) || collection.Count == 0 || s_onPageChanged == null)
            {
                return;
            }
            Type element = null;
            foreach (var iface in collectibles.GetType().GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(ICollection<>))
                {
                    element = iface.GetGenericArguments()[0];
                    break;
                }
            }
            if (element == null)
            {
                return;
            }
            var pageManager = display.Field<CollectiblePageManager>("m_pageManager");
            var actors = display.Field<List<CollectionCardActors>>("m_cardActors");
            s_onPageChanged.MakeGenericMethod(element).Invoke(CM, new object[] { pageManager.CurrentPageNum, collectibles, actors });
        }

        private static CraftingUI s_craftUI;
        private static bool s_craftAnimSeen;

        private static BaconCollectionDisplay s_baconDisplay;

        // Every frame: the ends of coroutines with nothing to hook there
        internal static void Frame()
        {
            // The Battlegrounds collection is ready to read at the end of WaitUntilReady
            if (!ReferenceEquals(s_baconDisplay, null))
            {
                if (s_baconDisplay == null)
                {
                    s_baconDisplay = null;
                }
                else if (s_baconDisplay.IsReady())
                {
                    s_baconDisplay = null;
                    Guard("battlegrounds collection ready", CM.OnCollectibleDisplayReady);
                }
            }
            bool animating = s_craftUI != null && s_craftUI.Field<bool>("m_isAnimating");
            if (s_craftAnimating && animating)
            {
                s_craftAnimSeen = true;
            }
            if (s_craftAnimating && s_craftAnimSeen && !animating)
            {
                s_craftAnimating = false;
                s_craftAnimSeen = false;
                Guard("craft anim done", () =>
                {
                    if (s_craftAnimIsCreate)
                    {
                        CM.OnCreateAnimDone();
                    }
                    else
                    {
                        CM.OnDisenchantAnimDone();
                    }
                });
            }
            // CollectionDeckTray.AutoAddCardsWithTiming (a coroutine) ends with OnFinishAutoAddCardsWithTiming
            var tray = CollectionDeckTray.Get();
            bool adding = tray != null && tray.Field<bool>("m_isAutoAddingCardsWithTiming");
            if (s_autoAdding && !adding)
            {
                Guard("auto add done", CM.OnFinishAutoAddCardsWithTiming);
            }
            s_autoAdding = adding;
        }
    }
}
