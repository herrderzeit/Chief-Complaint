using System.Collections.Generic;
using System.Reflection;
using ChiefComplaint.Board;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.Intake;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;
using NUnit.Framework;
using UnityEngine;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// Team Assessment in <see cref="StaffSynergyManager"/>: a Doctor plus a Nurse On Shift make the team ready (no
    /// auto-start), the player clicks the pair (<see cref="StaffSynergyManager.TryBeginTeamAssessment"/>) and picks a
    /// patient in <see cref="PatientPicker"/>. With no one eligible it stays ready. Cards that exhaust never join.
    /// Awake/Start don't run in EditMode, so the manager is driven through its public hooks, and Awake is invoked by
    /// reflection only where the shift and phase subscriptions are under test.
    /// </summary>
    [Category("Synergy")]
    public class StaffSynergyManagerTests
    {
        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private BoardManager board;
        private StaffSynergyManager synergy;
        private bool synergyAwake;

        private int teamReadyEvents;
        private int teamSpentEvents;
        private ActionCardSO lastReadyDoctor;
        private ActionCardSO lastReadyNurse;

        [SetUp]
        public void Setup()
        {
            gm = NewComponent<GameManager>("SynergyTestsGameManager");
            gm.maxReputation = 0;
            gm.shiftsToWin = 99;
            Override(gm);

            board = NewComponent<BoardManager>("SynergyTestsBoardManager");
            gm.boardManager = board;

            // Keep stray scene instances out of the feedback popups, CanInteract and the End Shift flow.
            Override<NotificationManager>(null);
            Override<IntakeManager>(null);
            Override<DeckManager>(null);
            Override<HandView>(null);
            Override<BoardView>(null);
            Override<PatientDeckManager>(null);
            ResetPickerStatics();

            synergy = NewComponent<StaffSynergyManager>("SynergyTestsStaffSynergyManager");
            Override(synergy);
            synergyAwake = false;

            teamReadyEvents = teamSpentEvents = 0;
            lastReadyDoctor = lastReadyNurse = null;
            synergy.OnTeamReady += RecordTeamReady;
            synergy.OnTeamSpent += RecordTeamSpent;
        }

        [TearDown]
        public void Teardown()
        {
            if (synergy != null)
            {
                synergy.OnTeamReady -= RecordTeamReady;
                synergy.OnTeamSpent -= RecordTeamSpent;
                // Unsubscribes from DraggableCard.OnCardPlayed and our GameManager; EditMode won't call it on destroy.
                if (synergyAwake) InvokePrivate(synergy, "OnDestroy");
            }
            ResetPickerStatics();

            // Restore singletons before destroying ours, so their OnDestroy cannot clear a real instance.
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        // ------------------------------------------------------------------ Helpers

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

        private static void InvokePrivate(object target, string method) =>
            target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);

        /// <summary>Subscribes the manager to the GameManager's shift and phase events, as Awake does in play mode.</summary>
        private void WakeSynergy()
        {
            InvokePrivate(synergy, "Awake");
            synergyAwake = true;
        }

        /// <summary>
        /// PatientPicker keeps a static instance (with a canvas) and the picking state, which outlive a test in EditMode:
        /// cancel, destroy the instance and clear the statics.
        /// </summary>
        private static void ResetPickerStatics()
        {
            PatientPicker.Cancel();
            var field = typeof(PatientPicker).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static);
            if (field?.GetValue(null) is PatientPicker picker && picker != null) Object.DestroyImmediate(picker.gameObject);
            typeof(PatientPicker).GetMethod("ResetStatics", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
        }

        private void RecordTeamReady(ActionCardSO doctor, ActionCardSO nurse)
        {
            teamReadyEvents++;
            lastReadyDoctor = doctor;
            lastReadyNurse = nurse;
        }

        private void RecordTeamSpent() => teamSpentEvents++;

        private ActionCardSO Card(CardTag tag, int tier)
        {
            var card = ScriptableObject.CreateInstance<ActionCardSO>();
            card.name = $"{tag}T{tier}";
            card.tags = new List<CardTag> { tag };
            card.powerTier = tier;
            created.Add(card);
            return card;
        }

        private ActionCardSO ExhaustingCard(CardTag tag, int tier)
        {
            ActionCardSO card = Card(tag, tier);
            card.exhaustsOnUse = true;
            return card;
        }

        private void MakeTeamReady(int doctorTier, int nurseTier)
        {
            synergy.RegisterPlayedCard(Card(CardTag.Doctor, doctorTier), Vector3.zero);
            synergy.RegisterPlayedCard(Card(CardTag.Nurse, nurseTier), Vector3.zero);
            Assume.That(synergy.TeamReady, "Fixture error: a Doctor plus a Nurse should make the team ready.");
        }

        /// <summary>Puts a patient in a Ward bed whose only hidden symptom has <paramref name="hiddenTier"/>.</summary>
        private PatientCardView AddWardPatient(SymptomTier hiddenTier)
        {
            var ward = new GameObject("Ward") { tag = "WardSlot" };
            created.Add(ward);
            var view = NewComponent<PatientCardView>("WardPatient");
            view.transform.SetParent(ward.transform);

            var patient = ScriptableObject.CreateInstance<PatientCardSO>();
            patient.startingStability = 10;
            created.Add(patient);
            var symptom = ScriptableObject.CreateInstance<SymptomCardSO>();
            created.Add(symptom);
            view.InitialiseCard(patient, new List<SymptomCardSO> { symptom }, new List<SymptomTier> { hiddenTier }, null);

            ((List<PatientCardView>)board.ActivePatients).Add(view);
            return view;
        }

        // ------------------------------------------------------------------ Team ready (no auto-start)

        [Test]
        public void DoctorAndNurse_MakeTheTeamReady_WithoutStartingIt()
        {
            ActionCardSO doctor = Card(CardTag.Doctor, 2);
            ActionCardSO nurse = Card(CardTag.Nurse, 1);

            synergy.RegisterPlayedCard(doctor, Vector3.zero);
            Assert.IsFalse(synergy.TeamReady, "A Doctor alone is not a team.");
            Assert.AreEqual(0, teamReadyEvents);

            synergy.RegisterPlayedCard(nurse, Vector3.zero);

            Assert.IsTrue(synergy.TeamReady, "A Doctor plus a Nurse On Shift should make the team ready.");
            Assert.AreSame(doctor, synergy.ReadyDoctor);
            Assert.AreSame(nurse, synergy.ReadyNurse);
            Assert.AreEqual(1, synergy.ReadyTier, "The team is only as good as its weaker member.");
            Assert.AreEqual(1, teamReadyEvents, "OnTeamReady should be raised once when the pair forms.");
            Assert.AreSame(doctor, lastReadyDoctor);
            Assert.AreSame(nurse, lastReadyNurse);
            Assert.IsFalse(synergy.UsedThisShift, "The Team Assessment no longer starts by itself.");
            Assert.IsFalse(PatientPicker.IsPicking, "No picker should open until the player clicks the pair.");
            Assert.AreEqual(0, teamSpentEvents);
        }

        [Test]
        public void StrongerCard_ReplacesTheReadyOne_AndRaisesOnTeamReadyAgain()
        {
            MakeTeamReady(doctorTier: 3, nurseTier: 1);
            Assume.That(synergy.ReadyTier, Is.EqualTo(1));
            ActionCardSO strongerNurse = Card(CardTag.Nurse, 2);

            synergy.RegisterPlayedCard(strongerNurse, Vector3.zero);

            Assert.AreSame(strongerNurse, synergy.ReadyNurse, "The stronger Nurse should replace the ready one.");
            Assert.AreEqual(2, synergy.ReadyTier, "The team's tier should rise with the stronger Nurse.");
            Assert.AreEqual(2, teamReadyEvents, "OnTeamReady should be raised again for the stronger pair.");
            Assert.AreSame(strongerNurse, lastReadyNurse);
        }

        [Test]
        public void EqualOrWeakerCard_DoesNotReplaceTheReadyOne()
        {
            MakeTeamReady(doctorTier: 2, nurseTier: 2);
            ActionCardSO firstDoctor = synergy.ReadyDoctor;

            synergy.RegisterPlayedCard(Card(CardTag.Doctor, 2), Vector3.zero);
            synergy.RegisterPlayedCard(Card(CardTag.Doctor, 1), Vector3.zero);

            Assert.AreSame(firstDoctor, synergy.ReadyDoctor, "Only a strictly stronger card replaces a team member.");
            Assert.AreEqual(1, teamReadyEvents, "OnTeamReady must not be raised again when nothing changed.");
        }

        [TestCase(1)]
        [TestCase(3)]
        public void DoctorAlone_NeverMakesATeam(int tier)
        {
            synergy.RegisterPlayedCard(Card(CardTag.Doctor, tier), Vector3.zero);
            synergy.RegisterPlayedCard(Card(CardTag.Doctor, tier), Vector3.zero);

            Assert.IsFalse(synergy.TeamReady, "Doctor cards alone must not make a team.");
            Assert.AreEqual(0, synergy.ReadyTier);
            Assert.AreEqual(0, teamReadyEvents);
            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero), "There is no team to start.");
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void CardThatExhaustsOnUse_DoesNotJoinTheTeam(bool doctorExhausts, bool nurseExhausts)
        {
            synergy.RegisterPlayedCard(doctorExhausts ? ExhaustingCard(CardTag.Doctor, 3) : Card(CardTag.Doctor, 1), Vector3.zero);
            synergy.RegisterPlayedCard(nurseExhausts ? ExhaustingCard(CardTag.Nurse, 3) : Card(CardTag.Nurse, 1), Vector3.zero);

            Assert.IsFalse(synergy.TeamReady, "A card that exhausts never goes On Shift, so it can't join the team.");
            Assert.AreEqual(0, teamReadyEvents);
            if (doctorExhausts) Assert.IsNull(synergy.ReadyDoctor);
            if (nurseExhausts) Assert.IsNull(synergy.ReadyNurse);
        }

        [Test]
        public void ExhaustingStrongerCard_DoesNotReplaceTheReadyOne()
        {
            MakeTeamReady(doctorTier: 1, nurseTier: 1);
            ActionCardSO firstDoctor = synergy.ReadyDoctor;

            synergy.RegisterPlayedCard(ExhaustingCard(CardTag.Doctor, 3), Vector3.zero);

            Assert.AreSame(firstDoctor, synergy.ReadyDoctor);
            Assert.AreEqual(1, synergy.ReadyTier);
            Assert.AreEqual(1, teamReadyEvents);
        }

        // ------------------------------------------------------------------ TryBeginTeamAssessment

        [Test]
        public void TryBegin_WithNoPatients_ReturnsFalse_AndStaysReady()
        {
            MakeTeamReady(doctorTier: 2, nurseTier: 1);

            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero), "With no one to assess, the assessment can't start.");

            Assert.IsTrue(synergy.TeamReady, "The team should stay ready for a later click.");
            Assert.IsFalse(synergy.UsedThisShift);
            Assert.IsFalse(PatientPicker.IsPicking);
            Assert.AreEqual(0, teamSpentEvents);
        }

        [Test]
        public void TryBegin_WithOnlyAnIneligiblePatient_ReturnsFalse_AndAStrongerTeamCanStillReachThem()
        {
            AddWardPatient(SymptomTier.Tier3);
            Assume.That(board.ActivePatients[0].CanTeamAssess(SymptomTier.Tier1), Is.False, "Fixture: the patient should be out of reach of a Tier 1 team.");
            MakeTeamReady(doctorTier: 1, nurseTier: 1);

            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero), "A patient the team can't assess must not start it.");
            Assert.IsTrue(synergy.TeamReady);
            Assert.IsFalse(PatientPicker.IsPicking);

            synergy.RegisterPlayedCard(Card(CardTag.Doctor, 3), Vector3.zero);
            synergy.RegisterPlayedCard(Card(CardTag.Nurse, 3), Vector3.zero);

            Assert.AreEqual(3, synergy.ReadyTier, "The best Doctor and Nurse On Shift this shift make up the team.");
            Assert.IsTrue(synergy.TryBeginTeamAssessment(Vector3.zero), "The stronger team can now reach the patient.");
        }

        [Test]
        public void TryBegin_WhileAnotherPickIsOpen_ReturnsFalse_AndStaysReady()
        {
            PatientCardView patient = AddWardPatient(SymptomTier.Tier1);
            MakeTeamReady(doctorTier: 1, nurseTier: 1);
            PatientPicker.Begin(new List<PatientCardView> { patient }, "Another pick", _ => { });

            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero), "An open picker must block the Team Assessment.");
            Assert.IsTrue(synergy.TeamReady);
        }

        [Test]
        public void TryBegin_OutsideTheShift_ReturnsFalse()
        {
            AddWardPatient(SymptomTier.Tier1);
            gm.EnterResearchDevelopment(); // the synergy isn't awake, so only CanInteract is tested here
            Assume.That(gm.CanInteract, Is.False);
            MakeTeamReady(doctorTier: 1, nurseTier: 1);

            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero), "The board can't be used outside the shift.");
            Assert.IsFalse(PatientPicker.IsPicking);
            Assert.IsTrue(synergy.TeamReady);
        }

        [Test]
        public void TryBegin_WithAnEligiblePatient_OpensThePicker_AndThePickSpendsIt()
        {
            PatientCardView patient = AddWardPatient(SymptomTier.Tier1);
            MakeTeamReady(doctorTier: 2, nurseTier: 1);

            Assert.IsTrue(synergy.TryBeginTeamAssessment(Vector3.zero), "With an eligible patient the assessment should start.");
            Assert.IsTrue(PatientPicker.IsPicking, "Starting it should open the patient picker.");
            Assert.IsTrue(synergy.TeamReady, "The team is only spent once a patient is picked.");
            Assert.AreEqual(0, teamSpentEvents);

            Assert.IsTrue(PatientPicker.TryPick(patient));

            Assert.IsFalse(PatientPicker.IsPicking);
            Assert.IsTrue(synergy.UsedThisShift, "The pick should use up this shift's Team Assessment.");
            Assert.IsFalse(synergy.TeamReady);
            Assert.AreEqual(0, synergy.ReadyTier);
            Assert.AreEqual(1, teamSpentEvents, "OnTeamSpent should be raised once on the pick.");
            Assert.AreEqual(1, patient.diagnosedCount, "The picked patient should have a hidden symptom diagnosed.");

            synergy.RegisterPlayedCard(Card(CardTag.Doctor, 3), Vector3.zero);
            synergy.RegisterPlayedCard(Card(CardTag.Nurse, 3), Vector3.zero);
            Assert.IsFalse(synergy.TeamReady, "Once per shift: later staff cards can't make a second team.");
            Assert.AreEqual(1, teamReadyEvents);
            Assert.IsFalse(synergy.TryBeginTeamAssessment(Vector3.zero));
        }

        [Test]
        public void TryBegin_ThenCancelThePicker_LeavesTheTeamReady()
        {
            AddWardPatient(SymptomTier.Tier1);
            MakeTeamReady(doctorTier: 1, nurseTier: 1);
            Assume.That(synergy.TryBeginTeamAssessment(Vector3.zero));

            PatientPicker.Cancel();

            Assert.IsTrue(synergy.TeamReady, "Skipping the picker must not waste the Team Assessment.");
            Assert.IsFalse(synergy.UsedThisShift);
            Assert.AreEqual(0, teamSpentEvents);
            Assert.IsTrue(synergy.TryBeginTeamAssessment(Vector3.zero), "The player can click the pair again.");
        }

        // ------------------------------------------------------------------ Reset on phase and shift change

        [Test]
        public void EndShift_PhaseChange_ClearsAReadyTeam()
        {
            WakeSynergy();
            MakeTeamReady(doctorTier: 2, nurseTier: 2);

            gm.EnterResearchDevelopment();

            Assume.That(gm.CurrentPhase, Is.EqualTo(GamePhase.ResearchDevelopment));
            Assert.IsFalse(synergy.TeamReady, "The team clocks off at End Shift; an unused assessment is lost.");
            Assert.IsNull(synergy.ReadyDoctor);
            Assert.IsNull(synergy.ReadyNurse);
            Assert.AreEqual(1, teamSpentEvents, "Resetting a ready team should raise OnTeamSpent once.");
        }

        [Test]
        public void NewShift_ClearsAReadyTeam_AndRaisesOnTeamSpent()
        {
            WakeSynergy();
            gm.EnterResearchDevelopment();
            Assume.That(gm.CurrentPhase, Is.EqualTo(GamePhase.ResearchDevelopment));
            // Registered during R&D, after the phase reset, so only OnShiftChanged can clear it.
            MakeTeamReady(doctorTier: 2, nurseTier: 2);

            gm.StartNewShift();

            Assert.IsFalse(synergy.TeamReady, "OnShiftChanged should clear the team.");
            Assert.IsNull(synergy.ReadyDoctor);
            Assert.IsNull(synergy.ReadyNurse);
            Assert.AreEqual(1, teamSpentEvents);
        }

        [Test]
        public void UsedAssessment_IsAvailableAgainNextShift_WithoutAnotherSpentEvent()
        {
            WakeSynergy();
            PatientCardView patient = AddWardPatient(SymptomTier.Tier1);
            MakeTeamReady(doctorTier: 1, nurseTier: 1);
            Assume.That(synergy.TryBeginTeamAssessment(Vector3.zero));
            PatientPicker.TryPick(patient);
            Assume.That(synergy.UsedThisShift);
            ((List<PatientCardView>)board.ActivePatients).Clear(); // keep End Shift and the next shift free of patient rules

            gm.EnterResearchDevelopment();
            gm.StartNewShift();

            Assert.IsFalse(synergy.UsedThisShift, "A new shift brings a fresh Team Assessment.");
            Assert.IsFalse(synergy.TeamReady);
            Assert.AreEqual(1, teamSpentEvents, "A spent team has nothing more to report when it clocks off.");

            MakeTeamReady(doctorTier: 1, nurseTier: 1);
            Assert.IsTrue(synergy.TeamReady, "The next shift's pair should make a new team.");
        }
    }
}
