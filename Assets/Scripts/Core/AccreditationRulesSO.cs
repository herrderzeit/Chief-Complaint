using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChiefComplaint.Core
{
    /// <summary>What one Accreditation Inspection requires. All five checks must pass.</summary>
    [Serializable]
    public class InspectionCriteria
    {
        [Tooltip("Shown on the HUD and in reports, e.g. \"Initial Review\".")]
        public string title = "Inspection";
        [Tooltip("Reputation must be at least this.")]
        [Min(0)] public int minReputation;
        [Tooltip("At most this many patients may be in Code Blue (at or below the low-stability threshold).")]
        [Min(0)] public int maxCodeBlue;
        [Tooltip("The player must own at least this many cards at Tier 2 or higher.")]
        [Min(0)] public int minUpgradedCards;
        [Tooltip("At least this many patients cured since the previous inspection (or the start of the run).")]
        [Min(0)] public int minCuresSinceLast;
        [Tooltip("At most this many patients may have died since the previous inspection (or the start of the run).")]
        [Min(0)] public int maxDeathsSinceLast;

        public InspectionCriteria() { }

        public InspectionCriteria(string title, int minReputation, int maxCodeBlue, int minUpgradedCards, int minCuresSinceLast, int maxDeathsSinceLast)
        {
            this.title = title;
            this.minReputation = minReputation;
            this.maxCodeBlue = maxCodeBlue;
            this.minUpgradedCards = minUpgradedCards;
            this.minCuresSinceLast = minCuresSinceLast;
            this.maxDeathsSinceLast = maxDeathsSinceLast;
        }
    }

    /// <summary>
    /// The Accreditation Inspection win condition: an inspector checks the hospital at the end of every
    /// <see cref="inspectionEveryNShifts"/>th shift, once per entry in <see cref="inspections"/>. Failing any check
    /// ends the run; passing the last inspection wins it (GameManager.EnterResearchDevelopment).
    /// </summary>
    [CreateAssetMenu(fileName = "AccreditationRules", menuName = "Chief Complaint/Accreditation Rules")]
    public class AccreditationRulesSO : ScriptableObject
    {
        [Tooltip("An inspection happens at the end of every Nth shift.")]
        [Min(1)] public int inspectionEveryNShifts = 5;

        [Tooltip("One entry per inspection, in order. The run is won by passing the last one.")]
        public List<InspectionCriteria> inspections = new List<InspectionCriteria>
        {
            new InspectionCriteria("Initial Review", 8, 1, 2, 3, 1),
            new InspectionCriteria("Clinical Audit", 10, 1, 4, 2, 1),
            new InspectionCriteria("Safety Review", 8, 2, 5, 2, 1),
            new InspectionCriteria("Full Accreditation", 6, 4, 6, 2, 2)
        };

        /// <summary>Number of inspections in a run.</summary>
        public int InspectionCount => inspections != null ? inspections.Count : 0;

        /// <summary>The shift whose end holds the final inspection: the last shift of the run.</summary>
        public int FinalShift => Interval * InspectionCount;

        private int Interval => Mathf.Max(1, inspectionEveryNShifts);

        /// <summary>The inspection (1-based) held at the end of <paramref name="shift"/>, or 0 if none.</summary>
        public int InspectionNumberAt(int shift)
        {
            if (shift <= 0 || shift % Interval != 0) return 0;
            int number = shift / Interval;
            return number <= InspectionCount ? number : 0;
        }

        /// <summary>The next inspection (1-based) at or after <paramref name="shift"/>, or 0 once all are done.</summary>
        public int NextInspectionNumber(int shift)
        {
            int number = (Mathf.Max(1, shift) + Interval - 1) / Interval;
            return number <= InspectionCount ? number : 0;
        }

        /// <summary>The shift whose end holds inspection <paramref name="number"/> (1-based).</summary>
        public int ShiftOf(int number) => number * Interval;

        /// <summary>The criteria for inspection <paramref name="number"/> (1-based), or null if out of range.</summary>
        public InspectionCriteria CriteriaFor(int number) =>
            number >= 1 && number <= InspectionCount ? inspections[number - 1] : null;
    }
}
