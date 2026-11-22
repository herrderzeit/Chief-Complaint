# On Shift pile (2026-11-22)

Change: played cards go On Shift until End Shift; every draw may reshuffle the discard pile (previously mid-shift draws never reshuffled).
This removes the "+AP, draw 1" loop guard's side effect (no cards for the rest of the shift once the draw pile ran out) without allowing a loop: each card works at most once per shift.

5000 runs per bot, `run --bot <bot> --runs 5000`:

| Bot | Before (handover roll) | After | Target |
|---|---|---|---|
| nobuy | 26.6% | 26.3% ± 1.2% | 20–27% |
| randombuy | 60.2% | 61.3% ± 1.4% | — |
| smart | 85.3% | 86.6% ± 0.9% | 85–92% |

Small gains for bots that buy (bigger decks reach the reshuffle mid-shift more often); within targets, so no data tuning.
The sim keeps Team Assessment automatic (the game now needs a click on the ready pair), as bots would always click it.
