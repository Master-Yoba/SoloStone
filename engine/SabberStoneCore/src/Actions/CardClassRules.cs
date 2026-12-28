using System;
using System.Collections.Generic;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;

namespace SabberStoneCore.Actions
{
    /// <summary>Printed deck membership, including modern class masks, historical faction groups, and Tourists.</summary>
    public static class CardClassRules
    {
        internal const GameTag NonRogueHandEntries = (GameTag)32703;
        public const GameTag TouristTag = (GameTag)3228;
        public const int TouristCardSet = 1905;

        public static bool IsInternalTag(GameTag tag) => tag == NonRogueHandEntries;

        public static CardClass TouristClass(Card card)
        {
            if (card == null) return CardClass.INVALID;
            int visited = card[TouristTag];
            return visited > 0 ? (CardClass)visited : CardClass.INVALID;
        }

        public static bool IsTourist(Card card) => TouristClass(card) != CardClass.INVALID;

        /// <summary>Validates at most one Tourist per deck and returns its visited class when it belongs to <paramref name="heroClass"/>.</summary>
        public static CardClass ResolveTouristClass(IEnumerable<Card> cards, CardClass heroClass)
        {
            if (cards == null) return CardClass.INVALID;
            Card tourist = null;
            foreach (Card card in cards)
            {
                if (!IsTourist(card)) continue;
                if (tourist != null)
                    throw new InvalidOperationException("A deck may contain at most one Tourist card.");
                tourist = card;
            }
            return tourist != null && IsAllowedInDeck(tourist, heroClass) ? TouristClass(tourist) : CardClass.INVALID;
        }

        internal static int CountNonRogueHandEntries(Controller controller) => controller[NonRogueHandEntries];

        internal static void RecordHandEntry(IPlayable card)
        {
            if (IsFromAnotherClass(card.Card, CardClass.ROGUE))
                card.Controller[NonRogueHandEntries]++;
        }

        internal static void HideHandEntryCount(Controller controller) => controller.NativeTags.Remove(NonRogueHandEntries);

        internal static bool IsFromAnotherClass(Card card, CardClass heroClass) =>
            card.Class != CardClass.INVALID && !IsAllowedInDeck(card, heroClass);

        /// <summary>True when <paramref name="card"/> belongs to <paramref name="heroClass"/> (single-class or multi-class), never Neutral.</summary>
        public static bool IsClassCard(Card card, CardClass heroClass) =>
            card != null && heroClass != CardClass.NEUTRAL && heroClass != CardClass.INVALID
            && (card.Class != CardClass.NEUTRAL || card[GameTag.MULTIPLE_CLASSES] != 0 || card.MultiClassGroup != 0)
            && IsAllowedInDeck(card, heroClass);

        public static bool IsAllowedInDeck(Card card, CardClass heroClass, CardClass touristClass)
        {
            if (IsAllowedInDeck(card, heroClass)) return true;
            return card != null && touristClass != CardClass.INVALID && touristClass != CardClass.NEUTRAL
                && (int)card.Set == TouristCardSet && !IsTourist(card) && IsClassCard(card, touristClass);
        }

        public static bool IsAllowedInDeck(Card card, CardClass heroClass)
        {
            if (card == null) return false;
            int mask = card[GameTag.MULTIPLE_CLASSES];
            int value = (int)heroClass;
            if (mask != 0) return value > 0 && value <= 32 && (mask & (1 << (value - 1))) != 0;
            switch ((MultiClassGroup)card.MultiClassGroup)
            {
                case MultiClassGroup.GRIMY_GOONS:
                    return heroClass == CardClass.HUNTER || heroClass == CardClass.PALADIN || heroClass == CardClass.WARRIOR;
                case MultiClassGroup.JADE_LOTUS:
                    return heroClass == CardClass.DRUID || heroClass == CardClass.ROGUE || heroClass == CardClass.SHAMAN;
                case MultiClassGroup.KABAL:
                    return heroClass == CardClass.MAGE || heroClass == CardClass.PRIEST || heroClass == CardClass.WARLOCK;
                default: return card.Class == heroClass || card.Class == CardClass.NEUTRAL;
            }
        }
    }
}
