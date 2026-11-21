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
using UnityEngine;
using Object = UnityEngine.Object;

namespace ChiefComplaint.Tests.EditMode
{
    /// <summary>Pure-logic tests for <see cref="ShiftReport"/>: Begin, Add, the totals and HasContent.</summary>
    [Category("ShiftReport")]
    public class ShiftReportLogicTests
    {
        private static DischargeRecord Record(string name, int reputation, int funding,
            DischargeRating rating = DischargeRating.Standard, bool claimRejected = false) =>
            new DischargeRecord(name, "Chest Pain", EscalationType.WalkIn, reputation, funding, rating, claimRejected, 4, 10);

        [Test]
        public void NewReport_IsEmpty()
        {
            var report = new ShiftReport();

            Assert.IsEmpty(report.Discharges);
            Assert.AreEqual(0, report.AuditRedTape);
            Assert.AreEqual(0, report.TotalReputation);
            Assert.AreEqual(0, report.TotalFunding);
            Assert.IsFalse(report.HasContent, "An empty report has nothing to show.");
        }

        [Test]
        public void Add_SumsTheTotals()
        {
            var report = new ShiftReport();
            report.Begin(3);

            report.Add(Record("Alpha", 2, 5));
            report.Add(Record("Bravo", 3, 0, DischargeRating.FastStabilisation, claimRejected: true));
            report.Add(Record("Charlie", 0, 4, DischargeRating.BarelyStable));

            Assert.AreEqual(3, report.Discharges.Count);
            CollectionAssert.AreEqual(new[] { "Alpha", "Bravo", "Charlie" }, report.Discharges.Select(d => d.PatientName),
                "Discharges should keep the order they were added in.");
            Assert.AreEqual(5, report.TotalReputation, "2 + 3 + 0 Reputation.");
            Assert.AreEqual(9, report.TotalFunding, "5 + 0 + 4 Funding.");
            Assert.AreEqual(3, report.Shift);
        }

        [Test]
        public void Begin_ClearsThePreviousShift()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.Add(Record("Alpha", 2, 5));
            report.AuditRedTape = 4;
            Assume.That(report.HasContent);

            report.Begin(2);

            Assert.AreEqual(2, report.Shift, "Begin should record the new shift.");
            Assert.IsEmpty(report.Discharges, "Begin should clear the previous shift's discharges.");
            Assert.AreEqual(0, report.AuditRedTape, "Begin should clear the previous audit.");
            Assert.AreEqual(0, report.TotalReputation);
            Assert.AreEqual(0, report.TotalFunding);
            Assert.IsFalse(report.HasContent);
        }

        [Test]
        public void HasContent_TrueWithADischarge()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.Add(Record("Alpha", 0, 0)); // a discharge that paid nothing is still worth showing

            Assert.IsTrue(report.HasContent);
        }

        [Test]
        public void HasContent_TrueWithAuditRedTapeOnly()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.AuditRedTape = 1;

            Assert.IsTrue(report.HasContent, "Audit Red Tape alone should make the report worth showing.");
            Assert.IsEmpty(report.Discharges);
        }

        [Test]
        public void NewReport_HasNoAuditFindings()
        {
            Assert.IsEmpty(new ShiftReport().AuditFindings);
        }

        [Test]
        public void AddAuditFinding_KeepsTheOrder_AndSumsAuditRedTape()
        {
            var report = new ShiftReport();
            report.Begin(1);

            report.AddAuditFinding(new AuditFinding("Alpha", "the consent form wasn't signed", 2));
            report.AddAuditFinding(new AuditFinding("Bravo", "the name was misspelt as \"Brvao\"", 3));
            report.AddAuditFinding(new AuditFinding("Charlie", "the documents gave age 30, the chart says 40", 1));

            Assert.AreEqual(3, report.AuditFindings.Count);
            CollectionAssert.AreEqual(new[] { "Alpha", "Bravo", "Charlie" }, report.AuditFindings.Select(f => f.PatientName),
                "Findings should keep the order they were added in.");
            CollectionAssert.AreEqual(new[] { 2, 3, 1 }, report.AuditFindings.Select(f => f.RedTape));
            Assert.AreEqual("the name was misspelt as \"Brvao\"", report.AuditFindings[1].Reason);
            Assert.AreEqual(6, report.AuditRedTape, "AuditRedTape should be 2 + 3 + 1.");
            Assert.IsEmpty(report.Discharges, "A finding is not a discharge.");
        }

        [Test]
        public void AddAuditFinding_AddsToAnExistingAuditRedTape()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.AuditRedTape = 4;

            report.AddAuditFinding(new AuditFinding("Alpha", "reason", 2));

            Assert.AreEqual(6, report.AuditRedTape, "AddAuditFinding should add to AuditRedTape, not replace it.");
        }

        [Test]
        public void AddAuditFinding_SetsHasContent()
        {
            var report = new ShiftReport();
            report.Begin(1);
            Assume.That(!report.HasContent);

            report.AddAuditFinding(new AuditFinding("Alpha", "the consent form wasn't signed", 1));

            Assert.IsTrue(report.HasContent, "An audit finding alone should make the report worth showing.");
        }

        [Test]
        public void Begin_ClearsTheAuditFindings()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.AddAuditFinding(new AuditFinding("Alpha", "the consent form wasn't signed", 2));
            report.AddAuditFinding(new AuditFinding("Bravo", "the consent form wasn't signed", 2));
            Assume.That(report.AuditFindings.Count == 2);

            report.Begin(2);

            Assert.IsEmpty(report.AuditFindings, "Begin should clear the previous shift's findings.");
            Assert.AreEqual(0, report.AuditRedTape);
            Assert.IsFalse(report.HasContent);
        }

        // ------------------------------------------------------------------ Referrals

        [Test]
        public void NewReport_HasNoReferrals()
        {
            var report = new ShiftReport();

            Assert.IsEmpty(report.Referrals);
            Assert.AreEqual(0, report.ReferralReputationLost);
        }

        [Test]
        public void AddReferral_KeepsTheOrder_AndSumsReferralReputationLost()
        {
            var report = new ShiftReport();
            report.Begin(1);

            report.AddReferral(new ReferralRecord("Zara Quinn", true, "the consent form wasn't signed", 0));
            report.AddReferral(new ReferralRecord("Aaron Bell", false, "", 2));
            report.AddReferral(new ReferralRecord("Mia Chen", false, "", 3));

            Assert.AreEqual(3, report.Referrals.Count);
            // Names chosen so alphabetical order differs from the order added.
            CollectionAssert.AreEqual(new[] { "Zara Quinn", "Aaron Bell", "Mia Chen" }, report.Referrals.Select(r => r.PatientName),
                "Referrals should keep the order they were added in.");
            CollectionAssert.AreEqual(new[] { true, false, false }, report.Referrals.Select(r => r.FaultCaught));
            CollectionAssert.AreEqual(new[] { 0, 2, 3 }, report.Referrals.Select(r => r.ReputationLost));
            Assert.AreEqual("the consent form wasn't signed", report.Referrals[0].Reason);
            Assert.AreEqual(5, report.ReferralReputationLost, "ReferralReputationLost should be 0 + 2 + 3.");
            Assert.IsEmpty(report.Discharges, "A referral is not a discharge.");
            Assert.IsEmpty(report.AuditFindings, "A referral is not an audit finding.");
            Assert.AreEqual(0, report.AuditRedTape);
        }

        [Test]
        public void HasContent_TrueWithOnlyAFreeReferral()
        {
            var report = new ShiftReport();
            report.Begin(1);
            Assume.That(!report.HasContent);

            // Reputation lost 0, so HasContent must come from the referral itself, not from the loss.
            report.AddReferral(new ReferralRecord("Alpha", true, "the consent form wasn't signed", 0));

            Assert.IsTrue(report.HasContent, "A referral alone should make the report worth showing.");
        }

        [Test]
        public void Begin_ClearsTheReferrals()
        {
            var report = new ShiftReport();
            report.Begin(1);
            report.AddReferral(new ReferralRecord("Alpha", false, "", 2));
            report.AddReferral(new ReferralRecord("Bravo", true, "the consent form wasn't signed", 0));
            Assume.That(report.Referrals.Count == 2 && report.ReferralReputationLost == 2);

            report.Begin(2);

            Assert.IsEmpty(report.Referrals, "Begin should clear the previous shift's referrals.");
            Assert.AreEqual(0, report.ReferralReputationLost, "Begin should reset ReferralReputationLost.");
            Assert.IsFalse(report.HasContent);
        }
    }

    /// <summary>The plain-English reason <see cref="IntakeForm.DescribeFault"/> gives for each document fault.</summary>
    [Category("ShiftReport")]
    public class IntakeFormDescribeFaultTests
    {
        private PatientCardSO chart;

        [SetUp]
        public void Setup()
        {
            chart = ScriptableObject.CreateInstance<PatientCardSO>();
            chart.patientName = "Margaret Holloway";
            chart.age = 84;
            chart.chiefComplaint = "Chest Pain";
        }

        [TearDown]
        public void Teardown()
        {
            if (chart != null) Object.DestroyImmediate(chart);
        }

        private static IntakeForm Form(DocumentFault fault) => new IntakeForm
        {
            name = "Margret Holloway", statedAge = 62, statedComplaint = "Ankle Sprain",
            signed = fault != DocumentFault.MissingSignature, signature = "M. Holloway", fault = fault
        };

        [TestCase(DocumentFault.AgeMismatch, "the documents gave age 62, the chart says 84")]
        [TestCase(DocumentFault.NameMismatch, "the name was misspelt as \"Margret Holloway\"")]
        [TestCase(DocumentFault.ComplaintMismatch, "the referral said Ankle Sprain, the chart says Chest Pain")]
        [TestCase(DocumentFault.MissingSignature, "the consent form wasn't signed")]
        [TestCase(DocumentFault.None, "", Description = "Genuine documents give no reason")]
        public void DescribeFault_GivesTheExactText(DocumentFault fault, string expected)
        {
            Assert.AreEqual(expected, Form(fault).DescribeFault(chart));
        }

        [Test]
        public void DescribeFault_None_IsEmptyNotNull()
        {
            string reason = Form(DocumentFault.None).DescribeFault(chart);
            Assert.IsNotNull(reason);
            Assert.IsEmpty(reason);
        }

        [Test]
        public void DescribeFault_DoesNotChangeTheChart()
        {
            Form(DocumentFault.AgeMismatch).DescribeFault(chart);
            Form(DocumentFault.ComplaintMismatch).DescribeFault(chart);

            Assert.AreEqual(84, chart.age);
            Assert.AreEqual("Chest Pain", chart.chiefComplaint);
            Assert.AreEqual("Margaret Holloway", chart.patientName);
        }
    }

    /// <summary>
    /// The shift report as filled by the real End Shift path: <see cref="GameManager.EnterResearchDevelopment"/> →
    /// <see cref="BoardManager.ResolveSurgeries"/> → <see cref="PatientCardView.ResolveSurgery"/> → discharge →
    /// <see cref="GameManager.RecordDischarge"/>. No BoardView, so discharged cards are destroyed outright.
    /// </summary>
    [Category("ShiftReport")]
    public class ShiftReportEndShiftTests
    {
        // Deliberately different from the GameManager defaults so a hard-coded value or a clamp would show.
        private const int WalkInFunding = 5;
        private const int AmbulanceFunding = 9;
        private const int ReputationCap = 5;
        private const int ReputationReward = 3;
        private const int MaxStability = 10;
        private const int NeutralStability = 4; // under half and above "barely stable": modifier 0

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private BoardManager board;

        private int reportsRaised;
        private ShiftReport receivedReport;
        private int receivedDischarges;
        private int receivedFunding;
        private int receivedReputation;

        [SetUp]
        public void Setup()
        {
            gm = NewComponent<GameManager>("ShiftReportTestsGameManager");
            gm.maxReputation = 0; // no cap: not under test
            gm.shiftsToWin = 99;
            gm.walkInFundingReward = WalkInFunding;
            gm.ambulanceFundingReward = AmbulanceFunding;
            gm.cureReputationCap = ReputationCap;
            Override(gm);

            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<HandView>(null);
            Override<DeckManager>(null);
            Override<PatientDeckManager>(null);
            Override<IntakeManager>(null);

            board = NewComponent<BoardManager>("ShiftReportTestsBoardManager");
            gm.boardManager = board;

            reportsRaised = 0;
            receivedReport = null;
            gm.OnShiftReportReady += HandleReport;
        }

        [TearDown]
        public void Teardown()
        {
            if (gm != null) gm.OnShiftReportReady -= HandleReport;
            // Restore singletons before destroying ours, so their OnDestroy cannot clear a real instance.
            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        // ------------------------------------------------------------------ Helpers

        /// <summary>The report instance is reused, so copy what it held at the moment the event fired.</summary>
        private void HandleReport(ShiftReport report)
        {
            reportsRaised++;
            receivedReport = report;
            receivedDischarges = report.Discharges.Count;
            receivedFunding = report.TotalFunding;
            receivedReputation = report.TotalReputation;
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

        /// <summary>A fully treated patient in surgery on the board, ready to be discharged at End Shift.</summary>
        private PatientCardView AddPatientAwaitingDischarge(string name, int stability, int maxStability = MaxStability,
            EscalationType arrival = EscalationType.WalkIn, IntakeForm form = null)
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = name;
            data.chiefComplaint = "Abdominal Pain";
            data.escalationPhase = arrival;
            data.reputationReward = ReputationReward;
            data.startingStability = maxStability;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>($"ShiftReportTestsPatient {name}");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null); // resets these fields
            view.intakeForm = form;
            view.maxStability = maxStability;
            view.currentStability = stability;
            view.isInSurgery = true;
            Assert.IsTrue(view.isAwaitingDischarge, "Fixture error: the patient should be waiting for discharge.");
            ((List<PatientCardView>)board.ActivePatients).Add(view);
            return view;
        }

        private static IntakeForm Cover(HealthCover cover, int validUntilShift) =>
            new IntakeForm { cover = cover, coverValidUntilShift = validUntilShift };

        private DischargeRecord OnlyDischarge()
        {
            Assert.AreEqual(1, gm.LastShiftReport.Discharges.Count, "Expected exactly one discharge in the report.");
            return gm.LastShiftReport.Discharges[0];
        }

        // ------------------------------------------------------------------ Listing and rewards

        [Test]
        public void EndShift_ListsEachDischargedPatientOnce_WithTheirRewards()
        {
            AddPatientAwaitingDischarge("Walk-In Patient", NeutralStability);
            AddPatientAwaitingDischarge("Ambulance Patient", NeutralStability, arrival: EscalationType.Ambulance);
            int fundingBefore = gm.CurrentFunding;
            int reputationBefore = gm.CurrentReputation;

            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
            Assert.AreEqual(1, report.Shift, "The report should be for the shift that just ended.");
            CollectionAssert.AreEquivalent(new[] { "Walk-In Patient", "Ambulance Patient" },
                report.Discharges.Select(d => d.PatientName), "Each discharged patient should be listed exactly once.");

            DischargeRecord walkIn = report.Discharges.Single(d => d.PatientName == "Walk-In Patient");
            DischargeRecord ambulance = report.Discharges.Single(d => d.PatientName == "Ambulance Patient");
            Assert.AreEqual(EscalationType.WalkIn, walkIn.Arrival);
            Assert.AreEqual(EscalationType.Ambulance, ambulance.Arrival);
            Assert.AreEqual("Abdominal Pain", walkIn.ChiefComplaint);
            Assert.AreEqual(ReputationReward, walkIn.ReputationGained);
            Assert.AreEqual(ReputationReward, ambulance.ReputationGained);
            Assert.AreEqual(WalkInFunding, walkIn.FundingGained, "A Walk-In cure pays walkInFundingReward.");
            Assert.AreEqual(AmbulanceFunding, ambulance.FundingGained, "An Ambulance cure pays ambulanceFundingReward.");

            Assert.AreEqual(2 * ReputationReward, report.TotalReputation);
            Assert.AreEqual(WalkInFunding + AmbulanceFunding, report.TotalFunding);
            Assert.AreEqual(fundingBefore + report.TotalFunding, gm.CurrentFunding, "The report should match the Funding paid.");
            Assert.AreEqual(reputationBefore + report.TotalReputation, gm.CurrentReputation, "The report should match the Reputation paid.");
        }

        [Test]
        public void EndShift_ReputationRewardAboveTheCap_IsReportedCapped()
        {
            gm.cureReputationCap = 2;
            AddPatientAwaitingDischarge("Capped Patient", NeutralStability);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(2, OnlyDischarge().ReputationGained, "The report should show the capped Reputation actually paid.");
        }

        [Test]
        public void EndShift_PatientStillWithSymptoms_IsNotListed()
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = "Untreated Patient";
            data.triggers = new List<PatientTrigger>();
            data.startingStability = MaxStability;
            created.Add(data);
            var symptom = ScriptableObject.CreateInstance<SymptomCardSO>();
            created.Add(symptom);
            PatientCardView view = NewComponent<PatientCardView>("ShiftReportTestsUntreated");
            view.InitialiseCard(data, new List<SymptomCardSO> { symptom }, new List<SymptomTier> { SymptomTier.Tier1 }, null);
            view.isInSurgery = true;
            Assume.That(!view.isAwaitingDischarge, "Fixture: a patient with symptoms left is not awaiting discharge.");
            ((List<PatientCardView>)board.ActivePatients).Add(view);

            gm.EnterResearchDevelopment();

            Assert.IsEmpty(gm.LastShiftReport.Discharges, "A patient returned to the ward was not discharged.");
            Assert.IsFalse(gm.LastShiftReport.HasContent);
        }

        // ------------------------------------------------------------------ Rating

        [TestCase(10, 10, DischargeRating.FastStabilisation, 1)]
        [TestCase(5, 10, DischargeRating.FastStabilisation, 1, Description = "Exactly half counts as fast")]
        [TestCase(4, 10, DischargeRating.Standard, 0)]
        [TestCase(3, 10, DischargeRating.Standard, 0)]
        [TestCase(2, 10, DischargeRating.BarelyStable, -1, Description = "BarelyStableThreshold is inclusive")]
        [TestCase(1, 10, DischargeRating.BarelyStable, -1)]
        [TestCase(5, 9, DischargeRating.FastStabilisation, 1, Description = "Odd max: half is 4.5")]
        [TestCase(4, 9, DischargeRating.Standard, 0)]
        public void EndShift_RatingMatchesStability(int stability, int maxStability, DischargeRating expected, int modifier)
        {
            AddPatientAwaitingDischarge("Rated Patient", stability, maxStability);

            gm.EnterResearchDevelopment();

            DischargeRecord record = OnlyDischarge();
            Assert.AreEqual(expected, record.Rating, $"Stability {stability}/{maxStability}.");
            Assert.AreEqual(ReputationReward + modifier, record.ReputationGained, $"Reputation modifier {modifier:+0;-0;0}.");
            Assert.AreEqual(WalkInFunding + modifier, record.FundingGained, $"Funding modifier {modifier:+0;-0;0}.");
            Assert.AreEqual(stability, record.StabilityLeft);
            Assert.AreEqual(maxStability, record.MaxStability);
        }

        // Pins current behaviour: fast stabilisation is checked first, so on a small chart the same stability can be
        // both "half or better" and "barely stable", and the bonus wins.
        [Test]
        public void EndShift_SmallChartAtHalf_FastStabilisationWinsOverBarelyStable()
        {
            AddPatientAwaitingDischarge("Small Chart Patient", 2, 4);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(DischargeRating.FastStabilisation, OnlyDischarge().Rating);
        }

        // ------------------------------------------------------------------ Health cover

        private static IEnumerable<TestCaseData> RejectedCover()
        {
            // Offsets are relative to the current shift (1).
            yield return new TestCaseData(HealthCover.Expired, 5).SetName("EndShift_ExpiredCover_ClaimRejectedNoFunding");
            yield return new TestCaseData(HealthCover.None, 5).SetName("EndShift_NoCover_ClaimRejectedNoFunding");
            yield return new TestCaseData(HealthCover.Valid, -1).SetName("EndShift_ValidCoverLapsed_ClaimRejectedNoFunding");
        }

        [TestCaseSource(nameof(RejectedCover))]
        public void EndShift_CoverThatDoesNotPay_IsClaimRejected(HealthCover cover, int validOffset)
        {
            // Fast stabilisation, so the +1 Funding bonus must also be cancelled by the rejected claim.
            AddPatientAwaitingDischarge("Uncovered Patient", MaxStability,
                form: Cover(cover, gm.CurrentShift + validOffset));
            int fundingBefore = gm.CurrentFunding;

            gm.EnterResearchDevelopment();

            DischargeRecord record = OnlyDischarge();
            Assert.IsTrue(record.ClaimRejected, $"{cover} cover valid until Shift {gm.CurrentShift + validOffset} should be rejected.");
            Assert.AreEqual(0, record.FundingGained, "A rejected claim pays no Funding, bonus included.");
            Assert.AreEqual(ReputationReward + 1, record.ReputationGained, "Reputation is still paid, with the fast bonus.");
            Assert.AreEqual(DischargeRating.FastStabilisation, record.Rating);
            Assert.AreEqual(0, gm.LastShiftReport.TotalFunding);
            Assert.AreEqual(fundingBefore, gm.CurrentFunding);
        }

        [Test]
        public void EndShift_ValidCover_IsNotRejected()
        {
            AddPatientAwaitingDischarge("Covered Patient", NeutralStability, form: Cover(HealthCover.Valid, gm.CurrentShift));

            gm.EnterResearchDevelopment();

            DischargeRecord record = OnlyDischarge();
            Assert.IsFalse(record.ClaimRejected, "Cover valid until this shift pays.");
            Assert.AreEqual(WalkInFunding, record.FundingGained);
        }

        [Test]
        public void EndShift_NoIntakeForm_IsNotRejected()
        {
            AddPatientAwaitingDischarge("Paperless Patient", NeutralStability, form: null);

            gm.EnterResearchDevelopment();

            DischargeRecord record = OnlyDischarge();
            Assert.IsFalse(record.ClaimRejected, "A patient who never had documents is paid.");
            Assert.AreEqual(WalkInFunding, record.FundingGained);
        }

        // ------------------------------------------------------------------ OnShiftReportReady

        [Test]
        public void EndShift_RaisesOnShiftReportReadyOnce_WithTheFilledReport()
        {
            AddPatientAwaitingDischarge("Alpha", NeutralStability);
            AddPatientAwaitingDischarge("Bravo", MaxStability);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, reportsRaised, "OnShiftReportReady should fire exactly once per End Shift.");
            Assert.AreSame(gm.LastShiftReport, receivedReport, "The event should carry LastShiftReport.");
            Assert.AreEqual(2, receivedDischarges, "The report should already hold the discharges when the event fires.");
            Assert.AreEqual(2 * ReputationReward + 1, receivedReputation);
            Assert.AreEqual(2 * WalkInFunding + 1, receivedFunding);
            Assert.AreEqual(GamePhase.ResearchDevelopment, gm.CurrentPhase);
        }

        [Test]
        public void EndShift_WithNothingToReport_StillRaisesTheEventOnce()
        {
            gm.EnterResearchDevelopment();

            Assert.AreEqual(1, reportsRaised);
            Assert.IsFalse(receivedReport.HasContent, "The UI decides what to do with an empty report.");
        }

        [Test]
        public void EndShift_OutsideTheShiftPhase_DoesNotRaiseTheEvent()
        {
            gm.EnterResearchDevelopment();
            Assume.That(gm.CurrentPhase == GamePhase.ResearchDevelopment);

            gm.EnterResearchDevelopment(); // a second press while already in R&D is ignored

            Assert.AreEqual(1, reportsRaised);
        }

        [Test]
        public void EndShift_OnTheFinalShift_TriggersVictoryWithoutTheReportEvent()
        {
            gm.shiftsToWin = 1; // the run starts on Shift 1
            Assume.That(gm.IsFinalShift);
            AddPatientAwaitingDischarge("Final Patient", NeutralStability);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(GamePhase.GameOver, gm.CurrentPhase, "Ending the final shift should win the run.");
            Assert.AreEqual(0, reportsRaised, "Victory should not open the shift report.");
            Assert.AreEqual(1, gm.LastShiftReport.Discharges.Count, "The final discharge is still recorded (and paid).");
        }

        [Test]
        public void NextEndShift_StartsAFreshReport()
        {
            AddPatientAwaitingDischarge("Shift One Patient", NeutralStability);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.Discharges.Count == 1);

            gm.StartNewShift();
            gm.EnterResearchDevelopment();

            Assert.AreEqual(2, reportsRaised);
            Assert.AreEqual(2, gm.LastShiftReport.Shift);
            Assert.IsEmpty(gm.LastShiftReport.Discharges, "Shift 1's discharge must not carry into Shift 2's report.");
            Assert.AreEqual(0, gm.LastShiftReport.TotalFunding);
            Assert.AreEqual(0, gm.LastShiftReport.TotalReputation);
        }

        // ------------------------------------------------------------------ RecordDischarge

        [Test]
        public void RecordDischarge_OutsideEndShift_ReturnsFalseAndRecordsNothing()
        {
            AddPatientAwaitingDischarge("Recorded Patient", NeutralStability);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.Discharges.Count == 1);
            Assert.IsFalse(gm.IsResolvingShiftEnd, "End Shift resolution should be over once R&D opens.");

            var stray = new DischargeRecord("Stray", "Cough", EscalationType.WalkIn, 9, 9, DischargeRating.Standard, false, 4, 10);
            bool recorded = gm.RecordDischarge(stray);

            Assert.IsFalse(recorded, "RecordDischarge should refuse outside End Shift resolution.");
            Assert.AreEqual(1, gm.LastShiftReport.Discharges.Count, "Nothing should be added to the report.");
            Assert.AreEqual(WalkInFunding, gm.LastShiftReport.TotalFunding, "The totals should be untouched.");
            Assert.AreEqual(ReputationReward, gm.LastShiftReport.TotalReputation);
        }

        [Test]
        public void RecordDischarge_OnAFreshGameManager_ReturnsFalse()
        {
            var stray = new DischargeRecord("Stray", "Cough", EscalationType.WalkIn, 1, 1, DischargeRating.Standard, false, 4, 10);

            Assert.IsFalse(gm.IsResolvingShiftEnd);
            Assert.IsFalse(gm.RecordDischarge(stray));
            Assert.IsEmpty(gm.LastShiftReport.Discharges);
        }

        [Test]
        public void MidShiftDischarge_IsPaidButNotRecorded()
        {
            AddPatientAwaitingDischarge("End Shift Patient", NeutralStability);
            gm.EnterResearchDevelopment();
            gm.StartNewShift();
            Assume.That(gm.LastShiftReport.Discharges.Count == 1);

            PatientCardView midShift = AddPatientAwaitingDischarge("Mid-Shift Patient", NeutralStability);
            int fundingBefore = gm.CurrentFunding;
            midShift.ResolveSurgery(); // e.g. a discharge outside End Shift

            Assert.AreEqual(fundingBefore + WalkInFunding, gm.CurrentFunding, "A mid-shift discharge still pays.");
            Assert.AreEqual(1, gm.LastShiftReport.Discharges.Count, "A mid-shift discharge must not go into the report.");
            Assert.IsFalse(gm.LastShiftReport.Discharges.Any(d => d.PatientName == "Mid-Shift Patient"));
        }
    }

    /// <summary>
    /// The intake audit's Red Tape in the shift report. Reuses the <see cref="IntakeManagerTests"/> set-up: a real
    /// <see cref="IntakeManager"/> wired by reflection, a slip listener that holds the stamp open, and a real
    /// <see cref="DeckManager"/> with a Red Tape pool.
    /// </summary>
    [Category("ShiftReport")]
    public class ShiftReportAuditTests
    {
        private const int RedTapePerFault = 2; // sentinel: proves the rule is read
        private const int ReferralPenalty = 3; // sentinel: the IntakeRulesSO default is 2
        private const int WalkInFunding = 5;
        private const int ReputationReward = 1;
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private readonly List<Object> created = new List<Object>();
        private readonly Dictionary<PropertyInfo, object> previousInstances = new Dictionary<PropertyInfo, object>();

        private GameManager gm;
        private DeckManager deck;
        private BoardManager board;
        private IntakeManager intake;
        private UnityEngine.Random.State previousRandomState;

        private int reportsRaised;
        private int auditAtEvent;
        private int dischargesAtEvent;
        private ReferralRecord[] referralsAtEvent;
        private int referralLostAtEvent;
        private bool hasContentAtEvent;

        [SetUp]
        public void Setup()
        {
            previousRandomState = UnityEngine.Random.state;
            UnityEngine.Random.InitState(4321);
            ClearAdmissionGate();

            gm = NewComponent<GameManager>("ShiftReportAuditGameManager");
            gm.maxReputation = 0;
            gm.shiftsToWin = 99;
            gm.walkInFundingReward = WalkInFunding;
            Override(gm);

            deck = NewComponent<DeckManager>("ShiftReportAuditDeckManager");
            deck.redTapePool = new List<ActionCardSO> { RedTapeCard("Audit Red Tape A"), RedTapeCard("Audit Red Tape B") };
            Override(deck);

            Override<NotificationManager>(null);
            Override<BoardView>(null);
            Override<HandView>(null);
            Override<PatientDeckManager>(null);

            board = NewComponent<BoardManager>("ShiftReportAuditBoardManager");
            gm.boardManager = board;

            var rules = ScriptableObject.CreateInstance<IntakeRulesSO>();
            rules.redTapePerFaultyAdmission = RedTapePerFault;
            rules.genuineReferralPenalty = ReferralPenalty;
            created.Add(rules);

            intake = NewComponent<IntakeManager>("ShiftReportAuditIntakeManager");
            typeof(IntakeManager).GetField("rules", Private).SetValue(intake, rules);
            Override(intake);
            Invoke(intake, "OnEnable"); // subscribes to AdmissionGate
            Invoke(intake, "Start");    // subscribes to GameManager.OnPhaseChanged
            intake.OnIntakeOpened += HoldStampOpen; // a slip is listening, so Walk-Ins wait for a stamp

            reportsRaised = 0;
            referralsAtEvent = null;
            gm.OnShiftReportReady += HandleReport;
        }

        [TearDown]
        public void Teardown()
        {
            if (gm != null) gm.OnShiftReportReady -= HandleReport;
            if (intake != null)
            {
                intake.OnIntakeOpened -= HoldStampOpen;
                Invoke(intake, "OnDisable");
            }
            ClearAdmissionGate();

            foreach (var kv in previousInstances) kv.Key.GetSetMethod(true).Invoke(null, new[] { kv.Value });
            previousInstances.Clear();
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
            UnityEngine.Random.state = previousRandomState;
        }

        // ------------------------------------------------------------------ Helpers

        private static void HoldStampOpen(PatientCardView patient, IntakeForm form) { }

        private void HandleReport(ShiftReport report)
        {
            reportsRaised++;
            auditAtEvent = report.AuditRedTape;
            dischargesAtEvent = report.Discharges.Count;
            // The report instance is reused, so copy the referrals as they were when the event fired.
            referralsAtEvent = report.Referrals.ToArray();
            referralLostAtEvent = report.ReferralReputationLost;
            hasContentAtEvent = report.HasContent;
        }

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

        private PatientCardView NewWalkIn(string name, DocumentFault fault, System.Action<IntakeForm> tweak = null)
        {
            var data = ScriptableObject.CreateInstance<PatientCardSO>();
            data.patientName = name;
            data.age = 40;
            data.chiefComplaint = "Chest Pain";
            data.escalationPhase = EscalationType.WalkIn;
            data.reputationReward = ReputationReward;
            data.startingStability = 10;
            data.triggers = new List<PatientTrigger>();
            created.Add(data);

            PatientCardView view = NewComponent<PatientCardView>($"ShiftReportAuditPatient {name}");
            view.InitialiseCard(data, new List<SymptomCardSO>(), new List<SymptomTier>(), null); // resets intakeForm
            view.intakeForm = new IntakeForm
            {
                name = name, statedAge = 40, statedComplaint = "Chest Pain", signed = true, signature = "J. Doe",
                cover = HealthCover.Valid, coverValidUntilShift = 99, fault = fault
            };
            tweak?.Invoke(view.intakeForm); // make the documents actually show the fault
            return view;
        }

        /// <summary>Stamps a Walk-In through the intake check as admitted.</summary>
        private PatientCardView AdmitWalkIn(string name, DocumentFault fault, System.Action<IntakeForm> tweak = null)
        {
            PatientCardView patient = NewWalkIn(name, fault, tweak);
            AdmissionGate.NotifyFirstAdmission(patient);
            Assume.That(intake.Pending == patient, "Fixture: the Walk-In should be waiting for a stamp.");
            intake.Admit();
            return patient;
        }

        /// <summary>Stamps a Walk-In through the intake check as referred out (the card is destroyed).</summary>
        private void ReferWalkIn(string name, DocumentFault fault, System.Action<IntakeForm> tweak = null)
        {
            PatientCardView patient = NewWalkIn(name, fault, tweak);
            AdmissionGate.NotifyFirstAdmission(patient);
            Assume.That(intake.Pending == patient, "Fixture: the Walk-In should be waiting for a stamp.");
            intake.Refer();
        }

        // ------------------------------------------------------------------ Tests

        [TestCase(1)]
        [TestCase(3)]
        public void EndShift_FaultyAdmissions_AddAuditRedTapeToTheReport(int faultyAdmissions)
        {
            for (int i = 0; i < faultyAdmissions; i++) AdmitWalkIn($"Faulty {i}", DocumentFault.AgeMismatch);
            AdmitWalkIn("Genuine", DocumentFault.None); // must not count

            gm.EnterResearchDevelopment();

            int expected = faultyAdmissions * RedTapePerFault;
            Assert.AreEqual(expected, gm.LastShiftReport.AuditRedTape,
                $"{faultyAdmissions} faulty admission(s) x redTapePerFaultyAdmission ({RedTapePerFault}).");
            Assert.AreEqual(1, reportsRaised);
            Assert.AreEqual(expected, auditAtEvent, "The audit must already be in the report when OnShiftReportReady fires.");
            Assert.IsTrue(gm.LastShiftReport.HasContent, "Audit Red Tape alone makes the report worth showing.");
        }

        [Test]
        public void EndShift_NoFaultyAdmission_ReportsNoAuditRedTape()
        {
            AdmitWalkIn("Genuine", DocumentFault.None);

            gm.EnterResearchDevelopment();

            Assert.AreEqual(0, gm.LastShiftReport.AuditRedTape);
            Assert.AreEqual(0, auditAtEvent);
        }

        [Test]
        public void EndShift_DischargeAndAudit_LandInTheSameReport()
        {
            PatientCardView faulty = AdmitWalkIn("Faulty Discharge", DocumentFault.MissingSignature);
            faulty.maxStability = 10;
            faulty.currentStability = 4;
            faulty.isInSurgery = true;
            Assume.That(faulty.isAwaitingDischarge);
            ((List<PatientCardView>)board.ActivePatients).Add(faulty);

            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(1, report.Discharges.Count, "The faulty admission was still treated and discharged.");
            Assert.AreEqual("Faulty Discharge", report.Discharges[0].PatientName);
            Assert.AreEqual(WalkInFunding, report.Discharges[0].FundingGained, "Valid cover still pays.");
            Assert.AreEqual(RedTapePerFault, report.AuditRedTape, "Begin must not wipe the audit that follows the discharges.");
            Assert.AreEqual(1, dischargesAtEvent);
            Assert.AreEqual(RedTapePerFault, auditAtEvent);
        }

        [Test]
        public void NextEndShift_AuditStartsFromZero()
        {
            AdmitWalkIn("Faulty", DocumentFault.NameMismatch);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.AuditRedTape == RedTapePerFault);

            gm.StartNewShift();
            gm.EnterResearchDevelopment();

            Assert.AreEqual(0, gm.LastShiftReport.AuditRedTape, "Shift 1's audit must not carry into Shift 2's report.");
            Assert.AreEqual(0, auditAtEvent);
            Assert.AreEqual(2, reportsRaised);
        }

        // ------------------------------------------------------------------ Audit findings

        [Test]
        public void EndShift_TwoFaultyAdmissions_GiveTwoFindingsInAdmissionOrder()
        {
            AdmitWalkIn("Zara Quinn", DocumentFault.AgeMismatch, f => f.statedAge = 29); // chart age is 40
            AdmitWalkIn("Genuine Patient", DocumentFault.None);
            AdmitWalkIn("Aaron Bell", DocumentFault.MissingSignature, f => { f.signed = false; f.signature = ""; });

            gm.EnterResearchDevelopment();

            IReadOnlyList<AuditFinding> findings = gm.LastShiftReport.AuditFindings;
            Assert.AreEqual(2, findings.Count, "One finding per faulty admission; the genuine one adds none.");
            // Names chosen so alphabetical order is the reverse of admission order.
            CollectionAssert.AreEqual(new[] { "Zara Quinn", "Aaron Bell" }, findings.Select(f => f.PatientName),
                "Findings should be in the order the patients were admitted.");
            Assert.AreEqual("the documents gave age 29, the chart says 40", findings[0].Reason);
            Assert.AreEqual("the consent form wasn't signed", findings[1].Reason);
            Assert.AreEqual(RedTapePerFault, findings[0].RedTape, "Each finding carries redTapePerFaultyAdmission.");
            Assert.AreEqual(RedTapePerFault, findings[1].RedTape);
            Assert.AreEqual(findings.Sum(f => f.RedTape), gm.LastShiftReport.AuditRedTape,
                "AuditRedTape should equal the sum of the findings' Red Tape.");
            Assert.AreEqual(2 * RedTapePerFault, gm.LastShiftReport.AuditRedTape);
            Assert.AreEqual(2 * RedTapePerFault, auditAtEvent, "The findings must be in the report when OnShiftReportReady fires.");
        }

        [Test]
        public void EndShift_NameAndComplaintFaults_DescribeTheDocuments()
        {
            AdmitWalkIn("Sarah Connell", DocumentFault.NameMismatch, f => f.name = "Sarah Connel");
            AdmitWalkIn("Tom Reyes", DocumentFault.ComplaintMismatch, f => f.statedComplaint = "Migraine");

            gm.EnterResearchDevelopment();

            IReadOnlyList<AuditFinding> findings = gm.LastShiftReport.AuditFindings;
            Assert.AreEqual(2, findings.Count);
            Assert.AreEqual("Sarah Connell", findings[0].PatientName, "The finding names the patient from the chart.");
            Assert.AreEqual("the name was misspelt as \"Sarah Connel\"", findings[0].Reason);
            Assert.AreEqual("Tom Reyes", findings[1].PatientName);
            Assert.AreEqual("the referral said Migraine, the chart says Chest Pain", findings[1].Reason);
        }

        [Test]
        public void EndShift_GenuineAdmissionOnly_AddsNoFinding()
        {
            AdmitWalkIn("Genuine Patient", DocumentFault.None);

            gm.EnterResearchDevelopment();

            Assert.IsEmpty(gm.LastShiftReport.AuditFindings, "A genuine admission is not an audit finding.");
            Assert.AreEqual(0, gm.LastShiftReport.AuditRedTape);
        }

        [Test]
        public void NextEndShift_HasNoFindingsLeftOverFromThePreviousShift()
        {
            AdmitWalkIn("Shift One Faulty", DocumentFault.MissingSignature);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.AuditFindings.Count == 1);

            gm.StartNewShift();
            AdmitWalkIn("Shift Two Genuine", DocumentFault.None);
            gm.EnterResearchDevelopment();

            Assert.IsEmpty(gm.LastShiftReport.AuditFindings, "Shift 1's finding must not carry into Shift 2's report.");
            Assert.AreEqual(0, gm.LastShiftReport.AuditRedTape);
        }

        [Test]
        public void NextEndShift_ListsOnlyThatShiftsFindings()
        {
            AdmitWalkIn("Shift One Faulty", DocumentFault.MissingSignature);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.AuditFindings.Count == 1);
            gm.StartNewShift();

            AdmitWalkIn("Shift Two Faulty", DocumentFault.AgeMismatch, f => f.statedAge = 55);
            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(1, report.AuditFindings.Count, "Shift 1's admission must not be audited a second time.");
            Assert.AreEqual("Shift Two Faulty", report.AuditFindings[0].PatientName);
            Assert.AreEqual("the documents gave age 55, the chart says 40", report.AuditFindings[0].Reason);
            Assert.AreEqual(RedTapePerFault, report.AuditRedTape);
        }

        // ------------------------------------------------------------------ Referrals

        [Test]
        public void EndShift_FaultyAndGenuineReferrals_AreReportedInOrder_PenaltyOnGenuineOnly()
        {
            int reputationBefore = gm.CurrentReputation;
            Assume.That(reputationBefore > ReferralPenalty, "Fixture: the penalty must not end the run.");

            // Names chosen so alphabetical order is the reverse of referral order.
            ReferWalkIn("Zara Quinn", DocumentFault.AgeMismatch, f => f.statedAge = 29); // chart age is 40
            ReferWalkIn("Aaron Bell", DocumentFault.None);
            Assert.AreEqual(reputationBefore - ReferralPenalty, gm.CurrentReputation,
                "Only the genuine referral should cost genuineReferralPenalty.");

            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(2, report.Referrals.Count);
            CollectionAssert.AreEqual(new[] { "Zara Quinn", "Aaron Bell" }, report.Referrals.Select(r => r.PatientName),
                "Referrals should be in the order the patients were referred.");

            ReferralRecord faulty = report.Referrals[0];
            Assert.IsTrue(faulty.FaultCaught, "Faulty documents were caught.");
            Assert.AreEqual("the documents gave age 29, the chart says 40", faulty.Reason);
            Assert.AreEqual(0, faulty.ReputationLost, "Referring faulty documents is free.");

            ReferralRecord genuine = report.Referrals[1];
            Assert.IsFalse(genuine.FaultCaught, "The genuine patient had no fault.");
            Assert.IsNotNull(genuine.Reason);
            Assert.IsEmpty(genuine.Reason, "A genuine patient has no fault to describe.");
            Assert.AreEqual(ReferralPenalty, genuine.ReputationLost, "Turning away a genuine patient costs the penalty.");

            Assert.AreEqual(ReferralPenalty, report.ReferralReputationLost);
            Assert.AreEqual(0, report.AuditRedTape, "A referred patient is never audited.");
            Assert.IsEmpty(report.AuditFindings);

            Assert.AreEqual(1, reportsRaised);
            Assert.IsNotNull(referralsAtEvent, "OnShiftReportReady should have fired.");
            CollectionAssert.AreEqual(new[] { "Zara Quinn", "Aaron Bell" }, referralsAtEvent.Select(r => r.PatientName),
                "The referrals must already be in the report when OnShiftReportReady fires.");
            CollectionAssert.AreEqual(new[] { true, false }, referralsAtEvent.Select(r => r.FaultCaught));
            CollectionAssert.AreEqual(new[] { 0, ReferralPenalty }, referralsAtEvent.Select(r => r.ReputationLost));
            Assert.AreEqual(ReferralPenalty, referralLostAtEvent);
        }

        [Test]
        public void EndShift_ReferralsWithNoFaultyAdmission_StillReachTheReport()
        {
            ReferWalkIn("Faulty Referral", DocumentFault.MissingSignature, f => { f.signed = false; f.signature = ""; });
            AdmitWalkIn("Genuine Admission", DocumentFault.None); // nothing for the audit to find

            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(0, report.AuditRedTape, "No faulty admission, so no audit Red Tape.");
            Assert.IsEmpty(report.AuditFindings);
            Assert.IsEmpty(report.Discharges);
            Assert.AreEqual(1, report.Referrals.Count, "Referrals must be reported even when there is nothing to audit.");
            Assert.AreEqual("Faulty Referral", report.Referrals[0].PatientName);
            Assert.AreEqual("the consent form wasn't signed", report.Referrals[0].Reason);
            Assert.AreEqual(0, report.ReferralReputationLost);
            Assert.IsTrue(report.HasContent, "A referral alone makes the report worth showing.");
            Assert.IsTrue(hasContentAtEvent, "HasContent should already be true when OnShiftReportReady fires.");
            Assert.AreEqual(1, referralsAtEvent.Length);
        }

        [Test]
        public void NextEndShift_ListsOnlyThatShiftsReferrals()
        {
            gm.AddReputation(10); // headroom so two penalties cannot end the run (no cap in this fixture)
            int reputationBefore = gm.CurrentReputation;

            ReferWalkIn("Shift One Genuine", DocumentFault.None);
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.Referrals.Count == 1);

            gm.StartNewShift();
            ReferWalkIn("Shift Two Genuine", DocumentFault.None);
            gm.EnterResearchDevelopment();

            ShiftReport report = gm.LastShiftReport;
            Assert.AreEqual(2, reportsRaised);
            Assert.AreEqual(1, report.Referrals.Count, "Shift 1's referral must not carry into Shift 2's report.");
            Assert.AreEqual("Shift Two Genuine", report.Referrals[0].PatientName);
            Assert.AreEqual(ReferralPenalty, report.ReferralReputationLost, "Only Shift 2's penalty should be counted.");
            Assert.AreEqual(1, referralsAtEvent.Length);
            Assert.AreEqual(reputationBefore - 2 * ReferralPenalty, gm.CurrentReputation, "Both penalties were still paid.");
        }

        [Test]
        public void NextEndShift_WithNoReferrals_HasNoneLeftOver()
        {
            ReferWalkIn("Shift One Faulty", DocumentFault.NameMismatch, f => f.name = "Shfit One Faulty");
            gm.EnterResearchDevelopment();
            Assume.That(gm.LastShiftReport.Referrals.Count == 1);

            gm.StartNewShift();
            gm.EnterResearchDevelopment();

            Assert.IsEmpty(gm.LastShiftReport.Referrals, "Shift 1's referral must not be reported again.");
            Assert.AreEqual(0, gm.LastShiftReport.ReferralReputationLost);
        }

        // ReputationLost clamping is not tested here: SpendReputation clamps at 0 and calls TriggerGameOver at 0, so a
        // clamped referral always ends the run and never reaches a shift report (EnterResearchDevelopment needs the Shift phase).
    }
}
