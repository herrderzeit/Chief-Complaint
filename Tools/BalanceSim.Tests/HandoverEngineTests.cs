using System.Collections.Generic;
using System.Linq;
using ChiefComplaint.Sim.Data;
using ChiefComplaint.Sim.Engine;
using Xunit;
using static ChiefComplaint.Sim.Tests.Fixtures;

namespace ChiefComplaint.Sim.Tests
{
    /// <summary>
    /// Simulator parity for the paramedic handover roll (HandoverRulesSO / PatientCardView.InitialiseCard): weights are
    /// forced through <see cref="GameConfig.Set"/>, the same path as <c>--set name=value</c>, so only one outcome is possible.
    /// </summary>
    [Trait("Category", "Handover")]
    public class HandoverEngineTests
    {
        private static readonly string[] Phases = { "Ambulance", "TraumaFlight" };

        /// <summary>A config where every Ambulance and Trauma Flight rolls <paramref name="only"/>.</summary>
        private static GameConfig Only(GameData data, HandoverKind only)
        {
            GameConfig config = data.Config.Clone();
            foreach (string phase in Phases)
            {
                config.Set($"handover{phase}FullWeight", only == HandoverKind.Full ? "1" : "0");
                config.Set($"handover{phase}RushedWeight", only == HandoverKind.Rushed ? "1" : "0");
                config.Set($"handover{phase}NoneWeight", only == HandoverKind.None ? "1" : "0");
            }
            return config;
        }

        private static Patient Spawn(PatientDef def, HandoverKind only, int seed = 1)
        {
            GameData data = Content(new CardDef[0], def);
            var game = new Game(data, seed, null, Only(data, only));
            game.Start();
            return game.Patients.Single();
        }

        [Fact]
        public void Set_accepts_every_handover_weight_by_name()
        {
            var config = new GameConfig();
            config.Set("handoverAmbulanceFullWeight", "11");
            config.Set("HandoverAmbulanceRushedWeight", "12");
            config.Set("handoverambulancenoneweight", "13");
            config.Set("handoverTraumaFlightFullWeight", "21");
            config.Set("handoverTraumaFlightRushedWeight", "22");
            config.Set("handoverTraumaFlightNoneWeight", "23");
            Assert.Equal(new[] { 11, 12, 13, 21, 22, 23 }, new[]
            {
                config.HandoverAmbulanceFullWeight, config.HandoverAmbulanceRushedWeight, config.HandoverAmbulanceNoneWeight,
                config.HandoverTraumaFlightFullWeight, config.HandoverTraumaFlightRushedWeight, config.HandoverTraumaFlightNoneWeight
            });
        }

        [Fact]
        public void Rushed_ambulance_reveals_the_minor_and_keeps_the_primary_hidden_in_place()
        {
            // Triage 2: the first category is the Tier 2 primary, the second a Tier 1 minor. Sorted: [Internal T1, Trauma T2].
            Patient p = Spawn(Patient(EscalationType.Ambulance, 2, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal), HandoverKind.Rushed);

            Assert.Equal(HandoverKind.Rushed, p.Handover);
            Assert.Equal(new[] { 1, 2 }, p.Symptoms.Select(s => s.Tier).ToArray());
            Assert.Equal(SymptomCategory.Trauma, p.Symptoms[1].Category);
            Assert.Equal(1, p.DiagnosedCount);
            Assert.False(p.IsFullyDiagnosed);
        }

        [Fact]
        public void Rushed_trauma_flight_reveals_both_tier_1_symptoms_but_not_the_tier_3_primary()
        {
            Patient p = Spawn(Patient(EscalationType.TraumaFlight, 1, 10, 1,
                SymptomCategory.Trauma, SymptomCategory.Internal, SymptomCategory.Cardiopulmonary), HandoverKind.Rushed);

            Assert.Equal(new[] { 1, 1, 3 }, p.Symptoms.Select(s => s.Tier).ToArray());
            Assert.Equal(SymptomCategory.Trauma, p.Symptoms[2].Category);
            Assert.Equal(2, p.DiagnosedCount); // Handover.RushedRevealCount([1,1,3]) == 2
            Assert.False(p.IsFullyDiagnosed);
        }

        [Theory]
        [InlineData(5, 1)] // a lone Tier 1 symptom
        [InlineData(1, 1)] // a lone Tier 3 symptom
        public void Rushed_single_symptom_patient_reveals_nothing(int triage, int categories)
        {
            var cats = Enumerable.Repeat(SymptomCategory.Trauma, categories).ToArray();
            Patient p = Spawn(Patient(EscalationType.Ambulance, triage, 10, 1, cats), HandoverKind.Rushed);

            Assert.Equal(HandoverKind.None, p.Handover); // a rushed roll with nothing minor to pass on counts as no handover (no label)
            Assert.Equal(0, p.DiagnosedCount);
        }

        [Fact]
        public void Rushed_single_tier_patient_reveals_nothing()
        {
            // Triage 5: every symptom is Tier 1, so nothing sits below the primary.
            Patient p = Spawn(Patient(EscalationType.Ambulance, 5, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal), HandoverKind.Rushed);

            Assert.Equal(new[] { 1, 1 }, p.Symptoms.Select(s => s.Tier).ToArray());
            Assert.Equal(0, p.DiagnosedCount);
        }

        [Fact]
        public void Full_trauma_flight_moves_the_primary_first_and_reveals_it()
        {
            Patient p = Spawn(Patient(EscalationType.TraumaFlight, 1, 10, 1,
                SymptomCategory.Trauma, SymptomCategory.Internal, SymptomCategory.Cardiopulmonary), HandoverKind.Full);

            Assert.Equal(HandoverKind.Full, p.Handover);
            Assert.Equal(new[] { 3, 1, 1 }, p.Symptoms.Select(s => s.Tier).ToArray());
            Assert.Equal(SymptomCategory.Trauma, p.Symptoms[0].Category);
            Assert.Equal(1, p.DiagnosedCount);
        }

        [Fact]
        public void None_ambulance_arrives_undiagnosed_and_sorted()
        {
            Patient p = Spawn(Patient(EscalationType.Ambulance, 2, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal), HandoverKind.None);

            Assert.Equal(HandoverKind.None, p.Handover);
            Assert.Equal(new[] { 1, 2 }, p.Symptoms.Select(s => s.Tier).ToArray());
            Assert.Equal(0, p.DiagnosedCount);
        }

        [Theory]
        [InlineData(HandoverKind.Full)]
        [InlineData(HandoverKind.Rushed)]
        public void Walk_ins_never_get_a_handover_whatever_the_weights(HandoverKind forced)
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                Patient p = Spawn(Patient(EscalationType.WalkIn, 4, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal), forced, seed);
                Assert.Equal(HandoverKind.None, p.Handover);
                Assert.Equal(0, p.DiagnosedCount);
            }
        }

        [Fact]
        public void All_zero_weights_give_no_handover()
        {
            GameData data = Content(new CardDef[0], Patient(EscalationType.TraumaFlight, 1, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal));
            GameConfig config = data.Config.Clone();
            foreach (string phase in Phases)
                foreach (string kind in new[] { "Full", "Rushed", "None" })
                    config.Set($"handover{phase}{kind}Weight", "0");
            var game = new Game(data, 1, null, config);
            game.Start();

            Assert.Equal(HandoverKind.None, game.Patients.Single().Handover);
        }

        [Theory]
        [InlineData(EscalationType.Ambulance, 7, 20, 73)]
        [InlineData(EscalationType.TraumaFlight, 65, 20, 15)]
        public void Default_weights_give_roughly_the_tuned_split(EscalationType phase, int full, int rushed, int none)
        {
            const int runs = 3000;
            var counts = new Dictionary<HandoverKind, int> { [HandoverKind.Full] = 0, [HandoverKind.Rushed] = 0, [HandoverKind.None] = 0 };
            for (int seed = 1; seed <= runs; seed++)
            {
                GameData data = Content(new CardDef[0], Patient(phase, 2, 10, 1, SymptomCategory.Trauma, SymptomCategory.Internal));
                counts[Start(data, seed).Patients.Single().Handover]++;
            }

            double total = full + rushed + none;
            Assert.InRange(counts[HandoverKind.Full] / (double)runs, full / total - 0.03, full / total + 0.03);
            Assert.InRange(counts[HandoverKind.Rushed] / (double)runs, rushed / total - 0.03, rushed / total + 0.03);
            Assert.InRange(counts[HandoverKind.None] / (double)runs, none / total - 0.03, none / total + 0.03);
        }
    }
}
