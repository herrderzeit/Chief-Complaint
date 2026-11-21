using System.Collections.Generic;
using System.Linq;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests
{
    /// <summary>
    /// The paramedic handover rolled on arrival: <see cref="Handover.Pick"/>, <see cref="Handover.RushedRevealCount"/>,
    /// <see cref="HandoverRulesSO.Roll"/>, <see cref="PatientDeckManager.RollHandover"/> and how
    /// <see cref="PatientCardView.InitialiseCard"/> applies each outcome. Every roll uses a seeded <see cref="System.Random"/>
    /// or weights that leave only one possible outcome, so the suite is deterministic.
    /// </summary>
    [TestFixture]
    [Category("Handover")]
    public class HandoverTests
    {
        private const SymptomTier T1 = SymptomTier.Tier1, T2 = SymptomTier.Tier2, T3 = SymptomTier.Tier3;

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void Teardown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
            viewGo = null;
            view = null;
        }

        private T Track<T>(T o) where T : Object { created.Add(o); return o; }

        private HandoverRulesSO Rules(int ambFull, int ambRushed, int ambNone, int tfFull, int tfRushed, int tfNone)
        {
            var rules = Track(ScriptableObject.CreateInstance<HandoverRulesSO>());
            rules.ambulanceFullWeight = ambFull;
            rules.ambulanceRushedWeight = ambRushed;
            rules.ambulanceNoneWeight = ambNone;
            rules.traumaFlightFullWeight = tfFull;
            rules.traumaFlightRushedWeight = tfRushed;
            rules.traumaFlightNoneWeight = tfNone;
            return rules;
        }

        // ------------------------------------------------------------------ Handover.Pick

        [Test]
        public void Pick_AllZeroWeights_GivesNone()
        {
            var rng = new System.Random(1);
            for (int i = 0; i < 100; i++)
                Assert.AreEqual(HandoverKind.None, Handover.Pick(0, 0, 0, rng), "All-zero weights must always give None.");
        }

        [Test]
        public void Pick_NegativeWeights_AreTreatedAsZero()
        {
            var rng = new System.Random(2);
            for (int i = 0; i < 100; i++)
                Assert.AreEqual(HandoverKind.None, Handover.Pick(-5, -1, -3, rng), "Negative weights count as zero, so the roll falls back to None.");
        }

        [TestCase(1, 0, 0, HandoverKind.Full)]
        [TestCase(0, 1, 0, HandoverKind.Rushed)]
        [TestCase(0, 0, 1, HandoverKind.None)]
        [TestCase(50, 0, -10, HandoverKind.Full)]
        public void Pick_OnlyOneNonZeroWeight_AlwaysGivesThatOutcome(int full, int rushed, int none, HandoverKind expected)
        {
            var rng = new System.Random(3);
            for (int i = 0; i < 200; i++)
                Assert.AreEqual(expected, Handover.Pick(full, rushed, none, rng), $"Weights {full}/{rushed}/{none} roll {i}.");
        }

        // Seeded, so the counts are fixed; the 2-point tolerance only guards against a changed algorithm.
        [TestCase(7, 20, 73, Description = "Ambulance defaults")]
        [TestCase(65, 20, 15, Description = "Trauma Flight defaults")]
        [TestCase(1, 1, 1)]
        public void Pick_DistributionOverManyRolls_MatchesTheWeights(int full, int rushed, int none)
        {
            const int rolls = 20000;
            var rng = new System.Random(20261122);
            var counts = new Dictionary<HandoverKind, int> { { HandoverKind.Full, 0 }, { HandoverKind.Rushed, 0 }, { HandoverKind.None, 0 } };
            for (int i = 0; i < rolls; i++) counts[Handover.Pick(full, rushed, none, rng)]++;

            float total = full + rushed + none;
            AssertShare(HandoverKind.Full, counts, rolls, full / total);
            AssertShare(HandoverKind.Rushed, counts, rolls, rushed / total);
            AssertShare(HandoverKind.None, counts, rolls, none / total);
        }

        private static void AssertShare(HandoverKind kind, Dictionary<HandoverKind, int> counts, int rolls, float expected)
        {
            float actual = counts[kind] / (float)rolls;
            Assert.That(actual, Is.EqualTo(expected).Within(0.02f),
                $"{kind}: rolled {actual:P1} of the time, expected about {expected:P1}.");
        }

        // ------------------------------------------------------------------ Handover.RushedRevealCount

        private static IEnumerable<TestCaseData> RushedRevealCases()
        {
            yield return new TestCaseData(new[] { T1, T1, T3 }, 2).SetName("RushedRevealCount_T1T1T3_RevealsBothMinors");
            yield return new TestCaseData(new[] { T1, T3 }, 1).SetName("RushedRevealCount_T1T3_RevealsTheMinor");
            yield return new TestCaseData(new[] { T1, T2 }, 1).SetName("RushedRevealCount_T1T2_RevealsTheMinor");
            yield return new TestCaseData(new[] { T1, T2, T3 }, 2).SetName("RushedRevealCount_T1T2T3_RevealsEverythingBelowThePrimary");
            yield return new TestCaseData(new[] { T3 }, 0).SetName("RushedRevealCount_SingleSymptom_RevealsNothing");
            yield return new TestCaseData(new[] { T2, T2 }, 0).SetName("RushedRevealCount_SingleTier_RevealsNothing");
            yield return new TestCaseData(new[] { T1, T3, T3 }, 1).SetName("RushedRevealCount_TwoPrimaries_RevealsOnlyTheLowerTier");
            yield return new TestCaseData(new SymptomTier[0], 0).SetName("RushedRevealCount_NoSymptoms_RevealsNothing");
        }

        [TestCaseSource(nameof(RushedRevealCases))]
        public void RushedRevealCount_RevealsOnlySymptomsBelowThePrimaryTier(SymptomTier[] tiersSortedAscending, int expected)
        {
            Assert.AreEqual(expected, Handover.RushedRevealCount(tiersSortedAscending),
                $"Tiers [{string.Join(", ", tiersSortedAscending)}].");
        }

        // ------------------------------------------------------------------ HandoverRulesSO

        [Test]
        public void RulesSO_CodeDefaults_AreTheTunedWeights()
        {
            var rules = Track(ScriptableObject.CreateInstance<HandoverRulesSO>());
            Assert.AreEqual(new[] { 7, 20, 73 }, new[] { rules.ambulanceFullWeight, rules.ambulanceRushedWeight, rules.ambulanceNoneWeight },
                "Ambulance Full / Rushed / None defaults.");
            Assert.AreEqual(new[] { 65, 20, 15 }, new[] { rules.traumaFlightFullWeight, rules.traumaFlightRushedWeight, rules.traumaFlightNoneWeight },
                "Trauma Flight Full / Rushed / None defaults.");
        }

        [TestCase(100, 0, 0)]
        [TestCase(0, 100, 0)]
        [TestCase(7, 20, 73)]
        public void RulesSO_Roll_WalkIn_IsAlwaysNoneWhateverTheWeights(int full, int rushed, int none)
        {
            var rules = Rules(full, rushed, none, full, rushed, none);
            var rng = new System.Random(4);
            for (int i = 0; i < 200; i++)
                Assert.AreEqual(HandoverKind.None, rules.Roll(EscalationType.WalkIn, rng), "Walk-Ins never arrive with a handover.");
        }

        [Test]
        public void RulesSO_Roll_UsesTheWeightsForTheArrivalType()
        {
            // Ambulance can only be Rushed, Trauma Flight only Full: proves each arrival reads its own weights.
            var rules = Rules(0, 1, 0, 1, 0, 0);
            var rng = new System.Random(5);
            for (int i = 0; i < 100; i++)
            {
                Assert.AreEqual(HandoverKind.Rushed, rules.Roll(EscalationType.Ambulance, rng), "Ambulance roll.");
                Assert.AreEqual(HandoverKind.Full, rules.Roll(EscalationType.TraumaFlight, rng), "Trauma Flight roll.");
            }
        }

        // ------------------------------------------------------------------ PatientDeckManager.RollHandover

        [Test]
        public void DeckManager_RollHandover_FollowsTheAssignedRules()
        {
            var go = Track(new GameObject("PatientDeckManagerUnderTest"));
            var pdm = go.AddComponent<PatientDeckManager>();
            pdm.HandoverRules = Rules(1, 0, 0, 0, 1, 0);

            var walkIn = Track(ScriptableObject.CreateInstance<PatientCardSO>());
            walkIn.escalationPhase = EscalationType.WalkIn;
            var ambulance = Track(ScriptableObject.CreateInstance<PatientCardSO>());
            ambulance.escalationPhase = EscalationType.Ambulance;
            var flight = Track(ScriptableObject.CreateInstance<PatientCardSO>());
            flight.escalationPhase = EscalationType.TraumaFlight;

            // Only one outcome is possible per arrival, so the unseeded manager RNG cannot make this flaky.
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(HandoverKind.None, pdm.RollHandover(walkIn), "Walk-In.");
                Assert.AreEqual(HandoverKind.Full, pdm.RollHandover(ambulance), "Ambulance (only Full weighted).");
                Assert.AreEqual(HandoverKind.Rushed, pdm.RollHandover(flight), "Trauma Flight (only Rushed weighted).");
            }
            Assert.AreEqual(HandoverKind.None, pdm.RollHandover(null), "A missing patient gets no handover.");
        }

        [Test]
        public void DeckManager_WithoutRulesAsset_FallsBackToTheCodeDefaults()
        {
            var go = Track(new GameObject("PatientDeckManagerUnderTest"));
            var pdm = go.AddComponent<PatientDeckManager>();

            HandoverRulesSO rules = pdm.HandoverRules;
            Track(rules);
            Assert.IsNotNull(rules, "An unassigned HandoverRules must fall back to an in-memory default.");
            Assert.AreEqual(7, rules.ambulanceFullWeight);
            Assert.AreEqual(65, rules.traumaFlightFullWeight);
        }

        // ------------------------------------------------------------------ PatientCardView.InitialiseCard

        private GameObject viewGo;
        private PatientCardView view;
        private List<SymptomCardSO> symptomsIn;

        private void InitialiseView(HandoverKind handover, params SymptomTier[] tiers)
        {
            if (viewGo == null)
            {
                viewGo = Track(new GameObject("PatientUnderTest"));
                view = viewGo.AddComponent<PatientCardView>();
            }
            var patient = Track(ScriptableObject.CreateInstance<PatientCardSO>());
            patient.startingStability = 10;
            symptomsIn = new List<SymptomCardSO>();
            for (int i = 0; i < tiers.Length; i++)
            {
                var s = Track(ScriptableObject.CreateInstance<SymptomCardSO>());
                s.name = $"Symptom{i}_{tiers[i]}";
                symptomsIn.Add(s);
            }
            view.InitialiseCard(patient, new List<SymptomCardSO>(symptomsIn), new List<SymptomTier>(tiers), null, handover);
        }

        [Test]
        public void InitialiseCard_Rushed_RevealsTheTier1SymptomsAndHidesThePrimaryInPlace()
        {
            InitialiseView(HandoverKind.Rushed, T3, T1, T1);
            SymptomCardSO primary = symptomsIn[0];

            Assert.AreEqual(HandoverKind.Rushed, view.Handover);
            Assert.AreEqual(2, view.diagnosedCount, "Both Tier 1 symptoms arrive diagnosed.");
            CollectionAssert.AreEqual(new[] { T1, T1, T3 }, view.assignedTiers, "Rushed keeps the sorted order: the primary is not moved to the front.");
            Assert.AreSame(primary, view.assignedSymptoms[2], "The primary symptom stays last, hidden.");
            Assert.IsFalse(view.isFullyDiagnosed, "The primary must still be undiagnosed.");
        }

        [Test]
        public void InitialiseCard_Rushed_TwoTiers_RevealsOnlyTheMinor()
        {
            InitialiseView(HandoverKind.Rushed, T2, T1);

            Assert.AreEqual(1, view.diagnosedCount);
            CollectionAssert.AreEqual(new[] { T1, T2 }, view.assignedTiers);
            Assert.AreSame(symptomsIn[0], view.assignedSymptoms[1], "The Tier 2 primary stays hidden at the back.");
        }

        [Test]
        public void InitialiseCard_Full_MovesThePrimaryFirstAndRevealsIt()
        {
            InitialiseView(HandoverKind.Full, T1, T3, T1);
            SymptomCardSO primary = symptomsIn[1];

            Assert.AreEqual(HandoverKind.Full, view.Handover);
            Assert.AreEqual(1, view.diagnosedCount, "Only the primary arrives diagnosed.");
            Assert.AreSame(primary, view.assignedSymptoms[0], "The primary symptom is handed over first.");
            CollectionAssert.AreEqual(new[] { T3, T1, T1 }, view.assignedTiers, "The hidden symptoms stay sorted behind it.");
        }

        [Test]
        public void InitialiseCard_None_RevealsNothingAndKeepsTheSortedOrder()
        {
            InitialiseView(HandoverKind.None, T3, T1, T2);

            Assert.AreEqual(HandoverKind.None, view.Handover);
            Assert.AreEqual(0, view.diagnosedCount);
            CollectionAssert.AreEqual(new[] { T1, T2, T3 }, view.assignedTiers);
        }

        [Test]
        public void InitialiseCard_PooledCard_ReplacesThePreviousHandover()
        {
            InitialiseView(HandoverKind.Full, T1, T3);
            InitialiseView(HandoverKind.None, T1, T3);

            Assert.AreEqual(HandoverKind.None, view.Handover, "A reused card must not keep the previous patient's handover.");
            Assert.AreEqual(0, view.diagnosedCount);
            CollectionAssert.AreEqual(new[] { T1, T3 }, view.assignedTiers);
        }

        private static IEnumerable<TestCaseData> EveryTierMix()
        {
            var tiers = new[] { T1, T2, T3 };
            yield return Mix(T1);
            yield return Mix(T3);
            foreach (var a in tiers)
            foreach (var b in tiers)
            {
                yield return Mix(a, b);
                foreach (var c in tiers) yield return Mix(a, b, c);
            }
        }

        private static TestCaseData Mix(params SymptomTier[] tiers) =>
            new TestCaseData((object)tiers).SetName(
                "InitialiseCard_Rushed_NeverFullyDiagnosed_" + string.Concat(tiers.Select(t => "T" + (int)t)));

        [TestCaseSource(nameof(EveryTierMix))]
        public void InitialiseCard_Rushed_NeverLeavesThePatientFullyDiagnosed(SymptomTier[] tiers)
        {
            InitialiseView(HandoverKind.Rushed, tiers);

            Assert.IsFalse(view.isFullyDiagnosed, $"Rushed handover fully diagnosed [{string.Join(", ", tiers)}].");
            Assert.Less(view.diagnosedCount, tiers.Length);
            SymptomTier primary = tiers.Max();
            for (int i = 0; i < view.diagnosedCount; i++)
                Assert.Less(view.assignedTiers[i], primary, $"Revealed symptom {i} must be below the primary's tier.");
        }
    }
}
