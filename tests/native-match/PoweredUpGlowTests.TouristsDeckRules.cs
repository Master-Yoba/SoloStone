using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using HarmonyLib;
using PegasusShared;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;

internal static partial class PoweredUpGlowTests
{
    private static EntityDef TouristRuleEntityDef(string cardId)
    {
        var card = Cards.FromId(cardId);
        var def = new EntityDef();
        def.SetCardId(cardId);
        foreach (var tag in card.Tags)
            def.SetTag((int)tag.Key, tag.Value);
        def.SetTag((int)GAME_TAG.CARD_SET, (int)card.Set);
        return def;
    }

    [GroupProof("native-wild-tourists-deck-rules", ProofKind.Native)]
    private static void NativeWildTouristsDeckRules()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wild-tourists-deck-rules-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        var harmony = new Harmony("offline.tests.wild.tourists.deckrules");
        try
        {
            // Verify every Tourist rule Harmony prefix/postfix binds cleanly to the pinned 37.0 method parameters.
            foreach (var check in new[] {
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.Filter),
                    new[] { typeof(EntityDef), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>) }, "LocalClassRuleFilter"),
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalClassRuleCanAdd"),
                (typeof(DeckRule_IsClassCardOrNeutral), nameof(DeckRule_IsClassCardOrNeutral.IsDeckValid),
                    new[] { typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalClassRuleDeckValid"),
                (typeof(DeckRule_TouristLimit), nameof(DeckRule_TouristLimit.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalTouristLimitCanAdd"),
                (typeof(DeckRule_TouristLimit), nameof(DeckRule_TouristLimit.IsDeckValid),
                    new[] { typeof(CollectionDeck), typeof(List<DeckRule.RuleType>), typeof(RuleInvalidReason).MakeByRefType() }, "LocalTouristLimitDeckValid"),
                (typeof(DeckRuleset), nameof(DeckRuleset.Filter),
                    new[] { typeof(EntityDef), typeof(CollectionDeck), typeof(DeckRule).MakeByRefType(), typeof(DeckRule.RuleType[]) }, "LocalRulesetFilter"),
                (typeof(DeckRuleset), nameof(DeckRuleset.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(RuleInvalidReason).MakeByRefType(), typeof(DeckRule).MakeByRefType(), typeof(DeckRule.RuleType[]) }, "LocalRulesetCanAddSingle"),
                (typeof(DeckRuleset), nameof(DeckRuleset.CanAddToDeck),
                    new[] { typeof(EntityDef), typeof(TAG_PREMIUM), typeof(CollectionDeck), typeof(List<RuleInvalidReason>).MakeByRefType(), typeof(List<DeckRule>).MakeByRefType(), typeof(DeckRule.RuleType[]) }, "LocalRulesetCanAddList"),
                (typeof(DeckRuleset), nameof(DeckRuleset.IsDeckValid),
                    new[] { typeof(CollectionDeck), typeof(IList<DeckRuleViolation>).MakeByRefType(), typeof(DeckRule.RuleType[]) }, "LocalRulesetDeckValid"),
                (typeof(CollectionManager), nameof(CollectionManager.StartEditingDeck),
                    new[] { typeof(CollectionDeck), typeof(object) }, "LogEditingDeckRuleset")
            })
            {
                var target = AccessTools.Method(check.Item1, check.Item2, check.Item3);
                var hook = AccessTools.Method(typeof(NativeTouristDeckRules), check.Item4);
                Check(target != null && hook != null, "tourist rule hook target/method found: " + check.Item1.Name + "." + check.Item2);
                var names = target.GetParameters().Select(p => p.Name).ToArray();
                Check(hook.GetParameters().All(p => p.Name.StartsWith("__") || names.Contains(p.Name)),
                    "tourist rule hook parameter names bind: " + check.Item4 + " -> " + string.Join(",", names));
            }

            // Verify CollectionDeck.CanAddCard has the named ignoreRules parameter expected by EnforcePersonalCopyLimit.
            Check(NativeClientApi.CanAddCardMethod.GetParameters().Any(p => p.Name == "ignoreRules" && p.ParameterType == typeof(DeckRule.RuleType[])),
                "CollectionDeck.CanAddCard exposes DeckRule.RuleType[] ignoreRules");

            using var profile = new LocalProfile(Path.Combine(dir, "profile.xml"));
            NativeUIProbe.Profile = profile;
            var priestDraft = profile.CreateDraft("Wild Priest Voljin", "HERO_09", LocalProfile.WildFormat);
            var mageDraft = profile.CreateDraft("Wild Mage Tourists", "HERO_08", LocalProfile.WildFormat);
            Check(profile.HasDraft(priestDraft.Id) && !profile.HasDraft(priestDraft.Id + 9999),
                "LocalProfile.HasDraft checks draft existence without copying");

            // Pick a real ISLAND_VACATION (1905) non-Tourist Hunter card from facts for filter/add/orphan checks.
            var vacationHunterCard = Cards.All.First(c => c.Collectible && (int)c.Set == 1905
                && c.Class == CardClass.HUNTER && !LocalDecks.IsTourist(c));
            var defArcaneShot = TouristRuleEntityDef("CORE_DS1_185");           // Hunter Core (1637 != 1905)
            var defVacationHunter = TouristRuleEntityDef(vacationHunterCard.Id); // Hunter ISLAND_VACATION (1905)
            var defRangerGilly = TouristRuleEntityDef("VAC_413");               // Hunter Tourist (1905, tag 3228)
            var defVoljin = TouristRuleEntityDef("VAC_957");                    // Priest Hunter Tourist
            var defPriest = TouristRuleEntityDef("CS1_112");                    // Priest card
            var defNeutral = TouristRuleEntityDef("CS2_189");                   // Neutral card
            var defRaylla = TouristRuleEntityDef("VAC_424");                    // Mage Paladin Tourist
            var defSkyla = TouristRuleEntityDef("WORK_063");                    // Mage Rogue Tourist
            var defDualMageRogue = TouristRuleEntityDef("END_001");             // Dual-class hero check

            // Construct real DeckRule_IsClassCardOrNeutral with an empty m_appliesToSubset (simulating offline missing SUBSET_CARD).
            var classRule = (DeckRule_IsClassCardOrNeutral)FormatterServices.GetUninitializedObject(typeof(DeckRule_IsClassCardOrNeutral));
            AccessTools.Field(typeof(DeckRule), "m_ruleType").SetValue(classRule, DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubsetId").SetValue(classRule, 99999);
            AccessTools.Field(typeof(DeckRule), "m_appliesToIsNot").SetValue(classRule, false);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubset").SetValue(classRule, new HashSet<string>());

            var touristLimit = (DeckRule_TouristLimit)FormatterServices.GetUninitializedObject(typeof(DeckRule_TouristLimit));
            AccessTools.Field(typeof(DeckRule), "m_ruleType").SetValue(touristLimit, DeckRule.RuleType.TOURIST_LIMIT);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubsetId").SetValue(touristLimit, 99998);
            AccessTools.Field(typeof(DeckRule), "m_appliesToIsNot").SetValue(touristLimit, false);
            AccessTools.Field(typeof(DeckRule), "m_appliesToSubset").SetValue(touristLimit, new HashSet<string>());
            touristLimit.MaxTourists = 1;

            var priestWithVoljin = B18Deck(priestDraft, new[] { "VAC_957" });
            priestWithVoljin.FormatType = PegasusShared.FormatType.FT_WILD;

            // Prove the unpatched empty-subset bug reproduces on real 37.0 DeckRule_IsClassCardOrNeutral:
            NativeUIProbe.active = false;
            Check(classRule.Filter(defArcaneShot, priestWithVoljin, null), "unpatched empty AppliesToSubset leaks CORE_DS1_185 in Filter");
            Check(classRule.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "unpatched empty AppliesToSubset leaks CORE_DS1_185 in CanAddToDeck");

            // Install our Tourist class + limit + ruleset fallbacks using allocation-free HasDraft.
            NativeTouristDeckRules.Initialize(harmony, () => NativeUIProbe.active, id => NativeUIProbe.Profile?.HasDraft(id) == true,
                patchFullClientBodies: false);
            NativeUIProbe.active = true;

            // 1. DeckRule_IsClassCardOrNeutral: Priest + VAC_957 (Hunter Tourist)
            Check(!classRule.Filter(defArcaneShot, priestWithVoljin, null), "Filter hides non-1905 Hunter card CORE_DS1_185");
            Check(!classRule.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out var invalidReason) && invalidReason != null,
                "CanAddToDeck blocks non-1905 Hunter card CORE_DS1_185 with reason");
            Check(classRule.Filter(defVacationHunter, priestWithVoljin, null), "Filter shows 1905 Hunter card on unlocked Hunter tab");
            Check(classRule.CanAddToDeck(defVacationHunter, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "CanAddToDeck allows 1905 Hunter card");
            Check(classRule.Filter(defRangerGilly, priestWithVoljin, null), "Filter keeps 1905 Hunter Tourist visible so native UI can ghost it");
            Check(!classRule.CanAddToDeck(defRangerGilly, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "CanAddToDeck blocks off-class Tourist VAC_413");
            Check(classRule.Filter(defPriest, priestWithVoljin, null) && classRule.CanAddToDeck(defPriest, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "Priest hero card remains allowed");
            Check(classRule.Filter(defNeutral, priestWithVoljin, null) && classRule.CanAddToDeck(defNeutral, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _), "Neutral card remains allowed");

            // 2. DeckRule_IsClassCardOrNeutral.IsDeckValid: valid Tourist combo, non-1905 Hunter invalid, orphaned Hunter invalid after Tourist removal
            var validCombo = B18Deck(priestDraft, new[] { "VAC_957", vacationHunterCard.Id, "CS1_112", "CS2_189" });
            validCombo.FormatType = PegasusShared.FormatType.FT_WILD;
            Check(classRule.IsDeckValid(validCombo, new List<DeckRule.RuleType>(), out _), "IsDeckValid accepts Priest + VAC_957 + 1905 Hunter");

            var illegalCoreHunter = B18Deck(priestDraft, new[] { "VAC_957", "CORE_DS1_185" });
            illegalCoreHunter.FormatType = PegasusShared.FormatType.FT_WILD;
            Check(!classRule.IsDeckValid(illegalCoreHunter, new List<DeckRule.RuleType>(), out var coreReason) && coreReason != null,
                "IsDeckValid rejects Priest + VAC_957 + CORE_DS1_185");

            var orphanedHunter = B18Deck(priestDraft, new[] { vacationHunterCard.Id });
            orphanedHunter.FormatType = PegasusShared.FormatType.FT_WILD;
            Check(!classRule.IsDeckValid(orphanedHunter, new List<DeckRule.RuleType>(), out var orphanReason) && orphanReason != null,
                "IsDeckValid rejects orphaned 1905 Hunter card after removing VAC_957");
            Check(!classRule.Filter(defVacationHunter, orphanedHunter, null), "Filter hides 1905 Hunter card once Tourist is removed");

            // 3. Dual-class hero-matching card in Mage deck remains allowed
            var mageWithRaylla = B18Deck(mageDraft, new[] { "VAC_424" });
            mageWithRaylla.FormatType = PegasusShared.FormatType.FT_WILD;
            bool end001AllowsMage = LocalDecks.IsAllowedInDeck(Cards.FromId("END_001"), CardClass.MAGE);
            Check(classRule.Filter(defDualMageRogue, mageWithRaylla, null) == end001AllowsMage,
                "dual-class card obeys hero class matching");

            // 4. DeckRule_TouristLimit + combined sideboard counting (main-deck class unlocking stays main-deck-only!)
            Check(!touristLimit.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, null, out var limitReason) && limitReason != null,
                "TouristLimit.CanAddToDeck blocks 2nd same-class Tourist WORK_063 in Mage with VAC_424");
            Check(!touristLimit.CanAddToDeck(defRangerGilly, TAG_PREMIUM.NORMAL, priestWithVoljin, null, out _),
                "TouristLimit.CanAddToDeck blocks 2nd Tourist VAC_413 in Priest with VAC_957");
            Check(touristLimit.CanAddToDeck(defVoljin, TAG_PREMIUM.NORMAL, orphanedHunter, null, out _),
                "TouristLimit.CanAddToDeck allows 1st Tourist when deck has none");
            var twoTourists = B18Deck(mageDraft, new[] { "VAC_424", "WORK_063" });
            twoTourists.FormatType = PegasusShared.FormatType.FT_WILD;
            Check(!touristLimit.IsDeckValid(twoTourists, new List<DeckRule.RuleType>(), out var twoReason) && twoReason != null,
                "TouristLimit.IsDeckValid rejects 2 Tourists");

            // Sideboard Tourist: counts toward 1-Tourist cap on add, but does NOT unlock off-class cards!
            var priestWithSideboardTourist = B18Deck(priestDraft, new[] { "ETC_080" });
            priestWithSideboardTourist.FormatType = PegasusShared.FormatType.FT_WILD;
            B18SideboardFixture(priestWithSideboardTourist, new[] { new LocalSideboard { Source = "ETC_080", Cards = new List<string> { "VAC_957" } } });
            Check(NativeTouristDeckRules.CountDeckTourists(priestWithSideboardTourist) == 1,
                "CountDeckTourists counts sideboard Tourist");
            Check(NativeTouristDeckRules.ExceedsTouristLimit(defVoljin, priestWithSideboardTourist)
                && !touristLimit.CanAddToDeck(defVoljin, TAG_PREMIUM.NORMAL, priestWithSideboardTourist, null, out _),
                "sideboard Tourist blocks adding a second main-deck Tourist before Done");
            Check(!classRule.Filter(defVacationHunter, priestWithSideboardTourist, null)
                && !classRule.CanAddToDeck(defVacationHunter, TAG_PREMIUM.NORMAL, priestWithSideboardTourist, null, out _),
                "sideboard Tourist does NOT unlock off-class 1905 cards");

            // 5. Missing-rule DeckRuleset fallbacks: Filter, CanAddToDeck (single & list), and IsDeckValid + ignoreRules!
            var emptyRuleset = new DeckRuleset();
            AccessTools.Field(typeof(DeckRuleset), "m_rules").SetValue(emptyRuleset, new List<DeckRule>());

            // 5a. DeckRuleset.Filter fallback
            Check(!emptyRuleset.Filter(defArcaneShot, priestWithVoljin, out DeckRule filterBroken, null)
                && filterBroken != null && filterBroken.Type == DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL,
                "DeckRuleset.Filter hides CORE_DS1_185 with typed non-null brokenRule when class rule is absent");
            Check(emptyRuleset.Filter(defVacationHunter, priestWithVoljin, out _, null),
                "DeckRuleset.Filter allows 1905 Hunter card with VAC_957");
            Check(emptyRuleset.Filter(defArcaneShot, priestWithVoljin, out _, new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }),
                "DeckRuleset.Filter respects explicit IS_CLASS_CARD_OR_NEUTRAL ignoreRules");

            // 5b. DeckRuleset.CanAddToDeck (single-reason) fallback + ignoreRules
            Check(!emptyRuleset.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, out RuleInvalidReason rsSingleReason, out DeckRule rsSingleBroken, null)
                && rsSingleReason != null && rsSingleBroken != null && rsSingleBroken.Type == DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL,
                "DeckRuleset.CanAddToDeck(single) rejects CORE_DS1_185 with typed non-null brokenRule");
            Check(emptyRuleset.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, out _, out DeckRule _, new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }),
                "DeckRuleset.CanAddToDeck(single) respects IS_CLASS_CARD_OR_NEUTRAL ignoreRules");
            Check(!emptyRuleset.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, out RuleInvalidReason rsTouristReason, out DeckRule rsTouristBroken, null)
                && rsTouristReason != null && rsTouristBroken != null && rsTouristBroken.Type == DeckRule.RuleType.TOURIST_LIMIT,
                "DeckRuleset.CanAddToDeck(single) rejects 2nd Tourist with typed non-null brokenRule");
            Check(emptyRuleset.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, out _, out DeckRule _, new[] { DeckRule.RuleType.TOURIST_LIMIT }),
                "DeckRuleset.CanAddToDeck(single) respects TOURIST_LIMIT ignoreRules");
            Check(!emptyRuleset.CanAddToDeck(defVoljin, TAG_PREMIUM.NORMAL, priestWithSideboardTourist, out _, out DeckRule rsSideBroken, null)
                && rsSideBroken != null && rsSideBroken.Type == DeckRule.RuleType.TOURIST_LIMIT,
                "DeckRuleset.CanAddToDeck(single) counts sideboard Tourists with typed non-null brokenRule");

            // 5c. DeckRuleset.CanAddToDeck (list-reason, UpdateCurrentPageCardLocks path) fallback + simultaneous failures + ignoreRules
            Check(!emptyRuleset.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, out List<RuleInvalidReason> listReasons, out List<DeckRule> listBroken, null)
                && listReasons.Count == 1 && listBroken.Count == 1
                && listBroken[0] != null && listBroken[0].Type == DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL,
                "DeckRuleset.CanAddToDeck(list) rejects CORE_DS1_185 with typed non-null brokenRule");
            Check(emptyRuleset.CanAddToDeck(defArcaneShot, TAG_PREMIUM.NORMAL, priestWithVoljin, out _, out List<DeckRule> _, new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }),
                "DeckRuleset.CanAddToDeck(list) respects IS_CLASS_CARD_OR_NEUTRAL ignoreRules");
            Check(!emptyRuleset.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, out List<RuleInvalidReason> touristListReasons, out List<DeckRule> touristListBroken, null)
                && touristListReasons.Count == 1 && touristListBroken.Count == 1
                && touristListBroken[0] != null && touristListBroken[0].Type == DeckRule.RuleType.TOURIST_LIMIT,
                "DeckRuleset.CanAddToDeck(list) rejects 2nd Tourist with typed non-null brokenRule");
            Check(emptyRuleset.CanAddToDeck(defSkyla, TAG_PREMIUM.NORMAL, mageWithRaylla, out _, out List<DeckRule> _, new[] { DeckRule.RuleType.TOURIST_LIMIT }),
                "DeckRuleset.CanAddToDeck(list) respects TOURIST_LIMIT ignoreRules");
            // Simultaneous failure (off-class Tourist VAC_413 into Priest with VAC_957): BOTH IS_CLASS_CARD_OR_NEUTRAL and TOURIST_LIMIT fail;
            // dereferencing rule.Type across brokenRules (as UpdateCurrentPageCardLocks does) must not throw NRE.
            Check(!emptyRuleset.CanAddToDeck(defRangerGilly, TAG_PREMIUM.NORMAL, priestWithVoljin, out List<RuleInvalidReason> bothReasons, out List<DeckRule> bothBroken, null)
                && bothReasons.Count == 2 && bothBroken.Count == 2
                && bothBroken.All(r => r != null)
                && bothBroken.Select(r => r.Type).SequenceEqual(new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL, DeckRule.RuleType.TOURIST_LIMIT }),
                "DeckRuleset.CanAddToDeck(list) returns non-null typed rules on simultaneous class + Tourist limit failures");

            // 5d. DeckRuleset.IsDeckValid fallback + simultaneous violations + NativeUIProbe violation consumption + ignoreRules
            // (invoke LocalRulesetDeckValid directly since headless references omit Blizzard's Microsoft.Extensions.Logging.Abstractions)
            bool CheckRulesetDeckValid(CollectionDeck d, DeckRule.RuleType[] ignored, out IList<DeckRuleViolation> v)
            {
                v = new List<DeckRuleViolation>();
                bool valid = true;
                NativeTouristDeckRules.LocalRulesetDeckValid(emptyRuleset, d, ref v, ignored, ref valid);
                return valid;
            }
            Check(CheckRulesetDeckValid(validCombo, null, out var okViolations) && okViolations.Count == 0,
                "DeckRuleset.IsDeckValid accepts valid Priest + VAC_957 + 1905 Hunter deck");
            Check(!CheckRulesetDeckValid(orphanedHunter, null, out var orphanViolations) && orphanViolations.Count == 1
                && orphanViolations[0].Rule != null && orphanViolations[0].Rule.Type == DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL,
                "DeckRuleset.IsDeckValid rejects orphaned 1905 Hunter card with typed non-null Rule");
            Check(CheckRulesetDeckValid(orphanedHunter, new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }, out _),
                "DeckRuleset.IsDeckValid respects IS_CLASS_CARD_OR_NEUTRAL ignoreRules");
            Check(!CheckRulesetDeckValid(twoTourists, null, out var twoViolations) && twoViolations.Count == 1
                && twoViolations[0].Rule != null && twoViolations[0].Rule.Type == DeckRule.RuleType.TOURIST_LIMIT,
                "DeckRuleset.IsDeckValid rejects 2 Tourists with typed non-null Rule");
            Check(CheckRulesetDeckValid(twoTourists, new[] { DeckRule.RuleType.TOURIST_LIMIT }, out _),
                "DeckRuleset.IsDeckValid respects TOURIST_LIMIT ignoreRules");
            // Simultaneous violations (Priest deck containing VAC_957 + off-class Tourist VAC_413): exercise NativeUIProbe.cs:2442 consumption + DeckRuleViolation.SortComparison_Violation
            var bothBadDeck = B18Deck(priestDraft, new[] { "VAC_957", "VAC_413" });
            bothBadDeck.FormatType = PegasusShared.FormatType.FT_WILD;
            Check(!CheckRulesetDeckValid(bothBadDeck, null, out var bothViolations) && bothViolations.Count == 2
                && bothViolations.All(v => v.Rule != null),
                "DeckRuleset.IsDeckValid emits non-null Rules for simultaneous class + Tourist limit violations");
            string formattedViolations = string.Join(",", bothViolations.Select(v => v.Rule.Type + "|" + v.DisplayError));
            Check(formattedViolations.Contains("IS_CLASS_CARD_OR_NEUTRAL|") && formattedViolations.Contains("TOURIST_LIMIT|"),
                "DeckRuleViolation entries are directly consumable via violation.Rule.Type (NativeUIProbe.cs:2442)");
            _ = DeckRuleViolation.SortComparison_Violation(bothViolations[0], bothViolations[1]);

            // 6. Independent ignoreRules helper semantics (used by EnforcePersonalCopyLimit)
            Check(!NativeTouristDeckRules.IsIgnored(null, DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL)
                && NativeTouristDeckRules.IsIgnored(new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }, DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL)
                && !NativeTouristDeckRules.IsIgnored(new[] { DeckRule.RuleType.IS_CLASS_CARD_OR_NEUTRAL }, DeckRule.RuleType.TOURIST_LIMIT),
                "ignoreRules exemptions are checked independently per rule type");

            // 7. Narrow guard: non-personal decks (loaners / Arena / Brawl) and SideboardDeck pass through untouched
            var nonPersonal = new CollectionDeck { ID = 42, HeroCardID = "HERO_09", FormatType = PegasusShared.FormatType.FT_WILD };
            Check(classRule.Filter(defArcaneShot, nonPersonal, null), "non-personal deck passes through untouched");
            var side = (SideboardDeck)FormatterServices.GetUninitializedObject(typeof(SideboardDeck));
            side.ID = priestWithVoljin.ID;
            Check(classRule.Filter(defArcaneShot, side, null), "SideboardDeck passes through untouched");

            // 8. Per-seat constructed class enforcement: AllowUnrestrictedPlayer2Deck (cross-class npcSkin) preserves Player 1 validation!
            var legalMageDeck = Enumerable.Repeat(Cards.FromId("CS2_029"), 2)
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_182"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_189"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_023"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_024"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_025"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_026"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_027"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_028"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_032"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_033"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_120"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_121"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_172"), 2))
                .Concat(Enumerable.Repeat(Cards.FromId("CS2_179"), 2))
                .ToList();
            var illegalP1Deck = new List<SabberStoneCore.Model.Card>(legalMageDeck) { [0] = Cards.FromId("CORE_DS1_185") };
            var warriorCardsOnDruidHero = new List<SabberStoneCore.Model.Card>(legalMageDeck) { [0] = Cards.FromId("CS2_106") }; // Fiery War Axe on Druid
            // Cross-class Player 2 allowed when AllowUnrestrictedPlayer2Deck=true, while legal Player 1 passes:
            _ = new SabberStoneCore.Model.Game(new GameConfig {
                FormatType = SabberStoneCore.Enums.FormatType.FT_WILD,
                Player1HeroClass = CardClass.MAGE, Player1Deck = legalMageDeck,
                Player2HeroClass = CardClass.DRUID, Player2Deck = warriorCardsOnDruidHero,
                AllowUnrestrictedPlayer2Deck = true
            });
            // Player 1 illegal deck MUST STILL throw even when AllowUnrestrictedPlayer2Deck=true:
            bool p1Rejected = false;
            try
            {
                _ = new SabberStoneCore.Model.Game(new GameConfig {
                    FormatType = SabberStoneCore.Enums.FormatType.FT_WILD,
                    Player1HeroClass = CardClass.MAGE, Player1Deck = illegalP1Deck,
                    Player2HeroClass = CardClass.DRUID, Player2Deck = warriorCardsOnDruidHero,
                    AllowUnrestrictedPlayer2Deck = true
                });
            }
            catch (InvalidOperationException) { p1Rejected = true; }
            Check(p1Rejected, "AllowUnrestrictedPlayer2Deck preserves Player 1 constructed class validation");
            // Same-class cosmetic npcSkin (AllowUnrestrictedPlayer2Deck=false) MUST STILL reject off-class Player 2 cards:
            bool p2Rejected = false;
            try
            {
                _ = new SabberStoneCore.Model.Game(new GameConfig {
                    FormatType = SabberStoneCore.Enums.FormatType.FT_WILD,
                    Player1HeroClass = CardClass.MAGE, Player1Deck = legalMageDeck,
                    Player2HeroClass = CardClass.DRUID, Player2Deck = warriorCardsOnDruidHero,
                    AllowUnrestrictedPlayer2Deck = false
                });
            }
            catch (InvalidOperationException) { p2Rejected = true; }
            Check(p2Rejected, "same-class npcSkin keeps Player 2 constructed class validation active");

            Console.WriteLine("PASS native Wild Tourist deck rules: Filter, CanAddToDeck, IsDeckValid, TouristLimit, sideboard cap, Ruleset fallbacks, ignoreRules, and per-seat npcSkin");
        }
        finally
        {
            NativeUIProbe.active = false;
            NativeUIProbe.Profile = null;
            harmony.UnpatchAll(harmony.Id);
            Directory.Delete(dir, true);
        }
    }
}
