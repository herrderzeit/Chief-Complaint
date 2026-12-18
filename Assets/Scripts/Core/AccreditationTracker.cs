using System;
using System.Collections.Generic;

namespace ChiefComplaint.Core
{
    /// <summary>One check an Accreditation Inspection makes. Append new values; never reorder.</summary>
    public enum InspectionCheck
    {
        Reputation,
        CodeBlue,
        UpgradedCards,
        Cures,
        Deaths
    }

    /// <summary>What the inspector sees: the hospital's state at the moment of an inspection (or right now).</summary>
    public readonly struct InspectionSnapshot
    {
        public readonly int Reputation;
        public readonly int CodeBlue;
        public readonly int UpgradedCards;
        public readonly int CuresSinceLast;
        public readonly int DeathsSinceLast;

        public InspectionSnapshot(int reputation, int codeBlue, int upgradedCards, int curesSinceLast, int deathsSinceLast)
        {
            Reputation = reputation;
            CodeBlue = codeBlue;
            UpgradedCards = upgradedCards;
            CuresSinceLast = curesSinceLast;
            DeathsSinceLast = deathsSinceLast;
        }

        /// <summary>The snapshot's value for <paramref name="check"/>.</summary>
        public int ValueOf(InspectionCheck check) => check switch
        {
            InspectionCheck.Reputation => Reputation,
            InspectionCheck.CodeBlue => CodeBlue,
            InspectionCheck.UpgradedCards => UpgradedCards,
            InspectionCheck.Cures => CuresSinceLast,
            _ => DeathsSinceLast
        };
    }

    /// <summary>The outcome of one inspection.</summary>
    public sealed class InspectionResult
    {
        /// <summary>1-based inspection number.</summary>
        public int Number { get; }
        /// <summary>The shift whose end held the inspection.</summary>
        public int Shift { get; }
        /// <summary><c>true</c> for the last inspection of the run (passing it wins).</summary>
        public bool IsFinal { get; }
        public InspectionCriteria Criteria { get; }
        public InspectionSnapshot Snapshot { get; }
        /// <summary>The checks that failed, in <see cref="InspectionCheck"/> order. Empty when passed.</summary>
        public IReadOnlyList<InspectionCheck> FailedChecks { get; }
        public bool Passed => FailedChecks.Count == 0;

        public InspectionResult(int number, int shift, bool isFinal, InspectionCriteria criteria, InspectionSnapshot snapshot, IReadOnlyList<InspectionCheck> failedChecks)
        {
            Number = number;
            Shift = shift;
            IsFinal = isFinal;
            Criteria = criteria;
            Snapshot = snapshot;
            FailedChecks = failedChecks;
        }
    }

    /// <summary>
    /// Runtime state of the Accreditation Inspections for one run: cures and deaths since the last inspection and
    /// the results so far. Plain C# owned by <see cref="GameManager"/> (runtime state never lives in the rules asset),
    /// with no Unity dependency so the rules can be tested directly.
    /// </summary>
    public sealed class AccreditationTracker
    {
        /// <summary>Every check, in display order.</summary>
        public static readonly InspectionCheck[] AllChecks =
            { InspectionCheck.Reputation, InspectionCheck.CodeBlue, InspectionCheck.UpgradedCards, InspectionCheck.Cures, InspectionCheck.Deaths };

        public AccreditationRulesSO Rules { get; }

        private readonly List<InspectionResult> results = new List<InspectionResult>(4);
        private int curesAtLastInspection;
        private int deathsAtLastInspection;

        /// <summary>Patients who have died this run.</summary>
        public int TotalDeaths { get; private set; }

        /// <summary>Inspections held so far, in order.</summary>
        public IReadOnlyList<InspectionResult> Results => results;

        /// <summary>The most recent inspection, or null before the first.</summary>
        public InspectionResult LastResult => results.Count > 0 ? results[results.Count - 1] : null;

        /// <summary>Raised after every inspection, before the run continues, ends or is won.</summary>
        public event Action<InspectionResult> OnInspectionResolved;

        public AccreditationTracker(AccreditationRulesSO rules)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        }

        /// <summary>Counts a patient death towards the next inspection.</summary>
        public void RecordDeath() => TotalDeaths++;

        /// <summary>What an inspector would see now, given the live values and the run's total cures.</summary>
        public InspectionSnapshot Snapshot(int reputation, int codeBlue, int upgradedCards, int totalCures) =>
            new InspectionSnapshot(reputation, codeBlue, upgradedCards,
                Math.Max(0, totalCures - curesAtLastInspection), Math.Max(0, TotalDeaths - deathsAtLastInspection));

        /// <summary><c>true</c> when <paramref name="snapshot"/> meets <paramref name="check"/> of <paramref name="criteria"/>.</summary>
        public static bool IsMet(InspectionCheck check, InspectionCriteria criteria, in InspectionSnapshot snapshot) => check switch
        {
            InspectionCheck.Reputation => snapshot.Reputation >= criteria.minReputation,
            InspectionCheck.CodeBlue => snapshot.CodeBlue <= criteria.maxCodeBlue,
            InspectionCheck.UpgradedCards => snapshot.UpgradedCards >= criteria.minUpgradedCards,
            InspectionCheck.Cures => snapshot.CuresSinceLast >= criteria.minCuresSinceLast,
            _ => snapshot.DeathsSinceLast <= criteria.maxDeathsSinceLast
        };

        /// <summary>The limit <paramref name="criteria"/> sets for <paramref name="check"/> (a minimum or a maximum).</summary>
        public static int LimitOf(InspectionCheck check, InspectionCriteria criteria) => check switch
        {
            InspectionCheck.Reputation => criteria.minReputation,
            InspectionCheck.CodeBlue => criteria.maxCodeBlue,
            InspectionCheck.UpgradedCards => criteria.minUpgradedCards,
            InspectionCheck.Cures => criteria.minCuresSinceLast,
            _ => criteria.maxDeathsSinceLast
        };

        /// <summary><c>true</c> when <paramref name="check"/> is a maximum (Code Blue, deaths) rather than a minimum.</summary>
        public static bool IsMaximum(InspectionCheck check) => check == InspectionCheck.CodeBlue || check == InspectionCheck.Deaths;

        /// <summary>The checks <paramref name="snapshot"/> fails, in display order.</summary>
        public static List<InspectionCheck> FailedChecks(InspectionCriteria criteria, in InspectionSnapshot snapshot)
        {
            var failed = new List<InspectionCheck>(AllChecks.Length);
            foreach (InspectionCheck check in AllChecks)
                if (!IsMet(check, criteria, snapshot)) failed.Add(check);
            return failed;
        }

        /// <summary>
        /// Holds the inspection due at the end of <paramref name="shift"/>, if any: records the result, starts the
        /// next "since last inspection" window and raises <see cref="OnInspectionResolved"/>. Returns null when no
        /// inspection is due at that shift or it was already held.
        /// </summary>
        public InspectionResult Inspect(int shift, int reputation, int codeBlue, int upgradedCards, int totalCures)
        {
            int number = Rules.InspectionNumberAt(shift);
            if (number == 0 || number <= results.Count) return null;

            InspectionCriteria criteria = Rules.CriteriaFor(number);
            InspectionSnapshot snapshot = Snapshot(reputation, codeBlue, upgradedCards, totalCures);
            var result = new InspectionResult(number, shift, number == Rules.InspectionCount, criteria, snapshot, FailedChecks(criteria, snapshot));

            results.Add(result);
            curesAtLastInspection = totalCures;
            deathsAtLastInspection = TotalDeaths;
            OnInspectionResolved?.Invoke(result);
            return result;
        }
    }
}
