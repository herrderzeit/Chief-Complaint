# Paramedic handover roll (2026-11-22)

## Goal
Ambulance and Trauma Flight patients no longer always (or never) arrive with a paramedic handover. Each arrival
rolls one of three outcomes, so diagnosis cards such as Consulting Specialist (Tier 3) stay useful:

| Outcome | What arrives diagnosed |
|---|---|
| Full | the primary (highest-tier) symptom, moved to the front (the old behaviour) |
| Rushed | only the minor symptoms below the primary's tier; the primary stays hidden |
| None | nothing |

Walk-Ins always roll None. A Rushed handover never reveals the primary (one-symptom or single-tier patients get 0).

## Lead (done)
- `Assets/Scripts/Cards/Data/HandoverRulesSO.cs`: `HandoverKind { None, Rushed, Full }`, `HandoverRulesSO` (weights
  per escalation type, `Roll(EscalationType, System.Random)`), static `Handover.Pick(full, rushed, none, rng)` and
  `Handover.RushedRevealCount(tiersSortedAscending)`.
- `PatientCardView.InitialiseCard(..., HandoverKind handover = None)` applies it and exposes `Handover`.
- `PatientDeckManager`: serialised `handoverRules` (in-memory default if empty), `HandoverRules`, `RollHandover(patient)`.
  `BoardManager.SpawnPatient` rolls and passes it.
- `PatientCardSO.arrivesWithHandover` is **removed** (asset YAML keys are harmless until re-saved).
- BalanceSim mirrors it: `GameConfig.Handover*Weight`, `Patient.Handover`, `Game.RollHandover`, loader reads
  `PatientDeckManager.handoverRules`; `PatientDef.ArrivesWithHandover` and the card-override key are removed.

## Tuned weights (BalanceSim, 5000 runs per bot)
Ambulance Full / Rushed / None = **7 / 20 / 73**; Trauma Flight = **65 / 20 / 15**.

| Bot | Before (fixed handovers) | After |
|---|---|---|
| nobuy | 27.2% ± 1.6 | 26.6% ± 1.2 |
| randombuy | 61.2% ± 1.7 | 60.6% ± 1.4 |
| smart | 85.7% ± 1.3 | 85.2% ± 1.0 |

## Needed
- **cc-medical-data-scraper:** `Assets/Data/Handover/HandoverRules.asset` with the tuned weights.
- **cc-unity-qa-tester:** fix the tests that used `arrivesWithHandover`, add roll tests (EditMode and BalanceSim).
- **Lead:** assign the asset to `PatientDeckManager.handoverRules` in MainBoard, save, play-mode check.
- Later (UI, optional): a "Handover" / "Rushed handover" label on the patient card.

## Data (cc-medical-data-scraper, done)
- Created `Assets/Data/Handover/` and `Assets/Data/Handover/HandoverRules.asset` (`HandoverRulesSO`,
  GUID `3a13994d024690d47aaab5810e7b2673`) via `unity command asset create` / `component set_field` in the live Editor.
- Weights written explicitly and read back from `component get_fields` and the YAML on disk: Ambulance Full / Rushed /
  None = 7 / 20 / 73; Trauma Flight = 65 / 20 / 15.
- The asset could only be created once the test compile errors (`arrivesWithHandover`) cleared and the domain reloaded.
- Clinical note: a rushed verbal handover realistically passes on the obvious findings (vital signs, visible injuries,
  treatment given on scene) while the underlying diagnosis usually needs emergency department assessment, so "Rushed
  reveals minor findings, not the primary" is plausible. Trauma Flight (aeromedical retrieval) crews often include a
  doctor or critical care paramedic, use a structured trauma handover and pre-alert a waiting trauma team, so more
  frequent full handovers is plausible. The 7% Ambulance full-handover rate is a game-balance abstraction; real road
  ambulance crews give a full handover far more often.
- **Lead:** assign the asset to `PatientDeckManager.handoverRules` in MainBoard (not done here, per brief).

## Tests (cc-unity-qa-tester, done)
Results: EditMode **682 / 682 passed** (616 before, minus 3 removed pins, plus 69 new tests in category "Handover"), with no console
errors after the run. BalanceSim.Tests **222 / 222 passed** (208 before, minus 1 pin, plus 15 new).

Fixed (they used the removed `arrivesWithHandover` field):
- `Assets/Tests/EditMode/CardDataValidationTests.cs`: removed `Handover_OnlyArthurMartinezAmongAmbulances`,
  `ArthurMiller_NoLongerArrivesWithHandover` and `Handover_EveryTraumaFlight_NoWalkIn`. Renamed
  `ArthurMartinez_IsATriageTwoAmbulanceWithHandover` to `ArthurMartinez_IsATriageTwoAmbulance` (the handover assert is gone).
  Added `Handover_ScenePatientDeckManager_GivesWalkInsNoHandover` and `Handover_SceneRules_UseTheTunedWeights`. Both use
  the MainBoard asset if it is assigned and the code defaults if not. They read the field through `SerializedObject`, so the
  lazy getter is never called on the scene.
- `PatientCardViewTests.cs` and `TeamAssessmentTests.cs` now pass `HandoverKind.Full` / `None` to `InitialiseCard`.
- `Tools/BalanceSim.Tests/ProjectDataTests.cs`: `Arthur_Martinez_is_a_triage_2_ambulance` (renamed) and
  `Handover_weights_match_the_CSharp_defaults` (`new GameConfig()` and the loaded config are both 7/20/73 and 65/20/15).
  `Missing_handover_rules_warning_only_when_the_scene_has_no_asset` expects the warning exactly when MainBoard.unity has
  no `handoverRules` guid that resolves to a `.meta` file. It passes now, while the scene has no asset assigned, and
  should still pass after the lead assigns it.
- `SupplyRoomEngineTests.cs` (both handover tests) and `EngineTests.Paging_costs_...` now force the Ambulance weights to one
  outcome. Ambulance fixtures roll a handover now, so without this the results depended on the seed.

New:
- `Assets/Tests/EditMode/HandoverTests.cs`:
  - `Handover.Pick`: all-zero or negative weights give None; a single weight gives only that outcome; seeded
    20,000-roll distributions land within 2 points of 7/20/73, 65/20/15 and 1/1/1.
  - `RushedRevealCount`: [1,1,3]→2, [1,3]→1, [1,2]→1, [1,2,3]→2, [3]→0, [2,2]→0, [1,3,3]→1, []→0.
  - `HandoverRulesSO`: the defaults, Walk-In always None for any weights, and each arrival reads its own weights.
  - `PatientDeckManager.RollHandover`: follows the assigned rules, a null patient gives None, and code defaults are used
    when no asset is assigned.
  - `InitialiseCard`:
    - Rushed reveals the Tier 1 symptoms and leaves the primary hidden and unmoved.
    - Full puts the primary first and reveals it.
    - None reveals nothing.
    - A pooled card resets its handover.
    - Rushed never fully diagnoses a patient, checked over 38 tier mixes: every pair and triple, plus a lone T1 and a lone T3.
- `Tools/BalanceSim.Tests/HandoverEngineTests.cs`: the weights are forced with `GameConfig.Set` (the `--set` path).
  - Rushed on an Ambulance (T1+T2) reveals 1; Rushed on a Trauma Flight (T1,T1,T3) reveals 2, with the primary hidden.
  - Rushed reveals 0 for a single symptom or a single tier.
  - Full puts the primary first and reveals it; None leaves the patient sorted and undiagnosed.
  - Walk-Ins get None even with only-Full or only-Rushed weights; all-zero weights give None.
  - With the default weights, 3,000 seeded spawns land within 3 points of the tuned split.

For cc-card-engine-specialist (production code, not changed):
- `PatientDeckManager.handoverRng` is an unseeded `new System.Random()` with no way to inject one. In-game rolls can't
  be reproduced. The tests get around it with weights that allow only one outcome. A seedable RNG (or a `Roll` overload
  that takes one) would make spawn tests deterministic.
- The `HandoverRules` getter writes a `CreateInstance` into the serialised `handoverRules` field when it is empty. If
  Editor code calls it on the scene object outside Play mode, the open scene holds a non-persistent reference. That
  instance is also never destroyed. A private cached default would avoid both.
- `Tools/BalanceSim/src/Data/CardOverrides.cs:20` still gives `"arrivesWithHandover": false` as its example patient
  override, but that key was removed.

## Lead (final)
- `HandoverRules.asset` assigned to `PatientDeckManager.handoverRules` in MainBoard (scene saved; it had no unsaved edits).
- QA follow-ups: the rules getter no longer writes a temporary instance into the serialised field (private `DontSave`
  default, destroyed in `OnDestroy`); the stale `arrivesWithHandover` example in `CardOverrides.cs` is fixed. Left as is:
  the in-game handover RNG is unseeded (tests force single-outcome weights instead).
- Checks: EditMode 682/682, PlayMode 7/7, BalanceSim.Tests 222/222, no console errors. Play mode: 3,000 real rolls per
  type gave Walk-In 0/0/100, Ambulance 6.4/20.8/72.8, Trauma Flight 65.7/19.5/14.8; a rushed Trauma Flight showed its
  two Tier 1 symptoms and kept the Tier 2 primary hidden in the centre.
- Report: `Tools/BalanceSim/reports/2026-11-22-handover-roll.md` (4000 runs): nobuy 26.6%, randombuy 60.2%, smart 85.3%.
  The focus experiment's Consulting Specialist upgrade path is unchanged (80.7% vs 80.8%); smart-bot Stat Labs buying
  rose slightly (60.5% to 63.1% of runs).

## UI (cc-ui-ux-specialist, done)
- New `Assets/Scripts/UI/HandoverBadge.cs` (`ChiefComplaint.UI.HandoverBadge`): a world-space label on each patient card,
  built like `IntakeCoverBadge` (9-sliced white `SpriteRenderer` plus a `TextMeshPro` label, a child of the card, drawn at
  orders 3/4 on the name text's sorting layer). Full shows green "Handover", Rushed shows amber "Rushed Handover", None
  shows nothing, so Walk-Ins never get one. The cover badge uses the same colours.
- Bootstraps itself on `sceneLoaded` when a `GameManager` exists (it doesn't go through `IntakeSlip`, which needs
  `IntakeManager`). No scene or prefab edits: `Patient_Card_Prefab.prefab` and MainBoard were not touched. Card scale is still 1.
- Placement (card space, card spans ±1.6 × ±2.1): centre (-0.70, 1.98), size 1.7 × 0.26, so x -1.55..0.15 and
  y 1.85..2.11. This is the top band left of the cover badge, sharing its top edge. Measured clearances:
  - Triage circle: top at 1.85, which the badge touches but doesn't overlap.
  - Name text: top at 1.80.
  - Cover badge: starts at x 0.30, a 0.15 gap.
  - Label text: "Rushed Handover" is x -1.37..-0.02.
- Hook: there is no "patient arrived" event. `OnShiftChanged` and `OnPhaseChanged` fire before `SpawnPatient`, and pooled
  cards are re-initialised in place. So `LateUpdate` makes an allocation-free pass over `GameManager.boardManager.ActivePatients`
  and only touches a label when a card's `Handover` differs from what it shows. Labels are created lazily, only for
  Full or Rushed.
- Checks: the recompile succeeded and the Editor reports no compile failure. EditMode 682/682. Console:
  - The only error this session is "Command 'capture game_view' failed: No camera found to capture". It came from one of
    my capture calls, made before its temporary camera existed, not from game code.
  - Error Pause is on in the Editor, so that error paused play mode until I resumed it.
  - The older `arrivesWithHandover` compile errors in the log date from before QA's test fix (21:54).
- Drag: `DraggablePatient` raises the card's root `SortingGroup`, so the label rises with a dragged card.
- Play mode:
  - Walk-Ins showed no label.
  - Forced Full and Rushed showed correctly in Triage and after admission to a Ward bed, beside the cover badge.
  - Forcing None hid the label.
  - A card released through `Refer()` to the pool and reused by `SpawnPatient` for a Walk-In came back with the label hidden.
  - Captures are in the project's `Temp/` (`handover_triage_zoom.png`, `handover_ward_zoom.png`, full board
    `handover_triage.png`, `handover_ward.png`). Unity clears `Temp/` when it quits.
  - The Rushed capture is a single Tier I patient, so the label says "Rushed Handover" but nothing is revealed. That
    is correct by the mechanic (a single tier reveals 0). The lead may want to decide whether to hide the label when
    the reveal count is 0; the code is unchanged.
- Not verified: a naturally rolled handover on a real Ambulance or Trauma Flight (the run was still in the Walk-In phase;
  the label only reads `Handover`, so this should behave the same).
- **For the lead (optional):**
  - A `BoardManager.OnPatientSpawned(PatientCardView)` event, raised after `InitialiseCard`, would let the label
    refresh on arrival instead of each frame. The `LateUpdate` pass would still be useful for direct `InitialiseCard` calls.
  - The Ward ghost (`SpawnGhostInWard`) is an `Instantiate` of the card, so it copies whichever labels are active at
    that moment, the cover badge included. That existing behaviour is unchanged.
