# Accreditation inspections

## Plan (lead: cc-card-engine-specialist)
- Goal: replace "survive 15 shifts" with four Accreditation Inspections. An inspector checks the hospital at the end
  of shifts 5, 10, 15 and 20; failing any check ends the run, passing the fourth wins. Ambulances arrive from
  shift 5 and Trauma Flights from shift 15, by shift only (cures no longer bring them forward).
- Decisions already made (with the user, 2026-12-18):
  - A failed inspection ends the run ("Failed accreditation" game over).
  - The next inspection's checklist is always visible on the HUD, each check ticked or crossed live.
  - Passing gives no reward; it keeps the run going, and the fourth pass wins.
  - Five checks per inspection (the simulator showed a Tier 3 requirement is too hard, so there is none):

    | Check | Insp. 1 (shift 5) | Insp. 2 (shift 10) | Insp. 3 (shift 15) | Insp. 4 (shift 20) |
    |---|---|---|---|---|
    | Reputation at least | 8 | 10 | 8 | 6 |
    | Code Blue at most | 1 | 1 | 2 | 4 |
    | Tier 2+ cards at least | 2 | 4 | 5 | 6 |
    | Cures since last at least | 3 | 2 | 2 | 2 |
    | Deaths since last at most | 1 | 1 | 1 | 2 |

  - Evidence: `Tools/BalanceSim/reports/2026-12-18-accreditation-inspections.md` (smart bot wins about 54%).
- Steps and owners:
  1. cc-card-engine-specialist (lead): rules SO, tracker, GameManager hook, shift-only unlocks, scene wiring
     (files: `Assets/Scripts/Core/Accreditation*.cs`, `GameManager.cs`, `PatientDeckManager.cs`, `BoardManager.cs`,
     `DeckManager.cs`, `ShiftReport.cs`, `Assets/Data/Accreditation/AccreditationRules.asset`, `MainBoard.unity`).
  2. cc-ui-ux-specialist: HUD inspection panel, inspection result in the shift report, game over screen forms,
     shift counter goal (files: `Assets/Scripts/UI/`).
  3. cc-unity-qa-tester: EditMode tests for the rule and edge cases; update tests that assumed cure-based unlocks
     (files: `Assets/Tests/`, `Tools/BalanceSim.Tests/`).
  4. cc-card-engine-specialist: mirror the rules in `Tools/BalanceSim` and re-run the report.
  Steps 2 and 3 run in parallel after step 1; their files don't overlap.
- Done when: inspections run at shifts 5/10/15/20 in play mode, a fail ends the run, the fourth pass wins, the HUD
  shows the live checklist, Ambulances arrive at shift 5 and Trauma Flights at 15, all tests pass and the
  simulator matches the game.

## cc-card-engine-specialist (lead): core
- Changed:
  - New `Assets/Scripts/Core/AccreditationRulesSO.cs`: `InspectionCriteria` (title, minReputation, maxCodeBlue,
    minUpgradedCards, minCuresSinceLast, maxDeathsSinceLast) and the rules asset (`inspectionEveryNShifts`,
    `inspections`, `InspectionCount`, `FinalShift`, `InspectionNumberAt(shift)`, `NextInspectionNumber(shift)`,
    `ShiftOf(number)`, `CriteriaFor(number)`).
  - New `Assets/Scripts/Core/AccreditationTracker.cs`: enum `InspectionCheck` (Reputation, CodeBlue, UpgradedCards,
    Cures, Deaths), struct `InspectionSnapshot`, class `InspectionResult` (Number, Shift, IsFinal, Criteria, Snapshot,
    FailedChecks, Passed) and `AccreditationTracker` (plain C#: `RecordDeath`, `Snapshot`, `Inspect`, `Results`,
    `LastResult`, `TotalDeaths`; static `AllChecks`, `IsMet`, `LimitOf`, `IsMaximum`, `FailedChecks`).
  - `GameManager`: enum `GameOverReason` (Reputation, FailedAccreditation); `AccreditationRules` (serialised, set in
    the scene), `Accreditation` (tracker, null without rules), `FinalShift` (20 with rules, else `shiftsToWin`),
    `IsFinalShift` now uses it, `LastGameOverReason`, `TriggerGameOver(GameOverReason reason = Reputation)`,
    `CurrentInspectionSnapshot()`, `NextInspectionNumber` (0 when all held or no rules).
    Events: `OnInspectionResolved(InspectionResult)` (at End Shift, after surgeries, before the game over / victory
    / R&D) and `OnInspectionProgressChanged()` (anything the next inspection checks may have changed).
    `EnterResearchDevelopment` holds the inspection; a fail calls `TriggerGameOver(FailedAccreditation)`, the final
    pass calls `TriggerVictory()`; a normal pass carries on to the shift report and R&D.
  - `ShiftReport.Inspection` (the inspection held that shift, or null); `HasContent` is true when there is one, so
    the shift report dialog opens after every passed inspection.
  - `BoardManager.OnPatientDied(PatientCardView)` event and `CountCodeBlue()`.
  - `DeckManager.CountOwnedCardsAtTier(int minTier)` (draw + hand + discard + On Shift).
  - `PatientDeckManager`: a cure threshold of 0 now means "by shift only" (was: unlock immediately).
  - Asset `Assets/Data/Accreditation/AccreditationRules.asset` (defaults = the table above). Scene: GameManager
    `accreditationRules` set, `shiftsToWin` 20; PatientDeckManager cure thresholds 0, shift thresholds 5 and 15.
- Checked: clean compile, 706/706 EditMode tests pass.

## cc-unity-qa-tester
- Added (EditMode, asmdef `EditModeTests`, category `Accreditation`):
  - `Assets/Tests/EditMode/AccreditationTests.cs`: `AccreditationRulesSO` (code defaults = the table, `InspectionNumberAt`
    5/10/15/20 → 1–4 and 0 for 4, 6, 25, 0, −5; `NextInspectionNumber`; `FinalShift`; interval below 1; `ShiftOf`;
    `CriteriaFor` out of range → null) and `AccreditationTracker` (every check exactly on its limit passes, one past
    fails only that check; `FailedChecks` display order; `LimitOf`/`IsMaximum`/`ValueOf`; `Inspect` null on
    non-inspection shifts and for an inspection already held, including an earlier one after a later; only the 4th is
    `IsFinal`; `OnInspectionResolved` once per inspection, also on a fail; `RecordDeath`; "since last" windows reset
    after each inspection, even a failed one, and clamp at 0; rules asset never mutated).
  - `Assets/Tests/EditMode/AccreditationGameManagerTests.cs`: End Shift on shift 5 exactly on the Initial Review limits
    passes (inspection on the report, `OnInspectionResolved` before `OnShiftReportReady`, phase R&D, R&D opens);
    one past each of the five limits → GameOver, `FailedAccreditation`, no report event, no R&D, nothing reopens the
    run; a surgery discharged at End Shift counts as a cure before the check; full lenient run wins at shift 20, not at
    `shiftsToWin` 15 (R&D opened 19 times, no report on the final shift); failed final inspection is a
    `FailedAccreditation`; shifts 1/4/6 hold no inspection; without rules (or with an empty rules list) `FinalShift ==
    shiftsToWin`, no tracker, no inspection, old victory still works; setting the rules starts a fresh tracker;
    `TriggerGameOver()` defaults to Reputation and keeps the first reason; `NextInspectionNumber` 1 → 1 (shift 5 before
    End Shift) → 2 (after, same shift) → 2 (shift 6) → 0 after the fourth; `CurrentInspectionSnapshot` reads the live
    counters; progress wiring (`SubscribeInspectionProgress` by reflection): a board death is recorded and raises
    `OnInspectionProgressChanged`, as do Reputation and cures, and nothing is raised without rules;
    `DeckManager.CountOwnedCardsAtTier` across draw/hand/discard/On Shift (nulls ignored); `BoardManager.CountCodeBlue`
    (at the threshold counts, one above doesn't, removed and missing patients ignored) and `NotifyCodeBlueStatus`;
    `ShiftReport.HasContent` with only an inspection, cleared by `Begin`.
  - `Assets/Tests/EditMode/AccreditationDataTests.cs`: `AccreditationRules.asset` matches the decided table (5 shifts,
    4 inspections, final shift 20); the MainBoard GameManager references that asset with `shiftsToWin` 20; the scene
    PatientDeckManager has cure thresholds 0 and shift thresholds 5 / 15 (read via SerializedObject).
  - `Assets/Tests/EditMode/EscalationByShiftTests.cs`: new cases for cure threshold 0 = by shift only (20 cures unlock
    nothing before shift 5 / 15; no announcement from cures; 0/0 thresholds never unlock; a non-zero Trauma Flight cure
    threshold still unlocks by cures while Ambulances wait for their shift).
- Expectations changed because the rule genuinely changed (lead's Trauma Flight shift default 10 → 15):
  `EscalationByShiftTests.ComponentDefaults_MatchTheDecidedThresholds` (10 → 15, message says shift 15) and
  `Tools/BalanceSim.Tests/BalanceFixesEngineTests.cs` `GameConfig_fallbacks_match_the_game_defaults` (10 → 15). No other
  existing test failed.
- Results: EditMode 825/825 passed (111 in category Accreditation, plus 8 new escalation cases); `dotnet test
  Tools/BalanceSim.Tests -c Release` 227/227 passed. No production bugs found.
- Not covered / notes:
  - Death recording relies on `SubscribeInspectionProgress`, which only runs in `Start`; the tests call it by reflection
    (and `BoardManager.HandlePatientDied` likewise), so the real `PatientCardView.OnDied → BoardManager` hook in play mode is
    not exercised here.
  - GameManager has no public "run won" flag: victory is asserted as phase GameOver plus a passed final inspection
    (`LastGameOverReason` stays at its default). A `RunWon` getter would make this explicit (cc-card-engine-specialist).
  - No simulator inspection tests yet (lead mirrors the rules first). No UI covered.
  - At the end of my run the Editor reported compile errors in `Assets/Scripts/UI/AccreditationPanel.cs` (lines 189 and
    213, CS0121 ambiguous `TMP_Text.SetText`) from the parallel UI work; my runs used the last good build, which already
    contained the new tests.

## cc-ui-ux-specialist (written up by the lead: the agent was stopped before writing its section)
- Changed:
  - New `Assets/Scripts/UI/AccreditationPanel.cs`: runtime-built strip under the HUD bar (over the Triage Area
    banner), bootstraps on every scene load; shows "INSPECTION N OF 4", the title and "End of Shift N" / "End of THIS
    shift", then five chips (label, value vs limit, OK/FAIL with a coloured edge). Refreshes on
    `OnInspectionProgressChanged`, `OnInspectionResolved` and `OnPhaseChanged`; hides without rules, after the last
    inspection and on game over; fades while Zoom is held; no raycast targets. `CheckLabel(InspectionCheck)` is shared.
  - `ShiftReportDialog.cs`: a passed inspection leads the report, with each check and its limit.
  - `GameOverScreen.cs`: "ACCREDITATION FAILED" with the failed checks (value vs limit) under the title,
    "FULLY ACCREDITED" for the win with rules, "GAME OVER" for a Reputation loss; long titles drop to 96 pt.
  - `MainHUD.cs`: the shift counter goal uses `GameManager.FinalShift`.
- Checked by the lead: code review against the brief; compile clean. Play-mode captures were not made by the agent.

## cc-unity-qa-tester (written up by the lead: the agent was stopped before writing its section)
- Changed:
  - New `Assets/Tests/EditMode/AccreditationTests.cs` (rules SO and tracker: boundaries, windows, ordering, events),
    `AccreditationGameManagerTests.cs` (End Shift pass / fail / final win, no rules, reasons, next inspection,
    progress event, deck and Code Blue counts, shift report), `AccreditationDataTests.cs` (asset and scene values).
  - `EscalationByShiftTests.cs`: new cases for cure threshold 0 = by shift only; default Trauma Flight shift 10 → 15
    (genuine rule change).
  - `Tools/BalanceSim.Tests/BalanceFixesEngineTests.cs`: Trauma Flight default 10 → 15 (genuine rule change).
  - Roster counts in `CardDataValidationTests.cs` and `ProjectDataTests.cs` were from the earlier patient changes.

## Result (lead, 2026-12-18)
- Compile clean; EditMode 825/825, PlayMode 8/8, BalanceSim tests 227/227; simulator (smart bot, 2,000 runs) wins 53.9%.
- Play mode: HUD checklist at shift 1 (1 / 20); forced pass at shift 5 → report shows Inspection 1, HUD moves to
  Inspection 2; forced fail → "ACCREDITATION FAILED" with failed checks; forced final pass → "FULLY ACCREDITED".
- Lead fix: game over stats move down 60 px while the failure reason shows (they overlapped).
- Not verified: a full natural playthrough to shift 20; Ambulance/Trauma Flight arrivals at shifts 5/15 were
  checked by tests, not watched in play mode. Nothing committed.
