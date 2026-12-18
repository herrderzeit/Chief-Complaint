using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;

namespace ChiefComplaint.Core
{
    /// <summary>
    /// Team Assessment synergy: once both a Doctor and a Nurse card are On Shift, the team is ready. The player
    /// clicks the glowing pair in the On Shift row (<see cref="TryBeginTeamAssessment"/>), picks a Ward patient,
    /// and one of their hidden symptoms is diagnosed for free. Its power is the lower of the two cards' tiers
    /// ("only as good as the weakest member of the team"). Once per shift.
    /// </summary>
    public class StaffSynergyManager : Singleton<StaffSynergyManager>
    {
        private ActionCardSO readyDoctor;
        private ActionCardSO readyNurse;
        private bool usedThisShift;

        /// <summary>Raised when a Doctor and a Nurse are both On Shift (and again if a stronger one joins the pair).</summary>
        public event System.Action<ActionCardSO, ActionCardSO> OnTeamReady;

        /// <summary>Raised when the shift's Team Assessment has been used, or the team clocked off.</summary>
        public event System.Action OnTeamSpent;

        /// <summary><c>true</c> once this shift's Team Assessment has been used on a patient.</summary>
        public bool UsedThisShift => usedThisShift;

        /// <summary>The strongest Doctor card On Shift this shift (null if none).</summary>
        public ActionCardSO ReadyDoctor => readyDoctor;

        /// <summary>The strongest Nurse card On Shift this shift (null if none).</summary>
        public ActionCardSO ReadyNurse => readyNurse;

        /// <summary><c>true</c> while a Doctor and a Nurse are On Shift and the assessment hasn't been used.</summary>
        public bool TeamReady => !usedThisShift && readyDoctor != null && readyNurse != null;

        /// <summary>The ready team's diagnostic tier (0 when the team isn't ready).</summary>
        public int ReadyTier => TeamReady ? SynergyTier(readyDoctor.powerTier, readyNurse.powerTier) : 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => SceneManager.sceneLoaded -= HandleSceneLoaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            // sceneLoaded covers both the first load and the restart after a game over (scene reload),
            // which destroys the manager along with the rest of the scene.
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        /// <summary>Creates the manager whenever a board scene loads, so no scene setup is needed.</summary>
        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Instance != null || GameManager.Instance == null) return;
            var go = new GameObject(nameof(StaffSynergyManager));
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<StaffSynergyManager>();
        }

        /// <summary>The synergy's diagnostic tier: the weaker of the two cards, clamped to 1-3.</summary>
        public static int SynergyTier(int doctorTier, int nurseTier) => Mathf.Clamp(Mathf.Min(doctorTier, nurseTier), 1, 3);

        protected override void Awake()
        {
            base.Awake();
            DraggableCard.OnCardPlayed += HandleCardPlayed;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.OnShiftChanged += HandleShiftChanged;
                GameManager.Instance.OnPhaseChanged += HandlePhaseChanged;
            }
        }

        protected override void OnDestroy()
        {
            DraggableCard.OnCardPlayed -= HandleCardPlayed;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.OnShiftChanged -= HandleShiftChanged;
                GameManager.Instance.OnPhaseChanged -= HandlePhaseChanged;
            }
            base.OnDestroy();
        }

        private void HandleShiftChanged(int shift) => ResetTeam();

        // The team clocks off at End Shift: an unused assessment is lost.
        private void HandlePhaseChanged(GamePhase phase)
        {
            if (phase != GamePhase.Shift) ResetTeam();
        }

        private void ResetTeam()
        {
            bool wasReady = TeamReady;
            readyDoctor = readyNurse = null;
            usedThisShift = false;
            if (wasReady) OnTeamSpent?.Invoke();
        }

        /// <summary>Records a played card (normally fed by <see cref="DraggableCard.OnCardPlayed"/>; public for tests).</summary>
        public void RegisterPlayedCard(ActionCardSO card, Vector3 position) => HandleCardPlayed(card, position);

        private void HandleCardPlayed(ActionCardSO card, Vector3 position)
        {
            // An exhausted card never goes On Shift, so it can't join the team.
            if (usedThisShift || card == null || card.tags == null || card.exhaustsOnUse) return;

            bool changed = false;
            if (card.tags.Contains(CardTag.Doctor) && (readyDoctor == null || card.powerTier > readyDoctor.powerTier))
            {
                readyDoctor = card;
                changed = true;
            }
            if (card.tags.Contains(CardTag.Nurse) && (readyNurse == null || card.powerTier > readyNurse.powerTier))
            {
                readyNurse = card;
                changed = true;
            }

            if (!changed || !TeamReady) return;
            OnTeamReady?.Invoke(readyDoctor, readyNurse);
            GameFeedback.ShowAt("Team ready: click the pair On Shift", position, GameFeedback.CareColour);
        }

        /// <summary>
        /// Starts the Team Assessment (the player clicked the ready pair). Returns <c>false</c>, leaving the team ready,
        /// when it can't start: not ready, another prompt is open, or no Ward patient has a symptom the team can assess.
        /// </summary>
        public bool TryBeginTeamAssessment(Vector3 position)
        {
            if (!TeamReady || ChoicePrompt.IsOpen || PatientPicker.IsPicking) return false;
            if (GameManager.Instance != null && !GameManager.Instance.CanInteract) return false;

            int tier = ReadyTier;
            var maxTier = (SymptomTier)tier;
            var eligible = new List<PatientCardView>();
            var board = GameManager.Instance != null ? GameManager.Instance.boardManager : null;
            if (board != null)
                foreach (var p in board.ActivePatients)
                    if (p != null && p.CanTeamAssess(maxTier)) eligible.Add(p);

            if (eligible.Count == 0)
            {
                GameFeedback.WarnAt("No one to assess", position);
                return false;
            }

            PatientPicker.Begin(eligible,
                $"TEAM ASSESSMENT (Tier {tier}): click a highlighted patient to diagnose a hidden symptom.",
                patient =>
                {
                    usedThisShift = true;
                    GameFeedback.ShowAt("Team Assessment!", patient.transform.position, GameFeedback.RewardColour);
                    patient.TeamAssess(maxTier);
                    OnTeamSpent?.Invoke();
                });
            return true;
        }
    }
}
