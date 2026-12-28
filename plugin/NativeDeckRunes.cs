using System;
using System.Collections.Generic;
using System.Linq;
using PegasusShared;
using SabberStoneCore.Model;

internal static class NativeDeckRunes
{
    internal static bool HasRunes(string hero, IEnumerable<string> ids)
    {
        if (hero == "HERO_11") return true;
        if (string.IsNullOrEmpty(hero) || ids == null || !LocalCoreProgression.Heroes.Contains(hero)) return false;
        try { return LocalDecks.TouristClass(ids, LocalDecks.HeroClass(hero)) == SabberStoneCore.Enums.CardClass.DEATHKNIGHT; }
        catch (InvalidOperationException) { return false; }
    }

    internal static RuneType[] Order(string hero, IEnumerable<string> ids)
    {
        var list = ids?.ToArray() ?? Array.Empty<string>();
        if (!HasRunes(hero, list)) return new[] { RuneType.RT_NONE, RuneType.RT_NONE, RuneType.RT_NONE };
        var cards = list.Select(Cards.FromId).ToArray();
        LocalDecks.ValidateRunes(cards, SabberStoneCore.Enums.CardClass.DEATHKNIGHT);
        int[] counts = LocalDecks.RuneCounts(cards);
        return Enumerable.Repeat(RuneType.RT_BLOOD, counts[0]).Concat(Enumerable.Repeat(RuneType.RT_FROST, counts[1]))
            .Concat(Enumerable.Repeat(RuneType.RT_UNHOLY, counts[2])).Concat(Enumerable.Repeat(RuneType.RT_NONE, 3))
            .Take(3).ToArray();
    }

    internal static bool ValidOrder(IEnumerable<RuneType> order)
    {
        if (order == null) return false;
        RuneType[] actual = order.ToArray();
        return actual.Length == 3 && actual.All(rune => rune == RuneType.RT_NONE || rune == RuneType.RT_BLOOD
            || rune == RuneType.RT_FROST || rune == RuneType.RT_UNHOLY);
    }

    internal static bool CanNormalize(string hero, IEnumerable<string> ids, IEnumerable<RuneType> order)
    {
        RuneType[] actual = order?.ToArray();
        if (!ValidOrder(actual)) return false;
        var list = ids?.ToArray() ?? Array.Empty<string>();
        RuneType[] required = Order(hero, list);
        return HasRunes(hero, list) || actual.SequenceEqual(required);
    }

    internal static bool Compatible(string hero, IEnumerable<string> ids, IEnumerable<RuneType> order)
    {
        RuneType[] actual = order.ToArray();
        if (!ValidOrder(actual)) return false;
        var list = ids?.ToArray() ?? Array.Empty<string>();
        RuneType[] required = Order(hero, list);
        return HasRunes(hero, list) ? new[] { RuneType.RT_BLOOD, RuneType.RT_FROST, RuneType.RT_UNHOLY }
            .All(rune => actual.Count(value => value == rune) >= required.Count(value => value == rune))
            : actual.SequenceEqual(required);
    }
}
