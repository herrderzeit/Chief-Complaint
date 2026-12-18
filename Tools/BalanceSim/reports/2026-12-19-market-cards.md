# Market cards: are they worth buying? (2026-12-19)

## Question

The smart bot wins 54% of runs; a "saver" bot that plays the board identically but keeps its Funding for
upgrades (market cards only for low Reputation or Red Tape removal) wins 89%. Which market cards cost runs?

## Method

New bot `saver` (`SaverPurchases`), plus the experiment form `saver+<card>`: the saver also buys up to two
copies of one market card whenever no upgrade is affordable. 2,000 runs each, seeds 1..2000, game rules as
committed (Accreditation Inspections, Ambulances at shift 5, Trauma Flights at 15). The built-in focus test
(`report`) no longer says anything: buying from a single group can't meet the inspections' upgraded-card
checks, so every focus group wins 0%.

## Results

Baseline `saver`: **89.3% ± 1.4%**, deck of 10.6 cards at shift 20.

| Card added | Cost | Bought / run | Win rate | Change | Deck at shift 20 |
|---|---|---|---|---|---|
| Agency Nurse | 5F | 1.37 | 68.3% | **-21.0** | 12.1 |
| Ward Round | 6F | 1.02 | 76.3% | **-13.0** | 11.8 |
| Sharps Bin | 5F | 1.83 | 80.1% | **-9.2** | 10.7 |
| Compliance Audit | 2F | 1.76 | 81.3% | **-8.0** | 11.5 |
| Shift Handover | 10F | 0.39 | 85.5% | -3.8 | 10.9 |
| Blood Bank | 4F | 0.90 | 86.4% | -2.9 | 10.9 |
| Grateful Patient | 6F | 0.37 | 87.8% | -1.5 | 10.6 |
| Stat Labs | 7F | 0.26 | 89.1% | 0 | 10.9 |
| Double Shift | 9F | 0.07 | 89.2% | 0 | 10.6 |
| Crash Cart | 11F | 0.01 | 89.3% | 0 | 10.6 |
| Trauma Team | 10F | 0.02 | 89.3% | 0 | 10.6 |
| Damage Control Surgery | 10F | 0.02 | 89.3% | 0 | 10.6 |

The smart bot buys Agency Nurse in 92% of runs (1.8 copies), which alone explains much of its gap to the saver.

## Findings

- **No market card helps.** The cheap ones (2-6F) are bought often and all cost runs; the strong ones (7-11F)
  are almost never affordable once upgrades are funded, so they change nothing.
- **Upgrades beat new cards.** An upgrade replaces a card, so the deck stays small and every draw gets better.
  A market card adds a card, so every draw gets a little worse; it has to be much stronger than an average
  card in the deck to pay for that, and none of the cheap ones is.
- **Agency Nurse** (1 AP: pause decay, heal 1) is the worst: it spends AP that would otherwise diagnose or cure.
- **Ward Round** (0 AP: diagnose Tier 1 symptoms on the Ward) only does what Initial Assessment already does.
- **Sharps Bin and Compliance Audit** only work on Red Tape. Beyond the copies that Red Tape needs, they are
  dead cards (the saver already buys them when Red Tape is in the deck).
- **The inspections were tuned against the smart bot (54%).** A player who saves for upgrades passes 95-99%
  of inspections, so they are easier than intended for careful play.

## Possible fixes (not yet tested)

1. Make the cheap cards worth a slot: Agency Nurse at 0 AP or heal 2-3; Ward Round diagnosing up to Tier 2.
2. Offer Red Tape removal only while the deck holds Red Tape, or give those cards "draw 1" so they never sit dead.
3. Make one strong card reachable mid-run (Stat Labs or Double Shift around 5-6F).
4. Retune the inspections against the saver bot, or add a deck-thinning option so the market is a real choice.

## Follow-up: a revamped market (`experiments/market-revamp.json`)

Test: `saver+<card>!` buys two copies at the first chance, ahead of the next upgrade, so it measures the card
*instead of* an upgrade. A card passes when it is bought in nearly every run and the change is within about
3 points of 0. Win rates are 2,000 runs each (about ±1.4 points). Only effects the game already has.

| Card | Revamp | Price | Bought / run | Change (now) | Change (revamp) |
|---|---|---|---|---|---|
| Agency Nurse | 0 AP, heal 2 or pause, draw 1, Nurse | 6 | 1.99 | -35.3 | -0.2 |
| Ward Round | 1 AP, diagnose up to Tier 2 on every Ward patient | 7 | 2.00 | -36.0 | +2.3 |
| Stat Labs | 0 AP, diagnose up to Tier 3, no fail chance | 7 | 1.88 | -10.2 | -1.4 |
| Shift Handover | 0 AP, draw 2 | 6 | 1.99 | -17.3 | -2.3 |
| Double Shift | 0 AP, +2 AP, draw 1, keeps | 8 | 1.79 | -4.7 | -2.1 |
| Grateful Patient | 0 AP, 2 Rep or 2 AP, draw 1, keeps | 7 | 1.86 | -16.2 | -3.7 |
| Blood Bank | 0 AP, heal 2 on every Ward patient, keeps | 7 | 1.85 | -11.1 | -3.1 |
| Compliance Audit | 0 AP, clear Red Tape (+1 Rep each), draw 1, keeps | 3 | 1.92 | -13.1 | -3.1 |
| Sharps Bin | 0 AP, bin a Red Tape card, draw 1, keeps | 3 | 2.91 | -16.9 | -6.8 (situational) |
| Crash Cart, Trauma Team, Damage Control Surgery | unchanged, price 8 | 8 | 1.3 | ~0 | ~0 |

All revamped cards are Tier 2, so they count towards the inspections' "Tier 2+ cards" check like an upgrade does
(a Tier 1 market card bought early made inspections 1 and 2 fail on that check). Whole market: the smart bot rises
from **53.9% to 88.1%**, level with the saver (88.2%): buying from the market is no longer a trap.

Design rules that came out of it:
- **Free actions that replace themselves** (0 AP, draw 1) cost nothing to hold, so they never weaken the deck.
- **One-use cards leave the deck**, so they no longer count for the inspection; revamped cards are kept.
- **Sharps Bin stays situational**: the game only lets a Red-Tape bin target a Red Tape card in hand, so it is dead
  without one. Fine as a cheap counter, not as a general buy.

Simulator changes made for this: `--cards` accepts `effects`, `tags`, `type` and `price` (a prototype-only fixed
price); `saver+<card>!` buys ahead of upgrades; the bot now plays a free draw card whose clean-up has nothing to do.

Still needed before this moves into the game:
1. **Prices.** The game prices market cards by formula, which would charge 10-14F for these Tier 2, 0 AP, draw
   cards. Either add an optional per-card price to `ActionCardSO` (simplest) or lower the formula's Tier 2 and draw terms.
2. **Inspections.** Good play now wins about 88% with either shopping style, so the inspection checks need retuning
   for the intended difficulty.

Side test: Surgical Intervention at 1 AP instead of 2 changes nothing measurable (saver 89.6% vs 89.3%,
smart 54.2% vs 53.9%).
