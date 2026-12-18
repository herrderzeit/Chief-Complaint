# Accreditation inspections prototype (2026-12-18)

Prototype of a new win condition: instead of surviving 15 shifts, an inspector checks the hospital at the end of
every 5th shift, four times (shifts 5, 10, 15, 20), with harder criteria each time. Simulator only; the game is
unchanged. All runs: smart bot, 2,000 runs, seed 1, current project data. The bot does not know about the
inspections, so these are pass rates for ordinary good play, not for a player preparing for them.

Config (all off by default, `InspectionEveryNShifts=0`): `InspectionEveryNShifts`, `InspectionCount`,
`InspectionFailEndsRun`, `InspectionFailReputationPenalty`, `InspectionPassFundingGrant`, and one comma-separated
list per criterion: `InspectionMinReputation`, `InspectionMaxCodeBlue` (patients at or below the low-stability
threshold), `InspectionMinUpgradedCards` (Tier 2+), `InspectionMinTier3Cards`, `InspectionMinCuresSinceLast`,
`InspectionMaxDeathsSinceLast`.

## What a run looks like at each inspection (no criteria enforced)

p10 / p50 / p90 over the runs that reached it.

| Inspection | Reputation | Code Blue | Tier 2+ cards | Tier 3 cards | Cures since last | Deaths since last |
|---|---|---|---|---|---|---|
| 1 (shift 5) | 10 / 12 / 14 | 0 / 0 / 0 | 2 / 3 / 4 | 0 / 0 / 0 | 3 / 4 / 6 | 0 / 0 / 0 |
| 2 (shift 10) | 13 / 15 / 15 | 0 / 0 / 1 | 3 / 5 / 7 | 0 / 0 / 1 | 2 / 3 / 5 | 0 / 0 / 0 |
| 3 (shift 15) | 6 / 15 / 15 | 0 / 2 / 4 | 4 / 6 / 9 | 0 / 0 / 1 | 2 / 3 / 5 | 0 / 0 / 1 |
| 4 (shift 20) | 3 / 8 / 15 | 1 / 3 / 5 | 5 / 8 / 11 | 0 / 1 / 1 | 2 / 3 / 4 | 0 / 2 / 3 |

Even with no criteria, only 41.7% of runs survive 20 shifts (the 15-shift game: 90.6%). Losses climb from shift 15
on, mostly patients dying with their own Reputation penalty (47.5%) and diversions (10.6%).

## Results

| Variant | Win rate | Inspection pass rate when reached (1 / 2 / 3 / 4) |
|---|---|---|
| First-draft criteria (Rep 6/8/10/12, cures 2/4/5/6, ...), fail ends run | 0.0% | 100% / 47% / 4% / 0% |
| Tuned criteria, every 5 shifts, fail ends run | 13.0% | 94% / 79% / 59% / 43% |
| Tuned criteria, every 4 shifts (16-shift run), fail ends run | 22.9% | 88% / 71% / 81% / 46% |
| Tuned, every 5, +6 Funding per pass | 9.6% | 94% / 80% / 52% / 36% |
| Tuned, every 5, +6 Funding per pass, a fail costs 3 Rep | 29.2% | 94% / 77% / 47% / 34% |

Tuned criteria, per inspection: Reputation ≥ 8 / 10 / 8 / 6; Code Blue ≤ 1 / 1 / 2 / 3; Tier 2+ cards ≥ 2 / 4 / 5 / 6;
Tier 3 cards ≥ 0 / 0 / 0 / 1; cures since last ≥ 3 / 2 / 2 / 2; deaths since last ≤ 1 / 1 / 1 / 2.

## Findings

- The first-draft cure quotas were far too high: a run cures about 3 patients per 5 shifts, not 4 to 6.
- Code Blue is the hardest late check (fails 33% of third and 25% of fourth inspections): by shift 15 the board
  usually has 2 or more patients at low stability.
- Tier 3 cards barely exist for the bot (median 0 at shift 15, 1 at shift 20), so a Tier 3 requirement only fits
  the final inspection, if at all.
- The biggest problem is not the inspections but run length: shifts 16 to 20 kill most runs on their own. A
  20-shift run needs the late game eased (fewer or slower Trauma Flights, more beds, or pass rewards that heal or
  calm the board) before inspection criteria can be tuned properly.
- A Funding grant for passing doesn't help the bot; it spends greedily on cards and the deaths come from the board.

## Follow-up: Ambulances from shift 5, Trauma Flights from shift 15 (shift-only unlocks)

`--set AmbulanceCureThreshold=999 --set TraumaFlightCureThreshold=999 --set AmbulanceShiftThreshold=5 --set TraumaFlightShiftThreshold=15`
(cures no longer bring either pool forward).

| Variant | Win rate | Pass rate when reached (1 / 2 / 3 / 4) |
|---|---|---|
| No criteria (survival only) | 77.9% (was 41.7%) | all pass |
| Cures still unlock early, Trauma Flights not before shift 15, no criteria | 71.5% | all pass |
| Tuned criteria, fail ends run | 39.0% (was 13.0%) | 94% / 88% / 87% / 58% |
| Tuned, final inspection eased (Code Blue ≤ 4, no Tier 3 needed) | 53.9% | 94% / 88% / 87% / 80% |

Holding Trauma Flights back to shift 15 is what makes a 20-shift run survivable: the late-game deaths mostly came
from Trauma Flights piling up from shift 10. The final inspection's Tier 3 requirement and tight Code Blue limit
were its main failures; easing them gives a run that is won a little over half the time by the bot.

## Follow-up: when should Trauma Flights start? (shift-only unlocks, Ambulances at 5)

| Trauma Flights from | Survival only | With the eased criteria | Pass rate when reached (1 / 2 / 3 / 4) |
|---|---|---|---|
| Shift 10 | 51.7% | 25.4% | 94% / 88% / 70% / 60% |
| Shift 12 | 59.4% | 32.7% | 94% / 88% / 78% / 65% |
| Shift 15 | 77.9% | 53.9% | 94% / 88% / 87% / 80% |

With shift 10, two inspection periods (shifts 10 to 20) carry Trauma Flights, and the board wears down: Code Blue
fails 24% of third inspections and Reputation 22% of fourth.
