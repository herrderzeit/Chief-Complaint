using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Core;
using ChiefComplaint.Utils;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// Covers time-based escalation (the stalling-exploit fix): <see cref="PatientDeckManager"/> unlocks the
    /// Ambulance and Trauma Flight pools on enough cures OR when a set shift starts, each pool exactly once,
    /// and <see cref="GameManager.StartNewShift"/> reports the new shift to it.
    /// </summary>
    [Category("Escalation")]
    public class EscalationByShiftTests
    {
        private readonly List<Object> created = new List<Object>();
        private PatientDeckManager pdm;
        private PatientCardSO walkIn;
        private List<PatientCardSO> ambulances;
        private List<PatientCardSO> traumas;

        private PatientDeckManager previousPdmInstance;
        private bool pdmOverridden;

        [SetUp]
        public void Setup()
        {
            var go = new GameObject("EscalationTestsPatientDeckManager");
            created.Add(go);
            pdm = go.AddComponent<PatientDeckManager>();
            pdm.ambulanceCureThreshold = 3;
            pdm.traumaFlightCureThreshold = 8;

            walkIn = NewPatient(EscalationType.WalkIn);
            ambulances = new List<PatientCardSO> { NewPatient(EscalationType.Ambulance), NewPatient(EscalationType.Ambulance) };
            traumas = new List<PatientCardSO> { NewPatient(EscalationType.TraumaFlight) };

            pdm.walkInPool = new List<PatientCardSO> { walkIn };
            pdm.ambulancePool = new List<PatientCardSO>(ambulances);
            pdm.traumaFlightPool = new List<PatientCardSO>(traumas);
            // Awake does not run for AddComponent in EditMode, so build the opening deck as Awake would.
            pdm.activePatientDeck = new List<PatientCardSO> { walkIn };
        }

        [TearDown]
        public void Teardown()
        {
            // Restore the singleton before destroying ours, so its OnDestroy cannot clear a real instance.
            if (pdmOverridden) SetInstance(previousPdmInstance);
            pdmOverridden = false;
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private PatientCardSO NewPatient(EscalationType phase)
        {
            var p = ScriptableObject.CreateInstance<PatientCardSO>();
            p.escalationPhase = phase;
            created.Add(p);
            return p;
        }

        private void Cure(int times)
        {
            for (int i = 0; i < times; i++) pdm.PatientSuccessfullyCured(walkIn);
        }

        private bool AmbulancesInDeck => ambulances.All(pdm.activePatientDeck.Contains);
        private bool TraumasInDeck => traumas.All(pdm.activePatientDeck.Contains);

        private static void SetInstance(PatientDeckManager value) =>
            typeof(Singleton<PatientDeckManager>).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
                .GetSetMethod(true).Invoke(null, new object[] { value });

        // ------------------------------------------------------------------ shift / cure matrix

        [TestCase(4, 0, 5, 10, false, false, TestName = "Shift4_NoCures_NothingUnlocked")]
        [TestCase(5, 0, 5, 10, true, false, TestName = "Shift5_NoCures_AmbulancesUnlock")]
        [TestCase(10, 0, 5, 10, true, true, TestName = "Shift10_NoCures_BothUnlock")]
        [TestCase(3, 3, 5, 10, true, false, TestName = "Shift3_ThreeCures_CuresStillUnlockAmbulances")]
        [TestCase(20, 0, 0, 0, false, false, TestName = "Shift20_ZeroThresholds_TimeRuleDisabled")]
        public void Escalation_UnlocksByShiftOrCures(int shift, int cures, int ambulanceShift, int traumaShift,
            bool expectAmbulance, bool expectTrauma)
        {
            pdm.AmbulanceShiftThreshold = ambulanceShift;
            pdm.TraumaFlightShiftThreshold = traumaShift;

            Cure(cures);
            pdm.NotifyShiftStarted(shift);

            Assert.AreEqual(expectAmbulance, AmbulancesInDeck,
                $"Ambulance pool in deck at shift {shift} with {cures} cures (shift threshold {ambulanceShift}).");
            Assert.AreEqual(expectTrauma, TraumasInDeck,
                $"Trauma Flight pool in deck at shift {shift} with {cures} cures (shift threshold {traumaShift}).");

            EscalationType expectedPhase = expectTrauma ? EscalationType.TraumaFlight
                : expectAmbulance ? EscalationType.Ambulance : EscalationType.WalkIn;
            Assert.AreEqual(expectedPhase, pdm.CurrentEscalation);
        }

        [Test]
        public void Escalation_ShiftJustBelowThreshold_StaysOnWalkIns()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;

            for (int shift = 1; shift <= 4; shift++) pdm.NotifyShiftStarted(shift);

            Assert.AreEqual("Walk-Ins", pdm.GetEscalationPhase());
            CollectionAssert.AreEqual(new[] { walkIn }, pdm.activePatientDeck, "Only the opening Walk-In should be in the deck.");
        }

        // ------------------------------------------------------------------ cure thresholds (time rule off)

        [TestCase(2, "Walk-Ins", TestName = "Cures2_StillWalkIns")]
        [TestCase(3, "Ambulances", TestName = "Cures3_AmbulancesUnlock")]
        [TestCase(7, "Ambulances", TestName = "Cures7_StillAmbulances")]
        [TestCase(8, "Trauma Flights", TestName = "Cures8_TraumaFlightsUnlock")]
        public void Escalation_CureThresholdBoundaries(int cures, string expectedPhase)
        {
            // Shift thresholds 0 switch the time rule off, so only cures can escalate.
            pdm.AmbulanceShiftThreshold = 0;
            pdm.TraumaFlightShiftThreshold = 0;

            Cure(cures);

            Assert.AreEqual(expectedPhase, pdm.GetEscalationPhase(),
                $"After {cures} cures (thresholds {pdm.ambulanceCureThreshold} / {pdm.traumaFlightCureThreshold}).");
            Assert.AreEqual(cures >= 3, AmbulancesInDeck, $"Ambulance pool in deck after {cures} cures.");
            Assert.AreEqual(cures >= 8, TraumasInDeck, $"Trauma Flight pool in deck after {cures} cures.");
        }

        // ------------------------------------------------------------------ cure threshold 0 = by shift only (Accreditation)

        [TestCase(1, false, false, TestName = "ZeroCureThresholds_Shift1_ManyCures_NothingUnlocked")]
        [TestCase(4, false, false, TestName = "ZeroCureThresholds_Shift4_ManyCures_NothingUnlocked")]
        [TestCase(5, true, false, TestName = "ZeroCureThresholds_Shift5_AmbulancesOnly")]
        [TestCase(14, true, false, TestName = "ZeroCureThresholds_Shift14_StillNoTraumaFlights")]
        [TestCase(15, true, true, TestName = "ZeroCureThresholds_Shift15_TraumaFlightsUnlock")]
        public void ZeroCureThresholds_UnlockByShiftOnly_NeverFromCures(int shift, bool expectAmbulance, bool expectTrauma)
        {
            pdm.ambulanceCureThreshold = 0;
            pdm.traumaFlightCureThreshold = 0;
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 15;

            Cure(20); // far more than any old cure threshold
            for (int s = 1; s <= shift; s++) pdm.NotifyShiftStarted(s);

            Assert.AreEqual(expectAmbulance, AmbulancesInDeck, $"Ambulance pool in deck at shift {shift} with 20 cures and cure threshold 0.");
            Assert.AreEqual(expectTrauma, TraumasInDeck, $"Trauma Flight pool in deck at shift {shift} with 20 cures and cure threshold 0.");
        }

        [Test]
        public void ZeroCureThresholds_CuringBeforeTheShift_DoesNotUnlock()
        {
            pdm.ambulanceCureThreshold = 0;
            pdm.traumaFlightCureThreshold = 0;
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 15;
            var raised = new List<string>();
            pdm.OnEscalationPhaseChanged += raised.Add;

            pdm.NotifyShiftStarted(2);
            Cure(1); // 0 cures already met "0", which used to unlock straight away

            Assert.AreEqual("Walk-Ins", pdm.GetEscalationPhase());
            CollectionAssert.IsEmpty(raised, "A cure threshold of 0 must not announce any escalation.");
        }

        [Test]
        public void ZeroCureThresholds_AndZeroShiftThresholds_NeverUnlock()
        {
            pdm.ambulanceCureThreshold = 0;
            pdm.traumaFlightCureThreshold = 0;
            pdm.AmbulanceShiftThreshold = 0;
            pdm.TraumaFlightShiftThreshold = 0;

            Cure(30);
            pdm.NotifyShiftStarted(40);

            Assert.IsFalse(AmbulancesInDeck);
            Assert.IsFalse(TraumasInDeck);
        }

        [Test]
        public void MixedThresholds_ANonZeroCureThresholdStillUnlocksByCures()
        {
            // Ambulances by shift only; Trauma Flights still by cures (or shift 15).
            pdm.ambulanceCureThreshold = 0;
            pdm.traumaFlightCureThreshold = 8;
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 15;

            pdm.NotifyShiftStarted(2);
            Cure(7);
            Assert.IsFalse(AmbulancesInDeck, "Cure threshold 0: Ambulances wait for shift 5.");
            Assert.IsFalse(TraumasInDeck, "7 cures is one short of 8.");

            Cure(1);
            Assert.IsTrue(TraumasInDeck, "The 8th cure still unlocks Trauma Flights.");
            Assert.IsFalse(AmbulancesInDeck, "Cures never unlock a pool whose cure threshold is 0.");
        }

        [Test]
        public void ComponentDefaults_MatchTheDecidedThresholds()
        {
            var go = new GameObject("EscalationTestsDefaultsPatientDeckManager");
            created.Add(go);
            var fresh = go.AddComponent<PatientDeckManager>();

            Assert.AreEqual(3, fresh.ambulanceCureThreshold, "Ambulances unlock after 3 cures by default.");
            Assert.AreEqual(8, fresh.traumaFlightCureThreshold, "Trauma Flights unlock after 8 cures by default.");
            Assert.AreEqual(5, fresh.AmbulanceShiftThreshold, "Ambulances unlock at shift 5 by default.");
            Assert.AreEqual(15, fresh.TraumaFlightShiftThreshold, "Trauma Flights unlock at shift 15 by default.");
        }

        // ------------------------------------------------------------------ exactly once

        [Test]
        public void Pools_AreAddedExactlyOnce_WhenCureAndShiftConditionsAreBothMet()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;

            Cure(3);                    // Ambulances by cures
            pdm.NotifyShiftStarted(5);      // ...and by shift
            pdm.NotifyShiftStarted(6);
            pdm.NotifyShiftStarted(10);     // Trauma Flights by shift
            Cure(5);                    // ...and by cures (8 total)
            pdm.NotifyShiftStarted(11);
            Cure(1);

            foreach (var a in ambulances)
                Assert.AreEqual(1, pdm.activePatientDeck.Count(p => p == a), "Each Ambulance patient should be in the deck exactly once.");
            foreach (var t in traumas)
                Assert.AreEqual(1, pdm.activePatientDeck.Count(p => p == t), "Each Trauma Flight patient should be in the deck exactly once.");
            Assert.AreEqual(1 + ambulances.Count + traumas.Count, pdm.activePatientDeck.Count);
        }

        [Test]
        public void Unlocking_DoesNotMutateThePoolLists()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;

            pdm.NotifyShiftStarted(10);
            pdm.DrawRandomPatient();
            pdm.DrawRandomPatient();

            CollectionAssert.AreEqual(ambulances, pdm.ambulancePool, "Drawing must remove from the active deck, not the Ambulance pool.");
            CollectionAssert.AreEqual(traumas, pdm.traumaFlightPool, "Drawing must remove from the active deck, not the Trauma Flight pool.");
        }

        // ------------------------------------------------------------------ events

        [Test]
        public void OnEscalationPhaseChanged_FiresOncePerNewPhase()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;
            var raised = new List<string>();
            pdm.OnEscalationPhaseChanged += raised.Add;

            for (int shift = 1; shift <= 15; shift++)
            {
                pdm.NotifyShiftStarted(shift);
                if (shift == 7) Cure(3); // a cure after the time unlock must not re-announce Ambulances
            }
            Cure(8);

            CollectionAssert.AreEqual(new[] { "Ambulances", "Trauma Flights" }, raised);
        }

        [Test]
        public void OnEscalationPhaseChanged_CureUnlockThenShift_DoesNotFireAgain()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 0;
            var raised = new List<string>();
            pdm.OnEscalationPhaseChanged += raised.Add;

            Cure(3);
            pdm.NotifyShiftStarted(5);
            pdm.NotifyShiftStarted(6);

            CollectionAssert.AreEqual(new[] { "Ambulances" }, raised);
        }

        [Test]
        public void OnEscalationPhaseChanged_JumpingStraightPastBothThresholds_FiresOncePerPhaseInOrder()
        {
            // One CheckProgressionTriggers call that unlocks both pools raises one event per phase, in order.
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;
            var raised = new List<string>();
            pdm.OnEscalationPhaseChanged += raised.Add;

            pdm.NotifyShiftStarted(10);

            CollectionAssert.AreEqual(new[] { "Ambulances", "Trauma Flights" }, raised);
            Assert.IsTrue(AmbulancesInDeck && TraumasInDeck, "Both pools should be added when both thresholds are passed at once.");
        }

        // ------------------------------------------------------------------ GameManager wiring

        [Test]
        public void GameManagerStartNewShift_ReportsTheShift_SoAmbulancesArriveAtShiftFive()
        {
            pdm.AmbulanceShiftThreshold = 5;
            pdm.TraumaFlightShiftThreshold = 10;
            previousPdmInstance = PatientDeckManager.Instance;
            pdmOverridden = true;
            SetInstance(pdm);

            var gmGo = new GameObject("EscalationTestsGameManager");
            created.Add(gmGo);
            var gm = gmGo.AddComponent<GameManager>(); // no BoardManager, so nothing spawns

            for (int i = 0; i < 3; i++) gm.StartNewShift();
            Assert.AreEqual(4, gm.CurrentShift);
            Assert.IsFalse(AmbulancesInDeck, "Ambulances must not unlock before shift 5.");

            gm.StartNewShift();
            Assert.AreEqual(5, gm.CurrentShift);
            Assert.IsTrue(AmbulancesInDeck, "StartNewShift should pass shift 5 to PatientDeckManager and unlock Ambulances.");
            Assert.IsFalse(TraumasInDeck);
        }
    }
}
