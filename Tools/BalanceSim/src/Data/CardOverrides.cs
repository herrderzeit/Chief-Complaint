using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ChiefComplaint.Sim.Data
{
    /// <summary>
    /// Balance prototypes without touching the Unity assets: a JSON file (passed with <c>--cards</c>) that changes
    /// card numbers in memory after the project is loaded. Example:
    /// <code>
    /// {
    ///   "upgradePricePercent": 60,
    ///   "cards": { "Double Shift": { "reputationCost": 1 }, "Ward Round": { "apCost": 1 } }
    /// }
    /// </code>
    /// <c>upgradePricePercent</c> sets every upgrade's Funding cost to that percentage of the upgraded card's market
    /// price (rounded, at least 1); a card's own <c>upgradeCost</c> override wins over it.
    /// Patients can be changed one by one (<c>"patients": { "Arthur Miller": { "startingStability": 8 } }</c>)
    /// or a whole pool at once (<c>"pools": { "Ambulance": { "decayPerTurn": 3 } }</c>, pools Walk-In, Ambulance,
    /// Trauma Flight); single-patient entries are applied after pools.
    /// </summary>
    public static class CardOverrides
    {
        /// <summary>Applies the overrides in <paramref name="path"/> and returns one line per change made.</summary>
        public static List<string> Apply(GameData data, string path)
        {
            var log = new List<string>();
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = doc.RootElement;
            var explicitUpgradeCost = new HashSet<CardDef>();

            if (root.TryGetProperty("cards", out JsonElement cards))
            {
                foreach (JsonProperty entry in cards.EnumerateObject())
                {
                    CardDef card = Find(data, entry.Name);
                    foreach (JsonProperty field in entry.Value.EnumerateObject())
                    {
                        string before = Describe(card, field.Name);
                        Set(card, field.Name, field.Value);
                        if (field.Name == "upgradeCost") explicitUpgradeCost.Add(card);
                        log.Add($"{card.Name}: {field.Name} {before} -> {Describe(card, field.Name)}");
                    }
                }
            }

            if (root.TryGetProperty("pools", out JsonElement pools))
            {
                foreach (JsonProperty entry in pools.EnumerateObject())
                {
                    List<PatientDef> pool = entry.Name.Replace(" ", "").Replace("-", "").ToLowerInvariant() switch
                    {
                        "walkin" => data.WalkInPool,
                        "ambulance" => data.AmbulancePool,
                        "traumaflight" => data.TraumaFlightPool,
                        _ => throw new ArgumentException($"--cards: unknown pool '{entry.Name}'.")
                    };
                    foreach (PatientDef patient in pool.Distinct())
                        foreach (JsonProperty field in entry.Value.EnumerateObject())
                            SetPatient(patient, field.Name, field.Value);
                    log.Add($"pool {entry.Name}: {entry.Value.GetRawText()}");
                }
            }

            if (root.TryGetProperty("patients", out JsonElement patients))
            {
                foreach (JsonProperty entry in patients.EnumerateObject())
                {
                    PatientDef patient = AllPatients(data).FirstOrDefault(p => string.Equals(p.Name, entry.Name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"--cards: no patient named '{entry.Name}'.");
                    foreach (JsonProperty field in entry.Value.EnumerateObject())
                        SetPatient(patient, field.Name, field.Value);
                    log.Add($"patient {patient.Name}: {entry.Value.GetRawText()}");
                }
            }

            if (root.TryGetProperty("upgradePricePercent", out JsonElement pct))
            {
                double percent = pct.GetDouble();
                foreach (CardDef card in data.AllCards.Values.Distinct())
                {
                    if (card.Upgrade == null || explicitUpgradeCost.Contains(card)) continue;
                    int cost = Math.Max(1, (int)Math.Round(card.Upgrade.MarketPrice * percent / 100.0, MidpointRounding.AwayFromZero));
                    if (cost == card.UpgradeCost) continue;
                    log.Add($"{card.Name} -> {card.Upgrade.Name}: upgradeCost {card.UpgradeCost} -> {cost} ({percent}% of {card.Upgrade.MarketPrice}F)");
                    card.UpgradeCost = cost;
                }
            }
            return log;
        }

        private static IEnumerable<PatientDef> AllPatients(GameData data) =>
            data.WalkInPool.Concat(data.AmbulancePool).Concat(data.TraumaFlightPool).Distinct();

        private static void SetPatient(PatientDef patient, string field, JsonElement value)
        {
            switch (field)
            {
                case "startingStability": patient.StartingStability = value.GetInt32(); break;
                case "decayPerTurn": patient.DecayPerTurn = value.GetInt32(); break;
                case "reputationReward": patient.ReputationReward = value.GetInt32(); break;
                case "triageLevel": patient.TriageLevel = value.GetInt32(); break;
                default: throw new ArgumentException($"--cards: patient field '{field}' can't be overridden (on {patient.Name}).");
            }
        }

        private static CardDef Find(GameData data, string name) =>
            data.AllCards.Values.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"--cards: no card named '{name}'.");

        private static void Set(CardDef card, string field, JsonElement value)
        {
            switch (field)
            {
                case "apCost": card.ApCost = value.GetInt32(); break;
                case "reputationCost": card.ReputationCost = value.GetInt32(); break;
                case "cardsToDraw": card.CardsToDraw = value.GetInt32(); break;
                case "powerTier": card.PowerTier = value.GetInt32(); break;
                case "successChance": card.SuccessChance = value.GetSingle(); break;
                case "exhaustsOnUse": card.ExhaustsOnUse = value.GetBoolean(); break;
                case "upgradeCost": card.UpgradeCost = value.GetInt32(); break;
                case "upgradeTokenCost": card.UpgradeTokenCost = value.GetInt32(); break;
                case "upgradeTokenAnyColour": card.UpgradeTokenAnyColour = value.GetBoolean(); break;
                case "trashRedTapeOnly": foreach (TrashEffect e in card.Effects.OfType<TrashEffect>()) e.RedTapeOnly = value.GetBoolean(); break;
                case "exhaustsAtShiftEnd": card.ExhaustsAtShiftEnd = value.GetBoolean(); break;
                case "addGainAp": card.Effects.Add(new GainApEffect { Amount = value.GetInt32() }); break;
                case "healAmount":
                    foreach (HealEffect e in AllEffects(card.Effects).OfType<HealEffect>()) e.Amount = value.GetInt32();
                    break;
                // Same rule as ActionCardSO.marketPriceOverride: 0 means "use the formula".
                case "price": card.PriceOverride = value.GetInt32() > 0 ? value.GetInt32() : (int?)null; break;
                case "type": card.Type = Enum.Parse<CardType>(value.GetString(), true); break;
                case "tags":
                    card.Tags = value.EnumerateArray().Select(t => Enum.Parse<CardTag>(t.GetString(), true)).ToList();
                    break;
                case "effects":
                    card.Effects = value.EnumerateArray().Select(t => ParseEffect(t.GetString())).ToList();
                    break;
                case "cleanseRepPerCard":
                    foreach (CleanseRedTapeEffect e in card.Effects.OfType<CleanseRedTapeEffect>()) e.RepPerCard = value.GetInt32();
                    break;
                default:
                    throw new ArgumentException($"--cards: '{field}' can't be overridden (on {card.Name}).");
            }
        }

        /// <summary>
        /// One effect from a short spec, for "effects" overrides: ap:N, rep:N, draw:N, diagnose:T, cure:T, heal:N, pause,
        /// trash (any card), trashRedTape, cleanse:N, ward:&lt;spec&gt; (every Ward patient), choice:&lt;spec&gt;|&lt;spec&gt;,
        /// either:REP,AP. Only effects the game already has as CardEffectSOs.
        /// </summary>
        public static EffectDef ParseEffect(string spec)
        {
            if (spec.StartsWith("ward:", StringComparison.Ordinal)) return new WardWideEffect { PatientEffect = ParseEffect(spec.Substring(5)) };
            if (spec.StartsWith("choice:", StringComparison.Ordinal))
            {
                string[] parts = spec.Substring(7).Split('|');
                return new ChoiceEffect { OptionA = ParseEffect(parts[0]), OptionB = ParseEffect(parts[1]), LabelA = parts[0], LabelB = parts[1] };
            }
            string[] kv = spec.Split(':');
            int N(int fallback) => kv.Length > 1 ? int.Parse(kv[1]) : fallback;
            switch (kv[0])
            {
                case "ap": return new GainApEffect { Amount = N(1) };
                case "rep": return new GainReputationEffect { Amount = N(1) };
                case "draw": return new DrawCardsEffect { Amount = N(1) };
                case "diagnose": return new DiagnoseEffect { MaxTier = N(3) };
                case "cure": return new CureEffect { MaxTier = N(3) };
                case "heal": return new HealEffect { Amount = N(1) };
                case "pause": return new PauseEffect();
                case "trash": return new TrashEffect { RedTapeOnly = false };
                case "trashRedTape": return new TrashEffect { RedTapeOnly = true };
                case "cleanse": return new CleanseRedTapeEffect { RepPerCard = N(1) };
                case "either":
                {
                    string[] v = kv[1].Split(',');
                    return new EitherOrEffect { Reputation = int.Parse(v[0]), Ap = int.Parse(v[1]) };
                }
                default: throw new ArgumentException($"--cards: unknown effect '{spec}'.");
            }
        }

        private static string EffectText(EffectDef e) => e switch
        {
            GainApEffect a => "ap:" + a.Amount,
            GainReputationEffect r => "rep:" + r.Amount,
            DrawCardsEffect d => "draw:" + d.Amount,
            DiagnoseEffect d => "diagnose:" + d.MaxTier,
            CureEffect c => "cure:" + c.MaxTier,
            HealEffect h => "heal:" + h.Amount,
            PauseEffect => "pause",
            TrashEffect t => t.RedTapeOnly ? "trashRedTape" : "trash",
            CleanseRedTapeEffect c => "cleanse:" + c.RepPerCard,
            WardWideEffect w => "ward:" + EffectText(w.PatientEffect),
            ChoiceEffect c => "choice:" + EffectText(c.OptionA) + "|" + EffectText(c.OptionB),
            EitherOrEffect e2 => $"either:{e2.Reputation},{e2.Ap}",
            _ => e.GetType().Name
        };

        /// <summary>Every effect, including those inside Ward-wide and Choice effects.</summary>
        private static IEnumerable<EffectDef> AllEffects(IEnumerable<EffectDef> effects)
        {
            foreach (EffectDef e in effects)
            {
                yield return e;
                if (e is WardWideEffect w && w.PatientEffect != null)
                    foreach (EffectDef inner in AllEffects(new[] { w.PatientEffect })) yield return inner;
                if (e is ChoiceEffect c)
                    foreach (EffectDef inner in AllEffects(new[] { c.OptionA, c.OptionB }.Where(x => x != null))) yield return inner;
            }
        }

        private static string Describe(CardDef card, string field) => field switch
        {
            "apCost" => card.ApCost.ToString(),
            "reputationCost" => card.ReputationCost.ToString(),
            "cardsToDraw" => card.CardsToDraw.ToString(),
            "powerTier" => card.PowerTier.ToString(),
            "successChance" => card.SuccessChance.ToString("0.##"),
            "exhaustsOnUse" => card.ExhaustsOnUse.ToString(),
            "upgradeCost" => card.UpgradeCost.ToString(),
            "upgradeTokenCost" => card.UpgradeTokenCost.ToString(),
            "upgradeTokenAnyColour" => card.UpgradeTokenAnyColour.ToString(),
            "trashRedTapeOnly" => string.Join(",", card.Effects.OfType<TrashEffect>().Select(e => e.RedTapeOnly)),
            "exhaustsAtShiftEnd" => card.ExhaustsAtShiftEnd.ToString(),
            "addGainAp" => string.Join(",", card.Effects.OfType<GainApEffect>().Select(e => e.Amount)),
            "healAmount" => string.Join(",", AllEffects(card.Effects).OfType<HealEffect>().Select(e => e.Amount)),
            "price" => card.MarketPrice.ToString(),
            "type" => card.Type.ToString(),
            "tags" => string.Join(",", card.Tags),
            "effects" => string.Join(", ", card.Effects.Select(EffectText)),
            "cleanseRepPerCard" => string.Join(",", card.Effects.OfType<CleanseRedTapeEffect>().Select(e => e.RepPerCard)),
            _ => "?"
        };
    }
}
