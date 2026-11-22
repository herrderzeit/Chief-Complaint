using System.Collections.Generic;
using System.Linq;
using ChiefComplaint.Sim.Data;
using ChiefComplaint.Sim.Engine;
using Xunit;
using static ChiefComplaint.Sim.Tests.Fixtures;

namespace ChiefComplaint.Sim.Tests
{
    /// <summary>
    /// Simulator parity for the On Shift pile (DeckManager.onShiftPile): a played card waits On Shift until End Shift,
    /// every draw may reshuffle the discard pile but never the On Shift cards, so each card works at most once per shift
    /// and "+AP, draw 1" cards can't loop. <see cref="Game.OwnedCards"/> counts the On Shift pile too.
    /// </summary>
    public class OnShiftPileEngineTests
    {
        private static void EndShiftAndSkipResearchDevelopment(Game g)
        {
            g.Apply(GameAction.EndShift);
            if (g.Phase == Phase.ResearchDevelopment) g.Apply(GameAction.LeaveResearchDevelopment);
        }

        /// <summary>A free, untagged "+1 AP, draw 1" card (no Doctor or Nurse tag, so Team Assessment never interrupts).</summary>
        private static CardDef FreeDrawer(int i) => new CardDef
        {
            Id = "drawer" + i, Name = "Drawer " + i, Type = CardType.Staff, ApCost = 0, CardsToDraw = 1,
            Effects = { new GainApEffect { Amount = 1 } }
        };

        [Fact]
        public void Played_card_goes_On_Shift_and_returns_to_the_discard_pile_at_End_Shift()
        {
            CardDef keep = Diagnose(1);
            var g = Start(Content(new[] { FreeDrawer(0), keep }, Patient(stability: 50)));
            CardDef played = g.Hand.First(c => c.Name == "Drawer 0");

            Assert.True(g.PlayCard(played, null));

            Assert.Equal(new[] { played }, g.OnShiftPile);
            Assert.DoesNotContain(played, g.DiscardPile);
            Assert.DoesNotContain(played, g.Hand);
            Assert.DoesNotContain(played, g.DrawPile);

            g.Apply(GameAction.EndShift);
            Assert.Equal(Phase.ResearchDevelopment, g.Phase);
            Assert.Empty(g.OnShiftPile);
            Assert.Contains(played, g.DiscardPile);
            Assert.Contains(keep, g.DiscardPile); // the hand is discarded too

            g.Apply(GameAction.LeaveResearchDevelopment);
            Assert.Contains(played, g.Hand); // back in the next shift's hand
        }

        [Fact]
        public void Card_that_exhausts_on_use_goes_nowhere()
        {
            CardDef once = FreeDrawer(0);
            once.ExhaustsOnUse = true;
            var g = Start(Content(new[] { once, Diagnose(1) }, Patient(stability: 50)));

            Assert.True(g.PlayCard(once, null));

            Assert.Empty(g.OnShiftPile);
            Assert.DoesNotContain(once, g.OwnedCards);

            EndShiftAndSkipResearchDevelopment(g);
            Assert.DoesNotContain(once, g.OwnedCards);
        }

        [Fact]
        public void Mid_shift_draw_reshuffles_the_discard_pile_only()
        {
            CardDef a = FreeDrawer(0);
            CardDef b = FreeDrawer(1);
            var g = Start(Content(new[] { a, b }, Patient(stability: 50)));
            Assert.Empty(g.DrawPile);

            Assert.True(g.PlayCard(a, null)); // nothing to draw: both piles are empty
            Assert.Equal(new[] { b }, g.Hand);

            CardDef discarded = Cure(1);
            g.DiscardPile.Add(discarded); // e.g. a patient's AddCardToDiscard trigger

            Assert.True(g.PlayCard(b, null));

            Assert.Equal(new[] { discarded }, g.Hand);
            Assert.Empty(g.DiscardPile);
            Assert.Empty(g.DrawPile);
            Assert.Equal(new[] { a, b }, g.OnShiftPile); // never reshuffled back mid-shift
        }

        [Fact]
        public void Loop_guard_free_draw_cards_are_each_played_at_most_once_per_shift()
        {
            // 8 cards, a 5-card hand, and 2 more already in the discard pile so the loop forces a mid-shift reshuffle.
            var deck = Enumerable.Range(0, 8).Select(FreeDrawer).ToList();
            var g = Start(Content(deck, Patient(stability: 50)));
            CardDef extraA = FreeDrawer(100), extraB = FreeDrawer(101);
            g.DiscardPile.Add(extraA);
            g.DiscardPile.Add(extraB);
            int owned = g.OwnedCards.Count();
            Assert.Equal(10, owned);

            var plays = new Dictionary<CardDef, int>();
            for (int guard = 0; guard < 100 && g.Hand.Count > 0; guard++)
            {
                CardDef card = g.Hand[0];
                Assert.True(g.PlayCard(card, null), $"{card.Name} should be playable (0 AP).");
                plays[card] = plays.TryGetValue(card, out int n) ? n + 1 : 1;
            }

            Assert.Empty(g.Hand);
            Assert.All(plays, kv => Assert.True(kv.Value == 1, $"{kv.Key.Name} was played {kv.Value} times in one shift."));
            Assert.Equal(owned, plays.Count);            // every card, including the reshuffled ones, played once
            Assert.Contains(extraA, plays.Keys);
            Assert.Contains(extraB, plays.Keys);
            Assert.Equal(owned, g.OnShiftPile.Count);
            Assert.Empty(g.DiscardPile);
            Assert.Empty(g.DrawPile);

            g.DrawCards(3); // the sim's DrawCards returns nothing: measure the hand
            Assert.Empty(g.Hand);
        }

        [Fact]
        public void OwnedCards_includes_the_On_Shift_pile()
        {
            CardDef a = FreeDrawer(0);
            var g = Start(Content(new[] { a, Diagnose(1) }, Patient(stability: 50)));
            int owned = g.OwnedCards.Count();

            Assert.True(g.PlayCard(a, null));

            Assert.Contains(a, g.OnShiftPile);
            Assert.Contains(a, g.OwnedCards);
            Assert.Equal(owned, g.OwnedCards.Count());
        }
    }
}
