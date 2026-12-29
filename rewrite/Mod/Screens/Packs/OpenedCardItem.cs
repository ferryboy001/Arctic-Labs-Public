using System.Collections.Generic;
using HearthstoneAccess.Core;
using PegasusLettuce;

namespace HearthstoneAccess
{
    class OpenedCardItem : UiItem
    {
        private readonly PackOpeningCard m_card;

        private readonly NetCache.BoosterCard m_boosterCard;
        private bool m_announced;

        internal OpenedCardItem(IUiComponent parent, PackOpeningCard card) : base(parent)
        {
            m_card = card;
        }

        internal OpenedCardItem(IUiComponent parent, NetCache.BoosterCard boosterCard) : base(parent)
        {
            m_boosterCard = boosterCard;
        }

        private bool IsRevealed => m_boosterCard != null || (m_card != null && m_card.IsRevealed());

        internal override List<string> GetLines() => IsRevealed ? GetLinesForRevealedCard() : GetLinesForHiddenCard();

        internal override IEnumerable<List<string>> GetPages()
        {
            if (!IsRevealed) return base.GetPages();
            var reward = Mercenary;
            if (reward != null && (reward.CurrencyAmount > 0 || IsPortrait(reward))) return base.GetPages();
            var def = GetEntityDef();
            return def == null ? base.GetPages() : RelatedCards.InCollection(def);
        }

        // The game shuffles the rewards and attaches one per frame. Only look up
        // this slot's component once the game has actually turned it over.
        private LettucePackComponent Mercenary => m_card != null && m_card.IsRevealed()
            ? m_card.Field<LettucePackComponent>("m_mercenaryPackComponent") : null;
        internal bool IsMercenaryReward => Mercenary != null;
        private static MercenaryArtVariationDbfRecord Art(LettucePackComponent reward) =>
            reward.HasMercenaryArtVariationId && GameDbf.MercenaryArtVariation.HasRecord(reward.MercenaryArtVariationId)
                ? GameDbf.MercenaryArtVariation.GetRecord(reward.MercenaryArtVariationId) : null;
        private static bool IsPortrait(LettucePackComponent reward) =>
            reward.MercenaryArtVariationPremium > 0 || Art(reward)?.DefaultVariation == false;

        // IsRevealed changes before the animation ends. Never let a late callback read a
        // role or a stat the player has since moved to, or reset their reading position.
        internal bool AnnounceReveal()
        {
            if (m_announced || !IsRevealed) return false;
            Output(GetLine(0));
            m_announced = true;
            return true;
        }

        private List<string> GetLinesForRevealedCard()
        {
            var ret = new List<string>();
            var entityDef = GetEntityDef();
            var reward = Mercenary;
            if (reward != null)
            {
                string name = entityDef?.GetName();
                if (string.IsNullOrEmpty(name)) name = MercenariesWords.NameOf(reward.MercenaryId);
                // All three rewards share the base mercenary's entity. Only a recruited
                // mercenary has card details. A coin stack takes priority over any art.
                if (reward.CurrencyAmount > 0)
                {
                    ret.Add(MercenariesWords.Coins((int)reward.CurrencyAmount, name));
                    return ret;
                }
                if (IsPortrait(reward))
                {
                    string artId = reward.HasMercenaryArtVariationId ? Art(reward)?.CardRecord?.NoteMiniGuid : entityDef?.GetCardId();
                    string portrait = MercenariesCollectionScreen.PortraitLine(reward.MercenaryId, artId, (TAG_PREMIUM)reward.MercenaryArtVariationPremium);
                    ret.Add(string.IsNullOrEmpty(portrait) ? name : name + ", " + portrait);
                    return ret;
                }
                ret.Add(Text.Get("ACCESSIBILITY_REWRITE_REWARD_MERCENARY", "Mercenary: {0}", name));
                if (entityDef == null) return ret;
            }
            if (entityDef == null) return GetLinesForHiddenCard();
            var premium = GetPremium();
            var roleName = MercenariesWords.GetRoleName(entityDef.GetMercenaryRole());
            if (reward != null || !string.IsNullOrEmpty(roleName))
            {
                // A mercenary says its role where the class goes, and no mana cost: it has neither
                var lines = CardWords.GetLinesForNormalEntityDef(entityDef, premium, string.IsNullOrEmpty(roleName) ? null : roleName);
                if (reward != null) lines.RemoveAt(0);
                lines.Remove(CardWords.GetCardCost(entityDef.GetCost()));
                ret.AddRange(lines);
            }
            else
            {
                ret.AddRange(CardWords.GetLinesForNormalEntityDef(entityDef, premium, PackOpeningCardClassName(entityDef)));
            }

            if (reward == null && m_card != null && IsNew())
            {
                ret.Add(CommonWords.COLLECTION_CARD_NEW);
            }

            return ret;
        }

        private List<string> GetLinesForHiddenCard()
        {
            // The glow gives away only rarity. Keep the card and any related pages hidden.
            string card = Words.Get(WordKey.UI_REWARD_TYPE_ONE_CARD);
            var rarity = GetEntityDef()?.GetRarity() ?? TAG_RARITY.INVALID;
            if (rarity >= TAG_RARITY.RARE)
            {
                card = Text.Get("ACCESSIBILITY_REWRITE_PACK_RARITY_GLOW", "{0}, {1} glow", card, GameStrings.GetRarityText(rarity));
            }
            return new List<string> { card };
        }

        private EntityDef GetEntityDef()
        {
            if (m_card != null) return m_card.GetEntityDef();
            var cardId = m_boosterCard?.Def?.Name;
            return string.IsNullOrEmpty(cardId) ? null : DefLoader.Get()?.GetEntityDef(cardId);
        }

        private TAG_PREMIUM GetPremium()
        {
            return m_card != null ? m_card.GetPremium() : m_boosterCard.Def.Premium;
        }

        public PackOpeningCard GetPackOpeningCard()
        {
            return m_card;
        }

        // PackOpeningCard.GetClassName
        private static string PackOpeningCardClassName(EntityDef entityDef)
        {
            TAG_CLASS @class = entityDef.GetClass();
            if (entityDef.IsMultiClass())
            {
                return MenuGameExtensions.GetFamilyClassNames(entityDef);
            }
            if (@class == TAG_CLASS.NEUTRAL)
            {
                return GameStrings.Get("GLUE_PACK_OPENING_ALL_CLASSES");
            }
            return GameStrings.GetClassName(@class);
        }

        // Never seen before, and this is the only copy
        private bool IsNew()
        {
            var entityDef = GetEntityDef();
            var card = entityDef != null ? CardVariants.GetCard(entityDef.GetCardId(), m_card.Field<TAG_PREMIUM>("m_premium")) : null;
            return card != null && card.SeenCount < 1 && card.OwnedCount < 2;
        }
    }
}
