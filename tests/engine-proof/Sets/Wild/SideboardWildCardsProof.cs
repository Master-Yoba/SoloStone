using System;
using System.Collections.Generic;
using System.Linq;
using HsSim;
using SabberStoneCore.Actions;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Decisions;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Model.Snapshots;
using SabberStoneCore.Tasks.PlayerTasks;
using static Core2026Proof;

internal static class SideboardWildCardsProof
{
    private const string Recursive = "TOY_330t92";
    private const string Haywire = "TOY_330t93";
    private const string Power = "TOY_330t94";
    private const string Pylon = "TOY_330t95";
    private const string Virus = "TOY_330t96";
    private const string Twin = "TOY_330t97";
    private const string Ticking = "TOY_330t98";
    private const string Perfect = "TOY_330t99";

    private static void Check(bool condition, string message) =>
        Core2026Proof.Check(condition, "Wild Sideboards: " + message);

    private static void Reject(Action action, string message)
    {
        bool rejected = false;
        try { action(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, message);
    }

    private static bool Answer(Game game, int entityId)
    {
        var decision = game.GetPendingDecisions().Single();
        return game.TryAnswer(new DecisionAnswer(decision.Id, decision.ControllerId, new[] { entityId }), out _);
    }

    private static Game StartWildDeck(CardClass heroClass, IEnumerable<string> deckIds,
        IReadOnlyDictionary<string, string[]> sideboards, int seed = 31, bool clearHands = true)
    {
        var deck = deckIds.Select(Cards.FromId).ToList();
        while (deck.Count < 30) deck.Insert(0, Cards.FromId("CS2_182"));
        var g = new Game(new GameConfig
        {
            StartPlayer = 1,
            RandomSeed = seed,
            Shuffle = false,
            SkipMulligan = true,
            History = true,
            Logging = false,
            FormatType = FormatType.FT_WILD,
            Player1HeroClass = heroClass,
            Player2HeroClass = CardClass.MAGE,
            Player1Deck = deck,
            Player2Deck = Enumerable.Repeat(Cards.FromId("CS2_182"), 30).ToList(),
            Player1Sideboards = sideboards
        });
        g.StartGame();
        if (clearHands)
        {
            B18ODeckProof.ClearHand(g.Player1);
            B18ODeckProof.ClearHand(g.Player2);
        }
        g.Player1.BaseMana = 10;
        g.Player1.UsedMana = 0;
        g.Player2.BaseMana = 10;
        g.Player2.UsedMana = 0;
        return g;
    }

    [GroupProof("wild-sideboards-etc-zilliax")]
    internal static void Run()
    {
        ZilliaxDefinitionsAndValidation();
        ZilliaxStartingDeckCostMetadata();
        ZilliaxAll28Pairs();
        ZilliaxUntouchableAndSilenceAndRandomFallback();
        EtcBandManagerGameplayAndDepletion();
        EtcBandManagerValidationAndTouristSeam();
        PlayerAndNpcAiSoak();
        Console.WriteLine("PASS wild-sideboards-etc-zilliax: 28 Zilliax module pairs, starting-deck cost metadata, ETC band lifecycle/validation, clone/snapshot, AI soak");
    }

    private static void ZilliaxStartingDeckCostMetadata()
    {
        // Deck with 9 distinct costs 0..8 plus Twin+Perfect Zilliax (composed Cost 9, cosmetic TOY_330t8):
        // Elise (CompositeLocationRules.Eligible) must see 10 distinct costs (0..9), not a bogus 0 from base TOY_330.
        var legalNeutrals = Cards.All.Where(c => c.Collectible && c.Implemented && c.Class == CardClass.NEUTRAL
            && c.Type == CardType.MINION && !DeckbuildingRules.HasSideboard(c.Id) && !FabledRules.IsFabled(c.Id)
            && !c.Id.StartsWith("VAN_", StringComparison.Ordinal)).ToArray();
        string NeutralAtCost(int cost) => legalNeutrals.First(c => c.Cost == cost).Id;

        var deck0To8PlusZilliax = Enumerable.Range(0, 9).Select(NeutralAtCost).Append(DeckbuildingRules.Zilliax).ToArray();
        var zilliaxBoard = new Dictionary<string, string[]>
        {
            [DeckbuildingRules.Zilliax] = new[] { Twin, Perfect, "TOY_330t8" }
        };
        var gEliseReady = StartWildDeck(CardClass.MAGE, deck0To8PlusZilliax, zilliaxBoard, seed: 401);
        Check(CompositeLocationRules.Eligible(gEliseReady.Player1),
            "Elise sees composed Zilliax cost (9) on top of 0..8 to reach 10 distinct costs");
        int padCount = gEliseReady.Player1.DeckCards.Count - deck0To8PlusZilliax.Length;
        int expectedMinionCostSum = Enumerable.Range(0, 9).Sum() + 9 + padCount * Cards.FromId("CS2_182").Cost;
        Check(gEliseReady.Player1.DeckCards.Single(c => DeckbuildingRules.IsZilliaxCard(c.Id)).Cost == 9
            && CostRules.StartingMinionCost(gEliseReady.Player1) == expectedMinionCostSum,
            "Vyranoth StartingMinionCost sums Zilliax composed cost (9) rather than base 0");

        // Deck with 9 distinct costs 1..9 plus Twin+Perfect Zilliax (composed Cost 9):
        // Distinct costs are still only 1..9 (9 distinct), proving Zilliax does NOT leak bogus cost 0 into DeckCards!
        var deck1To9PlusZilliax = Enumerable.Range(1, 9).Select(NeutralAtCost).Append(DeckbuildingRules.Zilliax).ToArray();
        var gEliseNotReady = StartWildDeck(CardClass.MAGE, deck1To9PlusZilliax, zilliaxBoard, seed: 402);
        Check(!CompositeLocationRules.Eligible(gEliseNotReady.Player1),
            "Elise does not count base Zilliax cost 0 when deck only has costs 1..9 plus 9-cost Zilliax");

        // Raw Zilliax modules (both cosmetic TOY_330t5-t12 and functional TOY_330t92-t99) placed directly into a main deck
        // must be rejected both without any sideboard and alongside a valid composed TOY_330.
        Reject(() => StartWildDeck(CardClass.MAGE, new[] { "TOY_330t8", "CS2_182" }, null, seed: 403),
            "uncomposed Zilliax cosmetic module in main deck without sideboard is rejected");
        Reject(() => StartWildDeck(CardClass.MAGE, new[] { Perfect, "CS2_182" }, null, seed: 404),
            "uncomposed Zilliax functional module in main deck without sideboard is rejected");
        Reject(() => StartWildDeck(CardClass.MAGE, new[] { DeckbuildingRules.Zilliax, "TOY_330t8", "CS2_182" }, zilliaxBoard, seed: 405),
            "raw Zilliax cosmetic module alongside valid TOY_330 in main deck is rejected");
        Reject(() => StartWildDeck(CardClass.MAGE, new[] { DeckbuildingRules.Zilliax, Perfect, "CS2_182" }, zilliaxBoard, seed: 406),
            "raw Zilliax functional module alongside valid TOY_330 in main deck is rejected");
    }

    private static void ZilliaxDefinitionsAndValidation()
    {
        var baseCard = Cards.FromId(DeckbuildingRules.Zilliax);
        Check(baseCard != null && baseCard.Implemented && baseCard.Collectible, "TOY_330 is implemented and collectible");
        Check(DeckbuildingRules.ZilliaxFunctionalModules.Length == 8 && DeckbuildingRules.ZilliaxCosmeticModules.Length == 8,
            "8 functional and 8 cosmetic modules declared");
        foreach (string id in DeckbuildingRules.ZilliaxFunctionalModules.Concat(DeckbuildingRules.ZilliaxCosmeticModules))
        {
            var card = Cards.FromId(id);
            Check(card != null && card.Implemented && !card.Collectible, id + " is implemented and non-collectible");
            Check(DeckbuildingRules.Eligible(DeckbuildingRules.Zilliax, card, FormatType.FT_WILD),
                id + " is eligible in TOY_330 Wild sideboard");
            Check(!DeckbuildingRules.Eligible(DeckbuildingRules.Zilliax, card, FormatType.FT_STANDARD),
                id + " is not eligible in Standard sideboard");
        }

        // Valid 2-entry (no cosmetic) and 3-entry (with cosmetic) sideboards.
        DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Perfect } },
            FormatType.FT_WILD, complete: true);
        DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Perfect, "TOY_330t11" } },
            FormatType.FT_WILD, complete: true);

        // Invalid Zilliax configurations.
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax }, null, FormatType.FT_WILD, complete: true),
            "missing Zilliax sideboard rejected when complete");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking } }, FormatType.FT_WILD, complete: true),
            "1 functional module rejected when complete");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Ticking } }, FormatType.FT_WILD, complete: false),
            "duplicate functional modules rejected");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Perfect, Twin } }, FormatType.FT_WILD, complete: false),
            "3 functional modules rejected");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, "TOY_330t5", "TOY_330t6" } }, FormatType.FT_WILD, complete: false),
            "2 cosmetic modules rejected");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, "CS2_182" } }, FormatType.FT_WILD, complete: false),
            "non-module card in Zilliax sideboard rejected");
        Reject(() => DeckbuildingRules.Validate(new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Perfect } }, FormatType.FT_CLASSIC, complete: true),
            "Classic rejects Zilliax sideboard");
    }

    private static void ZilliaxAll28Pairs()
    {
        var modules = DeckbuildingRules.ZilliaxFunctionalModules;
        var cosmetics = DeckbuildingRules.ZilliaxCosmeticModules;
        int pairCount = 0;

        for (int i = 0; i < modules.Length; i++)
        for (int j = i + 1; j < modules.Length; j++)
        {
            string m1 = modules[i];
            string m2 = modules[j];
            string cosmetic = pairCount % 9 == 8 ? null : cosmetics[pairCount % cosmetics.Length];
            pairCount++;
            string label = $"{m1}+{m2}" + (cosmetic != null ? "+" + cosmetic : "");
            var c1 = Cards.FromId(m1);
            var c2 = Cards.FromId(m2);
            int expectedCost = c1.Cost + c2.Cost;
            int expectedAtk = c1.ATK + c2.ATK;
            int expectedHp = c1.Health + c2.Health;

            // 1. Direct composition & detached definition codec round-trip.
            var composed = GeneratedDefinitionRules.Zilliax(c1, c2, cosmetic != null ? Cards.FromId(cosmetic) : null);
            Check(composed.Id == (cosmetic ?? DeckbuildingRules.Zilliax), label + ": expected template id");
            Check(composed.Cost == expectedCost && composed.ATK == expectedAtk && composed.Health == expectedHp,
                label + ": combined stats match sum of modules");
            Check(!composed.HideStat && composed[GameTag.HIDE_COST] == 0 && composed[(GameTag)3471] == 0 && composed[(GameTag)3472] == 0,
                label + ": hidden stat flags cleared");
            Check(composed[GameTag.MODULAR_ENTITY_PART_1] == c1.AssetId && composed[GameTag.MODULAR_ENTITY_PART_2] == c2.AssetId,
                label + ": modular part tags set");
            Check(composed.IsRace(Race.MECHANICAL), label + ": Mech race preserved");

            string encoded = SnapshotCodec.EncodeDefinition(composed);
            var decoded = SnapshotCodec.DecodeDefinition(encoded);
            Check(SnapshotCodec.EncodeDefinition(decoded) == encoded, label + ": detached definition round-trips byte-identically");

            // 2. Deck sideboard binding -> draw -> clone & snapshot parity -> play & module abilities.
            var slots = cosmetic != null ? new[] { m1, m2, cosmetic } : new[] { m1, m2 };
            var g = StartWildDeck(CardClass.WARRIOR, new[] { DeckbuildingRules.Zilliax },
                new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = slots }, seed: 100 + pairCount);
            var p = g.Player1;
            var deckZilliax = p.DeckZone.Single(e => DeckbuildingRules.IsZilliaxCard(e.Card.Id));
            Check(deckZilliax.Card.Id == (cosmetic ?? DeckbuildingRules.Zilliax)
                && deckZilliax.Card.Cost == expectedCost && deckZilliax.Card.ATK == expectedAtk && deckZilliax.Card.Health == expectedHp,
                label + ": deck entity bound with composed Zilliax");

            Generic.Draw(p, deckZilliax);
            var ally = Summon(p, "CS2_182");
            var enemy = Summon(p.Opponent, "CS2_182");
            enemy[GameTag.HEALTH] = 12;
            int allyBaseAtk = ally.AttackDamage;

            bool hasRecursive = m1 == Recursive || m2 == Recursive;
            bool hasHaywire = m1 == Haywire || m2 == Haywire;
            bool hasPower = m1 == Power || m2 == Power;
            bool hasPylon = m1 == Pylon || m2 == Pylon;
            bool hasVirus = m1 == Virus || m2 == Virus;
            bool hasTwin = m1 == Twin || m2 == Twin;
            bool hasTicking = m1 == Ticking || m2 == Ticking;
            bool hasPerfect = m1 == Perfect || m2 == Perfect;

            // Ticking hand cost discount (only counts friendly minions, not enemy).
            int expectedHandCost = hasTicking ? Math.Max(0, expectedCost - 1) : expectedCost;
            Check(deckZilliax.Cost == expectedHandCost,
                $"{label}: hand cost {deckZilliax.Cost} == expected {expectedHandCost}");
            if (hasPylon)
                Check(ally.AttackDamage == allyBaseAtk, label + ": Pylon board aura does not activate in hand");

            // Handbuff before play to verify Twin preserves enchantments.
            if (hasTwin)
                Generic.AddEnchantmentBlock(g, Cards.FromId("EX1_019e"), p.Hero, deckZilliax); // +1/+1 handbuff

            // Clone and snapshot BEFORE play, then play all three identically.
            var clone = g.CloneExact(history: true);
            var loaded = Game.LoadSnapshot(g.SaveSnapshot());

            foreach (var next in new[] { g, clone, loaded })
            {
                var owner = next.Player1;
                var z = (Minion)next.IdEntityDic[deckZilliax.Id];
                var friend = (Minion)next.IdEntityDic[ally.Id];
                var foe = (Minion)next.IdEntityDic[enemy.Id];
                owner.BaseMana = 10;
                owner.UsedMana = 0;
                int preHeroHp = owner.Hero.Health;
                if (hasPerfect) owner.Hero.Damage = 5;
                int damagedHeroHp = owner.Hero.Health;

                PlayEntity(next, owner, z);

                var zilliaxes = owner.BoardZone.Where(m => DeckbuildingRules.IsZilliaxCard(m.Card.Id)).ToArray();
                Check(zilliaxes.Length == (hasTwin ? 2 : 1), label + ": expected board count after play");
                foreach (var body in zilliaxes)
                {
                    Check(body.Card[GameTag.MODULAR_ENTITY_PART_1] == c1.AssetId
                        && body.Card[GameTag.MODULAR_ENTITY_PART_2] == c2.AssetId,
                        label + ": board body retains modular part tags");
                    int expectedBodyAtk = expectedAtk + (hasTwin ? 1 : 0) + (hasPylon && hasTwin ? 1 : 0);
                    int expectedBodyHp = expectedHp + (hasTwin ? 1 : 0);
                    Check(body.AttackDamage == expectedBodyAtk && body.Health == expectedBodyHp,
                        $"{label}: body stats {body.AttackDamage}/{body.Health} == expected {expectedBodyAtk}/{expectedBodyHp}");
                    Check(body.CantBeTargetedBySpells == hasVirus && body.CantBeTargetedByHeroPowers == hasVirus
                        && body.Poisonous == hasVirus, label + ": Virus keywords");
                    Check(body.HasDivineShield == hasPerfect && body.HasTaunt == hasPerfect
                        && body.HasLifeSteal == hasPerfect && body.IsRush == hasPerfect, label + ": Perfect keywords");
                }

                // Pylon aura checks.
                int pylonCount = hasPylon ? (hasTwin ? 2 : 1) : 0;
                Check(friend.AttackDamage == allyBaseAtk + pylonCount,
                    $"{label}: ally attack {friend.AttackDamage} == {allyBaseAtk + pylonCount}");

                // Perfect Rush + Lifesteal + Virus Poisonous combat check.
                if (hasPerfect)
                {
                    Check(next.Process(MinionAttackTask.Any(owner, z, foe)), label + ": Rush attacks enemy minion on play turn");
                    Check(owner.Hero.Health == Math.Min(owner.Hero.BaseHealth, damagedHeroHp + z.AttackDamage),
                        label + ": Lifesteal heals hero");
                    Check(!z.HasDivineShield, label + ": Divine Shield absorbs counter-damage");
                    if (hasVirus)
                        Check(foe.Zone == owner.Opponent.GraveyardZone, label + ": Poisonous kills high-health target");
                }

                // End of turn (Haywire) & start of next turn (Power).
                // With Perfect (Lifesteal), Haywire's damage to your own hero immediately Lifesteals back for net 0!
                int hpBeforeEnd = owner.Hero.Health;
                End(next);
                int expectedHaywireNet = !hasHaywire || hasPerfect ? 0 : (hasTwin ? 6 : 3);
                Check(owner.Hero.Health == hpBeforeEnd - expectedHaywireNet,
                    $"{label}: Haywire end-of-turn net damage {hpBeforeEnd - owner.Hero.Health} == {expectedHaywireNet}");
                int hpAfterOwnEnd = owner.Hero.Health;
                int atkBeforeOppEnd = z.AttackDamage;
                End(next); // opponent ends turn -> owner's next turn starts
                Check(owner.Hero.Health == hpAfterOwnEnd, label + ": Haywire does not trigger on opponent's turn");
                if (hasPower)
                    Check(z.AttackDamage == (atkBeforeOppEnd - (hasPylon && hasTwin ? 1 : 0)) * 2 + (hasPylon && hasTwin ? 1 : 0),
                        label + ": Power doubles Zilliax attack at start of turn");

                // Recursive Deathrattle shuffle into deck.
                if (hasRecursive)
                {
                    int deckBefore = owner.DeckZone.Count;
                    Kill(next, z);
                    Check(owner.DeckZone.Count == deckBefore + 1, label + ": Recursive shuffles copy into deck");
                    var shuffled = owner.DeckZone.FirstOrDefault(d => DeckbuildingRules.IsZilliaxCard(d.Card.Id)
                        && d.Card[GameTag.MODULAR_ENTITY_PART_1] == c1.AssetId
                        && d.Card[GameTag.MODULAR_ENTITY_PART_2] == c2.AssetId);
                    Check(shuffled != null && shuffled.Card.Id == (cosmetic ?? DeckbuildingRules.Zilliax)
                        && shuffled.Card.Cost == expectedCost && shuffled.Card.ATK == expectedAtk && shuffled.Card.Health == expectedHp,
                        label + ": shuffled Zilliax preserves composed definition");
                }
            }

            Check(Canonical.State(g) == Canonical.State(clone) && Canonical.State(g) == Canonical.State(loaded),
                label + ": clone and snapshot stay canonically identical");
        }
        Check(pairCount == 28, "tested all 28 unordered pairs of 8 functional modules");
    }

    private static void ZilliaxUntouchableAndSilenceAndRandomFallback()
    {
        // Ticking + Pylon must respect Untouchable minions via BoardZone.Interactable.
        var g = StartWildDeck(CardClass.WARRIOR, new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Ticking, Pylon, "TOY_330t9" } }, seed: 77);
        var p = g.Player1;
        var z = (Minion)p.DeckZone.Single(e => DeckbuildingRules.IsZilliaxCard(e.Card.Id));
        Generic.Draw(p, z);
        var normalAlly = Summon(p, "CS2_182");
        var untouchable = Summon(p, "UNG_829t2"); // Nether Portal: real Untouchable permanent
        Check(untouchable.Untouchable, "Nether Portal is Untouchable");
        g.AuraUpdate();
        // Base cost = 4 (Ticking) + 3 (Pylon) = 7. Only 1 interactable friendly minion -> cost 6.
        Check(z.Cost == 6, "Ticking ignores Untouchable friendly minion: cost=" + z.Cost);
        PlayEntity(g, p, z);
        Check(normalAlly.AttackDamage == normalAlly.Card.ATK + 1, "Pylon buffs normal friendly minion");
        Check(untouchable.AttackDamage == untouchable.Card.ATK, "Pylon skips Untouchable friendly minion");

        // Silence clears keywords, triggers, auras, deathrattle, while keeping composed base stats.
        var g2 = StartWildDeck(CardClass.WARRIOR, new[] { DeckbuildingRules.Zilliax },
            new Dictionary<string, string[]> { [DeckbuildingRules.Zilliax] = new[] { Perfect, Recursive, "TOY_330t11" } }, seed: 78);
        var p2 = g2.Player1;
        var z2 = (Minion)p2.DeckZone.Single(e => DeckbuildingRules.IsZilliaxCard(e.Card.Id));
        Generic.Draw(p2, z2);
        PlayEntity(g2, p2, z2);
        z2.Silence();
        g2.DeathProcessingAndAuraUpdate();
        Check(z2.AttackDamage == 4 && z2.Health == 3 && !z2.HasTaunt && !z2.HasDivineShield && !z2.HasLifeSteal && !z2.IsRush,
            "Silence removes keywords while keeping composed 4/3 stats");
        int deckBefore = p2.DeckZone.Count;
        Kill(g2, z2);
        Check(p2.DeckZone.Count == deckBefore, "Silenced Recursive Zilliax does not shuffle into deck");

        // Random generation fallback: generating uncomposed TOY_330 mid-game yields deterministic playable Zilliax.
        var g3 = StartWildDeck(CardClass.MAGE, Array.Empty<string>(), null, seed: 91);
        var g3Clone = g3.CloneExact(history: true);
        var rand1 = Generic.DrawCard(g3.Player1, Cards.FromId(DeckbuildingRules.Zilliax));
        var rand2 = Generic.DrawCard(g3Clone.Player1, Cards.FromId(DeckbuildingRules.Zilliax));
        Check(GeneratedDefinitionRules.IsZilliaxComposed(rand1.Card)
            && rand1.Card.Cost > 0 && rand1.Card.ATK > 0 && rand1.Card.Health > 0
            && rand1.Card[GameTag.MODULAR_ENTITY_PART_1] != rand1.Card[GameTag.MODULAR_ENTITY_PART_2],
            "randomly generated TOY_330 composes 2 distinct functional modules (never 0/0/0)");
        Check(rand1.Card.Id == rand2.Card.Id
            && rand1.Card[GameTag.MODULAR_ENTITY_PART_1] == rand2.Card[GameTag.MODULAR_ENTITY_PART_1]
            && rand1.Card[GameTag.MODULAR_ENTITY_PART_2] == rand2.Card[GameTag.MODULAR_ENTITY_PART_2],
            "randomly generated TOY_330 is deterministic across seeded clones");
        PlayEntity(g3, g3.Player1, rand1);
        Check(g3.Player1.BoardZone.Any(m => DeckbuildingRules.IsZilliaxCard(m.Card.Id)),
            "randomly generated TOY_330 plays onto board cleanly");
    }

    private static void EtcBandManagerGameplayAndDepletion()
    {
        var band = new[] { "CS2_029", "CS2_032", "EX1_012" }; // Fireball, Flamestrike, Bloodmage Thalnos
        var g = StartWildDeck(CardClass.MAGE, new[] { DeckbuildingRules.EtcBandManager, "CS2_029", "CS2_029" },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = band }, seed: 55);
        var p = g.Player1;
        var etc = (Minion)p.DeckZone.Single(e => e.Card.Id == DeckbuildingRules.EtcBandManager);
        Generic.Draw(p, etc);
        PlayEntity(g, p, etc);

        Check(p.Choice != null && p.Choice.Choices.Select(id => g.IdEntityDic[id].Card.Id).SequenceEqual(band),
            "ETC Battlecry offers all 3 band cards in order");

        // Clone and snapshot mid-Discover choice!
        foreach (var next in new[] { g, g.CloneExact(history: true), Game.LoadSnapshot(g.SaveSnapshot()) })
        {
            var owner = next.Player1;
            int pick1 = owner.Choice.Choices[1]; // CS2_032 Flamestrike
            Check(Answer(next, pick1), "answer 1st ETC Discover after clone/snapshot");
            Check(owner.HandZone.Any(c => c.Card.Id == "CS2_032"), "chosen band card added to hand");
            Check(DeckbuildingRules.Remaining(owner, DeckbuildingRules.EtcBandManager).Select(c => c.Card.Id)
                .SequenceEqual(new[] { "CS2_029", "EX1_012" }), "chosen card removed from stored band");

            // Opponent plays generated ETC without a band -> resolves cleanly with zero softlock.
            End(next);
            Play(next, next.Player2, DeckbuildingRules.EtcBandManager);
            Check(next.Player2.Choice == null && !next.Resolution.HasSuspendedEffect,
                "empty-band generated ETC resolves cleanly with zero softlock");
            End(next);

            // Bounce & replay own ETC -> only remaining 2 cards offered.
            var ownEtc = (Minion)next.IdEntityDic[etc.Id];
            owner.HandZone.Add(owner.BoardZone.Remove(ownEtc));
            owner.BaseMana = 10; owner.UsedMana = 0;
            PlayEntity(next, owner, ownEtc);
            Check(owner.Choice != null && owner.Choice.Choices.Select(id => next.IdEntityDic[id].Card.Id)
                .SequenceEqual(new[] { "CS2_029", "EX1_012" }), "2nd play offers remaining 2 band cards");
            Check(Answer(next, owner.Choice.Choices[0]), "answer 2nd ETC Discover");
            Check(DeckbuildingRules.Remaining(owner, DeckbuildingRules.EtcBandManager).Select(c => c.Card.Id)
                .SequenceEqual(new[] { "EX1_012" }), "2nd pick removed from stored band");

            // 3rd play -> 1 remaining card offered.
            Play(next, owner, DeckbuildingRules.EtcBandManager);
            Check(owner.Choice != null && owner.Choice.Choices.Count == 1
                && next.IdEntityDic[owner.Choice.Choices[0]].Card.Id == "EX1_012", "3rd play offers final band card");
            Check(Answer(next, owner.Choice.Choices[0]), "answer 3rd ETC Discover");
            Check(DeckbuildingRules.Remaining(owner, DeckbuildingRules.EtcBandManager).Length == 0, "band is now empty");

            // 4th play -> 0 remaining cards, resolves cleanly with zero softlock.
            Play(next, owner, DeckbuildingRules.EtcBandManager);
            Check(owner.Choice == null && !next.Resolution.HasSuspendedEffect,
                "4th play after band exhaustion resolves cleanly with zero softlock");
        }

        // Full-hand overflow: consumes band card and burns cleanly with zero softlock.
        var full = StartWildDeck(CardClass.MAGE, new[] { DeckbuildingRules.EtcBandManager },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = band }, seed: 56);
        var fp = full.Player1;
        Play(full, fp, DeckbuildingRules.EtcBandManager);
        while (!fp.HandZone.IsFull) Add(fp, "CS2_182");
        Check(Answer(full, fp.Choice.Choices[0]), "full-hand ETC Discover resolves");
        Check(fp.HandZone.Count == 10 && DeckbuildingRules.Remaining(fp, DeckbuildingRules.EtcBandManager).Length == 2
            && fp.GraveyardZone.Any(c => c.Card.Id == "CS2_029"), "full-hand ETC pick burns and consumes band slot");
    }

    private static void EtcBandManagerValidationAndTouristSeam()
    {
        // Legal Wild band: Mage spells + neutral + playable Hero card, even while main deck holds 2x CS2_029.
        DeckbuildingRules.Validate(
            new[] { DeckbuildingRules.EtcBandManager, "CS2_029", "CS2_029" },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = new[] { "CS2_029", "CS2_032", "EX1_012" } },
            FormatType.FT_WILD, complete: true, drafted: false, heroClass: CardClass.MAGE);

        // Tourist seam: Mage without Tourist cannot take Paladin 1905 card VAC_558; with Tourist visited class Paladin, can.
        // Non-1905 visited-class cards (CS2_012 for Warrior with Druid Tourist) stay rejected.
        var paladin1905 = Cards.FromId("VAC_558"); // Sea Shanty (Paladin, set 1905)
        Check(!DeckbuildingRules.Eligible(DeckbuildingRules.EtcBandManager, paladin1905, FormatType.FT_WILD, CardClass.MAGE),
            "Mage ETC band rejects Paladin 1905 card without Tourist");
        Check(DeckbuildingRules.Eligible(DeckbuildingRules.EtcBandManager, paladin1905, FormatType.FT_WILD, CardClass.MAGE, CardClass.PALADIN),
            "Mage ETC band accepts Paladin 1905 card via Tourist visited class seam");
        var nonParadiseDruid = Cards.FromId("CS2_012"); // Swipe (non-1905)
        Check(!DeckbuildingRules.Eligible(DeckbuildingRules.EtcBandManager, nonParadiseDruid, FormatType.FT_WILD, CardClass.WARRIOR, CardClass.DRUID),
            "Warrior ETC band rejects non-1905 Druid card even with Druid Tourist");

        // Duplicates inside band rejected (same printing and Core + original printing pair sharing CardIdentity).
        Reject(() => DeckbuildingRules.Validate(
            new[] { DeckbuildingRules.EtcBandManager },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = new[] { "CS2_029", "CS2_029", "EX1_012" } },
            FormatType.FT_WILD, complete: true, drafted: false, heroClass: CardClass.MAGE),
            "duplicate card inside ETC band rejected");
        Reject(() => DeckbuildingRules.Validate(
            new[] { DeckbuildingRules.EtcBandManager },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = new[] { "CS2_029", "CORE_CS2_029", "EX1_012" } },
            FormatType.FT_WILD, complete: true, drafted: false, heroClass: CardClass.MAGE),
            "Core + original printing duplicate CardIdentity inside ETC band rejected");

        // Off-class card rejected.
        Reject(() => DeckbuildingRules.Validate(
            new[] { DeckbuildingRules.EtcBandManager },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = new[] { "CS2_029", "CS2_012", "EX1_012" } },
            FormatType.FT_WILD, complete: true, drafted: false, heroClass: CardClass.MAGE),
            "off-class card inside ETC band rejected");

        // Banned cards from ETC band: ETC itself, Zilliax, Beatrix, Underbelly, Start-of-Game, Whizbang, Zayle, Galakrond, Tourist, Fabled, Hero skin.
        string[] bannedIds = {
            DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax, DeckbuildingRules.Beatrix, DeckbuildingRules.Underbelly,
            "GIL_826", "GIL_692", "REV_018", "SW_448", "RLK_214", "JAIL_430",
            "BOT_914", "TOY_700", "DAL_800", "DRG_600", "VAC_501", "VAC_503", "TIME_005", "HERO_01"
        };
        foreach (string banned in bannedIds)
            Check(!DeckbuildingRules.Eligible(DeckbuildingRules.EtcBandManager, Cards.FromId(banned), FormatType.FT_WILD),
                banned + " is banned from ETC band");

        // Incomplete band rejected when complete == true.
        Reject(() => DeckbuildingRules.Validate(
            new[] { DeckbuildingRules.EtcBandManager },
            new Dictionary<string, string[]> { [DeckbuildingRules.EtcBandManager] = new[] { "CS2_029", "CS2_032" } },
            FormatType.FT_WILD, complete: true, drafted: false, heroClass: CardClass.MAGE),
            "2-card ETC band rejected when complete");
    }

    private static void PlayerAndNpcAiSoak()
    {
        var zilliaxConfigs = new[]
        {
            new[] { Perfect, Virus, "TOY_330t11" },
            new[] { Pylon, Ticking, "TOY_330t9" },
            new[] { Twin, Perfect, "TOY_330t8" },
            new[] { Haywire, Power, "TOY_330t7" },
            new[] { Recursive, Power, "TOY_330t5" },
            new[] { Twin, Recursive, "TOY_330t12" }
        };

        string[] mageShell = {
            "CS2_024", "CS2_024", "CS2_029", "CS2_029", "CS2_023", "CS2_023", "CS2_033", "CS2_033",
            "CS2_182", "CS2_182", "CS2_179", "CS2_179", "CS2_200", "CS2_200", "EX1_015", "EX1_015",
            "EX1_019", "EX1_019", "EX1_556", "EX1_556", "EX1_284", "EX1_284", "NEW1_012", "NEW1_012",
            "CS2_027", "CS2_027", "CS2_032", "EX1_012", DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax
        };
        string[] warriorShell = {
            "CS2_106", "CS2_106", "CS2_108", "CS2_108", "CS2_114", "CS2_114", "EX1_606", "EX1_606",
            "EX1_400", "EX1_400", "NEW1_011", "NEW1_011", "EX1_603", "EX1_603", "EX1_007", "EX1_007",
            "EX1_556", "EX1_556", "CS2_179", "CS2_179", "CS2_182", "CS2_182", "CS2_200", "CS2_200",
            "CS2_222", "CS2_222", "EX1_402", "EX1_414", DeckbuildingRules.EtcBandManager, DeckbuildingRules.Zilliax
        };

        for (int matchIdx = 0; matchIdx < zilliaxConfigs.Length; matchIdx++)
        {
            var p1Zilliax = zilliaxConfigs[matchIdx];
            var p2Zilliax = zilliaxConfigs[(matchIdx + 3) % zilliaxConfigs.Length];
            var g = new Game(new GameConfig
            {
                StartPlayer = (matchIdx % 2) + 1,
                RandomSeed = 900 + matchIdx,
                Shuffle = true,
                SkipMulligan = true,
                History = false,
                Logging = false,
                FormatType = FormatType.FT_WILD,
                Player1HeroClass = CardClass.MAGE,
                Player2HeroClass = CardClass.WARRIOR,
                Player1Deck = mageShell.Select(Cards.FromId).ToList(),
                Player2Deck = warriorShell.Select(Cards.FromId).ToList(),
                Player1Sideboards = new Dictionary<string, string[]>
                {
                    [DeckbuildingRules.EtcBandManager] = new[] { "CS2_022", "CS2_028", "EX1_066" },
                    [DeckbuildingRules.Zilliax] = p1Zilliax
                },
                Player2Sideboards = new Dictionary<string, string[]>
                {
                    [DeckbuildingRules.EtcBandManager] = new[] { "EX1_407", "EX1_410", "EX1_066" },
                    [DeckbuildingRules.Zilliax] = p2Zilliax
                }
            });
            g.StartGame();

            int steps = 0;
            while (g.State == State.RUNNING && g.Turn < 24 && steps < 400)
            {
                steps++;
                var active = g.CurrentPlayer;
                var chooser = g.Player1.Choice != null ? g.Player1 : g.Player2.Choice != null ? g.Player2 : null;
                if (chooser != null)
                {
                    Check(chooser.Choice.Choices.Count > 0, "soak #" + matchIdx + ": choice has options");
                    Check(Answer(g, chooser.Choice.Choices[0]), "soak #" + matchIdx + ": choice answered cleanly");
                    continue;
                }
                var options = active.Options();
                Check(options.Count > 0, "soak #" + matchIdx + ": active player has legal options");
                var picked = LocalBot.Choose(options);
                Check(picked != null && g.Process(picked), "soak #" + matchIdx + ": bot action processed cleanly");
            }
            Check(g.Player1.Choice == null && g.Player2.Choice == null && !g.Resolution.HasSuspendedEffect,
                "soak #" + matchIdx + ": ended without stuck choice or suspended effect");
        }
    }
}
