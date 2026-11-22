using System.Collections.Generic;
using System.Linq;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Core;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// The On Shift pile in <see cref="DeckManager"/>: a played card waits On Shift until End Shift
    /// (<see cref="DeckManager.ClockOffStaff"/>), a mid-shift draw reshuffles only the discard pile, so each card works
    /// at most once per shift and free "+AP, draw 1" cards can't draw each other forever.
    /// Shuffles use <see cref="Random"/>, so the tests assert counts and sets, never order.
    /// </summary>
    [Category("OnShift")]
    public class DeckManagerOnShiftTests
    {
        private const int LoopIterationCap = 200;

        private GameObject go;
        private DeckManager deck;
        private readonly List<Object> created = new List<Object>();

        [SetUp]
        public void Setup()
        {
            go = new GameObject("DeckManagerOnShiftTests");
            deck = go.AddComponent<DeckManager>();
            deck.startingDeck = new List<ActionCardSO>();
            deck.redTapePool = new List<ActionCardSO>();
            deck.handSize = 5;
        }

        [TearDown]
        public void Teardown()
        {
            Object.DestroyImmediate(go);
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private ActionCardSO Card(string name, ActionCardType type = ActionCardType.Staff)
        {
            var card = ScriptableObject.CreateInstance<ActionCardSO>();
            card.name = name;
            card.cardName = name;
            card.cardType = type;
            created.Add(card);
            return card;
        }

        /// <summary>A free "+1 AP, draw 1" card, like Licensed Doctor or Chief of Medicine.</summary>
        private ActionCardSO FreeDrawer(int i)
        {
            ActionCardSO card = Card("Free Drawer " + i);
            card.apCost = 0;
            card.cardsToDraw = 1;
            return card;
        }

        private void StartWith(int cards, int handSize)
        {
            for (int i = 0; i < cards; i++) deck.startingDeck.Add(Card("Card " + i));
            deck.handSize = handSize;
            deck.InitializeDeck();
            deck.DrawCards(handSize);
        }

        // ------------------------------------------------------------------ PlayCardFromHand

        [Test]
        public void PlayCardFromHand_GoesOnShift_NotToTheDiscardPile()
        {
            StartWith(10, 5);
            ActionCardSO card = deck.handData[0];
            IReadOnlyList<ActionCardSO> reported = null;
            deck.OnOnShiftChanged += pile => reported = pile.ToList();

            deck.PlayCardFromHand(card, exhausts: false);

            CollectionAssert.AreEqual(new[] { card }, deck.onShiftPile, "A played card should wait On Shift.");
            CollectionAssert.AreEqual(new[] { card }, deck.OnShiftPile, "OnShiftPile should expose the same cards.");
            Assert.IsFalse(deck.handData.Contains(card), "The played card must leave the hand.");
            Assert.AreEqual(0, deck.discardPile.Count, "A played card must not go straight to the discard pile.");
            CollectionAssert.AreEqual(new[] { card }, reported, "OnOnShiftChanged should report the new On Shift pile.");
        }

        [Test]
        public void PlayCardFromHand_ExhaustingCard_GoesNowhere()
        {
            StartWith(10, 5);
            ActionCardSO card = deck.handData[0];
            bool raised = false;
            deck.OnOnShiftChanged += _ => raised = true;

            deck.PlayCardFromHand(card, exhausts: true);

            Assert.IsFalse(deck.handData.Contains(card));
            Assert.AreEqual(0, deck.onShiftPile.Count, "A card that exhausts on use never goes On Shift.");
            Assert.AreEqual(0, deck.discardPile.Count, "A card that exhausts on use never reaches the discard pile.");
            Assert.IsFalse(deck.drawPile.Contains(card));
            Assert.IsFalse(raised, "Nothing joined the On Shift pile, so OnOnShiftChanged should stay quiet.");
        }

        [Test]
        public void PlayCardFromHand_CardNotInHand_DoesNothing()
        {
            StartWith(10, 5);
            ActionCardSO stray = Card("Stray");

            deck.PlayCardFromHand(stray, exhausts: false);

            Assert.AreEqual(0, deck.onShiftPile.Count, "A card that was not in the hand must not be put On Shift.");
            Assert.AreEqual(5, deck.handData.Count);
        }

        // ------------------------------------------------------------------ Drawing

        [Test]
        public void DrawCards_WithAnEmptyDrawPile_ReshufflesOnlyTheDiscardPile()
        {
            StartWith(10, 10);
            List<ActionCardSO> played = deck.handData.Take(4).ToList();
            foreach (ActionCardSO c in played) deck.PlayCardFromHand(c, exhausts: false);
            List<ActionCardSO> discarded = deck.handData.Take(2).ToList();
            foreach (ActionCardSO c in discarded) deck.RemoveCardFromHand(c); // e.g. a patient's DiscardCard trigger
            Assume.That(deck.drawPile.Count, Is.EqualTo(0), "Fixture error: the draw pile should be empty.");

            int drawn = deck.DrawCards(5);

            Assert.AreEqual(2, drawn, "Only the 2 discarded cards can be drawn; the 4 On Shift cards must stay put.");
            CollectionAssert.IsSubsetOf(discarded, deck.handData, "The discarded cards should be reshuffled and drawn.");
            CollectionAssert.AreEquivalent(played, deck.onShiftPile, "A reshuffle must never pull On Shift cards back.");
            Assert.AreEqual(0, deck.discardPile.Count);
            Assert.AreEqual(0, deck.drawPile.Count);
        }

        [Test]
        public void DrawCards_WithBothPilesEmpty_ReturnsFewer()
        {
            StartWith(6, 6);
            foreach (ActionCardSO c in deck.handData.ToList()) deck.PlayCardFromHand(c, exhausts: false);
            int deckEvents = 0;
            deck.OnDeckCountChanged += _ => deckEvents++;

            int drawn = deck.DrawCards(3);

            Assert.AreEqual(0, drawn, "Every card is On Shift: nothing can be drawn.");
            Assert.AreEqual(0, deck.handData.Count);
            Assert.AreEqual(6, deck.onShiftPile.Count);
            Assert.AreEqual(1, deckEvents, "The counts are still refreshed once after an empty draw.");
        }

        [Test]
        public void DrawCards_PartlyEmpty_ReturnsWhatWasDrawn()
        {
            StartWith(6, 4);
            foreach (ActionCardSO c in deck.handData.ToList()) deck.PlayCardFromHand(c, exhausts: false);

            int drawn = deck.DrawCards(5);

            Assert.AreEqual(2, drawn, "Only 2 cards were left in the draw pile.");
            Assert.AreEqual(2, deck.handData.Count);
        }

        // ------------------------------------------------------------------ The loop guard

        [Test]
        public void LoopGuard_FreeDrawCards_AreEachPlayedAtMostOncePerShift()
        {
            // 4 free "+AP, draw 1" cards in the deck, a 2-card hand, and 2 more already in the discard pile, so the
            // loop has to reshuffle mid-shift. Before the On Shift pile, two such cards could draw each other forever.
            for (int i = 0; i < 4; i++) deck.startingDeck.Add(FreeDrawer(i));
            deck.handSize = 2;
            deck.InitializeDeck();
            ActionCardSO extraA = FreeDrawer(100), extraB = FreeDrawer(101);
            deck.discardPile.Add(extraA);
            deck.discardPile.Add(extraB);
            deck.DrawCards(deck.handSize);
            const int owned = 6;

            var plays = new Dictionary<ActionCardSO, int>();
            int iterations = 0;
            while (deck.handData.Count > 0 && iterations++ < LoopIterationCap)
            {
                ActionCardSO card = deck.handData[0];
                // DraggableCard's order: the draw resolves while the card is still in the hand, then it goes On Shift.
                deck.DrawCards(card.cardsToDraw);
                deck.PlayCardFromHand(card, card.exhaustsOnUse);
                plays[card] = plays.TryGetValue(card, out int n) ? n + 1 : 1;
            }

            Assert.Less(iterations, LoopIterationCap, "The draw loop never ended: played cards are being drawn again.");
            foreach (var kv in plays)
                Assert.AreEqual(1, kv.Value, $"{kv.Key.name} was played {kv.Value} times in one shift.");
            Assert.AreEqual(owned, plays.Count, "Every card, including the 2 reshuffled from the discard pile, is played once.");
            Assert.IsTrue(plays.ContainsKey(extraA) && plays.ContainsKey(extraB), "The discard pile should have been reshuffled in.");
            Assert.AreEqual(owned, deck.onShiftPile.Count, "Every played card waits On Shift.");
            Assert.AreEqual(0, deck.discardPile.Count);
            Assert.AreEqual(0, deck.drawPile.Count);
            Assert.AreEqual(0, deck.DrawCards(1), "With every card On Shift, a further draw returns 0.");

            // End Shift: the staff clock off, and the next shift can play them again.
            deck.ClockOffStaff();
            deck.DiscardHand();
            deck.StartNewShift();
            Assert.AreEqual(2, deck.handData.Count, "The next shift draws a full hand from the clocked-off cards.");
        }

        // ------------------------------------------------------------------ ClockOffStaff

        [Test]
        public void ClockOffStaff_MovesEverythingToTheDiscardPile_AndRaisesClockingOffFirst()
        {
            StartWith(10, 5);
            List<ActionCardSO> played = deck.handData.Take(3).ToList();
            foreach (ActionCardSO c in played) deck.PlayCardFromHand(c, exhausts: false);

            // The events pass the live pile, which is cleared straight after, so snapshot the contents.
            var log = new List<(string name, List<ActionCardSO> cards, int discardCount)>();
            deck.OnStaffClockingOff += pile => log.Add(("ClockingOff", pile.ToList(), deck.discardPile.Count));
            deck.OnOnShiftChanged += pile => log.Add(("OnShiftChanged", pile.ToList(), deck.discardPile.Count));

            deck.ClockOffStaff();

            Assert.AreEqual(2, log.Count, "ClockOffStaff should raise exactly two events.");
            Assert.AreEqual("ClockingOff", log[0].name, "OnStaffClockingOff must come first.");
            CollectionAssert.AreEquivalent(played, log[0].cards, "OnStaffClockingOff should carry the On Shift cards.");
            Assert.AreEqual(0, log[0].discardCount, "OnStaffClockingOff is raised before the cards reach the discard pile.");
            Assert.AreEqual("OnShiftChanged", log[1].name);
            Assert.IsEmpty(log[1].cards, "OnOnShiftChanged should then report an empty pile.");
            Assert.AreEqual(3, log[1].discardCount);

            Assert.AreEqual(0, deck.onShiftPile.Count);
            CollectionAssert.AreEquivalent(played, deck.discardPile, "The clocked-off cards join the discard pile.");
        }

        [Test]
        public void ClockOffStaff_WithNobodyOnShift_RaisesNothing()
        {
            StartWith(10, 5);
            int events = 0;
            deck.OnStaffClockingOff += _ => events++;
            deck.OnOnShiftChanged += _ => events++;

            deck.ClockOffStaff();

            Assert.AreEqual(0, events);
            Assert.AreEqual(0, deck.discardPile.Count);
        }

        [Test]
        public void InitializeDeck_ClearsTheOnShiftPile()
        {
            StartWith(10, 5);
            deck.PlayCardFromHand(deck.handData[0], exhausts: false);
            IReadOnlyList<ActionCardSO> reported = null;
            deck.OnOnShiftChanged += pile => reported = pile.ToList();

            deck.InitializeDeck();

            Assert.AreEqual(0, deck.onShiftPile.Count, "A new run starts with nobody On Shift.");
            Assert.IsNotNull(reported, "Clearing the pile should raise OnOnShiftChanged.");
            Assert.IsEmpty(reported);
        }

        // ------------------------------------------------------------------ Red Tape

        [Test]
        public void CleanseRedTape_RemovesRedTapeFromTheOnShiftPile()
        {
            StartWith(10, 5);
            ActionCardSO staff = deck.handData[0];
            deck.PlayCardFromHand(staff, exhausts: false);
            ActionCardSO tape = Card("Played Red Tape", ActionCardType.RedTape);
            deck.AddCardToHand(tape);
            deck.PlayCardFromHand(tape, exhausts: false);
            Assume.That(deck.onShiftPile, Has.Member(tape));
            IReadOnlyList<ActionCardSO> reported = null;
            deck.OnOnShiftChanged += pile => reported = pile.ToList();

            int cleansed = deck.CleanseRedTape(0);

            Assert.AreEqual(1, cleansed);
            CollectionAssert.AreEqual(new[] { staff }, deck.onShiftPile, "Only the Red Tape leaves the On Shift pile.");
            CollectionAssert.AreEqual(new[] { staff }, reported, "OnOnShiftChanged should report the cleansed pile.");
        }
    }
}
