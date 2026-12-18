using ChiefComplaint.Cards.Data;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests
{
    /// <summary>Pure-maths tests for <see cref="ActionCardSO.CalculateMarketPrice"/>, <see cref="ActionCardSO.FormulaMarketPrice"/> and the fixed-price override.</summary>
    [TestFixture]
    [Category("Economy")]
    public class ActionCardSOTests
    {
        private ActionCardSO _card;

        [SetUp]
        public void SetUp() => _card = ScriptableObject.CreateInstance<ActionCardSO>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_card);

        // type, powerTier, apCost, cardsToDraw, expected
        [TestCase(ActionCardType.Staff,          1, 1, 0, 5,  Description = "Base 4 + tier 1")]
        [TestCase(ActionCardType.Staff,          1, 0, 0, 7,  Description = "Free card adds 2")]
        [TestCase(ActionCardType.Treatment,      2, 2, 0, 6,  Description = "Base 3 + 4 - 1 for 2+ AP")]
        [TestCase(ActionCardType.Utility,        3, 1, 1, 14, Description = "Base 3 + 9 + 2 for one card drawn")]
        [TestCase(ActionCardType.Diagnostic,     2, 1, 2, 11, Description = "Base 3 + 4 + 4 for two cards drawn")]
        [TestCase(ActionCardType.Administration, 1, 1, 0, 4,  Description = "Base 3 + tier 1")]
        [TestCase(ActionCardType.Supply,         1, 1, 0, 3,  Description = "Base 2 + tier 1")]
        [TestCase(ActionCardType.Supply,         1, 2, 0, 2,  Description = "Clamped to the minimum of 2")]
        public void CalculateMarketPrice_MatchesFormula(ActionCardType type, int tier, int ap, int draw, int expected)
        {
            _card.cardType = type;
            _card.powerTier = tier;
            _card.apCost = ap;
            _card.cardsToDraw = draw;

            Assert.AreEqual(expected, _card.CalculateMarketPrice());
        }

        // type, tier, AP, draw, exhausts, Reputation cost, success chance, expected
        [TestCase(ActionCardType.Staff,      1, 1, 0, false, 0, 1f,    5,  Description = "Staff tier 1 at 1 AP: 4 + 1")]
        [TestCase(ActionCardType.Staff,      1, 0, 2, true,  0, 1f,    9,  Description = "Free, draws 2, exhausts: 4 + 1 + 2 + 2 x 2 - 2")]
        [TestCase(ActionCardType.Staff,      1, 0, 0, true,  0, 1f,    5,  Description = "Free and exhausting: 4 + 1 + 2 - 2")]
        [TestCase(ActionCardType.Staff,      3, 2, 0, false, 1, 1f,    10, Description = "4 + 9 - 1 - 2 per Reputation")]
        [TestCase(ActionCardType.Staff,      3, 2, 0, false, 2, 1f,    8,  Description = "Two Reputation take 4 off")]
        [TestCase(ActionCardType.Staff,      3, 2, 0, false, -1, 1f,   12, Description = "A negative Reputation cost is no cost")]
        [TestCase(ActionCardType.Diagnostic, 2, 0, 0, false, 0, 0.5f,  7,  Description = "Free Diagnostic tier 2: 3 + 4 + 2 - 2 for a failure chance")]
        [TestCase(ActionCardType.Diagnostic, 2, 0, 0, false, 0, 0.99f, 7,  Description = "Any failure chance takes 2 off")]
        [TestCase(ActionCardType.Diagnostic, 2, 0, 0, false, 0, 1f,    9,  Description = "A sure thing pays full price")]
        [TestCase(ActionCardType.Supply,     1, 0, 1, true,  0, 1f,    5,  Description = "Free Supply, draws 1, exhausts: 2 + 1 + 2 + 2 - 2")]
        [TestCase(ActionCardType.Diagnostic, 1, 0, 0, false, 0, 1f,    6,  Description = "Free Diagnostic tier 1: 3 + 1 + 2")]
        [TestCase(ActionCardType.Supply,     1, 1, 0, true,  0, 1f,    2,  Description = "2 + 1 - 2 = 1, clamped to 2")]
        [TestCase(ActionCardType.Utility,    1, 2, 0, true,  3, 0.5f,  2,  Description = "Every discount at once still floors at 2")]
        [TestCase(ActionCardType.RedTape,    1, 0, 0, true,  3, 0.5f,  0,  Description = "Red Tape is always free")]
        public void CalculateMarketPrice_DiscountsExhaustReputationCostAndFailureChance(
            ActionCardType type, int tier, int ap, int draw, bool exhausts, int reputationCost, float success, int expected)
        {
            _card.cardType = type;
            _card.powerTier = tier;
            _card.apCost = ap;
            _card.cardsToDraw = draw;
            _card.exhaustsOnUse = exhausts;
            _card.reputationCost = reputationCost;
            _card.successChance = success;

            Assert.AreEqual(expected, _card.CalculateMarketPrice());
        }

        [TestCase(1, 0, 0)]
        [TestCase(3, 0, 2)]
        [TestCase(2, 5, 1)]
        public void CalculateMarketPrice_RedTapeIsAlwaysFree(int tier, int ap, int draw)
        {
            _card.cardType = ActionCardType.RedTape;
            _card.powerTier = tier;
            _card.apCost = ap;
            _card.cardsToDraw = draw;

            Assert.AreEqual(0, _card.CalculateMarketPrice());
        }

        [Test]
        public void CalculateMarketPrice_NeverBelowTwoForPurchasableCards()
        {
            foreach (ActionCardType type in System.Enum.GetValues(typeof(ActionCardType)))
            {
                if (type == ActionCardType.RedTape) continue;
                _card.cardType = type;
                _card.powerTier = 1;
                _card.apCost = 5;
                _card.cardsToDraw = 0;

                Assert.GreaterOrEqual(_card.CalculateMarketPrice(), 2, $"{type} fell below the minimum cost.");
            }
        }

        // ------------------------------------------------------------------ fixed-price override

        /// <summary>A free Staff tier-2 card that draws 1: formula 4 + 4 + 2 + 2 = 12.</summary>
        private void MakeTwelveFundingStaffCard()
        {
            _card.cardType = ActionCardType.Staff;
            _card.powerTier = 2;
            _card.apCost = 0;
            _card.cardsToDraw = 1;
        }

        [TestCase(99, Description = "Far above the formula")]
        [TestCase(3,  Description = "Below the formula")]
        [TestCase(1,  Description = "Below the formula's floor of 2")]
        public void CalculateMarketPrice_OverrideAboveZeroBeatsTheFormula(int priceOverride)
        {
            MakeTwelveFundingStaffCard();
            _card.marketPriceOverride = priceOverride;

            Assert.AreEqual(priceOverride, _card.CalculateMarketPrice(), "A set marketPriceOverride should be the market price.");
        }

        [Test]
        public void CalculateMarketPrice_OverrideZeroFallsBackToTheFormula()
        {
            MakeTwelveFundingStaffCard();
            _card.marketPriceOverride = 0;

            Assert.AreEqual(12, _card.FormulaMarketPrice(), "Sanity check on the formula.");
            Assert.AreEqual(_card.FormulaMarketPrice(), _card.CalculateMarketPrice(), "With no override the formula sets the price.");
        }

        [Test]
        public void CalculateMarketPrice_DefaultOverrideIsZero()
        {
            Assert.AreEqual(0, _card.marketPriceOverride, "A new card should use the formula by default.");
        }

        [TestCase(1)]
        [TestCase(99)]
        public void CalculateMarketPrice_RedTapeIsFreeEvenWithAnOverride(int priceOverride)
        {
            _card.cardType = ActionCardType.RedTape;
            _card.powerTier = 2;
            _card.marketPriceOverride = priceOverride;

            Assert.AreEqual(0, _card.CalculateMarketPrice(), "Red Tape must stay free whatever the override.");
            Assert.AreEqual(0, _card.FormulaMarketPrice(), "The formula alone also prices Red Tape at 0.");
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(99)]
        public void FormulaMarketPrice_IgnoresTheOverride(int priceOverride)
        {
            MakeTwelveFundingStaffCard();
            _card.marketPriceOverride = priceOverride;

            Assert.AreEqual(12, _card.FormulaMarketPrice(), "FormulaMarketPrice must not read marketPriceOverride.");
        }
    }
}
