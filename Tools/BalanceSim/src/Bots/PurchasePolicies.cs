using System;
using System.Collections.Generic;
using System.Linq;
using ChiefComplaint.Sim.Data;
using ChiefComplaint.Sim.Engine;

namespace ChiefComplaint.Sim.Bots
{
    /// <summary>How a bot spends Funding in R&amp;D. Returns LeaveResearchDevelopment to stop buying.</summary>
    public interface IPurchasePolicy
    {
        string Name { get; }
        GameAction Choose(Game game, List<GameAction> legal, Random rng);
    }

    public static class PurchaseItems
    {
        /// <summary>Stable key for an R&amp;D action, e.g. "buy:Stat Labs" or "upgrade:Medical Student".</summary>
        public static string Key(GameAction a) => a.Kind switch
        {
            ActionKind.Buy => "buy:" + a.Card.Name,
            ActionKind.Upgrade => "upgrade:" + a.Card.Name,
            _ => ""
        };

        /// <summary>
        /// Purchase groups for focus experiments: each market card on its own, and each upgrade chain
        /// (e.g. Medical Student -> Licensed Doctor -> Chief of Medicine) as one group.
        /// </summary>
        public static List<KeyValuePair<string, List<string>>> FocusGroups(GameData data)
        {
            var groups = new List<KeyValuePair<string, List<string>>>();
            foreach (CardDef c in data.MarketPool.Distinct())
                groups.Add(new KeyValuePair<string, List<string>>("buy " + c.Name, new List<string> { "buy:" + c.Name }));
            foreach (CardDef root in data.StartingDeck.Concat(data.MarketPool).Distinct())
            {
                if (root.Upgrade == null) continue;
                var chain = new List<string>();
                var names = new List<string> { root.Name };
                for (CardDef c = root; c != null && c.Upgrade != null && chain.Count < 5; c = c.Upgrade)
                {
                    chain.Add("upgrade:" + c.Name);
                    names.Add(c.Upgrade.Name);
                }
                groups.Add(new KeyValuePair<string, List<string>>("upgrade " + string.Join(" > ", names), chain));
            }
            return groups;
        }
    }

    /// <summary>Never spends anything.</summary>
    public sealed class NoPurchases : IPurchasePolicy
    {
        public string Name => "nobuy";
        public GameAction Choose(Game game, List<GameAction> legal, Random rng) => GameAction.LeaveResearchDevelopment;
    }

    /// <summary>Buys a random affordable item, with a 1-in-3 chance each step of stopping and saving the rest.</summary>
    public sealed class RandomPurchases : IPurchasePolicy
    {
        public string Name => "randombuy";
        public GameAction Choose(Game game, List<GameAction> legal, Random rng)
        {
            var buys = legal.Where(a => a.Kind != ActionKind.LeaveResearchDevelopment).ToList();
            if (buys.Count == 0 || rng.NextDouble() < 1 / 3.0) return GameAction.LeaveResearchDevelopment;
            return buys[rng.Next(buys.Count)];
        }
    }

    /// <summary>
    /// Buys only the items of one focus group (one market card, or every rung of one upgrade chain) whenever
    /// affordable, and nothing else. Comparing focus groups measures how strong each purchase is on its own.
    /// </summary>
    public sealed class FocusPurchases : IPurchasePolicy
    {
        /// <summary>At most this many copies of one market card per run, so cheap cards aren't judged on a deck of a dozen copies.</summary>
        public const int MaxCopiesPerCard = 3;

        private readonly HashSet<string> keys;
        private readonly Dictionary<string, int> bought = new Dictionary<string, int>();
        public FocusPurchases(string label, IEnumerable<string> keys)
        {
            Name = "focus[" + label + "]";
            this.keys = new HashSet<string>(keys);
        }
        public string Name { get; }

        public GameAction Choose(Game game, List<GameAction> legal, Random rng)
        {
            GameAction pick = legal.FirstOrDefault(a => keys.Contains(PurchaseItems.Key(a)) &&
                (a.Kind != ActionKind.Buy || bought.GetValueOrDefault(PurchaseItems.Key(a)) < MaxCopiesPerCard));
            if (pick == null) return GameAction.LeaveResearchDevelopment;
            if (pick.Kind == ActionKind.Buy) bought[PurchaseItems.Key(pick)] = bought.GetValueOrDefault(PurchaseItems.Key(pick)) + 1;
            return pick;
        }
    }

    /// <summary>
    /// The smart bot's shopping list, but upgrade-first: it saves Funding for upgrades instead of buying market
    /// cards (except Reputation when low and Red Tape removal), so the deck stays small.
    /// </summary>
    public sealed class SaverPurchases : IPurchasePolicy
    {
        private readonly string extraCard;
        private readonly int extraCopies;
        private int extraBought;

        public SaverPurchases() { }

        /// <summary>Market-card experiment: the saver also buys up to <paramref name="copies"/> of one card with Funding left after upgrades.</summary>
        public SaverPurchases(string extraCard, int copies, bool buyFirst = false)
        {
            this.extraCard = extraCard; extraCopies = copies; this.buyFirst = buyFirst;
        }

        // When set, the extra card is bought at its first chance, ahead of any upgrade: the card instead of an upgrade.
        private readonly bool buyFirst;

        public string Name => extraCard == null ? "saver" : "saver+" + extraCard;

        public GameAction Choose(Game game, List<GameAction> legal, Random rng)
        {
            // While any owned card can still be upgraded, Funding is kept for upgrades: market cards are bought
            // only for Reputation when it is low or to clear Red Tape, never to grow the deck.
            if (buyFirst && extraCard != null && extraBought < extraCopies)
            {
                GameAction first = legal.FirstOrDefault(a => a.Kind == ActionKind.Buy && a.Card.Name == extraCard);
                if (first != null) { extraBought++; return first; }
            }
            bool upgradesLeft = game.OwnedCards.Any(c => c.Upgrade != null);
            GameAction best = null;
            double bestScore = 0;
            foreach (GameAction a in legal)
            {
                if (a.Kind == ActionKind.LeaveResearchDevelopment) continue;
                if (a.Kind == ActionKind.Buy && upgradesLeft && !IsDeckRepair(game, a.Card)) continue;
                double s = HeuristicPurchases.Priority(game, a);
                if (s > bestScore) { bestScore = s; best = a; }
            }
            if (best == null && extraCard != null && extraBought < extraCopies)
            {
                best = legal.FirstOrDefault(a => a.Kind == ActionKind.Buy && a.Card.Name == extraCard);
                if (best != null) extraBought++;
            }
            return best ?? GameAction.LeaveResearchDevelopment;
        }

        private static bool IsDeckRepair(Game g, CardDef c) =>
            (g.Reputation < 10 && c.Effects.OfType<GainReputationEffect>().Any(r => r.Amount > 0)) ||
            c.Effects.OfType<CleanseRedTapeEffect>().Any() || c.Effects.OfType<TrashEffect>().Any();
    }

    /// <summary>
    /// A sensible player's shopping list: AP engine and diagnosis tier first, treatment tier when the patient
    /// pool needs it, Reputation when low. Each item gets a priority; it buys the best affordable one until
    /// nothing is worth buying.
    /// </summary>
    public sealed class HeuristicPurchases : IPurchasePolicy
    {
        public string Name => "smart";

        public GameAction Choose(Game game, List<GameAction> legal, Random rng)
        {
            GameAction best = null;
            double bestScore = 0;
            foreach (GameAction a in legal)
            {
                if (a.Kind == ActionKind.LeaveResearchDevelopment) continue;
                double s = Priority(game, a);
                if (s > bestScore) { bestScore = s; best = a; }
            }
            return best ?? GameAction.LeaveResearchDevelopment;
        }

        internal static double Priority(Game g, GameAction a)
        {
            CardDef c = a.Card;
            List<CardDef> owned = g.OwnedCards.ToList();
            int diagTier = owned.SelectMany(x => x.Effects).OfType<DiagnoseEffect>().Select(d => d.MaxTier).DefaultIfEmpty(0).Max();
            int cureTier = owned.SelectMany(x => x.Effects).OfType<CureEffect>().Select(d => d.MaxTier).DefaultIfEmpty(0).Max();
            bool harder = g.AmbulancesUnlocked || g.PatientsCured >= 2;
            bool hardest = g.TraumaFlightsUnlocked || g.PatientsCured >= 6;

            if (a.Kind == ActionKind.Upgrade)
            {
                CardDef up = c.Upgrade;
                if (up.Effects.OfType<GainApEffect>().Any()) return up.PowerTier == 2 ? 90 : 60;
                if (up.Effects.OfType<DiagnoseEffect>().Any(d => d.MaxTier > diagTier)) return harder ? 95 : 70;
                if (up.Effects.OfType<DiagnoseEffect>().Any()) return 25;
                if (up.Effects.OfType<CureEffect>().Any(cu => cu.MaxTier > cureTier))
                    return (up.PowerTier == 2 && harder) || (up.PowerTier == 3 && hardest) ? 65 : 5;
                if (up.Effects.OfType<GainReputationEffect>().Any()) return g.Reputation < 10 ? 70 : 40;
                if (up.HasTag(CardTag.Nurse)) return 45;
                if (up.Effects.Any(e => e is PauseEffect || e is HealEffect)) return 35;
                return 10;
            }

            // Market
            if (c.Effects.OfType<GainReputationEffect>().Any(r => r.Amount > 0)) return g.Reputation < 10 ? 80 : 50;
            if (c.Effects.OfType<DiagnoseEffect>().Any()) return harder ? 60 : 40;
            if (c.Effects.OfType<CleanseRedTapeEffect>().Any())
            {
                int redTape = owned.Count(x => x.Type == CardType.RedTape);
                return redTape >= 2 ? 30 + 10 * redTape : 0;
            }
            if (c.Effects.OfType<TrashEffect>().Any())
            {
                // A trash card is only worth a slot while there's Red Tape to remove (one bin per Red Tape card).
                int redTape = owned.Count(x => x.Type == CardType.RedTape);
                int bins = owned.Count(x => x.Effects.OfType<TrashEffect>().Any());
                return bins < redTape ? 35 : 0;
            }
            if (c.Effects.Any(e => e is PauseEffect || e is HealEffect)) return hardest ? 45 : 30;
            return 15;
        }
    }
}
