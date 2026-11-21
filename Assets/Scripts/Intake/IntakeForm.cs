using System.Collections.Generic;
using ChiefComplaint.Cards.Data;

namespace ChiefComplaint.Intake
{
    /// <summary>What, if anything, is wrong with a patient's documents. At most one per patient.</summary>
    public enum DocumentFault
    {
        None,
        /// <summary>The documents give a different age from the chart.</summary>
        AgeMismatch,
        /// <summary>The name on the documents is misspelt.</summary>
        NameMismatch,
        /// <summary>The referral note names a different complaint from the chart.</summary>
        ComplaintMismatch,
        /// <summary>The consent form was never signed.</summary>
        MissingSignature
    }

    /// <summary>The patient's health cover card (public or private). Never a reason to refer; it only decides Funding.</summary>
    public enum HealthCover
    {
        Valid,
        Expired,
        None
    }

    /// <summary>
    /// The documents a patient brings to the Ward: identity, referral note, consent and health cover.
    /// Generated at runtime; the player compares it with the patient's chart and stamps it ADMIT or REFER OUT.
    /// </summary>
    public class IntakeForm
    {
        public string name;
        public int statedAge;
        public string statedComplaint;
        public bool signed;
        public string signature;
        public HealthCover cover;
        /// <summary>A valid cover card pays up to and including this shift.</summary>
        public int coverValidUntilShift;

        /// <summary>The fault in these documents. Hidden from the player.</summary>
        public DocumentFault fault;

        /// <summary>Set once the form has been stamped (or waved through for an emergency), so it is only checked once.</summary>
        public bool processed;
        /// <summary>Set when a form with a fault was admitted; the End Shift audit turns it into Red Tape.</summary>
        public bool admittedWithFault;

        public bool HasDocumentFault => fault != DocumentFault.None;

        /// <summary><c>true</c> if a cure discharged on <paramref name="shift"/> is paid Funding.</summary>
        public bool CoverPays(int shift) => cover == HealthCover.Valid && coverValidUntilShift >= shift;

        /// <summary>
        /// Plain-English reason the documents were faulty, comparing them with <paramref name="chart"/>
        /// (e.g. "the documents gave age 62, the chart says 84"). Empty when there is no fault.
        /// </summary>
        public string DescribeFault(PatientCardSO chart)
        {
            switch (fault)
            {
                case DocumentFault.AgeMismatch:
                    return $"the documents gave age {statedAge}, the chart says {chart.age}";
                case DocumentFault.NameMismatch:
                    return $"the name was misspelt as \"{name}\"";
                case DocumentFault.ComplaintMismatch:
                    return $"the referral said {statedComplaint}, the chart says {chart.chiefComplaint}";
                case DocumentFault.MissingSignature:
                    return "the consent form wasn't signed";
                default:
                    return string.Empty;
            }
        }
    }

    /// <summary>Builds intake forms. Pure and seedable so it can be unit tested (and mirrored in BalanceSim).</summary>
    public static class IntakeFormGenerator
    {
        /// <summary>
        /// Generates the documents for <paramref name="patient"/> on <paramref name="shift"/>. Only Walk-Ins can
        /// carry a document fault: emergencies are admitted under duty of care, so only their cover matters.
        /// </summary>
        public static IntakeForm Generate(PatientCardSO patient, int shift, IntakeRulesSO rules, System.Random rng)
        {
            var form = new IntakeForm
            {
                name = patient.patientName,
                statedAge = patient.age,
                statedComplaint = patient.chiefComplaint,
                signed = true,
                signature = Initials(patient.patientName)
            };

            RollCover(form, shift, rules, rng);

            if (patient.escalationPhase != EscalationType.WalkIn) return form;
            if (rng.NextDouble() >= rules.FaultChance(shift)) return form;

            var options = new List<DocumentFault> { DocumentFault.AgeMismatch, DocumentFault.MissingSignature };
            if (!string.IsNullOrEmpty(patient.patientName) && patient.patientName.Length >= 4) options.Add(DocumentFault.NameMismatch);
            string decoy = PickDecoy(patient.chiefComplaint, rules.decoyComplaints, rng);
            if (decoy != null) options.Add(DocumentFault.ComplaintMismatch);

            form.fault = options[rng.Next(options.Count)];
            switch (form.fault)
            {
                case DocumentFault.AgeMismatch:
                    // Either direction when both stay plausible, so the direction gives nothing away.
                    int gap = 15 + rng.Next(0, 16);
                    bool canGoDown = patient.age - gap >= 16;
                    bool canGoUp = patient.age + gap <= 95;
                    bool goDown = canGoDown && (!canGoUp || rng.Next(2) == 0);
                    form.statedAge = goDown ? patient.age - gap : patient.age + gap;
                    break;
                case DocumentFault.NameMismatch:
                    form.name = Misspell(patient.patientName, rng);
                    break;
                case DocumentFault.ComplaintMismatch:
                    form.statedComplaint = decoy;
                    break;
                case DocumentFault.MissingSignature:
                    form.signed = false;
                    form.signature = "";
                    break;
            }
            return form;
        }

        private static void RollCover(IntakeForm form, int shift, IntakeRulesSO rules, System.Random rng)
        {
            int total = rules.coverValidWeight + rules.coverExpiredWeight + rules.coverNoneWeight;
            int roll = total > 0 ? rng.Next(total) : 0;
            if (total <= 0 || roll < rules.coverValidWeight)
            {
                form.cover = HealthCover.Valid;
                form.coverValidUntilShift = shift + 2 + rng.Next(0, 8);
            }
            else if (roll < rules.coverValidWeight + rules.coverExpiredWeight)
            {
                form.cover = HealthCover.Expired;
                form.coverValidUntilShift = shift - 1 - rng.Next(0, 3);
            }
            else
            {
                form.cover = HealthCover.None;
            }
        }

        private static string PickDecoy(string realComplaint, IList<string> decoys, System.Random rng)
        {
            if (decoys == null || decoys.Count == 0) return null;
            int start = rng.Next(decoys.Count);
            for (int i = 0; i < decoys.Count; i++)
            {
                string candidate = decoys[(start + i) % decoys.Count];
                if (!string.IsNullOrEmpty(candidate) && candidate != realComplaint) return candidate;
            }
            return null;
        }

        /// <summary>
        /// Swaps two adjacent letters inside the last word, so the misspelling is small but visible. The capital
        /// stays first (no "aGrcia" giving it away), so the swap starts at the word's second letter.
        /// </summary>
        private static string Misspell(string fullName, System.Random rng)
        {
            int wordStart = fullName.LastIndexOf(' ') + 1;
            if (fullName.Length - wordStart < 4) wordStart = 0;
            wordStart++;
            // Pick i so both i and i + 1 are inside the word and the two letters differ.
            var chars = fullName.ToCharArray();
            int span = chars.Length - wordStart - 1;
            int offset = rng.Next(span);
            for (int k = 0; k < span; k++)
            {
                int i = wordStart + (offset + k) % span;
                bool firstLetterOfWord = i == 0 || chars[i - 1] == ' ';
                if (!firstLetterOfWord && chars[i] != chars[i + 1] && chars[i] != ' ' && chars[i + 1] != ' ')
                {
                    (chars[i], chars[i + 1]) = (chars[i + 1], chars[i]);
                    return new string(chars);
                }
            }
            // No swappable pair (e.g. "Aaaa"): change the last letter instead.
            chars[chars.Length - 1] = chars[chars.Length - 1] == 'e' ? 'a' : 'e';
            return new string(chars);
        }

        private static string Initials(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return "X";
            var parts = fullName.Split(' ');
            return parts.Length > 1 ? $"{parts[0][0]}. {parts[parts.Length - 1]}" : fullName;
        }
    }
}
