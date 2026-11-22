using System.Collections.Generic;
using UnityEngine;

namespace ChiefComplaint.Intake
{
    /// <summary>
    /// Tuning for the intake check: how often a Walk-In's documents carry a fault, what each stamp costs,
    /// how health cover is spread, and the complaints a mismatched referral note can show. Static data only;
    /// the runtime state lives in <see cref="IntakeManager"/>.
    /// </summary>
    [CreateAssetMenu(fileName = "IntakeRules", menuName = "Chief Complaint/Intake Rules")]
    public class IntakeRulesSO : ScriptableObject
    {
        [Header("Document Faults")]
        [Range(0f, 1f)]
        [Tooltip("Chance that a Walk-In's documents carry one fault on Shift 1.")]
        public float faultChanceStart = 0.20f;
        [Range(0f, 0.1f)]
        [Tooltip("Added to the fault chance each shift after the first.")]
        public float faultChancePerShift = 0.01f;
        [Range(0f, 1f)]
        [Tooltip("The fault chance never rises above this.")]
        public float faultChanceCap = 0.30f;

        [Header("Stamps")]
        [Min(0)]
        [Tooltip("Reputation lost for referring out a Walk-In whose documents were genuine.")]
        public int genuineReferralPenalty = 2;
        [Min(0)]
        [Tooltip("Red Tape cards the End Shift audit adds for each patient admitted on faulty documents.")]
        public int redTapePerFaultyAdmission = 1;

        [Header("Health Cover (relative weights)")]
        [Min(0)] public int coverValidWeight = 80;
        [Min(0)] public int coverExpiredWeight = 10;
        [Min(0)] public int coverNoneWeight = 10;

        [Header("Referral Note")]
        [Tooltip("Complaints a mismatched referral note can show instead of the patient's real chief complaint.")]
        public List<string> decoyComplaints = new List<string>
        {
            "Toothache",
            "Nosebleed",
            "Itchy Eyes",
            "Stiff Neck",
            "Sore Shoulder",
            "Dog Bite",
            "Bee Sting",
            "Ingrown Toenail",
            "Painful Urination",
            "Hip Pain"
        };

        /// <summary>Fault chance on <paramref name="shift"/>: the start value plus the per-shift step, capped.</summary>
        public float FaultChance(int shift) =>
            Mathf.Min(faultChanceCap, faultChanceStart + faultChancePerShift * Mathf.Max(0, shift - 1));
    }
}
