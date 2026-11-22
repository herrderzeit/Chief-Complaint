using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ChiefComplaint.Board;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.Intake;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>
    /// Pure-logic tests for the intake check: <see cref="IntakeRulesSO.FaultChance"/>, the seedable
    /// <see cref="IntakeFormGenerator"/> and <see cref="IntakeForm.CoverPays"/>. Every rule object is created at
    /// runtime with <c>ScriptableObject.CreateInstance</c>; every random roll uses a seeded <see cref="System.Random"/>.
    /// </summary>
    [Category("Intake")]
    public class IntakeGeneratorTests
    {
        private readonly List<Object> created = new List<Object>();
        private IntakeRulesSO rules;

        [SetUp]
        public void Setup()
        {
            rules = ScriptableObject.CreateInstance<IntakeRulesSO>();
            created.Add(rules);
        }

        [TearDown]
        public void Teardown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private PatientCardSO Patient(EscalationType type = EscalationType.WalkIn, string name = "Jane Doe",
                                      int age = 40, string complaint = "Chest Pain")
        {
            var p = ScriptableObject.CreateInstance<PatientCardSO>();
            p.patientName = name;
            p.age = age;
            p.chiefComplaint = complaint;
            p.escalationPhase = type;
            created.Add(p);
            return p;
        }

        /// <summary>The fields of a form that differ from the patient's chart (the signature counts if it is missing).</summary>
        private static List<DocumentFault> Differences(IntakeForm form, PatientCardSO chart)
        {
            var diffs = new List<DocumentFault>();
            if (form.name != chart.patientName) diffs.Add(DocumentFault.NameMismatch);
            if (form.statedAge != chart.age) diffs.Add(DocumentFault.AgeMismatch);
            if (form.statedComplaint != chart.chiefComplaint) diffs.Add(DocumentFault.ComplaintMismatch);
            if (!form.signed || string.IsNullOrEmpty(form.signature)) diffs.Add(DocumentFault.MissingSignature);
            return diffs;
        }

        // ------------------------------------------------------------------ Decided tuning

        [Test]
        public void DefaultRules_PinTheDecidedTuning()
        {
            Assert.AreEqual(0.20f, rules.faultChanceStart, 1e-5f, "Decided: 20% fault chance on Shift 1.");
            Assert.AreEqual(0.01f, rules.faultChancePerShift, 1e-5f, "Decided: +1% per shift.");
            Assert.AreEqual(0.30f, rules.faultChanceCap, 1e-5f, "Decided: capped at 30%.");
            Assert.AreEqual(2, rules.genuineReferralPenalty, "Decided: referring a genuine Walk-In costs 2 Reputation.");
            Assert.AreEqual(1, rules.redTapePerFaultyAdmission, "Decided: +1 Red Tape per faulty admission.");
            Assert.AreEqual(80, rules.coverValidWeight, "Decided cover mix: 80% Valid.");
            Assert.AreEqual(10, rules.coverExpiredWeight, "Decided cover mix: 10% Expired.");
            Assert.AreEqual(10, rules.coverNoneWeight, "Decided cover mix: 10% None.");
        }

        // ------------------------------------------------------------------ 1. Fault chance

        [TestCase(0, 0.20f, Description = "Shift 0 never goes below the Shift 1 value")]
        [TestCase(1, 0.20f, Description = "Shift 1 starts at 20%")]
        [TestCase(2, 0.21f, Description = "Each shift adds 1%")]
        [TestCase(6, 0.25f, Description = "Shift 6 is 25%")]
        [TestCase(11, 0.30f, Description = "Shift 11 reaches the cap")]
        [TestCase(12, 0.30f, Description = "One past the cap stays capped")]
        [TestCase(1000, 0.30f, Description = "Very long runs stay capped")]
        public void FaultChance_RisesOnePercentPerShiftAndCaps(int shift, float expected)
        {
            Assert.AreEqual(expected, rules.FaultChance(shift), 1e-5f, $"FaultChance({shift})");
        }

        // ------------------------------------------------------------------ 2 and 3. One visible fault at most

        [TestCase("Jane Doe", 40, "Chest Pain")]
        [TestCase("Margaret Okonkwo", 72, "Shortness of Breath")]
        [TestCase("Li Wu", 19, "Abdominal Pain")]
        [TestCase("Bob", 46, "Headache", Description = "Short name: NameMismatch is not available")]
        [TestCase("Anna Lee", 0, "Fever", Description = "Age 0: an age fault must still differ")]
        public void WalkInForm_HasAtMostOneDifference_AndFaultNamesIt(string name, int age, string complaint)
        {
            PatientCardSO chart = Patient(EscalationType.WalkIn, name, age, complaint);
            rules.faultChanceStart = 1f; // force a fault roll on every form so each fault type is exercised
            rules.faultChanceCap = 1f;

            var seen = new HashSet<DocumentFault>();
            for (int seed = 0; seed < 1000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 3, rules, new System.Random(seed));
                List<DocumentFault> diffs = Differences(form, chart);

                Assert.LessOrEqual(diffs.Count, 1, $"Seed {seed}: more than one field differs ({string.Join(", ", diffs)}).");
                if (form.fault == DocumentFault.None)
                    Assert.IsEmpty(diffs, $"Seed {seed}: no fault, yet {string.Join(", ", diffs)} differs from the chart.");
                else
                    CollectionAssert.AreEqual(new[] { form.fault }, diffs, $"Seed {seed}: fault {form.fault} is not the field that differs.");
                seen.Add(form.fault);
            }

            Assert.IsFalse(seen.Contains(DocumentFault.None), "With a 100% fault chance every Walk-In form should carry a fault.");
            if (name.Length < 4)
                Assert.IsFalse(seen.Contains(DocumentFault.NameMismatch), "Names under four letters should never be misspelt.");
            else
                Assert.IsTrue(seen.Contains(DocumentFault.NameMismatch), "NameMismatch never came up in 1000 seeds.");
            Assert.IsTrue(seen.Contains(DocumentFault.AgeMismatch), "AgeMismatch never came up in 1000 seeds.");
            Assert.IsTrue(seen.Contains(DocumentFault.ComplaintMismatch), "ComplaintMismatch never came up in 1000 seeds.");
            Assert.IsTrue(seen.Contains(DocumentFault.MissingSignature), "MissingSignature never came up in 1000 seeds.");
        }

        [Test]
        public void GenuineForm_MatchesTheChartAndIsSigned()
        {
            PatientCardSO chart = Patient();
            rules.faultChanceStart = 0f;
            rules.faultChancePerShift = 0f;

            IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(42));

            Assert.AreEqual(DocumentFault.None, form.fault);
            Assert.AreEqual("Jane Doe", form.name);
            Assert.AreEqual(40, form.statedAge);
            Assert.AreEqual("Chest Pain", form.statedComplaint);
            Assert.IsTrue(form.signed);
            Assert.AreEqual("J. Doe", form.signature, "A genuine signature is the first initial and the surname.");
            Assert.IsFalse(form.processed);
            Assert.IsFalse(form.admittedWithFault);
        }

        [TestCase("Jane Doe")]
        [TestCase("Margaret Okonkwo")]
        [TestCase("Wei Zhang")]
        [TestCase("Aaaa", Description = "No swappable pair: falls back to changing the last letter")]
        public void NameMismatch_IsASmallButVisibleMisspelling(string name)
        {
            PatientCardSO chart = Patient(name: name);
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            int checkedCount = 0;

            for (int seed = 0; seed < 2000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.NameMismatch) continue;
                checkedCount++;

                Assert.AreNotEqual(name, form.name, $"Seed {seed}: the misspelt name must differ.");
                Assert.AreEqual(name.Length, form.name.Length, $"Seed {seed}: '{form.name}' should keep the length of '{name}'.");

                var diffAt = Enumerable.Range(0, name.Length).Where(i => name[i] != form.name[i]).ToList();
                bool adjacentSwap = diffAt.Count == 2 && diffAt[1] == diffAt[0] + 1
                                    && name[diffAt[0]] == form.name[diffAt[1]] && name[diffAt[1]] == form.name[diffAt[0]];
                bool lastLetterChanged = diffAt.Count == 1 && diffAt[0] == name.Length - 1;
                Assert.IsTrue(adjacentSwap || lastLetterChanged,
                    $"Seed {seed}: '{form.name}' should be '{name}' with two adjacent letters swapped (or the last letter changed).");
                Assert.IsFalse(form.name.Contains("  ") || form.name.StartsWith(" ") || form.name.EndsWith(" "),
                    $"Seed {seed}: the misspelling moved a space ('{form.name}').");
                Assert.AreEqual(name[0], form.name[0], $"Seed {seed}: '{form.name}' moved the name's first letter.");

                // With a surname of four or more letters, the swap stays inside the surname and leaves its first letter.
                int surnameStart = name.LastIndexOf(' ') + 1;
                if (surnameStart > 0 && name.Length - surnameStart >= 4)
                    Assert.IsTrue(diffAt.All(i => i > surnameStart),
                        $"Seed {seed}: '{form.name}' changed a letter outside the surname, or the surname's first letter.");
            }

            Assert.Greater(checkedCount, 0, "No NameMismatch was generated; the test proved nothing.");
        }

        // The rule (lead, 2026-11-21): the misspelling never moves a word's first letter, so every capital stays first.
        // Surnames under four letters fall back to swapping across the whole name, so they are the cases most at risk
        // (e.g. "Jane Doe" once became "Jane oDe"; fixed 2026-11-21).
        [TestCase("Margaret Okonkwo")]
        [TestCase("Jennifer Martinez")]
        [TestCase("Jane Doe", Description = "Three-letter surname: whole-name fallback")]
        [TestCase("Li Wu", Description = "Two-letter surname: whole-name fallback")]
        public void NameMismatch_NeverMovesTheFirstLetterOfAnyWord(string name)
        {
            PatientCardSO chart = Patient(name: name);
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            var wordStarts = Enumerable.Range(0, name.Length).Where(i => i == 0 || name[i - 1] == ' ').ToList();
            int checkedCount = 0;

            for (int seed = 0; seed < 2000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.NameMismatch) continue;
                checkedCount++;
                foreach (int i in wordStarts)
                    Assert.AreEqual(name[i], form.name[i],
                        $"Seed {seed}: '{name}' was misspelt as '{form.name}', moving the first letter of a word.");
            }

            Assert.Greater(checkedCount, 0, "No NameMismatch was generated; the test proved nothing.");
        }

        [TestCase(1, Description = "Youngest: can only go up")]
        [TestCase(16)]
        [TestCase(30)]
        [TestCase(45)]
        [TestCase(46)]
        [TestCase(50, Description = "Both directions possible")]
        [TestCase(65)]
        [TestCase(80)]
        [TestCase(95, Description = "Oldest: can only go down")]
        public void AgeMismatch_IsFifteenToThirtyYearsOff_AndStaysBetween16And95(int age)
        {
            PatientCardSO chart = Patient(age: age);
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            int checkedCount = 0;

            for (int seed = 0; seed < 1000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.AgeMismatch) continue;
                checkedCount++;

                int gap = Math.Abs(form.statedAge - age);
                Assert.That(gap, Is.InRange(15, 30), $"Seed {seed}: stated {form.statedAge} vs chart {age}.");
                Assert.That(form.statedAge, Is.InRange(16, 95), $"Seed {seed}: stated age {form.statedAge} (chart {age}) is implausible.");
            }

            Assert.Greater(checkedCount, 0, "No AgeMismatch was generated; the test proved nothing.");
        }

        [TestCase(50)]
        [TestCase(60)]
        public void AgeMismatch_DirectionGivesNothingAway(int age)
        {
            PatientCardSO chart = Patient(age: age);
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            int older = 0, younger = 0;

            for (int seed = 0; seed < 2000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.AgeMismatch) continue;
                if (form.statedAge > age) older++; else younger++;
            }

            int total = older + younger;
            Assert.Greater(total, 100, "Too few AgeMismatch forms to judge the direction.");
            Assert.AreEqual(0.5f, older / (float)total, 0.12f,
                $"Age {age} can go either way, so older and younger should be roughly even ({older} older, {younger} younger).");
        }

        [Test]
        public void MissingSignature_IsUnsignedWithAnEmptySignature()
        {
            PatientCardSO chart = Patient();
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            int checkedCount = 0;

            for (int seed = 0; seed < 500; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.MissingSignature) continue;
                checkedCount++;
                Assert.IsFalse(form.signed, $"Seed {seed}");
                Assert.IsEmpty(form.signature, $"Seed {seed}");
            }

            Assert.Greater(checkedCount, 0);
        }

        // ------------------------------------------------------------------ 4. No faults on emergencies

        [TestCase(EscalationType.Ambulance)]
        [TestCase(EscalationType.TraumaFlight)]
        public void Emergencies_NeverCarryADocumentFault(EscalationType type)
        {
            PatientCardSO chart = Patient(type);
            rules.faultChanceStart = 1f; // even at a 100% fault chance
            rules.faultChanceCap = 1f;

            for (int seed = 0; seed < 1000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 20, rules, new System.Random(seed));
                Assert.AreEqual(DocumentFault.None, form.fault, $"Seed {seed}: a {type} patient got a document fault.");
                Assert.IsEmpty(Differences(form, chart), $"Seed {seed}: a {type} patient's documents differ from the chart.");
            }
        }

        // ------------------------------------------------------------------ 5. Rates

        [TestCase(1)]
        [TestCase(6)]
        [TestCase(30)]
        public void FaultRate_OverManySeeds_IsCloseToFaultChance(int shift)
        {
            PatientCardSO chart = Patient();
            const int samples = 5000;
            var seeds = new System.Random(2026);
            int faulty = 0;

            for (int i = 0; i < samples; i++)
                if (IntakeFormGenerator.Generate(chart, shift, rules, new System.Random(seeds.Next())).HasDocumentFault) faulty++;

            float rate = faulty / (float)samples;
            // Standard error is about 0.006 at these rates; 0.03 is about five of them.
            Assert.AreEqual(rules.FaultChance(shift), rate, 0.03f, $"Observed fault rate at Shift {shift}: {faulty}/{samples}.");
        }

        [Test]
        public void CoverMix_OverManySeeds_FollowsTheWeights()
        {
            PatientCardSO chart = Patient(EscalationType.Ambulance); // cover is rolled for every arrival type
            const int samples = 5000;
            var seeds = new System.Random(77);
            int valid = 0, expired = 0, none = 0;

            for (int i = 0; i < samples; i++)
            {
                switch (IntakeFormGenerator.Generate(chart, 4, rules, new System.Random(seeds.Next())).cover)
                {
                    case HealthCover.Valid: valid++; break;
                    case HealthCover.Expired: expired++; break;
                    case HealthCover.None: none++; break;
                }
            }

            Assert.AreEqual(0.80f, valid / (float)samples, 0.03f, $"Valid cover: {valid}/{samples}.");
            Assert.AreEqual(0.10f, expired / (float)samples, 0.02f, $"Expired cover: {expired}/{samples}.");
            Assert.AreEqual(0.10f, none / (float)samples, 0.02f, $"No cover: {none}/{samples}.");
        }

        [Test]
        public void CoverMix_AllWeightsZero_FallsBackToValid()
        {
            PatientCardSO chart = Patient();
            rules.coverValidWeight = rules.coverExpiredWeight = rules.coverNoneWeight = 0;

            for (int seed = 0; seed < 200; seed++)
                Assert.AreEqual(HealthCover.Valid, IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed)).cover);
        }

        // ------------------------------------------------------------------ 6. Cover

        [TestCase(5, 4, true, Description = "Before the last valid shift")]
        [TestCase(5, 5, true, Description = "On the last valid shift (inclusive)")]
        [TestCase(5, 6, false, Description = "The shift after: lapsed")]
        public void CoverPays_Valid_PaysUpToAndIncludingTheLastValidShift(int validUntil, int shift, bool expected)
        {
            var form = new IntakeForm { cover = HealthCover.Valid, coverValidUntilShift = validUntil };
            Assert.AreEqual(expected, form.CoverPays(shift), $"Valid until {validUntil}, discharged on Shift {shift}.");
        }

        [TestCase(HealthCover.Expired)]
        [TestCase(HealthCover.None)]
        public void CoverPays_ExpiredOrNone_NeverPays(HealthCover cover)
        {
            var form = new IntakeForm { cover = cover, coverValidUntilShift = 99 };
            for (int shift = 0; shift <= 20; shift++)
                Assert.IsFalse(form.CoverPays(shift), $"{cover} cover paid on Shift {shift}.");
        }

        [Test]
        public void GeneratedCover_ValidPaysOnTheShiftItWasIssued_ExpiredNeverDoes()
        {
            PatientCardSO chart = Patient();
            const int shift = 7;
            for (int seed = 0; seed < 1000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, shift, rules, new System.Random(seed));
                if (form.cover == HealthCover.Valid)
                {
                    Assert.IsTrue(form.CoverPays(shift), $"Seed {seed}: Valid cover issued on Shift {shift} does not pay.");
                    Assert.IsTrue(form.CoverPays(shift + 2), $"Seed {seed}: Valid cover should last at least two more shifts.");
                }
                else
                {
                    Assert.IsFalse(form.CoverPays(shift), $"Seed {seed}: {form.cover} cover paid.");
                }
                if (form.cover == HealthCover.Expired)
                    Assert.Less(form.coverValidUntilShift, shift, $"Seed {seed}: an Expired card should have lapsed before Shift {shift}.");
            }
        }

        // ------------------------------------------------------------------ 7. Complaint mismatch

        [Test]
        public void ComplaintMismatch_NeverUsesTheRealComplaint()
        {
            PatientCardSO chart = Patient(complaint: "Earache");
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            rules.decoyComplaints = new List<string> { "Earache", "Rash", "", null, "Sore Throat" };
            int checkedCount = 0;

            for (int seed = 0; seed < 2000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                if (form.fault != DocumentFault.ComplaintMismatch) continue;
                checkedCount++;
                Assert.AreNotEqual("Earache", form.statedComplaint, $"Seed {seed}: the decoy is the real complaint.");
                Assert.IsFalse(string.IsNullOrEmpty(form.statedComplaint), $"Seed {seed}: an empty decoy was used.");
                CollectionAssert.Contains(rules.decoyComplaints, form.statedComplaint, $"Seed {seed}: the decoy is not from the list.");
            }

            Assert.Greater(checkedCount, 0, "No ComplaintMismatch was generated; the test proved nothing.");
        }

        private static IEnumerable<TestCaseData> UnusableDecoyLists()
        {
            yield return new TestCaseData(null).SetName("ComplaintMismatch_NullDecoyList_IsNeverChosen");
            yield return new TestCaseData(new List<string>()).SetName("ComplaintMismatch_EmptyDecoyList_IsNeverChosen");
            yield return new TestCaseData(new List<string> { "Chest Pain" }).SetName("ComplaintMismatch_OnlyTheRealComplaint_IsNeverChosen");
            yield return new TestCaseData(new List<string> { "Chest Pain", "", null, "Chest Pain" }).SetName("ComplaintMismatch_OnlyRealOrBlankEntries_IsNeverChosen");
        }

        [TestCaseSource(nameof(UnusableDecoyLists))]
        public void ComplaintMismatch_WithNoUsableDecoy_IsNeverChosen(List<string> decoys)
        {
            PatientCardSO chart = Patient(complaint: "Chest Pain");
            rules.faultChanceStart = 1f;
            rules.faultChanceCap = 1f;
            rules.decoyComplaints = decoys;

            for (int seed = 0; seed < 1000; seed++)
            {
                IntakeForm form = IntakeFormGenerator.Generate(chart, 1, rules, new System.Random(seed));
                Assert.AreNotEqual(DocumentFault.ComplaintMismatch, form.fault, $"Seed {seed}: ComplaintMismatch chosen with no usable decoy.");
                Assert.AreEqual("Chest Pain", form.statedComplaint, $"Seed {seed}");
                Assert.AreNotEqual(DocumentFault.None, form.fault, $"Seed {seed}: another fault should be chosen instead.");
            }
        }

        // ------------------------------------------------------------------ Determinism

        [Test]
        public void Generate_SameSeed_GivesTheSameForm()
        {
            PatientCardSO chart = Patient();
            rules.faultChanceStart = 0.5f;
            rules.faultChanceCap = 0.5f;

            for (int seed = 0; seed < 100; seed++)
            {
                IntakeForm a = IntakeFormGenerator.Generate(chart, 3, rules, new System.Random(seed));
                IntakeForm b = IntakeFormGenerator.Generate(chart, 3, rules, new System.Random(seed));
                Assert.AreEqual(a.fault, b.fault, $"Seed {seed}");
                Assert.AreEqual(a.name, b.name, $"Seed {seed}");
                Assert.AreEqual(a.statedAge, b.statedAge, $"Seed {seed}");
                Assert.AreEqual(a.statedComplaint, b.statedComplaint, $"Seed {seed}");
                Assert.AreEqual(a.cover, b.cover, $"Seed {seed}");
                Assert.AreEqual(a.coverValidUntilShift, b.coverValidUntilShift, $"Seed {seed}");
            }
        }

        // ------------------------------------------------------------------ Real data

        [Test]
        public void Generate_OverEveryProjectPatient_NeverThrowsOrMutatesTheAsset()
        {
            List<PatientCardSO> patients = AssetDatabase.FindAssets("t:PatientCardSO", new[] { "Assets/Data" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<PatientCardSO>)
                .Where(p => p != null)
                .ToList();
            Assume.That(patients, Is.Not.Empty, "No PatientCardSO assets found under Assets/Data.");

            rules.faultChanceStart = 1f; // exercise every fault path on every Walk-In
            rules.faultChanceCap = 1f;

            foreach (PatientCardSO patient in patients)
            {
                string name = patient.patientName;
                int age = patient.age;
                string complaint = patient.chiefComplaint;
                EscalationType type = patient.escalationPhase;

                for (int seed = 0; seed < 200; seed++)
                {
                    IntakeForm form = null;
                    Assert.DoesNotThrow(() => form = IntakeFormGenerator.Generate(patient, 1 + seed % 15, rules, new System.Random(seed)),
                        $"'{patient.name}' (name '{name}'), seed {seed}: Generate threw.");
                    Assert.LessOrEqual(Differences(form, patient).Count, 1, $"'{patient.name}', seed {seed}: more than one difference.");
                    if (form.fault == DocumentFault.AgeMismatch)
                        Assert.That(form.statedAge, Is.InRange(16, 95), $"'{patient.name}' (age {age}), seed {seed}: stated age {form.statedAge}.");
                    if (form.fault == DocumentFault.NameMismatch)
                        for (int i = 0; i < name.Length; i++)
                            if (i == 0 || name[i - 1] == ' ')
                                Assert.AreEqual(name[i], form.name[i], $"'{name}' misspelt as '{form.name}' moved a word's first letter.");
                }

                Assert.AreEqual(name, patient.patientName, $"'{patient.name}': Generate changed the asset's patientName.");
                Assert.AreEqual(age, patient.age, $"'{patient.name}': Generate changed the asset's age.");
                Assert.AreEqual(complaint, patient.chiefComplaint, $"'{patient.name}': Generate changed the asset's chiefComplaint.");
                Assert.AreEqual(type, patient.escalationPhase, $"'{patient.name}': Generate changed the asset's escalation type.");
            }
        }

        // The generator only compares decoys with exact (case-sensitive) equality, so a decoy that matches a real chief
        // complaint in another case or spacing would show the player a "mismatch" that reads the same as the chart.
        [Test]
        public void Decoys_InDefaultsAndProjectAsset_NeverMatchARealChiefComplaint()
        {
            var realComplaints = new HashSet<string>(
                AssetDatabase.FindAssets("t:PatientCardSO", new[] { "Assets/Data" })
                    .Select(g => AssetDatabase.LoadAssetAtPath<PatientCardSO>(AssetDatabase.GUIDToAssetPath(g)))
                    .Where(p => p != null && !string.IsNullOrWhiteSpace(p.chiefComplaint))
                    .Select(p => p.chiefComplaint.Trim()),
                StringComparer.OrdinalIgnoreCase);
            Assume.That(realComplaints, Is.Not.Empty, "No patient chief complaints found under Assets/Data.");

            var sources = new List<(string label, IntakeRulesSO so)> { ("IntakeRulesSO defaults", rules) };
            foreach (string guid in AssetDatabase.FindAssets("t:IntakeRulesSO", new[] { "Assets/Data" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                sources.Add((path, AssetDatabase.LoadAssetAtPath<IntakeRulesSO>(path)));
            }

            foreach (var (label, so) in sources)
            {
                Assert.IsNotEmpty(so.decoyComplaints, $"{label}: no decoy complaints.");
                foreach (string decoy in so.decoyComplaints)
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(decoy), $"{label}: blank decoy complaint.");
                    Assert.IsFalse(realComplaints.Contains(decoy.Trim()), $"{label}: decoy '{decoy}' is also a real chief complaint.");
                }
            }
        }
    }

    /// <summary>
    /// Manager rules for the intake check, run in EditMode without a scene: <see cref="IntakeManager"/> is driven
    /// through the public <see cref="AdmissionGate.NotifyFirstAdmission"/> path, with its lifecycle methods
    /// (<c>OnEnable</c>, <c>Start</c>, <c>OnDisable</c>) invoked by reflection because EditMode does not run them.
    /// Forms are assigned before admission so the manager's unseeded RNG is never used.
    /// </summary>
    [Category("Intake")]
    public class IntakeManagerTests
    {
        private const int StartingReputation = 10;
        private const int ReferralPenalty = 3; // sentinel: proves the rule is read, not hard-coded
        private const int RedTapePerFault = 2; // sentinel

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private DeckManager deck;
        private IntakeManager intake;
        private IntakeRulesSO rules;
        private UnityEngine.Random.State previousRandomState;

        private readonly List<(PatientCardView patient, IntakeForm form, bool admitted)> stamped =
            new List<(PatientCardView, IntakeForm, bool)>();

        [SetUp]
        public void Setup()
        {
            previousRandomState = UnityEngine.Random.state;
            UnityEngine.Random.InitState(4321);
            ClearAdmissionGate();

            gm = NewComponent<GameManager>("IntakeTestsGameManager");
            gm.maxReputation = 0; // the cap is not under test here
            gm.shiftsToWin = 99;
            gm.AddReputation(StartingReputation - gm.CurrentReputation);
            Assert.AreEqual(StartingReputation, gm.CurrentReputation, "Fixture error: starting Reputation not set.");
            Override(gm);

            deck = NewComponent<DeckManager>("IntakeTestsDeckManager");
            deck.redTapePool = new List<ActionCardSO> { RedTapeCard("Intake Red Tape A"), RedTapeCard("Intake Red Tape B") };
            Override(deck);

            // No visuals or pooling: feedback is skipped and referred cards are destroyed outright.
            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<HandView>(null);
            Override<PatientDeckManager>(null);

            rules = ScriptableObject.CreateInstance<IntakeRulesSO>();
            rules.genuineReferralPenalty = ReferralPenalty;
            rules.redTapePerFaultyAdmission = RedTapePerFault;
            created.Add(rules);

            intake = NewComponent<IntakeManager>("IntakeTestsIntakeManager");
            typeof(IntakeManager).GetField("rules", Private).SetValue(intake, rules);
            Override(intake);
            Invoke(intake, "OnEnable"); // subscribes to AdmissionGate
            Invoke(intake, "Start");    // subscribes to GameManager.OnPhaseChanged

            intake.OnIntakeStamped += RecordStamp;
            stamped.Clear();
        }

        [TearDown]
        public void Teardown()
        {
            if (intake != null)
            {
                intake.OnIntakeStamped -= RecordStamp;
                Invoke(intake, "OnDisable");
            }
            ClearAdmissionGate();

            // Restore singletons before destroying ours, so their OnDestroy cannot clear a real instance.
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
            UnityEngine.Random.state = previousRandomState;
        }

        // ------------------------------------------------------------------ Helpers

        private void RecordStamp(PatientCardView p, IntakeForm f, bool admitted) => stamped.Add((p, f, admitted));

        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, Private).Invoke(target, null);

        /// <summary>AdmissionGate's static event is only reset on entering play mode, so clear it to keep tests isolated.</summary>
        private static void ClearAdmissionGate() =>
            typeof(AdmissionGate).GetField(nameof(AdmissionGate.OnFirstAdmission), BindingFlags.NonPublic | BindingFlags.Static)
                ?.SetValue(null, null);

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

        private ActionCardSO RedTapeCard(string name)
        {
            var card = ScriptableObject.CreateInstance<ActionCardSO>();
            card.name = name;
            card.cardName = name;
            card.cardType = ActionCardType.RedTape;
            created.Add(card);
            return card;
        }

        /// <summary>A patient card with a pre-assigned form, so the manager's own (unseeded) generator is not used.</summary>
        private PatientCardView NewPatient(EscalationType type, DocumentFault fault, string name = "Jane Doe")
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = name;
            data.age = 40;
            data.chiefComplaint = "Chest Pain";
            data.escalationPhase = type;
            data.startingStability = 10;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>($"IntakeTestsPatient {name}");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null); // resets intakeForm
            view.intakeForm = new IntakeForm
            {
                name = name, statedAge = 40, statedComplaint = "Chest Pain", signed = true, signature = "J. Doe",
                cover = HealthCover.Valid, coverValidUntilShift = 99, fault = fault
            };
            return view;
        }

        private int RedTapeInDiscard() => deck.discardPile.Count(c => c != null && c.cardType == ActionCardType.RedTape);

        /// <summary>Opens a slip listener that never stamps, so the Walk-In stays pending.</summary>
        private void HoldStampsOpen(List<PatientCardView> opened = null) =>
            intake.OnIntakeOpened += (p, f) => opened?.Add(p);

        // ------------------------------------------------------------------ Walk-Ins wait for a stamp

        [Test]
        public void WalkIn_WithASlipListening_BecomesPendingAndLocksTheBoard()
        {
            var opened = new List<PatientCardView>();
            HoldStampsOpen(opened);
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.None);

            AdmissionGate.NotifyFirstAdmission(patient);

            CollectionAssert.AreEqual(new[] { patient }, opened, "OnIntakeOpened should fire once for the Walk-In.");
            Assert.AreSame(patient, intake.Pending);
            Assert.IsTrue(IntakeManager.IsAwaitingStamp);
            Assert.IsFalse(gm.CanInteract, "The board should be locked while a stamp is pending.");
            Assert.IsEmpty(stamped, "Nothing should be stamped yet.");
            Assert.IsFalse(patient.intakeForm.processed);
        }

        [Test]
        public void EndShift_WhileAStampIsPending_IsBlocked()
        {
            HoldStampsOpen();
            AdmissionGate.NotifyFirstAdmission(NewPatient(EscalationType.WalkIn, DocumentFault.None));

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.Shift, gm.CurrentPhase, "End Shift must wait for the pending stamp.");

            intake.Admit();
            gm.EnterResearchDevelopment();
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase, "Once stamped, the shift can end.");
        }

        // ------------------------------------------------------------------ Refer out

        [Test]
        public void ReferGenuineWalkIn_CostsTheReferralPenalty()
        {
            HoldStampsOpen();
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.None);
            IntakeForm form = patient.intakeForm;
            AdmissionGate.NotifyFirstAdmission(patient);

            intake.Refer();

            Assert.AreEqual(StartingReputation - ReferralPenalty, gm.CurrentReputation,
                $"Referring a genuine Walk-In should cost genuineReferralPenalty ({ReferralPenalty}) Reputation.");
            Assert.IsNull(intake.Pending);
            Assert.IsFalse(IntakeManager.IsAwaitingStamp);
            Assert.IsTrue(form.processed);
            Assert.AreEqual(1, stamped.Count);
            Assert.IsFalse(stamped[0].admitted, "OnIntakeStamped should report a referral as not admitted.");
            Assert.IsTrue(patient == null, "A referred patient leaves the board (destroyed with no BoardView pool).");
        }

        [TestCase(DocumentFault.AgeMismatch)]
        [TestCase(DocumentFault.NameMismatch)]
        [TestCase(DocumentFault.ComplaintMismatch)]
        [TestCase(DocumentFault.MissingSignature)]
        public void ReferFaultyWalkIn_IsFree(DocumentFault fault)
        {
            HoldStampsOpen();
            PatientCardView patient = NewPatient(EscalationType.WalkIn, fault);
            IntakeForm form = patient.intakeForm;
            AdmissionGate.NotifyFirstAdmission(patient);

            intake.Refer();

            Assert.AreEqual(StartingReputation, gm.CurrentReputation, $"Referring a Walk-In with {fault} should be free.");
            Assert.IsFalse(form.admittedWithFault, "A referred patient was not admitted.");
            Assert.IsTrue(patient == null, "A referred patient leaves the board.");

            gm.EnterResearchDevelopment();
            Assert.AreEqual(0, RedTapeInDiscard(), "A faulty patient who was referred out must not add Red Tape.");
        }

        // ------------------------------------------------------------------ Admit

        [Test]
        public void AdmitFaultyWalkIn_SetsAdmittedWithFault()
        {
            HoldStampsOpen();
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.AgeMismatch);
            AdmissionGate.NotifyFirstAdmission(patient);

            intake.Admit();

            Assert.IsTrue(patient.intakeForm.admittedWithFault);
            Assert.IsTrue(patient.intakeForm.processed);
            Assert.AreEqual(StartingReputation, gm.CurrentReputation, "Admitting costs no Reputation at the stamp.");
            Assert.IsNull(intake.Pending);
            Assert.AreEqual(1, stamped.Count);
            Assert.IsTrue(stamped[0].admitted);
            Assert.IsTrue(patient != null, "An admitted patient stays in their bed.");
        }

        [Test]
        public void AdmitGenuineWalkIn_DoesNotSetAdmittedWithFault()
        {
            HoldStampsOpen();
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.None);
            AdmissionGate.NotifyFirstAdmission(patient);

            intake.Admit();

            Assert.IsFalse(patient.intakeForm.admittedWithFault);
            Assert.IsTrue(patient.intakeForm.processed);
        }

        [Test]
        public void ProcessedForm_IsNeverCheckedAgain()
        {
            var opened = new List<PatientCardView>();
            HoldStampsOpen(opened);
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.None);
            AdmissionGate.NotifyFirstAdmission(patient);
            intake.Admit();

            AdmissionGate.NotifyFirstAdmission(patient); // e.g. a later move back into a bed

            Assert.AreEqual(1, opened.Count, "A stamped form must not open the slip again.");
            Assert.IsNull(intake.Pending);
        }

        [Test]
        public void StampsWithNothingPending_DoNothing()
        {
            intake.Admit();
            intake.Refer();

            Assert.AreEqual(StartingReputation, gm.CurrentReputation);
            Assert.IsEmpty(stamped);
        }

        // ------------------------------------------------------------------ End Shift audit

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void EnterResearchDevelopment_AddsRedTapePerFaultyAdmission(int faultyAdmissions)
        {
            HoldStampsOpen();
            for (int i = 0; i < faultyAdmissions; i++)
            {
                AdmissionGate.NotifyFirstAdmission(NewPatient(EscalationType.WalkIn, DocumentFault.MissingSignature, $"Faulty {i}"));
                intake.Admit();
            }
            // A genuine admission alongside must not count.
            AdmissionGate.NotifyFirstAdmission(NewPatient(EscalationType.WalkIn, DocumentFault.None, "Genuine"));
            intake.Admit();

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
            Assert.AreEqual(faultyAdmissions * RedTapePerFault, RedTapeInDiscard(),
                $"{faultyAdmissions} faulty admission(s) x redTapePerFaultyAdmission ({RedTapePerFault}).");
        }

        [Test]
        public void AuditCount_ResetsEachShift()
        {
            HoldStampsOpen();
            AdmissionGate.NotifyFirstAdmission(NewPatient(EscalationType.WalkIn, DocumentFault.AgeMismatch));
            intake.Admit();
            gm.EnterResearchDevelopment();
            Assert.AreEqual(RedTapePerFault, RedTapeInDiscard(), "Fixture: the first audit should add Red Tape.");

            gm.StartNewShift();
            int redTapeBefore = RedTapeInDiscard() + deck.drawPile.Count(c => c.cardType == ActionCardType.RedTape)
                                + deck.handData.Count(c => c.cardType == ActionCardType.RedTape);
            gm.EnterResearchDevelopment();
            int redTapeAfter = RedTapeInDiscard() + deck.drawPile.Count(c => c.cardType == ActionCardType.RedTape)
                               + deck.handData.Count(c => c.cardType == ActionCardType.RedTape);

            Assert.AreEqual(redTapeBefore, redTapeAfter, "A shift with no faulty admissions must not add Red Tape again.");
        }

        // ------------------------------------------------------------------ Emergencies

        [TestCase(EscalationType.Ambulance, DocumentFault.None)]
        [TestCase(EscalationType.TraumaFlight, DocumentFault.None)]
        [TestCase(EscalationType.Ambulance, DocumentFault.AgeMismatch, Description = "Even a hand-made faulty form is waved through")]
        public void Emergencies_NeverBecomePending_AndAreAdmittedWithoutASlip(EscalationType type, DocumentFault fault)
        {
            var opened = new List<PatientCardView>();
            HoldStampsOpen(opened); // a slip is listening, so a Walk-In would stay pending
            PatientCardView patient = NewPatient(type, fault);

            AdmissionGate.NotifyFirstAdmission(patient);

            Assert.IsEmpty(opened, $"A {type} patient must not open the intake slip.");
            Assert.IsNull(intake.Pending, $"A {type} patient must never be pending.");
            Assert.IsFalse(IntakeManager.IsAwaitingStamp);
            Assert.IsTrue(patient.intakeForm.processed);
            Assert.IsFalse(patient.intakeForm.admittedWithFault, "Duty-of-care admissions are never counted as faulty.");
            Assert.AreEqual(1, stamped.Count);
            Assert.AreSame(patient, stamped[0].patient);
            Assert.IsTrue(stamped[0].admitted, "Emergencies are reported as admitted.");

            gm.EnterResearchDevelopment();
            Assert.AreEqual(0, RedTapeInDiscard(), "Emergencies never add audit Red Tape.");
        }

        // ------------------------------------------------------------------ No slip in the scene

        [Test]
        public void NoSlipListening_WalkInIsAutoAdmitted()
        {
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.None);

            AdmissionGate.NotifyFirstAdmission(patient);

            Assert.IsNull(intake.Pending, "With no OnIntakeOpened subscriber the board must never lock.");
            Assert.IsFalse(IntakeManager.IsAwaitingStamp);
            Assert.IsTrue(patient.intakeForm.processed);
            Assert.AreEqual(1, stamped.Count);
            Assert.IsTrue(stamped[0].admitted);
            Assert.AreEqual(StartingReputation, gm.CurrentReputation);
        }

        // Decided by the lead: with no slip the player never sees the documents, so a faulty Walk-In is waved through
        // like an emergency and is never penalised at the audit.
        [Test]
        public void NoSlipListening_FaultyWalkIn_IsWavedThroughWithNoPenalty()
        {
            PatientCardView patient = NewPatient(EscalationType.WalkIn, DocumentFault.NameMismatch);
            IntakeForm form = patient.intakeForm;

            AdmissionGate.NotifyFirstAdmission(patient);

            Assert.IsNull(intake.Pending, "With no slip the board must never lock.");
            Assert.IsFalse(IntakeManager.IsAwaitingStamp);
            Assert.IsTrue(form.processed, "The form should be settled.");
            Assert.IsFalse(form.admittedWithFault, "A check the player could not see must not count as a faulty admission.");
            Assert.AreEqual(1, stamped.Count, "OnIntakeStamped should fire once.");
            Assert.AreSame(patient, stamped[0].patient);
            Assert.AreSame(form, stamped[0].form);
            Assert.IsTrue(stamped[0].admitted);
            Assert.AreEqual(StartingReputation, gm.CurrentReputation);

            gm.EnterResearchDevelopment();
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
            Assert.AreEqual(0, RedTapeInDiscard(), "No Red Tape for a Walk-In waved through without a slip.");
        }

        // ------------------------------------------------------------------ Edge cases

        // Pins current behaviour: a second first-admission while one stamp is pending is ignored outright. The lead
        // confirmed this cannot happen in play, because the board is locked until the stamp.
        [Test]
        public void SecondAdmissionWhilePending_IsIgnored()
        {
            var opened = new List<PatientCardView>();
            HoldStampsOpen(opened);
            PatientCardView first = NewPatient(EscalationType.WalkIn, DocumentFault.None, "First Patient");
            PatientCardView second = NewPatient(EscalationType.WalkIn, DocumentFault.None, "Second Patient");

            AdmissionGate.NotifyFirstAdmission(first);
            AdmissionGate.NotifyFirstAdmission(second);

            Assert.AreSame(first, intake.Pending);
            CollectionAssert.AreEqual(new[] { first }, opened);
            Assert.IsFalse(second.intakeForm.processed, "The second patient was dropped, not stamped.");
        }

        [Test]
        public void GameOver_ClearsThePendingStamp()
        {
            HoldStampsOpen();
            AdmissionGate.NotifyFirstAdmission(NewPatient(EscalationType.WalkIn, DocumentFault.None));
            Assume.That(IntakeManager.IsAwaitingStamp);

            gm.TriggerGameOver();

            Assert.IsNull(intake.Pending, "Game over should release the board lock.");
            Assert.IsFalse(IntakeManager.IsAwaitingStamp);
        }

        [Test]
        public void ManagerWithoutAForm_GeneratesOneOnFirstAdmission()
        {
            PatientCardView patient = NewPatient(EscalationType.Ambulance, DocumentFault.None);
            patient.intakeForm = null;

            AdmissionGate.NotifyFirstAdmission(patient);

            Assert.IsNotNull(patient.intakeForm, "The manager should generate documents for a patient without any.");
            Assert.AreEqual(DocumentFault.None, patient.intakeForm.fault, "An emergency's generated form never carries a fault.");
            Assert.IsTrue(patient.intakeForm.processed);
        }
    }

    /// <summary>
    /// Health cover at discharge (<see cref="PatientCardView.ResolveSurgery"/>): expired or missing cover means the
    /// claim is rejected, so the cure pays Reputation but no Funding.
    /// </summary>
    [Category("Intake")]
    public class IntakeDischargeFundingTests
    {
        private const int WalkInFunding = 5;
        private const int ReputationReward = 1;

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;

        [SetUp]
        public void Setup()
        {
            gm = NewComponent<GameManager>("CoverTestsGameManager");
            gm.maxReputation = 0;
            gm.walkInFundingReward = WalkInFunding;
            Override(gm);
            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<PatientDeckManager>(null);
        }

        [TearDown]
        public void Teardown()
        {
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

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

        /// <summary>Discharges a fully treated Walk-In with a neutral stability (no bonus or penalty modifier).</summary>
        private void Discharge(IntakeForm form)
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = "Cover Test Patient";
            data.escalationPhase = EscalationType.WalkIn;
            data.reputationReward = ReputationReward;
            data.startingStability = 10;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>("CoverTestsPatient");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null);
            view.intakeForm = form;
            view.maxStability = 10;
            view.currentStability = 4; // under half and above "barely stable": modifier 0
            view.isInSurgery = true;

            view.ResolveSurgery();
        }

        private static IEnumerable<TestCaseData> CoverCases()
        {
            // Offsets are relative to the current shift.
            yield return new TestCaseData(HealthCover.Valid, 3, true).SetName("Discharge_ValidCover_PaysFunding");
            yield return new TestCaseData(HealthCover.Valid, 0, true).SetName("Discharge_ValidCoverOnItsLastShift_PaysFunding");
            yield return new TestCaseData(HealthCover.Valid, -1, false).SetName("Discharge_ValidCoverLapsedLastShift_PaysNoFunding");
            yield return new TestCaseData(HealthCover.Expired, 5, false).SetName("Discharge_ExpiredCover_PaysNoFunding");
            yield return new TestCaseData(HealthCover.None, 5, false).SetName("Discharge_NoCover_PaysNoFunding");
        }

        [TestCaseSource(nameof(CoverCases))]
        public void Discharge_FundingFollowsCover_ReputationAlwaysPaid(HealthCover cover, int validOffset, bool pays)
        {
            int fundingBefore = gm.CurrentFunding;
            int reputationBefore = gm.CurrentReputation;
            var form = new IntakeForm { cover = cover, coverValidUntilShift = gm.CurrentShift + validOffset };

            Discharge(form);

            Assert.AreEqual(fundingBefore + (pays ? WalkInFunding : 0), gm.CurrentFunding,
                $"{cover} cover valid until Shift {form.coverValidUntilShift}, discharged on Shift {gm.CurrentShift}.");
            int expectedRep = Mathf.Min(ReputationReward, gm.cureReputationCap);
            Assert.AreEqual(reputationBefore + expectedRep, gm.CurrentReputation, "Reputation is paid whatever the cover.");
        }

        [Test]
        public void Discharge_WithNoIntakeForm_PaysFunding()
        {
            int fundingBefore = gm.CurrentFunding;

            Discharge(null);

            Assert.AreEqual(fundingBefore + WalkInFunding, gm.CurrentFunding, "A patient who never had documents (e.g. no intake check) is paid.");
        }
    }

    /// <summary>Checks the MainBoard scene wiring for the intake check.</summary>
    [Category("Intake")]
    public class IntakeSceneTests
    {
        private const string ScenePath = "Assets/Scenes/MainBoard.unity";

        [Test]
        public void MainBoard_HasOneIntakeManagerWithRulesAssigned()
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                var managers = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<IntakeManager>(true)).ToList();
                Assert.AreEqual(1, managers.Count, "MainBoard should contain exactly one IntakeManager.");

                var so = new SerializedObject(managers[0]);
                var rulesAsset = so.FindProperty("rules").objectReferenceValue as IntakeRulesSO;
                Assert.IsNotNull(rulesAsset, "MainBoard's IntakeManager should have an IntakeRules asset assigned.");
                Assert.IsNotEmpty(rulesAsset.decoyComplaints, "The assigned IntakeRules asset should list decoy complaints.");
                Assert.IsFalse(rulesAsset.decoyComplaints.Any(string.IsNullOrWhiteSpace), "The IntakeRules asset has a blank decoy complaint.");
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
