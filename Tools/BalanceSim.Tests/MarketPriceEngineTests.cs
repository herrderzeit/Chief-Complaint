using ChiefComplaint.Sim.Data;
using Xunit;
using static ChiefComplaint.Sim.Tests.Fixtures;

namespace ChiefComplaint.Sim.Tests
{
    /// <summary>
    /// <see cref="CardDef.MarketPrice"/> mirrors <c>ActionCardSO.CalculateMarketPrice</c>: Red Tape is always free, a set
    /// <see cref="CardDef.PriceOverride"/> (from <c>marketPriceOverride</c>) is the price, otherwise the formula prices it.
    /// </summary>
    public class MarketPriceEngineTests
    {
        /// <summary>A free Staff tier-2 card that draws 1: formula 4 + 4 + 2 + 2 = 12.</summary>
        private static CardDef TwelveFundingStaff() => new CardDef
        {
            Id = "staff12", Name = "Staff 12", Type = CardType.Staff, PowerTier = 2, ApCost = 0, CardsToDraw = 1,
        };

        [Fact]
        public void No_override_uses_the_formula()
        {
            CardDef card = TwelveFundingStaff();
            Assert.Null(card.PriceOverride);
            Assert.Equal(12, card.MarketPrice);
        }

        [Theory]
        [InlineData(99)]
        [InlineData(3)]
        [InlineData(1)]   // below the formula's floor of 2: the override still wins
        public void PriceOverride_beats_the_formula(int priceOverride)
        {
            CardDef card = TwelveFundingStaff();
            card.PriceOverride = priceOverride;
            Assert.Equal(priceOverride, card.MarketPrice);
        }

        [Fact]
        public void PriceOverride_beats_the_formula_on_a_fixture_card()
        {
            CardDef cure = Cure(3);              // formula 3 + 9 = 12
            Assert.Equal(12, cure.MarketPrice);
            cure.PriceOverride = 5;
            Assert.Equal(5, cure.MarketPrice);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(1)]
        [InlineData(99)]
        public void Red_Tape_stays_free_even_with_an_override(int? priceOverride)
        {
            CardDef redTape = RedTape();
            redTape.PowerTier = 2;
            redTape.PriceOverride = priceOverride;
            Assert.Equal(0, redTape.MarketPrice);
        }
    }
}
