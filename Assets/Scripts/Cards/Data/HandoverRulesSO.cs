using System.Collections.Generic;
using UnityEngine;

namespace ChiefComplaint.Cards.Data
{
    /// <summary>What the paramedics had time to hand over when an emergency patient arrived.</summary>
    public enum HandoverKind
    {
        /// <summary>No handover: every symptom arrives hidden. Walk-Ins always arrive this way.</summary>
        None,
        /// <summary>A rushed handover: only the minor (lower-tier) symptoms arrive diagnosed; the primary stays hidden.</summary>
        Rushed,
        /// <summary>A full handover: the primary (highest-tier) symptom arrives diagnosed.</summary>
        Full
    }

    /// <summary>
    /// How often Ambulance and Trauma Flight patients arrive with a full, rushed or no paramedic handover. Rolled
    /// once per arrival, so the same patient can arrive differently each run. Static data only.
    /// </summary>
    [CreateAssetMenu(fileName = "HandoverRules", menuName = "Chief Complaint/Handover Rules")]
    public class HandoverRulesSO : ScriptableObject
    {
        [Header("Ambulance (relative weights)")]
        [Min(0)] public int ambulanceFullWeight = 7;
        [Min(0)] public int ambulanceRushedWeight = 20;
        [Min(0)] public int ambulanceNoneWeight = 73;

        [Header("Trauma Flight (relative weights)")]
        [Min(0)] public int traumaFlightFullWeight = 65;
        [Min(0)] public int traumaFlightRushedWeight = 20;
        [Min(0)] public int traumaFlightNoneWeight = 15;

        /// <summary>Rolls the handover for a patient arriving by <paramref name="arrival"/>. Walk-Ins always get none.</summary>
        public HandoverKind Roll(EscalationType arrival, System.Random rng)
        {
            switch (arrival)
            {
                case EscalationType.Ambulance:
                    return Handover.Pick(ambulanceFullWeight, ambulanceRushedWeight, ambulanceNoneWeight, rng);
                case EscalationType.TraumaFlight:
                    return Handover.Pick(traumaFlightFullWeight, traumaFlightRushedWeight, traumaFlightNoneWeight, rng);
                default:
                    return HandoverKind.None;
            }
        }
    }

    /// <summary>Pure handover rules, shared by the game and mirrored in BalanceSim so they can be unit tested.</summary>
    public static class Handover
    {
        /// <summary>Picks Full, Rushed or None by relative weight. All-zero weights give None.</summary>
        public static HandoverKind Pick(int fullWeight, int rushedWeight, int noneWeight, System.Random rng)
        {
            int full = Mathf.Max(0, fullWeight), rushed = Mathf.Max(0, rushedWeight), none = Mathf.Max(0, noneWeight);
            int total = full + rushed + none;
            if (total <= 0) return HandoverKind.None;
            int roll = rng.Next(total);
            if (roll < full) return HandoverKind.Full;
            return roll < full + rushed ? HandoverKind.Rushed : HandoverKind.None;
        }

        /// <summary>
        /// How many symptoms a rushed handover reveals: the leading symptoms (sorted lowest tier first) whose tier is
        /// below the primary's. Never the primary, so a patient with one symptom, or all symptoms of one tier, gets 0.
        /// </summary>
        public static int RushedRevealCount(IReadOnlyList<SymptomTier> tiersSortedAscending)
        {
            int count = tiersSortedAscending.Count;
            if (count == 0) return 0;
            SymptomTier primary = tiersSortedAscending[count - 1];
            int revealed = 0;
            while (revealed < count && tiersSortedAscending[revealed] < primary) revealed++;
            return revealed;
        }
    }
}
