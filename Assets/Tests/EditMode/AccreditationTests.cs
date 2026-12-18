using System.Collections.Generic;
using ChiefComplaint.Core;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// The Accreditation Inspection rules on their own: <see cref="AccreditationRulesSO"/> scheduling (which shift holds
    /// which inspection) and <see cref="AccreditationTracker"/> (each check at its boundary, the "since last inspection"
    /// windows, one result per inspection). Plain logic, no scene.
    /// </summary>
    [Category("Accreditation")]
    public class AccreditationTests
    {
        private AccreditationRulesSO rules;

        [SetUp]
        public void Setup()
        {
            rules = ScriptableObject.CreateInstance<AccreditationRulesSO>(); // code defaults: every 5 shifts, 4 inspections
        }

        [TearDown]
        public void Teardown()
        {
            if (rules != null) Object.DestroyImmediate(rules);
        }

        /// <summary>A criteria set whose limits are all exactly the given values.</summary>
        private static InspectionCriteria Criteria(int minRep = 5, int maxCodeBlue = 1, int minUpgraded = 2, int minCures = 3, int maxDeaths = 1) =>
            new InspectionCriteria("Test Inspection", minRep, maxCodeBlue, minUpgraded, minCures, maxDeaths);

        /// <summary>A snapshot that sits exactly on every limit of <see cref="Criteria"/>'s defaults.</summary>
        private static InspectionSnapshot OnTheLimits(int rep = 5, int codeBlue = 1, int upgraded = 2, int cures = 3, int deaths = 1) =>
            new InspectionSnapshot(rep, codeBlue, upgraded, cures, deaths);

        /// <summary>Rules with one lenient inspection (all zero minimums, generous maximums) per entry.</summary>
        private void UseLenientRules(int count, int everyN = 5)
        {
            rules.inspectionEveryNShifts = everyN;
            rules.inspections = new List<InspectionCriteria>();
            for (int i = 0; i < count; i++) rules.inspections.Add(new InspectionCriteria($"Lenient {i + 1}", 0, 99, 0, 0, 99));
        }

        // ------------------------------------------------------------------ AccreditationRulesSO

        [Test]
        public void Rules_CodeDefaults_MatchTheDecidedTable()
        {
            Assert.AreEqual(5, rules.inspectionEveryNShifts);
            Assert.AreEqual(4, rules.InspectionCount);
            int[,] expected = { { 8, 1, 2, 3, 1 }, { 10, 1, 4, 2, 1 }, { 8, 2, 5, 2, 1 }, { 6, 4, 6, 2, 2 } };
            string[] titles = { "Initial Review", "Clinical Audit", "Safety Review", "Full Accreditation" };
            for (int i = 0; i < 4; i++)
            {
                InspectionCriteria c = rules.CriteriaFor(i + 1);
                Assert.AreEqual(titles[i], c.title, $"Inspection {i + 1}: title.");
                CollectionAssert.AreEqual(new[] { expected[i, 0], expected[i, 1], expected[i, 2], expected[i, 3], expected[i, 4] },
                    new[] { c.minReputation, c.maxCodeBlue, c.minUpgradedCards, c.minCuresSinceLast, c.maxDeathsSinceLast },
                    $"Inspection {i + 1} ({c.title}): minRep / maxCodeBlue / minUpgraded / minCures / maxDeaths.");
            }
        }

        [TestCase(5, 1)]
        [TestCase(10, 2)]
        [TestCase(15, 3)]
        [TestCase(20, 4)]
        [TestCase(4, 0)]
        [TestCase(6, 0)]
        [TestCase(25, 0)]
        [TestCase(0, 0)]
        [TestCase(-5, 0)]
        public void InspectionNumberAt_OnlyEveryFifthShiftUpToTheFourth(int shift, int expected)
        {
            Assert.AreEqual(expected, rules.InspectionNumberAt(shift), $"Inspection held at the end of shift {shift}.");
        }

        [TestCase(-3, 1)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(5, 1)]
        [TestCase(6, 2)]
        [TestCase(10, 2)]
        [TestCase(11, 3)]
        [TestCase(16, 4)]
        [TestCase(20, 4)]
        [TestCase(21, 0)]
        [TestCase(100, 0)]
        public void NextInspectionNumber_IsTheNextAtOrAfterTheShift(int shift, int expected)
        {
            Assert.AreEqual(expected, rules.NextInspectionNumber(shift), $"Next inspection at or after shift {shift}.");
        }

        [Test]
        public void FinalShift_IsIntervalTimesCount()
        {
            Assert.AreEqual(20, rules.FinalShift);
            UseLenientRules(3, everyN: 4);
            Assert.AreEqual(12, rules.FinalShift);
        }

        [Test]
        public void FinalShift_WithNoInspections_IsZero()
        {
            rules.inspections = new List<InspectionCriteria>();
            Assert.AreEqual(0, rules.InspectionCount);
            Assert.AreEqual(0, rules.FinalShift);
            Assert.AreEqual(0, rules.InspectionNumberAt(5));
            Assert.AreEqual(0, rules.NextInspectionNumber(1));
        }

        [Test]
        public void Interval_BelowOne_IsTreatedAsEveryShift()
        {
            rules.inspectionEveryNShifts = 0; // [Min(1)] in the Inspector, but a script could still set it
            Assert.AreEqual(1, rules.InspectionNumberAt(1));
            Assert.AreEqual(4, rules.InspectionNumberAt(4));
            Assert.AreEqual(0, rules.InspectionNumberAt(5));
            Assert.AreEqual(4, rules.FinalShift);
        }

        [TestCase(1, 5)]
        [TestCase(2, 10)]
        [TestCase(4, 20)]
        public void ShiftOf_IsNumberTimesInterval(int number, int shift)
        {
            Assert.AreEqual(shift, rules.ShiftOf(number));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(5)]
        public void CriteriaFor_OutOfRange_IsNull(int number)
        {
            Assert.IsNull(rules.CriteriaFor(number), $"Inspection {number} does not exist.");
        }

        [Test]
        public void CriteriaFor_InRange_ReturnsTheEntryInOrder()
        {
            Assert.AreSame(rules.inspections[0], rules.CriteriaFor(1));
            Assert.AreSame(rules.inspections[3], rules.CriteriaFor(4));
        }

        // ------------------------------------------------------------------ Checks at their boundaries

        [Test]
        public void Snapshot_ExactlyOnEveryLimit_Passes()
        {
            CollectionAssert.IsEmpty(AccreditationTracker.FailedChecks(Criteria(), OnTheLimits()),
                "Meeting a minimum exactly, or sitting exactly on a maximum, must pass.");
        }

        [TestCase(InspectionCheck.Reputation, 4, 1, 2, 3, 1)]
        [TestCase(InspectionCheck.CodeBlue, 5, 2, 2, 3, 1)]
        [TestCase(InspectionCheck.UpgradedCards, 5, 1, 1, 3, 1)]
        [TestCase(InspectionCheck.Cures, 5, 1, 2, 2, 1)]
        [TestCase(InspectionCheck.Deaths, 5, 1, 2, 3, 2)]
        public void Snapshot_OnePastOneLimit_FailsOnlyThatCheck(InspectionCheck check, int rep, int codeBlue, int upgraded, int cures, int deaths)
        {
            var snapshot = new InspectionSnapshot(rep, codeBlue, upgraded, cures, deaths);

            CollectionAssert.AreEqual(new[] { check }, AccreditationTracker.FailedChecks(Criteria(), snapshot),
                $"One past the {check} limit should fail {check} alone.");
            Assert.IsFalse(AccreditationTracker.IsMet(check, Criteria(), snapshot));
        }

        [Test]
        public void FailedChecks_AreInDisplayOrder()
        {
            var snapshot = new InspectionSnapshot(0, 9, 0, 0, 9); // fails everything

            CollectionAssert.AreEqual(AccreditationTracker.AllChecks, AccreditationTracker.FailedChecks(Criteria(), snapshot));
            CollectionAssert.AreEqual(
                new[] { InspectionCheck.Reputation, InspectionCheck.CodeBlue, InspectionCheck.UpgradedCards, InspectionCheck.Cures, InspectionCheck.Deaths },
                AccreditationTracker.AllChecks, "Display order: Reputation, Code Blue, Tier 2+ cards, cures, deaths.");
        }

        [Test]
        public void FailedChecks_SomeFailing_KeepsDisplayOrder()
        {
            var snapshot = new InspectionSnapshot(5, 2, 2, 0, 1); // Code Blue over and cures short

            CollectionAssert.AreEqual(new[] { InspectionCheck.CodeBlue, InspectionCheck.Cures },
                AccreditationTracker.FailedChecks(Criteria(), snapshot));
        }

        [TestCase(InspectionCheck.Reputation, 5, false)]
        [TestCase(InspectionCheck.CodeBlue, 1, true)]
        [TestCase(InspectionCheck.UpgradedCards, 2, false)]
        [TestCase(InspectionCheck.Cures, 3, false)]
        [TestCase(InspectionCheck.Deaths, 1, true)]
        public void LimitOf_AndIsMaximum_DescribeEachCheck(InspectionCheck check, int limit, bool isMaximum)
        {
            Assert.AreEqual(limit, AccreditationTracker.LimitOf(check, Criteria()));
            Assert.AreEqual(isMaximum, AccreditationTracker.IsMaximum(check));
        }

        [TestCase(InspectionCheck.Reputation, 7)]
        [TestCase(InspectionCheck.CodeBlue, 2)]
        [TestCase(InspectionCheck.UpgradedCards, 3)]
        [TestCase(InspectionCheck.Cures, 4)]
        [TestCase(InspectionCheck.Deaths, 5)]
        public void Snapshot_ValueOf_ReadsTheMatchingField(InspectionCheck check, int expected)
        {
            Assert.AreEqual(expected, new InspectionSnapshot(7, 2, 3, 4, 5).ValueOf(check));
        }

        // ------------------------------------------------------------------ AccreditationTracker

        [Test]
        public void Tracker_WithoutRules_Throws()
        {
            Assert.Throws<System.ArgumentNullException>(() => new AccreditationTracker(null));
        }

        [Test]
        public void Inspect_OnANonInspectionShift_ReturnsNullAndRecordsNothing()
        {
            var tracker = new AccreditationTracker(rules);
            int raised = 0;
            tracker.OnInspectionResolved += _ => raised++;

            foreach (int shift in new[] { 0, 1, 4, 6, 9, 25 })
                Assert.IsNull(tracker.Inspect(shift, 99, 0, 99, 99), $"No inspection is due at the end of shift {shift}.");

            Assert.AreEqual(0, tracker.Results.Count);
            Assert.IsNull(tracker.LastResult);
            Assert.AreEqual(0, raised, "OnInspectionResolved must not fire without an inspection.");
        }

        [Test]
        public void Inspect_OnShiftFive_HoldsInspectionOne()
        {
            var tracker = new AccreditationTracker(rules);

            InspectionResult result = tracker.Inspect(5, 8, 1, 2, 3);

            Assert.IsNotNull(result);
            Assert.AreEqual(1, result.Number);
            Assert.AreEqual(5, result.Shift);
            Assert.IsFalse(result.IsFinal);
            Assert.AreSame(rules.CriteriaFor(1), result.Criteria);
            Assert.IsTrue(result.Passed, "8 Reputation, 1 Code Blue, 2 Tier 2+ cards and 3 cures exactly meet the Initial Review.");
            Assert.AreEqual(8, result.Snapshot.Reputation);
            Assert.AreEqual(3, result.Snapshot.CuresSinceLast);
            Assert.AreSame(result, tracker.LastResult);
        }

        [Test]
        public void Inspect_AFailingSnapshot_ListsTheFailedChecks()
        {
            var tracker = new AccreditationTracker(rules);

            InspectionResult result = tracker.Inspect(5, 7, 2, 2, 3); // Reputation one short, Code Blue one over

            Assert.IsFalse(result.Passed);
            CollectionAssert.AreEqual(new[] { InspectionCheck.Reputation, InspectionCheck.CodeBlue }, result.FailedChecks);
        }

        [Test]
        public void Inspect_TheSameShiftTwice_HoldsItOnce()
        {
            var tracker = new AccreditationTracker(rules);
            int raised = 0;
            tracker.OnInspectionResolved += _ => raised++;

            Assert.IsNotNull(tracker.Inspect(5, 99, 0, 99, 99));
            Assert.IsNull(tracker.Inspect(5, 99, 0, 99, 99), "An inspection already held must not be held again.");

            Assert.AreEqual(1, tracker.Results.Count);
            Assert.AreEqual(1, raised, "OnInspectionResolved fires once per inspection.");
        }

        [Test]
        public void Inspect_AnEarlierInspectionAfterALaterOne_IsNotHeld()
        {
            var tracker = new AccreditationTracker(rules);
            Assert.IsNotNull(tracker.Inspect(5, 99, 0, 99, 99));
            Assert.IsNotNull(tracker.Inspect(10, 99, 0, 99, 99));

            Assert.IsNull(tracker.Inspect(5, 99, 0, 99, 99), "Inspection 1 is already behind the hospital.");
            Assert.AreEqual(2, tracker.Results.Count);
        }

        [Test]
        public void Inspect_AllFour_OnlyTheLastIsFinal()
        {
            var tracker = new AccreditationTracker(rules);
            var results = new List<InspectionResult>();
            tracker.OnInspectionResolved += results.Add;

            for (int shift = 1; shift <= 25; shift++) tracker.Inspect(shift, 99, 0, 99, 99);

            Assert.AreEqual(4, results.Count, "Exactly four inspections in shifts 1–25.");
            CollectionAssert.AreEqual(new[] { 5, 10, 15, 20 }, results.ConvertAll(r => r.Shift));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, results.ConvertAll(r => r.Number));
            CollectionAssert.AreEqual(new[] { false, false, false, true }, results.ConvertAll(r => r.IsFinal));
            CollectionAssert.AreEqual(results, tracker.Results, "Results holds the same inspections, in order.");
        }

        [Test]
        public void OnInspectionResolved_FiresOnceWithTheReturnedResult()
        {
            var tracker = new AccreditationTracker(rules);
            var raised = new List<InspectionResult>();
            tracker.OnInspectionResolved += raised.Add;

            InspectionResult result = tracker.Inspect(5, 0, 9, 0, 0); // a fail still raises it

            Assert.AreEqual(1, raised.Count);
            Assert.AreSame(result, raised[0]);
            Assert.IsFalse(result.Passed);
        }

        [Test]
        public void RecordDeath_CountsTowardsTotalAndTheWindow()
        {
            var tracker = new AccreditationTracker(rules);

            tracker.RecordDeath();
            tracker.RecordDeath();

            Assert.AreEqual(2, tracker.TotalDeaths);
            Assert.AreEqual(2, tracker.Snapshot(8, 0, 0, 0).DeathsSinceLast);
        }

        [Test]
        public void Snapshot_PassesTheLiveValuesThrough()
        {
            var tracker = new AccreditationTracker(rules);

            InspectionSnapshot s = tracker.Snapshot(9, 2, 4, 6);

            Assert.AreEqual(9, s.Reputation);
            Assert.AreEqual(2, s.CodeBlue);
            Assert.AreEqual(4, s.UpgradedCards);
            Assert.AreEqual(6, s.CuresSinceLast, "Before any inspection the window starts at the start of the run.");
            Assert.AreEqual(0, s.DeathsSinceLast);
        }

        [Test]
        public void SinceLastWindows_ResetAfterEachInspection()
        {
            var tracker = new AccreditationTracker(rules);
            tracker.RecordDeath();
            InspectionResult first = tracker.Inspect(5, 99, 0, 99, 4);
            Assert.AreEqual(4, first.Snapshot.CuresSinceLast);
            Assert.AreEqual(1, first.Snapshot.DeathsSinceLast);

            InspectionSnapshot straightAfter = tracker.Snapshot(99, 0, 99, 4);
            Assert.AreEqual(0, straightAfter.CuresSinceLast, "Cures counted at inspection 1 must not count towards inspection 2.");
            Assert.AreEqual(0, straightAfter.DeathsSinceLast, "Deaths counted at inspection 1 must not count towards inspection 2.");

            tracker.RecordDeath();
            tracker.RecordDeath();
            InspectionResult second = tracker.Inspect(10, 99, 0, 99, 6); // 2 more cures this window
            Assert.AreEqual(2, second.Snapshot.CuresSinceLast);
            Assert.AreEqual(2, second.Snapshot.DeathsSinceLast);
            Assert.AreEqual(3, tracker.TotalDeaths, "TotalDeaths covers the whole run.");
        }

        [Test]
        public void SinceLastWindows_ResetEvenAfterAFailedInspection()
        {
            var tracker = new AccreditationTracker(rules);
            tracker.RecordDeath();
            tracker.RecordDeath();
            Assert.IsFalse(tracker.Inspect(5, 99, 0, 99, 5).Passed, "Fixture: two deaths fail the Initial Review.");

            Assert.AreEqual(0, tracker.Snapshot(99, 0, 99, 5).DeathsSinceLast);
            Assert.AreEqual(0, tracker.Snapshot(99, 0, 99, 5).CuresSinceLast);
        }

        [Test]
        public void SinceLastWindows_CuresBelowTheLastCount_ClampToZero()
        {
            var tracker = new AccreditationTracker(rules);
            tracker.Inspect(5, 99, 0, 99, 6);

            Assert.AreEqual(0, tracker.Snapshot(99, 0, 99, 2).CuresSinceLast, "A lower cure total (e.g. a reset counter) must never go negative.");
        }

        [Test]
        public void Inspect_CuresWindow_FailsTheSecondInspectionWhenAllCuresCameBeforeTheFirst()
        {
            var tracker = new AccreditationTracker(rules);
            Assert.IsTrue(tracker.Inspect(5, 99, 0, 99, 10).Passed);

            InspectionResult second = tracker.Inspect(10, 99, 0, 99, 11); // one cure since; Clinical Audit needs 2

            CollectionAssert.AreEqual(new[] { InspectionCheck.Cures }, second.FailedChecks);
        }

        [Test]
        public void Tracker_DoesNotMutateTheRulesAsset()
        {
            var tracker = new AccreditationTracker(rules);
            for (int shift = 1; shift <= 20; shift++) tracker.Inspect(shift, 0, 9, 0, 0);

            Assert.AreEqual(5, rules.inspectionEveryNShifts);
            Assert.AreEqual(4, rules.InspectionCount);
            Assert.AreEqual(8, rules.CriteriaFor(1).minReputation, "Inspecting must never write into the rules asset.");
            Assert.AreEqual(2, rules.CriteriaFor(4).maxDeathsSinceLast);
        }

        [Test]
        public void Inspect_CustomRules_FollowTheirIntervalAndCount()
        {
            UseLenientRules(2, everyN: 3);
            var tracker = new AccreditationTracker(rules);

            Assert.IsNull(tracker.Inspect(2, 0, 0, 0, 0));
            InspectionResult first = tracker.Inspect(3, 0, 0, 0, 0);
            InspectionResult last = tracker.Inspect(6, 0, 0, 0, 0);

            Assert.AreEqual(1, first.Number);
            Assert.IsFalse(first.IsFinal);
            Assert.AreEqual(2, last.Number);
            Assert.IsTrue(last.IsFinal);
            Assert.IsNull(tracker.Inspect(9, 0, 0, 0, 0), "No third inspection with two entries.");
        }
    }
}
