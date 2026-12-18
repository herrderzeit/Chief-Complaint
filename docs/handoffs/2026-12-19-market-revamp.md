# Market revamp and fixed market prices (2026-12-19)

## Goal

Make every R&D market card about as useful as an upgrade, so buying from the market is a real choice rather than
a trap. Prototyped in `Tools/BalanceSim` (`experiments/market-revamp.json`, report
`Tools/BalanceSim/reports/2026-12-19-market-cards.md`): with the revamp the smart bot wins 88% instead of 54%,
level with a player who only buys upgrades. Also: Surgical Intervention drops from 2 AP to 1 AP.

## Decisions (made with the user)

- Prices are fixed per card with a new optional field, `ActionCardSO.marketPriceOverride` (0 = use the formula).
  The formula stays as the default and as a starting point (`ActionCardSO.FormulaMarketPrice()`).
- Only effects the game already has. Every revamped card is Tier 2 (counts for the inspections' "Tier 2+ cards"),
  and none of them is one-use.

## Plan

1. **cc-card-engine-specialist (lead): done.** `marketPriceOverride` + `FormulaMarketPrice()` on `ActionCardSO`;
   `CalculateMarketPrice()` returns the override when set (Red Tape always 0). The simulator reads the field
   (`ProjectLoader`) into `CardDef.PriceOverride`.
2. **cc-medical-data-scraper:** the card assets below.
3. **cc-unity-qa-tester:** tests for the override and the new card numbers.
4. **Lead:** recompile, all tests, re-run the simulator against the real assets, check the market in play mode.

## Card spec (`Assets/Data/Actions/Market/`, plus two upgrade cards)

Unless stated: `powerTier: 2`, `exhaustsOnUse: 0`, `exhaustsAtShiftEnd: 0`, `successChance: 1`, `reputationCost: 0`.

| Card | apCost | cardsToDraw | Effects | Tags | marketPriceOverride |
|---|---|---|---|---|---|
| Agency Nurse | 0 | 1 | Choice: A = Heal 2 ("Restore 2 Stability"), B = Pause ("Pause decay") | Nurse | 6 |
| Ward Round | 1 | 0 | Ward-wide Diagnose (up to Tier 2) | (keep) | 7 |
| Stat Labs | 0 | 0 | Diagnose (up to Tier 3) | (keep) | 7 |
| Shift Handover | 0 | 2 | none | (keep) | 6 |
| Double Shift | 0 | 1 | Gain 2 AP | (keep) | 8 |
| Grateful Patient | 0 | 1 | Either/Or: 2 Reputation or 2 AP | (keep) | 7 |
| Blood Bank | 0 | 0 | Ward-wide Heal 2 | (keep) | 7 |
| Compliance Audit | 0 | 1 | Cleanse Red Tape, +1 Rep per card | (keep) | 3 |
| Sharps Bin | 0 | 1 | Trash, Red Tape only | (keep) | 3 |
| Crash Cart | unchanged | unchanged | unchanged | unchanged | 8 |
| Trauma Team | unchanged | unchanged | unchanged | unchanged | 8 |
| Damage Control Surgery | unchanged | unchanged | unchanged | unchanged | 8 |

Upgrade cards:
- **Philanthropist** (Grateful Patient's upgrade): `powerTier: 3`, `apCost: 0`, `cardsToDraw: 1`, not one-use,
  Either/Or 3 Reputation or 3 AP, no override. Grateful Patient's `upgradeCost` follows the existing rule:
  round(0.6 × Philanthropist's price).
- **Surgical Intervention** (`Upgrade/Starter/Card_T3_SurgicalIntervention.asset`): `apCost: 1`. Specialised Care's
  `upgradeCost` must still equal round(0.6 × Surgical Intervention's price).

`rulesText` must match each new card (Australian English); keep the flavour text unless it now contradicts the card.

## Log

(Each role appends what it did and anything it needs from others.)

### cc-medical-data-scraper (2026-12-19)

Applied the card spec through the live Editor (`script eval`, no YAML hand-edits, no scenes touched).

- **Changed:** all 12 assets in `Assets/Data/Actions/Market/`, `Assets/Data/Actions/Upgrade/Market/Card_Philanthropist.asset`,
  `Assets/Data/Actions/Upgrade/Starter/Card_T3_SurgicalIntervention.asset`. Specialised Care unchanged.
- **Effect sub-assets:** Agency Nurse has a new `Choice` (A = `Heal2`, which was `Heal1` changed to 2; B = `Pause`). Grateful
  Patient (`EitherOr2Rep2AP`) and Philanthropist (`EitherOr3Rep3AP`) had their `GainReputationEffect` replaced. Blood Bank's
  `Heal3` is now `Heal2`. Ward Round's inner `Diagnose` is now Tier 2. Double Shift's `GainAPEffect` is now 2. I checked
  every edited card for orphaned sub-assets and found none.
- **Rules text** rewritten for every revamped card. Compliance Audit's flavour text now spells "materialises".
- **For QA, new prices** (`CalculateMarketPrice()`, override / formula):
  - Agency Nurse 6 / 12, Ward Round 7 / 7, Stat Labs 7 / 9, Shift Handover 6 / 13.
  - Double Shift 8 / 12, Grateful Patient 7 / 12, Blood Bank 7 / 8.
  - Compliance Audit 3 / 11, Sharps Bin 3 / 10.
  - Crash Cart 8 / 11, Trauma Team 8 / 10, Damage Control Surgery 8 / 10.
  - Philanthropist 17 (formula, no override), Surgical Intervention 12 (formula, was 11).
- **For QA, upgrade costs:**
  - Grateful Patient `upgradeCost` goes from **7 to 10** (0.6 × 17 = 10.2). Its token cost (2, any colour) is unchanged.
  - Specialised Care stays **7** (0.6 × 12 = 7.2).
- **Simulator** against the real assets (2000 runs): smart **87.4% ± 1.5%**, saver **88.1% ± 1.4%**. The prototype gave
  88.1% / 88.2%, so both are within noise.
- **For the lead:** Agency Nurse now has the `Nurse` tag (per the spec), so it can pair with a Doctor for Team Assessment.
  Please confirm that is intended.

### cc-unity-qa-tester (2026-12-19)

Updated the tests that pinned the old card numbers, and added tests for the price override. No production code or data changed.

- **Results:** EditMode **848/848** pass (was 825, of which 20 failed: one Agency Nurse case removed, 24 added). Console has no errors.
  BalanceSim.Tests **227/227** pass (`dotnet test Tools/BalanceSim.Tests -c Release`; was 25 failing). PlayMode not run.
- **Files:** `Assets/Tests/EditMode/CardDataValidationTests.cs`, `Assets/Tests/EditMode/ActionCardSOTests.cs`,
  `Tools/BalanceSim.Tests/ProjectDataTests.cs`, `Tools/BalanceSim.Tests/TrashEngineTests.cs`, new `Tools/BalanceSim.Tests/MarketPriceEngineTests.cs`.
- **Updated to the spec:** the market card prices, plus the AP, tier, draws and exhaust values of Agency Nurse, Double Shift, Sharps Bin,
  Ward Round, Compliance Audit and Shift Handover. Also Philanthropist at 17, Surgical Intervention at 1 AP for 12, and Grateful Patient's upgrade
  cost 7 → 10 (tests renamed `...ForTen` / `..._for_10`). Removed Agency Nurse from the "heal and pause, no choice" cases, since it is now a Choice.
- **Added:**
  - Agency Nurse Choice (Heal 2 / Pause). Ward Round's Ward-wide Diagnose at Tier 2. Stat Labs Diagnose at Tier 3. Blood Bank Ward-wide Heal 2.
  - Grateful Patient and Philanthropist Either/Or (2/2 and 3/3).
  - "Revamped market cards are Tier 2 and reusable".
  - `marketPriceOverride` asserted per card.
  - ActionCardSO override tests: an override wins, 0 falls back, Red Tape stays 0, `FormulaMarketPrice` ignores the override.
  - Sim: the market pool is exactly the 12 cards at their fixed prices. Upgrade-only cards use the formula. `PriceOverride` and Red Tape engine tests.
- **For cc-card-engine-specialist:**
  1. `CardOverrides` `healAmount` only edits top-level `HealEffect`s, so it now silently does nothing on Agency Nurse (heal inside the Choice)
     and Blood Bank (Ward-wide heal). `experiments/market-revamp.json` doesn't use it, so it has no effect today.
     I moved the override test to Registered Nurse.
  2. In the simulator, a `--cards` `"price": 0` sets `PriceOverride = 0` and makes the card free. In Unity, 0 means "use the formula".
     The loader maps 0 to null, so real data is fine.

### cc-card-engine-specialist, result (2026-12-19)

- Agency Nurse's Nurse tag is intended (it was in the spec): it can pair with a Doctor for Team Assessment.
- Fixed the two simulator points QA raised: `--cards` "price" of 0 now means "use the formula" (same as the game), and
  `healAmount` also reaches heals inside Ward-wide and Choice effects.
- Checks: Unity compiles with no errors; EditMode 848/848, PlayMode 8/8, BalanceSim tests 227/227. The R&D market in
  play mode shows the new rules text and prices (Sharps Bin 3, Agency Nurse 6, Shift Handover 6, Ward Round 7), and the
  later piles still unlock with Ambulances and Trauma Flights.
- Not done yet: the Accreditation Inspections were tuned for a 54% win rate; good play now wins about 88%.
