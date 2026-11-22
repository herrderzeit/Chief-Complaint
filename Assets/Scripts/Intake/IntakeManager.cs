using UnityEngine;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;

namespace ChiefComplaint.Intake
{
    /// <summary>
    /// The intake check. When a Walk-In takes their first Ward bed, their documents wait to be stamped
    /// ADMIT or REFER OUT, and the board stays locked until they are. Emergencies are admitted under duty of
    /// care with no stamp; their cover still decides Funding. Faulty documents that were admitted become
    /// Red Tape in the End Shift audit.
    /// </summary>
    public class IntakeManager : Singleton<IntakeManager>
    {
        [Tooltip("Fault rates, stamp costs and cover mix. Defaults are used if left empty.")]
        [SerializeField] private IntakeRulesSO rules;

        /// <summary>Raised when a Walk-In's documents are waiting for a stamp (the slip shows them).</summary>
        public event System.Action<PatientCardView, IntakeForm> OnIntakeOpened;

        /// <summary>Raised when a form is settled: <c>true</c> if the patient was admitted, <c>false</c> if referred out.</summary>
        public event System.Action<PatientCardView, IntakeForm, bool> OnIntakeStamped;

        /// <summary>The patient whose documents are waiting for a stamp, or <c>null</c>.</summary>
        public PatientCardView Pending { get; private set; }

        /// <summary><c>true</c> while a stamp is pending; the board waits until it is answered.</summary>
        public static bool IsAwaitingStamp => Instance != null && Instance.Pending != null;

        /// <summary>The rules in use (an in-memory default if none is assigned).</summary>
        public IntakeRulesSO Rules => rules;

        private readonly System.Random rng = new System.Random();
        private int faultyAdmissionsThisShift;
        // Who was admitted with faulty documents this shift, and why, for the shift report.
        private readonly System.Collections.Generic.List<(string name, string reason)> faultyAdmissions =
            new System.Collections.Generic.List<(string name, string reason)>(4);
        // Walk-Ins referred out this shift, for the shift report.
        private readonly System.Collections.Generic.List<ReferralRecord> referralsThisShift =
            new System.Collections.Generic.List<ReferralRecord>(4);
        private GameManager subscribedGameManager;

        protected override void Awake()
        {
            base.Awake();
            if (rules == null)
            {
                GameLog.Warn("IntakeManager has no IntakeRules asset; using defaults.");
                rules = ScriptableObject.CreateInstance<IntakeRulesSO>();
            }
        }

        private void OnEnable() => AdmissionGate.OnFirstAdmission += HandleFirstAdmission;

        private void Start()
        {
            subscribedGameManager = GameManager.Instance;
            if (subscribedGameManager != null) subscribedGameManager.OnPhaseChanged += HandlePhaseChanged;
        }

        private void OnDisable()
        {
            AdmissionGate.OnFirstAdmission -= HandleFirstAdmission;
            if (subscribedGameManager != null) subscribedGameManager.OnPhaseChanged -= HandlePhaseChanged;
            subscribedGameManager = null;
        }

        // -------------------------------------------------------------------------
        // Admission
        // -------------------------------------------------------------------------

        private void HandleFirstAdmission(PatientCardView patient)
        {
            if (patient == null || patient.patientData == null || Pending != null) return;

            int shift = GameManager.Instance != null ? GameManager.Instance.CurrentShift : 1;
            patient.intakeForm ??= IntakeFormGenerator.Generate(patient.patientData, shift, rules, rng);
            var form = patient.intakeForm;
            if (form.processed) return;

            // Emergencies are admitted under duty of care: no stamp, only their cover matters.
            if (patient.patientData.escalationPhase != EscalationType.WalkIn)
            {
                form.processed = true;
                OnIntakeStamped?.Invoke(patient, form, true);
                return;
            }

            Pending = patient;
            if (OnIntakeOpened == null)
            {
                // No slip in the scene: never lock the board, and never penalise a check the player couldn't see.
                GameLog.Warn("No intake slip is listening; admitting without a check.");
                Pending = null;
                form.processed = true;
                OnIntakeStamped?.Invoke(patient, form, true);
                return;
            }
            OnIntakeOpened.Invoke(patient, form);
        }

        /// <summary>Stamps the pending form ADMIT. Faulty documents are remembered for the End Shift audit.</summary>
        public void Admit()
        {
            var patient = Pending;
            if (patient == null) return;
            Pending = null;

            var form = patient.intakeForm;
            form.processed = true;
            if (form.HasDocumentFault)
            {
                form.admittedWithFault = true;
                faultyAdmissionsThisShift++;
                faultyAdmissions.Add((patient.patientData.patientName, form.DescribeFault(patient.patientData)));
            }
            GameLog.Info($"Admitted {patient.patientData.patientName}.");
            OnIntakeStamped?.Invoke(patient, form, true);
        }

        /// <summary>
        /// Stamps the pending form REFER OUT: the patient leaves for another service. Free if the documents
        /// were faulty; costs Reputation if they were genuine (bad health cover alone is never a reason).
        /// </summary>
        public void Refer()
        {
            var patient = Pending;
            if (patient == null) return;
            Pending = null;

            var form = patient.intakeForm;
            form.processed = true;
            Vector3 position = patient.transform.position;

            int reputationLost = 0;
            if (form.HasDocumentFault)
            {
                GameFeedback.ShowAt("Incorrect documents caught", position, GameFeedback.CareColour);
            }
            else
            {
                GameFeedback.WarnAt("A genuine patient was turned away!", position);
                if (GameManager.Instance != null && rules.genuineReferralPenalty > 0)
                {
                    int before = GameManager.Instance.CurrentReputation;
                    GameManager.Instance.SpendReputation(rules.genuineReferralPenalty);
                    reputationLost = before - GameManager.Instance.CurrentReputation;
                }
            }
            // Kept until End Shift, when the shift report is filled. Not when the penalty just ended the run:
            // game over has already cleared the list, and the record would leak into a run that reused this manager.
            if (GameManager.Instance == null || GameManager.Instance.CurrentPhase != GamePhase.GameOver)
                referralsThisShift.Add(new ReferralRecord(patient.patientData.patientName, form.HasDocumentFault,
                form.DescribeFault(patient.patientData), reputationLost));

            OnIntakeStamped?.Invoke(patient, form, false);
            patient.Refer();
        }

        // -------------------------------------------------------------------------
        // End Shift audit
        // -------------------------------------------------------------------------

        private void HandlePhaseChanged(GamePhase phase)
        {
            if (phase == GamePhase.GameOver)
            {
                Pending = null;
                faultyAdmissionsThisShift = 0;
                faultyAdmissions.Clear();
                referralsThisShift.Clear();
                return;
            }
            if (phase != GamePhase.ResearchDevelopment) return;

            // Referrals go into the report whether or not there is anything to audit.
            if (GameManager.Instance != null)
            {
                var shiftReport = GameManager.Instance.LastShiftReport;
                for (int i = 0; i < referralsThisShift.Count; i++) shiftReport.AddReferral(referralsThisShift[i]);
            }
            referralsThisShift.Clear();

            int redTape = faultyAdmissionsThisShift * rules.redTapePerFaultyAdmission;
            faultyAdmissionsThisShift = 0;
            if (redTape <= 0 || DeckManager.Instance == null) { faultyAdmissions.Clear(); return; }

            for (int i = 0; i < redTape; i++) DeckManager.Instance.SpawnRandomRedTape(false);
            if (GameManager.Instance != null)
            {
                var report = GameManager.Instance.LastShiftReport;
                for (int i = 0; i < faultyAdmissions.Count; i++)
                    report.AddAuditFinding(new AuditFinding(faultyAdmissions[i].name, faultyAdmissions[i].reason, rules.redTapePerFaultyAdmission));
            }
            faultyAdmissions.Clear();
            GameLog.Warn($"Audit: faulty admission paperwork added {redTape} Red Tape.");
        }
    }
}
