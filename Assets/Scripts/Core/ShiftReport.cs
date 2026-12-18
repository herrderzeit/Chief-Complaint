using System.Collections.Generic;
using ChiefComplaint.Cards.Data;

namespace ChiefComplaint.Core
{
    /// <summary>How the patient's stability at discharge changed their rewards.</summary>
    public enum DischargeRating
    {
        /// <summary>No modifier.</summary>
        Standard,
        /// <summary>Discharged at half stability or better: +1 Reputation and +1 Funding.</summary>
        FastStabilisation,
        /// <summary>Discharged barely stable: −1 Reputation and −1 Funding.</summary>
        BarelyStable
    }

    /// <summary>One patient discharged at End Shift, with what the cure paid.</summary>
    public readonly struct DischargeRecord
    {
        public readonly string PatientName;
        public readonly string ChiefComplaint;
        public readonly EscalationType Arrival;
        public readonly int ReputationGained;
        public readonly int FundingGained;
        public readonly DischargeRating Rating;
        /// <summary>True when the claim was rejected (expired or no health cover), so the cure paid no Funding.</summary>
        public readonly bool ClaimRejected;
        public readonly int StabilityLeft;
        public readonly int MaxStability;

        public DischargeRecord(string patientName, string chiefComplaint, EscalationType arrival, int reputationGained,
            int fundingGained, DischargeRating rating, bool claimRejected, int stabilityLeft, int maxStability)
        {
            PatientName = patientName;
            ChiefComplaint = chiefComplaint;
            Arrival = arrival;
            ReputationGained = reputationGained;
            FundingGained = fundingGained;
            Rating = rating;
            ClaimRejected = claimRejected;
            StabilityLeft = stabilityLeft;
            MaxStability = maxStability;
        }
    }

    /// <summary>One faulty admission found by the End Shift intake audit, and why it was faulty.</summary>
    public readonly struct AuditFinding
    {
        public readonly string PatientName;
        /// <summary>Plain-English reason, e.g. "the consent form wasn't signed".</summary>
        public readonly string Reason;
        public readonly int RedTape;

        public AuditFinding(string patientName, string reason, int redTape)
        {
            PatientName = patientName;
            Reason = reason;
            RedTape = redTape;
        }
    }

    /// <summary>One Walk-In referred out at the intake check during the shift.</summary>
    public readonly struct ReferralRecord
    {
        public readonly string PatientName;
        /// <summary>True when the documents had a fault, so the referral was free.</summary>
        public readonly bool FaultCaught;
        /// <summary>The fault found (e.g. "the consent form wasn't signed"); empty for a genuine patient.</summary>
        public readonly string Reason;
        /// <summary>Reputation lost for turning away a genuine patient (0 when a fault was caught).</summary>
        public readonly int ReputationLost;

        public ReferralRecord(string patientName, bool faultCaught, string reason, int reputationLost)
        {
            PatientName = patientName;
            FaultCaught = faultCaught;
            Reason = reason;
            ReputationLost = reputationLost;
        }
    }

    /// <summary>
    /// What happened when a shift ended: the patients discharged and the intake audit. Filled by
    /// <see cref="GameManager.EnterResearchDevelopment"/> and handed to the UI through <see cref="GameManager.OnShiftReportReady"/>.
    /// The same instance is reused every shift, so listeners must read it when the event fires, not keep it.
    /// </summary>
    public sealed class ShiftReport
    {
        private readonly List<DischargeRecord> discharges = new List<DischargeRecord>(8);

        /// <summary>The shift that just ended.</summary>
        public int Shift { get; private set; }

        /// <summary>Patients discharged at End Shift, in the order they were resolved.</summary>
        public IReadOnlyList<DischargeRecord> Discharges => discharges;

        private readonly List<AuditFinding> auditFindings = new List<AuditFinding>(4);
        private readonly List<ReferralRecord> referrals = new List<ReferralRecord>(4);

        /// <summary>Walk-Ins referred out during the shift, in the order they were referred.</summary>
        public IReadOnlyList<ReferralRecord> Referrals => referrals;

        /// <summary>Reputation lost to referring genuine patients this shift.</summary>
        public int ReferralReputationLost { get; private set; }

        /// <summary>Records one referral and adds its Reputation cost to <see cref="ReferralReputationLost"/>.</summary>
        public void AddReferral(in ReferralRecord referral)
        {
            referrals.Add(referral);
            ReferralReputationLost += referral.ReputationLost;
        }

        /// <summary>Red Tape cards added by the intake audit for faulty admissions.</summary>
        public int AuditRedTape { get; set; }

        /// <summary>Each faulty admission the audit found, with the reason, in the order the patients were admitted.</summary>
        public IReadOnlyList<AuditFinding> AuditFindings => auditFindings;

        /// <summary>Records one faulty admission and adds its Red Tape to <see cref="AuditRedTape"/>.</summary>
        public void AddAuditFinding(in AuditFinding finding)
        {
            auditFindings.Add(finding);
            AuditRedTape += finding.RedTape;
        }

        public int TotalReputation { get; private set; }
        public int TotalFunding { get; private set; }

        /// <summary>The Accreditation Inspection held at the end of this shift, or null if there was none.</summary>
        public InspectionResult Inspection { get; set; }

        /// <summary>True when there is anything worth showing.</summary>
        public bool HasContent => discharges.Count > 0 || AuditRedTape > 0 || referrals.Count > 0 || Inspection != null;

        /// <summary>Starts a fresh report for <paramref name="shift"/>.</summary>
        public void Begin(int shift)
        {
            Shift = shift;
            discharges.Clear();
            auditFindings.Clear();
            referrals.Clear();
            ReferralReputationLost = 0;
            AuditRedTape = 0;
            TotalReputation = 0;
            TotalFunding = 0;
            Inspection = null;
        }

        /// <summary>Adds one discharged patient and their rewards to the totals.</summary>
        public void Add(in DischargeRecord record)
        {
            discharges.Add(record);
            TotalReputation += record.ReputationGained;
            TotalFunding += record.FundingGained;
        }
    }
}
