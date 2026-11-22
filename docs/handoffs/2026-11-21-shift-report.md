# Shift report dialog (2026-11-21)

Branch: `feature/intake-check` (uncommitted, alongside the intake check).

## Goal
When the player presses End Shift, show a dialog listing the patients cured that shift and what each paid, instead of the floating "X cured!" / "+N Funding +N Rep" popups.

## Plan (CardEngineSpecialist, done)
- `Assets/Scripts/Core/ShiftReport.cs` (new):
  - `ShiftReport`: `Shift`, `Discharges`, `AuditRedTape`, `TotalReputation`, `TotalFunding`, `HasContent`.
  - `DischargeRecord`: name, chief complaint, arrival, Reputation and Funding gained, `DischargeRating`, `ClaimRejected`, stability left and maximum.
- `GameManager`:
  - `event Action<ShiftReport> OnShiftReportReady`, raised at the end of `EnterStaffRoom` after `OpenStaffRoom`. It isn't raised when the final shift ends in victory.
  - `LastShiftReport`, `IsResolvingShiftEnd`, `RecordDischarge(in DischargeRecord)`.
  - The report instance is reused every shift.
- `PatientCardView.DischargePatient`: records the discharge, and skips the three floating popups when the report took it. Cures only happen at End Shift, so in practice the popups are gone. They remain as a fallback outside End Shift.
- `IntakeManager` audit: adds its Red Tape count to `LastShiftReport.AuditRedTape`.

## UI (cc-ui-ux-specialist)
- New: `Assets/Scripts/UI/ShiftReportDialog.cs` (namespace `ChiefComplaint.UI`). No other files and no scene edits.
- Bootstraps like `IntakeSlip`: `RuntimeInitializeOnLoadMethod` reset and register, then built on `sceneLoaded` when `GameManager.Instance` exists. It subscribes to `OnShiftReportReady` and `OnPhaseChanged`.
- Opens only when `report.HasContent` and the phase is `StaffRoom`. It copies the report into its own labels, so the reused report instance doesn't matter. It closes when the phase leaves `StaffRoom`.
- Layout: a centred dark box (`RuntimeUIBuilder.BoxColour`) over a 65% dim backdrop. It holds:
  - the title "Shift N report";
  - one row per discharge: name, arrival (Walk-In / Ambulance / Trauma Flight), complaint, `+R Rep +F Funding`, and a note;
  - the totals line;
  - an optional audit line;
  - a Continue button.
- Row notes: "Claim rejected: no valid health cover" (orange) takes priority. Otherwise the note is "Fast stabilisation +1" (green) or "Barely stable -1" (orange).
  - The minus is an ASCII hyphen. The project has no U+2212 in any TMP string, and the default font may not have the glyph.
- Long lists: rows are pooled. They are created lazily, reused, and surplus rows are deactivated. More than 5 rows scroll inside a `ScrollRect` with a `RectMask2D` viewport, and half of the sixth row shows so the player can tell there is more. When there are no discharges but there is an audit, one line reads "No patients were discharged this shift."
- Canvas sorting order **470**:
  - The staff room is on `Main_Canvas`, an overlay canvas at order 50, so the dialog sits above it.
  - It also sits above `IntakeSlip` (450).
  - It sits below `PatientPicker` (480), `ChoicePrompt` (500, which includes the Escape quit prompt during the staff room) and `TutorialDialog` (510).
- Click blocking: the backdrop Image is a raycast target over the whole screen. The staff room controls are all uGUI Buttons or `IPointer*` handlers on the overlay canvas at order 50, so they're blocked.
  - `BoardPointer` doesn't check for UI. During the staff room, board objects rely on `GameManager.CanInteract` (Shift phase only), so the board can't be clicked anyway.
- Closing: the Continue button or Enter (`GameInput.StampAdmit.WasPressedThisFrame()`). Enter is ignored:
  - on the frame the dialog opened;
  - while `ChoicePrompt.IsOpen` or `PatientPicker.IsPicking`.
  - The button has `Navigation.Mode.None`, and the EventSystem selection is cleared on open and on close, so UI Submit can't double-fire on the same Enter.
- Public API:
  - `ShiftReportDialog.IsOpen`;
  - `ShiftReportDialog.Show(ShiftReport)` (builds on demand, so it's usable from tests and `script eval_file` in play mode);
  - `ShiftReportDialog.Hide()`;
  - static events `OnShown` and `OnClosed` for audio (cc-audio-specialist).
- Possible follow-ups for the lead (not done; outside my files):
  - `NextShift_Button` is blocked by the backdrop. If anything else should wait for the report, check `ShiftReportDialog.IsOpen`: for example, Escape-to-pause in `GameManager.HandleEscape` currently opens its prompt above the report, which is fine.
  - The tutorial may also want to wait until the report is closed.
- Verified: recompiled with no compile errors or warnings. Not verified in play mode (the lead does the in-Editor check).

## Tests (cc-unity-qa-tester)
- New file `Assets/Tests/EditMode/ShiftReportTests.cs`, category "ShiftReport", 35 tests in three fixtures. No production code changed.
  - `ShiftReportLogicTests` (pure): a new report is empty; `Add` sums the totals and keeps the order; `Begin` clears the discharges, audit and totals and records the shift; `HasContent` is false when empty and true with one discharge (even one that paid 0) or with audit Red Tape only.
  - `ShiftReportEndShiftTests` (real `EnterStaffRoom` → `BoardManager.ResolveSurgeries` → `DischargePatient`, using the `CarriedAPTests` board and the `IntakeDischargeFundingTests` patient pattern):
    - each discharged patient is listed once, with the right Arrival, Reputation and Funding (Walk-In and Ambulance), and the totals match the Reputation and Funding actually paid; a capped Reputation reward is reported capped; a patient with symptoms left is not listed;
    - rating boundaries at max 10 (10, 5 Fast; 4, 3 Standard; 2, 1 Barely) and max 9 (5 Fast, 4 Standard), including the +1/-1 on both rewards and the stability fields; a small chart (2/4) pins that Fast wins over Barely;
    - Expired cover, no cover, and Valid cover that lapsed last shift give `ClaimRejected` and 0 Funding even with the Fast +1, while Reputation is still paid; Valid cover on its last shift and a null form are not rejected;
    - `OnShiftReportReady` fires exactly once, carries `LastShiftReport`, and already holds the discharges; it still fires for an empty report; a second End Shift press in the staff room does not raise it again; on the final shift (`shiftsToWin = 1`) victory is triggered and it doesn't fire, though the discharge is still recorded;
    - the next End Shift starts a fresh report;
    - `RecordDischarge` returns false and changes nothing outside End Shift (fresh GameManager and after the staff room opens); a mid-shift `ResolveSurgery` discharge is paid but not recorded.
  - `ShiftReportAuditTests` (the `IntakeManagerTests` set-up, with a slip listener holding stamps open): 1 or 3 faulty Walk-In admissions put `count x redTapePerFaultyAdmission` in `AuditRedTape`, and it is already set when the event fires; a genuine admission adds none; a discharge and the audit land in the same report; the next shift's audit starts from 0.
- Results (live Editor): ShiftReport category 35/35; full EditMode suite 580/580 (545 before plus 35).
- Audit findings (added later, 17 tests, still in `ShiftReportTests.cs`): `AddAuditFinding` keeps the order, sums `AuditRedTape` (adding to any existing value) and sets `HasContent`, and `Begin` clears the findings; new fixture `IntakeFormDescribeFaultTests` checks the exact `DescribeFault` text for all four faults, an empty (not null) string for None, and that the chart is not changed; in `ShiftReportAuditTests`, two faulty admissions with a genuine one between them give two findings in admission order with the right names, reasons and `redTapePerFaultyAdmission`, Name and Complaint faults give the right reasons, a genuine admission adds none, the next shift has no findings left over, only that shift's are listed, and `AuditRedTape` equals the sum. Results: ShiftReport category 52/52, full EditMode 597/597. No bugs found.
- Referrals (added later, 8 tests, still in `ShiftReportTests.cs`): pure: a new report has no referrals, `AddReferral` keeps the order and sums `ReferralReputationLost`, `HasContent` is true with one free referral, `Begin` clears the list and the loss; through `IntakeManager.Refer` and `EnterStaffRoom` (penalty sentinel 3): a faulty then a genuine referral are reported in order with the right `FaultCaught`, `Reason` (empty for genuine) and `ReputationLost` (penalty on the genuine one only), also as seen by `OnShiftReportReady`; a referral with no faulty admission still reaches the report (`AuditRedTape` 0, `HasContent` true); Shift 1's referrals are not in Shift 2's report. Clamping skipped: `SpendReputation` only clamps at 0, which ends the run, so a clamped referral can never reach a report. Results: ShiftReport category 60/60, full EditMode 605/605. No bugs found.
- No bugs found. Not covered: the floating popups being skipped at End Shift (GameFeedback has no observable hook with `NotificationManager` null), and the `ShiftReportDialog` UI.

## Audit reasons (lead, 2026-11-21)
- `ShiftReport.AuditFindings` / `AddAuditFinding` (`AuditFinding`: patient name, reason, Red Tape). `IntakeForm.DescribeFault(chart)` gives the plain-English reason, and `IntakeManager` records one finding per faulty admission (and clears them at game over).
- The dialog lists each finding under the audit line ("You admitted incorrect paperwork:"). Row text now uses Truncate instead of Ellipsis, because LiberationSans SDF has no ellipsis glyph and Ellipsis logged a warning.
- Checked in play mode with two faulty Walk-Ins (age mismatch and unsigned consent).
- **Referrals (lead):** `ReferralRecord` (name, `FaultCaught`, `Reason`, `ReputationLost`), `ShiftReport.Referrals`, `AddReferral` and `ReferralReputationLost`; `HasContent` now includes referrals. `IntakeManager.Refer` keeps a list during the shift and adds it to the report at End Shift (before the audit), clearing it at game over. The dialog shows a "Referred out:" section (green when a fault was caught, with the reason on the next line; orange with the Reputation lost for a genuine patient), and the totals line shows net Reputation (cures minus referral losses).

## Update 2026-11-22: Enter removed
The report now closes only with the Continue button; the "(Enter)" hint and the Enter hotkey (`GameInput.StampAdmit`, now deleted) are gone.

## Tests: report before staff room (cc-unity-qa-tester, 2026-11-22)
- New file `Assets/Tests/EditMode/ShiftReportFlowTests.cs`, fixture `ShiftReportFlowTests`, category "ShiftReport", 11 tests. No production code changed.
- Set-up: real `GameManager`, `BoardManager` and `StaffRoomManager` (empty supply piles, a plain inactive `staffRoomPanel`); staff room opens are counted through `StaffRoomManager.OnSupplyChanged`. The real `ShiftReportDialog` is used: EditMode doesn't run Awake/OnEnable, so the tests call them by reflection (builds the UI, subscribes to the test GameManager). TearDown calls OnDisable, destroys everything and clears the dialog's `instance` and `IsOpen` statics.
- Covered:
  - an empty report opens the staff room at once (dialog stays closed); with no dialog listening, a report with content still opens it at once;
  - with a discharge, after `EnterStaffRoom` the phase is StaffRoom, the dialog is open and the panel is inactive (0 opens); `ShiftReportDialog.Hide()` closes it and opens the panel (1 open); the same through a handler calling `ShiftReportDialog.Show(report)`;
  - `Hide()` twice and `ContinueToStaffRoom()` twice each open the staff room once; `ContinueToStaffRoom()` after the staff room opened by itself, during the Shift phase, or after `StartNewShift` (which closes the dialog) does nothing; the next shift's report holds the staff room back again;
  - final shift (victory): GameOver, the dialog never opens, and `ContinueToStaffRoom()` / `Hide()` afterwards don't open the staff room.
- Results (live Editor): new fixture 11/11; full EditMode suite 616/616 (605 + 11); no console errors.
- Findings for the lead (not fixed):
  - `ShiftReportDialog.Show` NREs when no dialog exists yet outside play mode: `Create` adds the component, but Awake (which sets `instance`) only runs in play mode, so `instance.Open` dereferences null. Its comment says it is usable from tests and editor scripts; that only holds in play mode.
  - An exception from any `OnShiftReportReady` handler now aborts `EnterStaffRoom` before `ContinueToStaffRoom`, leaving the phase at StaffRoom with no panel and no way forward (before, the staff room had already opened). Worth a try/finally or opening the staff room on failure.
  - `staffRoomPending` is never cleared on game over or `StartNewShift`; harmless today because every path back into the StaffRoom phase sets it again, but it relies on that.

## Update 2026-11-22: StaffRoom renamed to ResearchDevelopment
At the user's request every StaffRoom name is now ResearchDevelopment: namespace `ChiefComplaint.ResearchDevelopment`, folder `Assets/Scripts/ResearchDevelopment/`, `ResearchDevelopmentManager`, `GamePhase.ResearchDevelopment`, `EnterResearchDevelopment`, `ContinueToResearchDevelopment`, `CloseResearchDevelopmentAndStartShift`, the `ResearchDevelopment_Panel` object and the background art. Serialised fields keep `FormerlySerializedAs("staffRoom…")`. Sections above use the old names.
