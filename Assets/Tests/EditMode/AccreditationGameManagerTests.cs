using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using ChiefComplaint.Board;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.Intake;
using ChiefComplaint.ResearchDevelopment;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// The Accreditation Inspections inside the shift loop: <see cref="GameManager.EnterResearchDevelopment"/> holds the
    /// inspection after surgeries resolve; a fail ends the run (<see cref="GameOverReason.FailedAccreditation"/>, no
    /// report, no R&amp;D), the final pass wins it and a normal pass carries on to the shift report and R&amp;D. Also the
    /// live counters the inspector reads (<see cref="DeckManager.CountOwnedCardsAtTier"/>,
    /// <see cref="BoardManager.CountCodeBlue"/>) and the behaviour without rules (<see cref="GameManager.shiftsToWin"/>).
    /// Awake/Start don't run in EditMode, so singletons are set by reflection and restored in TearDown.
    /// </summary>
    [Category("Accreditation")]
    public class AccreditationGameManagerTests
    {
        private const int MaxStability = 10;
        private const int SafeStability = 8;

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private BoardManager board;
        private PatientDeckManager pdm;
        private ResearchDevelopmentManager researchDevelopment;
        private GameObject researchDevelopmentPanel;
        private AccreditationRulesSO rules;

        private int researchDevelopmentOpens;
        private readonly List<string> eventOrder = new List<string>();
        private readonly List<InspectionResult> resolved = new List<InspectionResult>();
        private readonly List<ShiftReport> reports = new List<ShiftReport>();

        [SetUp]
        public void Setup()
        {
            ResetDialogStatics();

            gm = NewComponent<GameManager>("AccreditationTestsGameManager");
            gm.maxReputation = 0;            // no cap, so Reputation can be set freely
            gm.shiftsToWin = 15;             // the old rule, which the inspections must override
            gm.extraPatientEveryNShifts = 0;
            Override(gm);

            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<HandView>(null);
            Override<DeckManager>(null);
            Override<IntakeManager>(null);

            pdm = NewComponent<PatientDeckManager>("AccreditationTestsPatientDeckManager");
            pdm.ambulanceCureThreshold = 0;
            pdm.traumaFlightCureThreshold = 0;
            Override(pdm);

            board = NewComponent<BoardManager>("AccreditationTestsBoardManager");
            gm.boardManager = board;

            researchDevelopment = NewComponent<ResearchDevelopmentManager>("AccreditationTestsResearchDevelopmentManager");
            researchDevelopmentPanel = new GameObject("AccreditationTestsResearchDevelopmentPanel");
            created.Add(researchDevelopmentPanel);
            researchDevelopmentPanel.SetActive(false);
            researchDevelopment.researchDevelopmentPanel = researchDevelopmentPanel;
            gm.researchDevelopmentManager = researchDevelopment;
            researchDevelopmentOpens = 0;
            researchDevelopment.OnSupplyChanged += CountResearchDevelopmentOpen;

            rules = ScriptableObject.CreateInstance<AccreditationRulesSO>(); // the decided table (code defaults)
            created.Add(rules);
            gm.AccreditationRules = rules;

            eventOrder.Clear();
            resolved.Clear();
            reports.Clear();
            gm.OnInspectionResolved += RecordResolved;
            gm.OnShiftReportReady += RecordReport;
        }

        [TearDown]
        public void Teardown()
        {
            if (gm != null)
            {
                gm.OnInspectionResolved -= RecordResolved;
                gm.OnShiftReportReady -= RecordReport;
            }
            if (researchDevelopment != null) researchDevelopment.OnSupplyChanged -= CountResearchDevelopmentOpen;

            // Restore singletons before destroying ours, so their OnDestroy cannot clear a real instance.
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();

            ResetDialogStatics();
        }

        // ------------------------------------------------------------------ Helpers

        private void CountResearchDevelopmentOpen() => researchDevelopmentOpens++;

        private void RecordResolved(InspectionResult result)
        {
            resolved.Add(result);
            eventOrder.Add("inspection");
        }

        private void RecordReport(ShiftReport report)
        {
            reports.Add(report);
            eventOrder.Add("report");
        }

        private static void ResetDialogStatics()
        {
            typeof(ShiftReportDialog).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, null);
            typeof(ShiftReportDialog).GetProperty(nameof(ShiftReportDialog.IsOpen), BindingFlags.Public | BindingFlags.Static)
                ?.GetSetMethod(true)?.Invoke(null, new object[] { false });
        }

        private T NewComponent<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            created.Add(go);
            return go.AddComponent<T>();
        }

        private void Override<T>(T instance) where T : Singleton<T>
        {
            PropertyInfo prop = typeof(Singleton<T>).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            if (!previousInstances.ContainsKey(prop)) previousInstances[prop] = prop.GetValue(null);
            prop.GetSetMethod(true).Invoke(null, new object[] { instance });
        }

        private static void InvokePrivate(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, args);

        /// <summary>Starts shifts (with an empty board, so nothing decays or arrives) until <paramref name="shift"/>.</summary>
        private void AdvanceToShift(int shift)
        {
            while (gm.CurrentShift < shift) gm.StartNewShift();
            Assume.That(gm.CurrentShift, Is.EqualTo(shift), "Fixture error: could not reach the shift.");
            Assume.That(gm.CurrentPhase, Is.EqualTo(GamePhase.Shift));
        }

        /// <summary>Plays out shifts with End Shift each time, holding every inspection on the way.</summary>
        private void PlayShiftsUntil(int shift)
        {
            while (gm.CurrentShift < shift && gm.CurrentPhase != GamePhase.GameOver)
            {
                gm.EnterResearchDevelopment();
                gm.StartNewShift();
            }
        }

        private void SetReputation(int value)
        {
            int delta = value - gm.CurrentReputation;
            if (delta > 0) gm.AddReputation(delta);
            else if (delta < 0) gm.SpendReputation(-delta);
            Assume.That(gm.CurrentReputation, Is.EqualTo(value), "Fixture error: Reputation not set.");
        }

        /// <summary>Every check of every inspection passes trivially.</summary>
        private void UseLenientRules()
        {
            for (int i = 0; i < rules.inspections.Count; i++)
                rules.inspections[i] = new InspectionCriteria($"Lenient {i + 1}", 0, 99, 0, 0, 99);
        }

        private DeckManager InstallDeck(int tierTwoCards)
        {
            var deck = NewComponent<DeckManager>("AccreditationTestsDeckManager");
            deck.startingDeck = new List<ActionCardSO>();
            deck.redTapePool = new List<ActionCardSO>();
            for (int i = 0; i < tierTwoCards; i++) deck.drawPile.Add(NewCard($"Tier 2 card {i}", 2));
            deck.drawPile.Add(NewCard("Tier 1 card", 1));
            Override(deck);
            return deck;
        }

        private ActionCardSO NewCard(string name, int tier)
        {
            var card = ScriptableObject.CreateInstance<ActionCardSO>();
            card.name = name;
            card.cardName = name;
            card.powerTier = tier;
            created.Add(card);
            return card;
        }

        private PatientCardView AddPatient(string name, int stability)
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = name;
            data.chiefComplaint = "Abdominal Pain";
            data.escalationPhase = EscalationType.WalkIn;
            data.reputationReward = 1;
            data.startingStability = MaxStability;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>($"AccreditationTestsPatient {name}");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null);
            view.maxStability = MaxStability;
            view.currentStability = stability;
            ((List<PatientCardView>)board.ActivePatients).Add(view);
            return view;
        }

        /// <summary>
        /// Sets the hospital exactly on every limit of the Initial Review (8 Reputation, 1 Code Blue, 2 Tier 2+ cards,
        /// 3 cures, 1 death) at the end of shift 5. <paramref name="reputation"/> lets a test step one past a limit.
        /// </summary>
        private void PrepareInitialReviewOnTheLimits(int reputation = 8)
        {
            AdvanceToShift(5);
            InstallDeck(2);
            AddPatient("Code Blue Patient", PatientCardView.LowStabilityThreshold);
            AddPatient("Stable Patient", SafeStability);
            pdm.patientsCured = 3;
            gm.Accreditation.RecordDeath();
            SetReputation(reputation);

            InspectionSnapshot s = gm.CurrentInspectionSnapshot();
            Assume.That(new[] { s.Reputation, s.CodeBlue, s.UpgradedCards, s.CuresSinceLast, s.DeathsSinceLast },
                Is.EqualTo(new[] { reputation, 1, 2, 3, 1 }), "Fixture error: the snapshot is not on the Initial Review limits.");
        }

        // ------------------------------------------------------------------ Pass

        [Test]
        public void EndShift_OnShiftFive_ExactlyOnTheLimits_PassesAndCarriesOnToTheReport()
        {
            PrepareInitialReviewOnTheLimits();

            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, resolved.Count, "OnInspectionResolved should fire once.");
            InspectionResult result = resolved[0];
            Assert.IsTrue(result.Passed, "Exactly meeting every limit passes. Failed: " + string.Join(", ", result.FailedChecks));
            Assert.AreEqual(1, result.Number);
            Assert.AreEqual(5, result.Shift);
            Assert.IsFalse(result.IsFinal);

            Assert.AreEqual(1, reports.Count, "A normal pass still raises OnShiftReportReady.");
            Assert.AreSame(result, reports[0].Inspection, "The shift report should carry the inspection.");
            Assert.AreSame(result, gm.LastShiftReport.Inspection);
            Assert.IsTrue(gm.LastShiftReport.HasContent, "A passed inspection is worth reporting.");
            CollectionAssert.AreEqual(new[] { "inspection", "report" }, eventOrder, "The inspection resolves before the report.");

            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase, "A pass must not end the run.");
            Assert.AreEqual(1, researchDevelopmentOpens, "With no dialog listening, R&D should open after a pass.");
            Assert.AreSame(result, gm.Accreditation.LastResult);
        }

        [Test]
        public void EndShift_AfterAPass_TheRunContinuesToTheNextShift()
        {
            PrepareInitialReviewOnTheLimits();
            gm.EnterResearchDevelopment();
            Assume.That(resolved.Count == 1 && resolved[0].Passed);

            gm.StartNewShift();

            Assert.AreEqual(6, gm.CurrentShift);
            Assert.AreEqual(GamePhase.Shift, gm.CurrentPhase);

            gm.EnterResearchDevelopment();
            Assert.AreEqual(1, resolved.Count, "Shift 6 holds no inspection.");
            Assert.IsNull(gm.LastShiftReport.Inspection, "The next shift's report starts without an inspection.");
        }

        [Test]
        public void EndShift_ASurgeryDischargedAtEndShift_CountsTowardsTheCuresCheck()
        {
            UseLenientRules();
            rules.inspections[0].minCuresSinceLast = 1;
            AdvanceToShift(5);
            PatientCardView patient = AddPatient("Discharged Patient", SafeStability);
            patient.isInSurgery = true;
            Assume.That(patient.isAwaitingDischarge, "Fixture error: the patient should be waiting for discharge.");
            Assume.That(pdm.patientsCured, Is.EqualTo(0));

            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, resolved.Count);
            Assert.AreEqual(1, resolved[0].Snapshot.CuresSinceLast, "Surgeries resolve before the inspector counts cures.");
            Assert.IsTrue(resolved[0].Passed);
        }

        // ------------------------------------------------------------------ Fail

        [Test]
        public void EndShift_OnShiftFive_OnePastALimit_FailsAndEndsTheRun()
        {
            PrepareInitialReviewOnTheLimits(reputation: 7);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, resolved.Count, "OnInspectionResolved fires for a fail too.");
            Assert.IsFalse(resolved[0].Passed);
            CollectionAssert.AreEqual(new[] { InspectionCheck.Reputation }, resolved[0].FailedChecks);
            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase, "A failed inspection ends the run.");
            Assert.AreEqual(GameOverReason.FailedAccreditation, gm.LastGameOverReason);
            Assert.IsFalse(gm.CanInteract);
            Assert.AreEqual(0, reports.Count, "A fail must not raise OnShiftReportReady.");
            Assert.AreEqual(0, researchDevelopmentOpens, "A fail must not open R&D.");
            Assert.IsFalse(researchDevelopmentPanel.activeSelf);
            Assert.AreSame(resolved[0], gm.LastShiftReport.Inspection, "The failed inspection is still recorded on the report.");
        }

        [Test]
        public void EndShift_AfterAFail_NothingReopensTheRun()
        {
            PrepareInitialReviewOnTheLimits(reputation: 7);
            gm.EnterResearchDevelopment();
            Assume.That(gm.CurrentPhase == GamePhase.GameOver);

            gm.ContinueToResearchDevelopment();
            gm.StartNewShift();
            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase);
            Assert.AreEqual(5, gm.CurrentShift, "No new shift may start after a failed inspection.");
            Assert.AreEqual(0, researchDevelopmentOpens);
            Assert.AreEqual(1, resolved.Count);
        }

        [TestCase(InspectionCheck.CodeBlue)]
        [TestCase(InspectionCheck.UpgradedCards)]
        [TestCase(InspectionCheck.Cures)]
        [TestCase(InspectionCheck.Deaths)]
        public void EndShift_OnShiftFive_EachOtherCheckOnePast_Fails(InspectionCheck check)
        {
            PrepareInitialReviewOnTheLimits();
            switch (check)
            {
                case InspectionCheck.CodeBlue: AddPatient("Second Code Blue", 1); break;
                case InspectionCheck.UpgradedCards: DeckManager.Instance.drawPile.RemoveAt(0); break; // a Tier 2 card
                case InspectionCheck.Cures: pdm.patientsCured = 2; break;
                case InspectionCheck.Deaths: gm.Accreditation.RecordDeath(); break;
            }

            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, resolved.Count);
            CollectionAssert.AreEqual(new[] { check }, resolved[0].FailedChecks, $"Only {check} should fail.");
            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase);
            Assert.AreEqual(GameOverReason.FailedAccreditation, gm.LastGameOverReason);
        }

        // ------------------------------------------------------------------ Final inspection / victory

        [Test]
        public void FullRun_PassingAllFour_WinsAtShiftTwenty_NotAtShiftsToWin()
        {
            UseLenientRules();
            Assume.That(gm.shiftsToWin, Is.EqualTo(15));

            PlayShiftsUntil(15);
            gm.EnterResearchDevelopment(); // end of shift 15: inspection 3, the old win shift
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase, "With rules, shiftsToWin (15) must not win the run.");
            Assert.AreEqual(3, resolved.Count);

            gm.StartNewShift();
            PlayShiftsUntil(20);
            Assert.AreEqual(20, gm.CurrentShift);
            Assert.IsTrue(gm.IsFinalShift);
            int opensBefore = researchDevelopmentOpens;
            int reportsBefore = reports.Count;
            // TriggerVictory's log is the only public trace that tells a win from a game over.
            LogAssert.Expect(LogType.Log, new Regex("VICTORY: .*passed all 4 Accreditation Inspections"));

            gm.EnterResearchDevelopment();

            Assert.AreEqual(4, resolved.Count);
            Assert.IsTrue(resolved[3].IsFinal && resolved[3].Passed);
            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase, "Passing the final inspection wins (ends) the run.");
            Assert.AreEqual(opensBefore, researchDevelopmentOpens, "Victory must not open R&D.");
            Assert.AreEqual(reportsBefore, reports.Count, "Victory must not raise OnShiftReportReady.");
            CollectionAssert.AreEqual(new[] { 5, 10, 15, 20 }, resolved.ConvertAll(r => r.Shift));
            Assert.AreEqual(19, researchDevelopmentOpens, "R&D opens after shifts 1–19.");
            Assert.AreEqual(0, gm.NextInspectionNumber, "No inspection left after the fourth.");
            Assert.AreNotEqual(GameOverReason.FailedAccreditation, gm.LastGameOverReason, "A win is not a failed accreditation.");
        }

        [Test]
        public void EndShift_FinalInspectionFailed_IsAFailedAccreditationNotAVictory()
        {
            UseLenientRules();
            rules.inspections[3].minReputation = 99;
            PlayShiftsUntil(20);
            Assume.That(gm.CurrentShift, Is.EqualTo(20));

            gm.EnterResearchDevelopment();

            Assert.AreEqual(4, resolved.Count);
            Assert.IsFalse(resolved[3].Passed);
            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase);
            Assert.AreEqual(GameOverReason.FailedAccreditation, gm.LastGameOverReason);
        }

        // ------------------------------------------------------------------ No inspection due

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(6)]
        public void EndShift_OnANonInspectionShift_HoldsNoInspection(int shift)
        {
            AdvanceToShift(shift);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(0, resolved.Count, $"Shift {shift} holds no inspection.");
            Assert.IsNull(gm.LastShiftReport.Inspection);
            Assert.IsFalse(gm.LastShiftReport.HasContent, "Nothing else happened, so there is nothing to report.");
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
            Assert.AreEqual(1, researchDevelopmentOpens);
            Assert.AreEqual(0, gm.Accreditation.Results.Count);
        }

        [Test]
        public void EndShift_WhenADeathAlreadyEndedTheRun_HoldsNoInspection()
        {
            AdvanceToShift(5);
            gm.TriggerGameOver();

            gm.EnterResearchDevelopment();

            Assert.AreEqual(0, resolved.Count);
            Assert.AreEqual(GameOverReason.Reputation, gm.LastGameOverReason);
        }

        // ------------------------------------------------------------------ Without rules

        [Test]
        public void WithoutRules_FinalShiftIsShiftsToWin_AndNoInspectionIsHeld()
        {
            gm.AccreditationRules = null;
            gm.shiftsToWin = 7;

            Assert.IsNull(gm.Accreditation);
            Assert.AreEqual(7, gm.FinalShift);
            Assert.AreEqual(0, gm.NextInspectionNumber);
            Assert.AreEqual(default(InspectionSnapshot), gm.CurrentInspectionSnapshot());

            AdvanceToShift(5);
            gm.EnterResearchDevelopment();

            Assert.AreEqual(0, resolved.Count);
            Assert.IsNull(gm.LastShiftReport.Inspection);
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
        }

        [Test]
        public void WithoutRules_EndingTheShiftsToWinShift_StillWins()
        {
            gm.AccreditationRules = null;
            gm.shiftsToWin = 3;
            PlayShiftsUntil(3);
            Assume.That(gm.IsFinalShift);
            LogAssert.Expect(LogType.Log, new Regex("VICTORY: .*survived all 3 shifts"));

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase, "Without rules the old shiftsToWin victory applies.");
            Assert.AreEqual(2, researchDevelopmentOpens);
            Assert.AreEqual(0, resolved.Count);
        }

        [Test]
        public void RulesWithNoInspections_BehaveLikeNoRules()
        {
            rules.inspections = new List<InspectionCriteria>();
            gm.AccreditationRules = rules;
            gm.shiftsToWin = 9;

            Assert.IsNull(gm.Accreditation, "An empty rules asset should not start a tracker.");
            Assert.AreEqual(9, gm.FinalShift);
        }

        [Test]
        public void WithRules_FinalShiftIsTheLastInspection()
        {
            Assert.AreEqual(20, gm.FinalShift, "With the decided rules the run ends at shift 20 whatever shiftsToWin says.");
            Assert.IsNotNull(gm.Accreditation);
            AdvanceToShift(19);
            Assert.IsFalse(gm.IsFinalShift);
            gm.StartNewShift();
            Assert.IsTrue(gm.IsFinalShift);
        }

        [Test]
        public void SettingTheRules_StartsAFreshTracker()
        {
            UseLenientRules();
            PlayShiftsUntil(6); // holds inspection 1
            Assume.That(gm.Accreditation.Results.Count, Is.EqualTo(1));
            AccreditationTracker before = gm.Accreditation;

            gm.AccreditationRules = rules;

            Assert.AreNotSame(before, gm.Accreditation);
            Assert.AreEqual(0, gm.Accreditation.Results.Count);
            Assert.AreSame(rules, gm.Accreditation.Rules);
        }

        // ------------------------------------------------------------------ Game over reason

        [Test]
        public void TriggerGameOver_DefaultReason_IsReputation()
        {
            gm.TriggerGameOver();

            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase);
            Assert.AreEqual(GameOverReason.Reputation, gm.LastGameOverReason);
        }

        [Test]
        public void SpendReputationToZero_EndsTheRunForReputation()
        {
            gm.SpendReputation(gm.CurrentReputation);

            Assert.AreEqual(GameOverReason.Reputation, gm.LastGameOverReason);
        }

        [Test]
        public void TriggerGameOver_SecondCall_KeepsTheFirstReason()
        {
            gm.TriggerGameOver(GameOverReason.FailedAccreditation);
            gm.TriggerGameOver(GameOverReason.Reputation);

            Assert.AreEqual(GameOverReason.FailedAccreditation, gm.LastGameOverReason, "Game over fires once per run.");
        }

        // ------------------------------------------------------------------ NextInspectionNumber

        [Test]
        public void NextInspectionNumber_BeforeAndAfterTheInspectionInTheSameShift()
        {
            UseLenientRules();
            Assert.AreEqual(1, gm.NextInspectionNumber, "Shift 1: inspection 1 is next.");

            AdvanceToShift(5);
            Assert.AreEqual(1, gm.NextInspectionNumber, "Shift 5 before End Shift: inspection 1 is still next.");

            gm.EnterResearchDevelopment();
            Assert.AreEqual(5, gm.CurrentShift, "Fixture: R&D still belongs to shift 5.");
            Assert.AreEqual(2, gm.NextInspectionNumber, "Shift 5 after the inspection: inspection 2 is next.");

            gm.StartNewShift();
            Assert.AreEqual(2, gm.NextInspectionNumber, "Shift 6: inspection 2 is next.");
        }

        // ------------------------------------------------------------------ Live snapshot and progress wiring

        [Test]
        public void CurrentInspectionSnapshot_ReadsTheLiveCounters()
        {
            AdvanceToShift(3);
            InstallDeck(4);
            AddPatient("Code Blue A", 1);
            AddPatient("Code Blue B", PatientCardView.LowStabilityThreshold);
            AddPatient("Stable", PatientCardView.LowStabilityThreshold + 1);
            pdm.patientsCured = 5;
            gm.Accreditation.RecordDeath();
            SetReputation(11);

            InspectionSnapshot s = gm.CurrentInspectionSnapshot();

            Assert.AreEqual(11, s.Reputation);
            Assert.AreEqual(2, s.CodeBlue);
            Assert.AreEqual(4, s.UpgradedCards, "Only Tier 2+ cards count.");
            Assert.AreEqual(5, s.CuresSinceLast);
            Assert.AreEqual(1, s.DeathsSinceLast);
        }

        [Test]
        public void ProgressWiring_ABoardDeath_IsRecordedAndRaisesProgress()
        {
            int progress = 0;
            System.Action count = () => progress++;
            gm.OnInspectionProgressChanged += count;
            InvokePrivate(gm, "SubscribeInspectionProgress"); // what Start does in play mode
            try
            {
                PatientCardView patient = AddPatient("Dying Patient", 0);

                InvokePrivate(board, "HandlePatientDied", patient); // BoardManager's PatientCardView.OnDied handler

                Assert.AreEqual(1, gm.Accreditation.TotalDeaths, "A death on the board should count towards the next inspection.");
                Assert.AreEqual(1, gm.CurrentInspectionSnapshot().DeathsSinceLast);
                Assert.Greater(progress, 0, "A death should raise OnInspectionProgressChanged.");

                progress = 0;
                gm.AddReputation(1);
                Assert.Greater(progress, 0, "A Reputation change should raise OnInspectionProgressChanged.");

                progress = 0;
                pdm.PatientSuccessfullyCured(patient.patientData);
                Assert.Greater(progress, 0, "A cure should raise OnInspectionProgressChanged.");
            }
            finally
            {
                InvokePrivate(gm, "UnsubscribeInspectionProgress");
                gm.OnInspectionProgressChanged -= count;
            }
        }

        [Test]
        public void ProgressWiring_WithoutRules_RaisesNothing()
        {
            gm.AccreditationRules = null;
            int progress = 0;
            System.Action count = () => progress++;
            gm.OnInspectionProgressChanged += count;
            InvokePrivate(gm, "SubscribeInspectionProgress");
            try
            {
                gm.AddReputation(1);
                Assert.AreEqual(0, progress, "Without rules there is no checklist to refresh.");
            }
            finally
            {
                InvokePrivate(gm, "UnsubscribeInspectionProgress");
                gm.OnInspectionProgressChanged -= count;
            }
        }

        [Test]
        public void Inspection_DoesNotMutateTheRulesAsset()
        {
            PrepareInitialReviewOnTheLimits(reputation: 7);
            gm.EnterResearchDevelopment();

            Assert.AreEqual(8, rules.CriteriaFor(1).minReputation);
            Assert.AreEqual(5, rules.inspectionEveryNShifts);
            Assert.AreEqual(4, rules.InspectionCount);
        }

        // ------------------------------------------------------------------ CountOwnedCardsAtTier

        [Test]
        public void CountOwnedCardsAtTier_CountsAllFourPiles()
        {
            var deck = NewComponent<DeckManager>("AccreditationTestsCountDeckManager");
            deck.drawPile.Add(NewCard("Draw T1", 1));
            deck.drawPile.Add(NewCard("Draw T2", 2));
            deck.handData.Add(NewCard("Hand T3", 3));
            deck.handData.Add(null); // a missing card is ignored
            deck.discardPile.Add(NewCard("Discard T2", 2));
            deck.discardPile.Add(NewCard("Discard T1", 1));
            deck.onShiftPile.Add(NewCard("On Shift T2", 2));
            deck.onShiftPile.Add(NewCard("On Shift T3", 3));

            Assert.AreEqual(7, deck.CountOwnedCardsAtTier(1), "Tier 1+ is every card.");
            Assert.AreEqual(5, deck.CountOwnedCardsAtTier(2), "Tier 2+: draw, hand, discard and On Shift all count.");
            Assert.AreEqual(2, deck.CountOwnedCardsAtTier(3));
            Assert.AreEqual(0, deck.CountOwnedCardsAtTier(4));
        }

        [TestCase("draw")]
        [TestCase("hand")]
        [TestCase("discard")]
        [TestCase("onShift")]
        public void CountOwnedCardsAtTier_EachPileCounts(string pile)
        {
            var deck = NewComponent<DeckManager>("AccreditationTestsPileDeckManager");
            ActionCardSO card = NewCard("Tier 2 " + pile, 2);
            switch (pile)
            {
                case "draw": deck.drawPile.Add(card); break;
                case "hand": deck.handData.Add(card); break;
                case "discard": deck.discardPile.Add(card); break;
                default: deck.onShiftPile.Add(card); break;
            }

            Assert.AreEqual(1, deck.CountOwnedCardsAtTier(2), $"A Tier 2 card in the {pile} pile is owned.");
        }

        [Test]
        public void CountOwnedCardsAtTier_EmptyDeck_IsZero()
        {
            var deck = NewComponent<DeckManager>("AccreditationTestsEmptyDeckManager");
            Assert.AreEqual(0, deck.CountOwnedCardsAtTier(2));
        }

        // ------------------------------------------------------------------ CountCodeBlue

        [Test]
        public void CountCodeBlue_CountsLivePatientsAtOrBelowTheThreshold()
        {
            AddPatient("At threshold", PatientCardView.LowStabilityThreshold);
            AddPatient("One above", PatientCardView.LowStabilityThreshold + 1);
            AddPatient("Critical", 1);
            AddPatient("Healthy", MaxStability);

            Assert.AreEqual(2, board.CountCodeBlue());
        }

        [Test]
        public void CountCodeBlue_IgnoresRemovedAndMissingPatients()
        {
            PatientCardView removed = AddPatient("Removed", 1);
            typeof(PatientCardView).GetProperty(nameof(PatientCardView.isRemoved)).GetSetMethod(true).Invoke(removed, new object[] { true });
            ((List<PatientCardView>)board.ActivePatients).Add(null);
            AddPatient("Live Code Blue", 2);

            Assert.AreEqual(1, board.CountCodeBlue(), "Removed (dead, discharged, referred) and missing patients are not in Code Blue.");
        }

        [Test]
        public void CountCodeBlue_EmptyBoard_IsZero()
        {
            Assert.AreEqual(0, board.CountCodeBlue());
        }

        [Test]
        public void NotifyCodeBlueStatus_RaisesTheCount()
        {
            AddPatient("Critical", 1);
            int? raised = null;
            System.Action<int> record = n => raised = n;
            board.OnCodeBlueCountChanged += record;
            try
            {
                board.NotifyCodeBlueStatus();
            }
            finally
            {
                board.OnCodeBlueCountChanged -= record;
            }
            Assert.AreEqual(1, raised);
        }

        // ------------------------------------------------------------------ ShiftReport

        [Test]
        public void ShiftReport_AnInspectionAlone_HasContent_AndBeginClearsIt()
        {
            var report = new ShiftReport();
            report.Begin(5);
            Assume.That(report.HasContent, Is.False);

            report.Inspection = new AccreditationTracker(rules).Inspect(5, 99, 0, 99, 99);

            Assert.IsTrue(report.HasContent, "A report holding only an inspection should still open the dialog.");

            report.Begin(6);
            Assert.IsNull(report.Inspection, "A new shift's report starts without an inspection.");
            Assert.IsFalse(report.HasContent);
        }
    }
}
