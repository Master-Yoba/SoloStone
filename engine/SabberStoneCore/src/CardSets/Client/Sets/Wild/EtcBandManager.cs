using System;
using System.Linq;
using SabberStoneCore.Actions;
using SabberStoneCore.Enchants;
using SabberStoneCore.Identity;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks;
using SabberStoneCore.Tasks.SimpleTasks;

namespace SabberStoneCore.CardSets.Client.Sets.Wild
{
    /// <summary>ETC_080 E.T.C., Band Manager: Battlecry Discover from controller's 3-card sideboard band.</summary>
    internal static class EtcBandManager
    {
        internal static void Apply(Action<int, string, Action<Card>> register) =>
            register(90749, DeckbuildingRules.EtcBandManager, Configure);

        private static void Configure(Card card)
        {
            card.Implemented = true;
            card.ExcludeFromLegacyRandomPools = true;
            card.Power = new Power
            {
                PowerTask = new DecisionBattlecryTask("wild/ETC_080/v1",
                    new DiscoverThenContinueTask(BandOffers, markDiscover: true),
                    new CustomTask(ReceiveBandPick))
            };
        }

        private static Card[] BandOffers(Game g, Controller c, IEntity s, TaskStack stack) =>
            DeckbuildingRules.Remaining(c, DeckbuildingRules.EtcBandManager)
                .Select(p => p.Card).Distinct(CardIdentity.Comparer).ToArray();

        private static void ReceiveBandPick(Game g, Controller c, IEntity s, IPlayable t, TaskStack stack) =>
            DeckbuildingRules.ReceiveFromSideboard(c, DeckbuildingRules.EtcBandManager, stack.Playables.FirstOrDefault());
    }
}
