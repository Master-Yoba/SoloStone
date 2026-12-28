using System;
using SabberStoneCore.Actions;
using SabberStoneCore.Auras;
using SabberStoneCore.Enchants;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.SimpleTasks;
using SabberStoneCore.Triggers;

namespace SabberStoneCore.CardSets.Client.Sets.Wild
{
    /// <summary>TOY_330 Zilliax Deluxe 3000, its 8 functional modules, 8 cosmetic modules, and module enchantments.</summary>
    internal static class ZilliaxDeluxe3000
    {
        internal static void Apply(Action<int, string, Action<Card>> register)
        {
            void Register(int dbfId, string id, Action<Card> configure = null) =>
                register(dbfId, id, card =>
                {
                    card.Implemented = true;
                    card.ExcludeFromLegacyRandomPools = true;
                    configure?.Invoke(card);
                });

            // Base customizable collectible card and 8 cosmetic portrait variants.
            Register(102983, DeckbuildingRules.Zilliax);
            Register(110440, "TOY_330t5");
            Register(110441, "TOY_330t6");
            Register(110442, "TOY_330t7");
            Register(110443, "TOY_330t8");
            Register(110444, "TOY_330t9");
            Register(110445, "TOY_330t10");
            Register(110446, "TOY_330t11");
            Register(112530, "TOY_330t12");

            // TOY_330t92 Recursive Module (1m 1/1): Deathrattle: Shuffle this into your deck.
            Register(104944, "TOY_330t92", card => card.Power = new Power
            {
                DeathrattleTask = new CopyTask(EntityType.SOURCE, Zone.DECK)
            });

            // TOY_330t93 Haywire Module (2m 4/4): At the end of your turn, deal 3 damage to your hero.
            Register(104945, "TOY_330t93", card => card.Power = new Power
            {
                Trigger = new Trigger(TriggerType.TURN_END)
                {
                    SingleTask = new DamageTask(3, EntityType.HERO)
                }
            });

            // TOY_330t94 Power Module (2m 1/3): At the start of your turn, double this minion's Attack.
            Register(104946, "TOY_330t94", card => card.Power = new Power
            {
                Trigger = new Trigger(TriggerType.TURN_START)
                {
                    SingleTask = new AddEnchantmentTask("TOY_330t94e", EntityType.SOURCE)
                }
            });
            Register(104952, "TOY_330t94e", card => card.Power = new Power
            {
                Enchant = new Enchant(ATK.Effect(EffectOperator.MUL, 2))
            });

            // TOY_330t95 Pylon Module (3m 2/2): Your other minions have +1 Attack.
            Register(104947, "TOY_330t95", card => card.Power = new Power
            {
                Aura = new Aura(AuraType.BOARD_EXCEPT_SOURCE, "TOY_330t95e1")
            });
            Register(108850, "TOY_330t95e1", card => card.Power = new Power
            {
                Enchant = new Enchant(Effects.Attack_N(1))
            });

            // TOY_330t96 Virus Module (4m 2/5): Elusive, Poisonous (keywords in card facts).
            Register(104948, "TOY_330t96", card => card.Power = new Power());

            // TOY_330t97 Twin Module (4m 3/3): Battlecry: Summon a copy of this.
            Register(104949, "TOY_330t97", card => card.Power = new Power
            {
                PowerTask = new SummonCopyTask(EntityType.SOURCE)
            });

            // TOY_330t98 Ticking Module (4m 1/3): Costs (1) less for each friendly minion.
            Register(104950, "TOY_330t98", card => card.Power = new Power
            {
                Aura = new AdaptiveCostEffect(FriendlyMinionDiscount)
            });

            // TOY_330t99 Perfect Module (5m 3/2): Divine Shield, Taunt, Lifesteal, Rush (keywords in card facts).
            Register(104951, "TOY_330t99", card => card.Power = new Power());
        }

        private static int FriendlyMinionDiscount(IPlayable playable) =>
            playable.Controller.BoardZone.CountInteractable();
    }
}
