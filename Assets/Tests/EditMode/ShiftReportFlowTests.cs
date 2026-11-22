using System.Collections.Generic;
using System.Reflection;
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
using Object = UnityEngine.Object;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// The End Shift flow with the report shown before R&amp;D: <see cref="GameManager.EnterResearchDevelopment"/> holds
    /// R&amp;D panel back while <see cref="ShiftReportDialog"/> is open, and
    /// <see cref="GameManager.ContinueToResearchDevelopment"/> (the dialog's Continue to R&amp;D button and
    /// <see cref="ShiftReportDialog.Hide"/>) opens it exactly once.
    /// The real dialog is used: EditMode doesn't run Awake/OnEnable, so the tests call them by reflection, which builds
    /// the dialog and subscribes it to this fixture's GameManager just as the scene-load bootstrap does in play mode.
    /// </summary>
    [Category("ShiftReport")]
    public class ShiftReportFlowTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private const int MaxStability = 10;
        private const int NeutralStability = 4;

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private BoardManager board;
        private ResearchDevelopmentManager researchDevelopment;
        private GameObject researchDevelopmentPanel;
        private ShiftReportDialog dialog;

        private int researchDevelopmentOpens;
        private bool dialogOpenWhenReportRaised;

        [SetUp]
        public void Setup()
        {
            ResetDialogStatics();

            gm = NewComponent<GameManager>("ShiftReportFlowTestsGameManager");
            gm.maxReputation = 0;
            gm.shiftsToWin = 99;
            Override(gm);

            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<HandView>(null);
            Override<DeckManager>(null);
            Override<PatientDeckManager>(null);
            Override<IntakeManager>(null);

            board = NewComponent<BoardManager>("ShiftReportFlowTestsBoardManager");
            gm.boardManager = board;

            researchDevelopment = NewComponent<ResearchDevelopmentManager>("ShiftReportFlowTestsResearchDevelopmentManager");
            researchDevelopmentPanel = new GameObject("ShiftReportFlowTestsResearchDevelopmentPanel");
            created.Add(researchDevelopmentPanel);
            researchDevelopmentPanel.SetActive(false);
            researchDevelopment.researchDevelopmentPanel = researchDevelopmentPanel;
            gm.researchDevelopmentManager = researchDevelopment;

            researchDevelopmentOpens = 0;
            researchDevelopment.OnSupplyChanged += CountResearchDevelopmentOpen;
            dialogOpenWhenReportRaised = false;
        }

        [TearDown]
        public void Teardown()
        {
            if (researchDevelopment != null) researchDevelopment.OnSupplyChanged -= CountResearchDevelopmentOpen;
            if (gm != null) gm.OnShiftReportReady -= RecordDialogState;
            if (dialog != null) Invoke(dialog, "OnDisable"); // unsubscribe from our GameManager (safe if never subscribed)

            // Restore singletons before destroying ours, so their OnDestroy cannot clear a real instance.
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
            dialog = null;

            ResetDialogStatics();
        }

        // ------------------------------------------------------------------ Helpers

        // OpenResearchDevelopment raises OnSupplyChanged once per visit; Buy/Undo are never called here.
        private void CountResearchDevelopmentOpen() => researchDevelopmentOpens++;

        private void RecordDialogState(ShiftReport report) => dialogOpenWhenReportRaised = ShiftReportDialog.IsOpen;

        /// <summary>Builds the real dialog and subscribes it to <see cref="gm"/> (Awake and OnEnable by reflection).</summary>
        private void WireDialog(bool subscribe = true)
        {
            var go = new GameObject("ShiftReportFlowTestsDialog");
            created.Add(go);
            dialog = go.AddComponent<ShiftReportDialog>();
            Invoke(dialog, "Awake");                    // sets the static instance and builds the UI
            if (subscribe) Invoke(dialog, "OnEnable"); // subscribes to OnShiftReportReady and OnPhaseChanged
            Assume.That(ShiftReportDialog.IsOpen, Is.False, "Fixture error: the dialog should start closed.");
        }

        /// <summary>The dialog's statics outlive a test in EditMode (OnDestroy isn't guaranteed), so clear them.</summary>
        private static void ResetDialogStatics()
        {
            typeof(ShiftReportDialog).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, null);
            typeof(ShiftReportDialog).GetProperty(nameof(ShiftReportDialog.IsOpen), BindingFlags.Public | BindingFlags.Static)
                ?.GetSetMethod(true)?.Invoke(null, new object[] { false });
        }

        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, Private).Invoke(target, null);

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

        /// <summary>A fully treated patient in surgery, so End Shift discharges them and the report has content.</summary>
        private void AddPatientAwaitingDischarge(string name)
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = name;
            data.chiefComplaint = "Abdominal Pain";
            data.escalationPhase = EscalationType.WalkIn;
            data.reputationReward = 1;
            data.startingStability = MaxStability;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>($"ShiftReportFlowTestsPatient {name}");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null);
            view.maxStability = MaxStability;
            view.currentStability = NeutralStability;
            view.isInSurgery = true;
            Assume.That(view.isAwaitingDischarge, "Fixture error: the patient should be waiting for discharge.");
            ((List<PatientCardView>)board.ActivePatients).Add(view);
        }

        // ------------------------------------------------------------------ Nothing to report

        [Test]
        public void EndShift_WithAnEmptyReport_OpensTheResearchDevelopmentImmediately()
        {
            WireDialog();

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
            Assert.IsFalse(gm.LastShiftReport.HasContent, "Fixture error: nothing should have been reported.");
            Assert.IsFalse(ShiftReportDialog.IsOpen, "An empty report should not open the dialog.");
            Assert.IsTrue(researchDevelopmentPanel.activeSelf, "With no report to read, R&D should open straight away.");
            Assert.AreEqual(1, researchDevelopmentOpens, "R&D should open exactly once.");
        }

        [Test]
        public void EndShift_WithNoDialogListening_OpensTheResearchDevelopmentEvenWithAReport()
        {
            AddPatientAwaitingDischarge("Unread Patient");

            gm.EnterResearchDevelopment();

            Assert.IsTrue(gm.LastShiftReport.HasContent, "Fixture error: the discharge should be in the report.");
            Assert.IsTrue(researchDevelopmentPanel.activeSelf, "If nothing shows the report, R&D must not wait for it.");
            Assert.AreEqual(1, researchDevelopmentOpens);
        }

        // ------------------------------------------------------------------ Report before R&D

        [Test]
        public void EndShift_WithAReport_HoldsTheResearchDevelopmentBackUntilTheDialogIsHidden()
        {
            WireDialog();
            AddPatientAwaitingDischarge("Reported Patient");

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase, "The phase should already be ResearchDevelopment behind the report.");
            Assert.IsTrue(ShiftReportDialog.IsOpen, "The report dialog should open on OnShiftReportReady.");
            Assert.IsFalse(researchDevelopmentPanel.activeSelf, "R&D panel must wait behind the report.");
            Assert.AreEqual(0, researchDevelopmentOpens, "OpenResearchDevelopment must not run while the report is open.");

            ShiftReportDialog.Hide(); // the same path as Continue to R&D

            Assert.IsFalse(ShiftReportDialog.IsOpen, "Hide should close the report.");
            Assert.IsTrue(researchDevelopmentPanel.activeSelf, "Closing the report should open R&D panel.");
            Assert.AreEqual(1, researchDevelopmentOpens);
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
        }

        [Test]
        public void EndShift_WithAReport_HoldsTheResearchDevelopmentBack_WhenShownFromAHandler()
        {
            // The route the brief allows for any other listener: Show from OnShiftReportReady. The dialog is built but
            // not subscribed, because Show only builds on demand when Awake runs (play mode), not in EditMode.
            WireDialog(subscribe: false);
            gm.OnShiftReportReady += ShiftReportDialog.Show;
            try
            {
                AddPatientAwaitingDischarge("Shown Patient");

                gm.EnterResearchDevelopment();

                Assert.IsTrue(ShiftReportDialog.IsOpen);
                Assert.IsFalse(researchDevelopmentPanel.activeSelf, "R&D panel must wait behind the report.");
                Assert.AreEqual(0, researchDevelopmentOpens);

                ShiftReportDialog.Hide();

                Assert.IsTrue(researchDevelopmentPanel.activeSelf);
                Assert.AreEqual(1, researchDevelopmentOpens);
            }
            finally
            {
                gm.OnShiftReportReady -= ShiftReportDialog.Show;
            }
        }

        [Test]
        public void HideTwice_OpensTheResearchDevelopmentOnce()
        {
            WireDialog();
            AddPatientAwaitingDischarge("Twice Hidden Patient");
            gm.EnterResearchDevelopment();
            Assume.That(ShiftReportDialog.IsOpen);

            ShiftReportDialog.Hide();
            ShiftReportDialog.Hide();

            Assert.AreEqual(1, researchDevelopmentOpens, "A second Hide on a closed dialog must not reopen R&D.");
        }

        // ------------------------------------------------------------------ ContinueToResearchDevelopment

        [Test]
        public void ContinueToResearchDevelopment_CalledTwice_OpensTheResearchDevelopmentOnce()
        {
            WireDialog();
            AddPatientAwaitingDischarge("Continued Patient");
            gm.EnterResearchDevelopment();
            Assume.That(researchDevelopmentOpens == 0);

            gm.ContinueToResearchDevelopment();
            gm.ContinueToResearchDevelopment();

            Assert.IsTrue(researchDevelopmentPanel.activeSelf);
            Assert.AreEqual(1, researchDevelopmentOpens, "ContinueToResearchDevelopment should open R&D only once per End Shift.");
        }

        [Test]
        public void ContinueToResearchDevelopment_AfterTheResearchDevelopmentOpenedByItself_DoesNothing()
        {
            gm.EnterResearchDevelopment(); // empty report: R&D opens straight away
            Assume.That(researchDevelopmentOpens == 1);

            gm.ContinueToResearchDevelopment();

            Assert.AreEqual(1, researchDevelopmentOpens);
        }

        [Test]
        public void ContinueToResearchDevelopment_DuringTheShift_DoesNothing()
        {
            Assume.That(gm.CurrentPhase == GamePhase.Shift);

            gm.ContinueToResearchDevelopment();

            Assert.IsFalse(researchDevelopmentPanel.activeSelf, "R&D must not open mid-shift.");
            Assert.AreEqual(0, researchDevelopmentOpens);
            Assert.AreEqual(GamePhase.Shift, gm.CurrentPhase);
        }

        [Test]
        public void ContinueToResearchDevelopment_AfterTheNextShiftStarted_DoesNothing()
        {
            WireDialog();
            AddPatientAwaitingDischarge("Skipped Patient");
            gm.EnterResearchDevelopment();
            Assume.That(ShiftReportDialog.IsOpen);

            gm.StartNewShift(); // leaving R&D phase closes the report

            Assert.IsFalse(ShiftReportDialog.IsOpen, "Leaving R&D phase should close the report.");
            gm.ContinueToResearchDevelopment();
            ShiftReportDialog.Hide();

            Assert.AreEqual(GamePhase.Shift, gm.CurrentPhase);
            Assert.IsFalse(researchDevelopmentPanel.activeSelf, "A stale Continue must not open R&D during the shift.");
            Assert.AreEqual(0, researchDevelopmentOpens);
        }

        [Test]
        public void EndShift_TheShiftAfterAContinue_HoldsTheResearchDevelopmentBackAgain()
        {
            WireDialog();
            AddPatientAwaitingDischarge("Shift One Patient");
            gm.EnterResearchDevelopment();
            ShiftReportDialog.Hide();
            Assume.That(researchDevelopmentOpens == 1);
            researchDevelopmentPanel.SetActive(false); // CloseResearchDevelopmentAndStartShift's job; not under test

            gm.StartNewShift();
            AddPatientAwaitingDischarge("Shift Two Patient");
            gm.EnterResearchDevelopment();

            Assert.IsTrue(ShiftReportDialog.IsOpen, "The second shift's report should open too.");
            Assert.IsFalse(researchDevelopmentPanel.activeSelf, "R&D should wait behind the second report as well.");
            Assert.AreEqual(1, researchDevelopmentOpens);

            ShiftReportDialog.Hide();

            Assert.IsTrue(researchDevelopmentPanel.activeSelf);
            Assert.AreEqual(2, researchDevelopmentOpens);
        }

        // ------------------------------------------------------------------ On Shift pile

        [Test]
        public void EndShift_ClocksOffTheStaffBeforeTheReport()
        {
            var deck = NewComponent<DeckManager>("ShiftReportFlowTestsDeckManager");
            deck.startingDeck = new List<ActionCardSO>();
            deck.redTapePool = new List<ActionCardSO>();
            Override(deck);
            var played = new List<ActionCardSO>();
            for (int i = 0; i < 3; i++)
            {
                var card = ScriptableObject.CreateInstance<ActionCardSO>();
                card.name = "Played " + i;
                created.Add(card);
                played.Add(card);
                deck.AddCardToHand(card);
                deck.PlayCardFromHand(card, exhausts: false);
            }
            var held = ScriptableObject.CreateInstance<ActionCardSO>();
            held.name = "Held";
            created.Add(held);
            deck.AddCardToHand(held);
            Assume.That(deck.onShiftPile.Count, Is.EqualTo(3), "Fixture error: three cards should be On Shift.");

            int onShiftAtReport = -1;
            List<ActionCardSO> discardAtReport = null;
            System.Action<ShiftReport> check = _ =>
            {
                onShiftAtReport = deck.onShiftPile.Count;
                discardAtReport = new List<ActionCardSO>(deck.discardPile);
            };
            gm.OnShiftReportReady += check;
            try
            {
                gm.EnterResearchDevelopment();
            }
            finally
            {
                gm.OnShiftReportReady -= check;
            }

            Assert.AreEqual(0, onShiftAtReport, "The staff should clock off before the shift report is raised.");
            Assert.IsNotNull(discardAtReport, "The shift report should have been raised.");
            CollectionAssert.IsSubsetOf(played, discardAtReport, "The On Shift cards should be in the discard pile by the report.");
            CollectionAssert.Contains(discardAtReport, held, "The hand is discarded too.");
            Assert.AreEqual(4, discardAtReport.Count);
            Assert.AreEqual(0, deck.handData.Count);
        }

        // ------------------------------------------------------------------ Victory

        [Test]
        public void EndShift_OnTheFinalShift_NeverOpensTheResearchDevelopment()
        {
            WireDialog();
            gm.OnShiftReportReady += RecordDialogState;
            gm.shiftsToWin = 1; // the run starts on Shift 1
            Assume.That(gm.IsFinalShift);
            AddPatientAwaitingDischarge("Final Patient");

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase, "Ending the final shift should win the run.");
            Assert.IsFalse(dialogOpenWhenReportRaised, "Fixture check: the report event should not have opened the dialog.");
            Assert.IsFalse(ShiftReportDialog.IsOpen, "Victory should not show the shift report.");

            gm.ContinueToResearchDevelopment();
            ShiftReportDialog.Hide();

            Assert.IsFalse(researchDevelopmentPanel.activeSelf, "Neither End Shift nor ContinueToResearchDevelopment may open R&D after victory.");
            Assert.AreEqual(0, researchDevelopmentOpens);
        }
    }
}
