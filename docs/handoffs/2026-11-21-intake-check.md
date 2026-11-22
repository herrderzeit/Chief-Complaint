# Intake check (Papers, Please-style stamp on the Triage-to-Ward move)

## Plan (lead: cc-card-engine-specialist)
- Goal: when a **Walk-In** first moves from the Triage Zone into an East or West Ward bed, the player compares the patient's chart with their documents on a compact slip and stamps **ADMIT** or **REFER OUT**. It's one mechanic on branch `feature/intake-check`, for the user to playtest before anything else is added.
- Decisions already made (by the user):
  - **Every drop gets a stamp, but streamlined:**
    - the patient snaps into the bed first;
    - the slip is compact and sits beside the bed, not full screen;
    - two buttons only, no "Not yet";
    - hotkeys (Enter / R);
    - the board is locked only until the stamp.
  - **Health cover** is a generic card (Valid / Expired / None), never "insurance". It is **never** a reason to refer: bad cover only means the claim is rejected, so the cure pays Reputation but 0 Funding.
  - **Only Walk-Ins** can be referred. Ambulance and Trauma Flight patients are admitted under duty of care with no slip; their cover still decides Funding.
  - At most **one** document fault per Walk-In. The chance is 20% at Shift 1, rising 1% per shift to a 30% cap. The faults are an age mismatch, a misspelt name, a different complaint on the referral note, or a missing consent signature.
  - **Outcomes:**
    - Admit a faulty Walk-In: +1 Red Tape in the End Shift audit.
    - Refer out a faulty one: free, and the bed is freed.
    - Refer out a genuine one: −2 Reputation.
  - **What's not coming back from the shelved `experimental/bureaucracy-update` M3:** citations, directives, the "drug-seeker" wording, insurance.
- Steps and owners:
  1. cc-card-engine-specialist (done):
     - `Assets/Scripts/Intake/IntakeRulesSO.cs`, `IntakeForm.cs` (with `IntakeFormGenerator`) and `IntakeManager.cs`;
     - `Assets/Scripts/Cards/Interaction/AdmissionGate.cs`;
     - hooks in `DraggablePatient.PointerUp`, `PatientCardView` (`intakeForm`, `Refer()`, Funding withheld in `DischargePatient`) and `GameManager` (`CanInteract`, End Shift blocked while a stamp is pending);
     - the `StampAdmit` / `StampRefer` actions in the Gameplay map, exposed as `GameInput.StampAdmit` / `GameInput.StampRefer`;
     - the `IntakeManager` GameObject under `[MANAGERS]` in `MainBoard.unity`, with `Assets/Data/Intake/IntakeRules.asset` assigned.
  2. cc-card-engine-specialist: mirror the rules in `Tools/BalanceSim` and run the report.
  3. cc-medical-data-scraper: review and tune `Assets/Data/Intake/IntakeRules.asset`, mainly the decoy complaints. Use plain, generic, globally understood complaints that are plausibly different from real chief complaints, with no stigmatising framing. Keep the numbers unless there's a reason to change them.
  4. cc-ui-ux-specialist: `Assets/Scripts/UI/IntakeSlip.cs` plus the cover badge on the patient card.
  5. cc-unity-qa-tester: `Assets/Tests/EditMode/IntakeTests.cs`.
- Integration contract for the UI and tests (don't change these signatures without telling the lead):
  - `IntakeManager.Instance.OnIntakeOpened(PatientCardView, IntakeForm)` fires when a Walk-In's form is waiting. The slip must then call `IntakeManager.Instance.Admit()` or `.Refer()`. If nothing subscribes to `OnIntakeOpened`, the manager auto-admits.
  - `IntakeManager.Instance.OnIntakeStamped(PatientCardView, IntakeForm, bool admitted)` fires for every settled form, including emergencies, which are auto-admitted.
  - `IntakeManager.IsAwaitingStamp` is static and `true` while the board is locked. `IntakeManager.Instance.Pending` is the patient waiting for a stamp.
  - `IntakeForm` holds:
    - `name`, `statedAge`, `statedComplaint`, `signed`, `signature`;
    - `cover` (`HealthCover`) and `coverValidUntilShift`;
    - `fault` (`DocumentFault`, hidden from the player), `processed`, `admittedWithFault`;
    - `HasDocumentFault` and `CoverPays(shift)`.

    The chart side is `PatientCardView.patientData` (`patientName`, `age`, `chiefComplaint`).
- Done when: the slip works in play mode; the EditMode tests pass; BalanceSim is in step and its report is within target (smart bot about 85–92%, never-buy bot about 20–26%); the user has playtested it.

## cc-medical-data-scraper
- **Changed:** `Assets/Data/Intake/IntakeRules.asset`, `decoyComplaints` only. It was written through the live Editor (`script eval_file` → `SerializedObject` → `AssetDatabase.SaveAssets`), and I checked the YAML afterwards. No other file was touched.
- **Why:** all five old decoys failed the "clearly different" rule. `PickDecoy` only rejects an exact match, so these slipped through:
  - Earache = Ear Pain;
  - Sprained Ankle ≈ Ankle Pain;
  - Lower Back Pain ≈ Back Pain;
  - Rash ≈ Rash on Arm;
  - Sore Throat is Karen Jackson's real complaint, so it could appear on any other Walk-In's referral note.
- **New decoys (10):**
  - Toothache, Nosebleed, Itchy Eyes, Stiff Neck, Sore Shoulder;
  - Dog Bite, Bee Sting, Ingrown Toenail, Painful Urination, Hip Pain.

  Each uses a body site or symptom word that none of the 15 Walk-In complaints use, and none clashes with an Ambulance or Trauma Flight complaint. They are lay, Walk-In severity, Title Case, 2 words or fewer, and at most 17 characters.
- **Numbers:** unchanged (0.20 / +0.01 / cap 0.30, penalty 2, 1 Red Tape, cover 80/10/10). Two things for the lead to check in BalanceSim:
  1. **Always-admit may be the best strategy.**
     - Admitting a faulty Walk-In with valid cover still earns 3 Funding plus a bed cure, against one random Red Tape card. That card costs 1–3 Reputation, or 2–3 AP, or is an unplayable card blocking a hand slot that exhausts at shift end.
     - Referring is free but gives up the 3 Funding.
     - If the sim shows always-admit is no worse than checking, raise `redTapePerFaultyAdmission` to 2. Don't lower the referral penalty instead: a blind refer already costs an expected 0.8 × 2 = 1.6 Reputation, which correctly stops players referring on a guess.
  2. **Bad cover pays nothing.** All Walk-Ins have `reputationReward: 0`, so a Walk-In with Expired or None cover (20%) earns nothing on cure. That's about a 20% cut to Walk-In Funding, and BalanceSim should include it.
- **For cc-card-engine-specialist (C#):**
  - The default `decoyComplaints` list in `IntakeRulesSO.cs` still holds the five bad values, so a newly created asset or an Inspector Reset brings them back. Please mirror the asset list there.
  - `Misspell` can swap a name's first two letters, giving "aGrcia" with a lowercase first letter that gives the fault away. Suggest starting the swap from index `wordStart + 1`.
  - "Garcia" can become "Gracia", a real surname, so the misspelling doesn't look wrong.
- **Walk-In patient notes (no changes made):**
  - No name is under 4 characters and there are no duplicate full names.
  - Surnames repeat (Martinez ×3; Jackson, Gonzalez, Garcia and Wilson ×2) and first names repeat (Chloe, Jennifer, Joseph and Richard ×2). That's harmless, because the misspelling only swaps letters within one name.
  - No ages are implausible: stated ages under a mismatch range from 21 to 74 (lowest is Richard Martinez, 51 → 21–36; highest is Susan Martin, 44 → 59–74).
  - The direction of the age shift is fixed by the age (over 45 goes down, otherwise up), so an experienced player could learn the pattern. That's minor and a C# matter.
- **Outside this task:** Red Tape cards "HIPAA Violation" and "Prior Authorization" use US-specific terms and spelling. If the user wants them generalised, that's a separate content pass.

## cc-ui-ux-specialist
- **Added** `Assets/Scripts/UI/IntakeSlip.cs`. It builds itself at runtime with `RuntimeUIBuilder` (overlay canvas, sort order 450, below `ChoicePrompt`'s 500). It bootstraps through `SceneManager.sceneLoaded`, registered in `BeforeSceneLoad`, so it also comes back after the game-over scene reload. No scene edits; `MainBoard.unity` is untouched.
  - Subscribes to `IntakeManager.Instance.OnIntakeOpened` in `OnEnable` and unsubscribes in `OnDisable`.
  - A compact 470x330 slip sits beside the card. It goes right of the bed, or left when the card is in the right half or there's no room, and is clamped only vertically so it never covers the card. It follows the card in `LateUpdate` while the snap animates or the camera zooms.
  - The CHART and DOCUMENTS columns share fixed rows (Name, Age, Complaint, Consent). Both columns use the same font, size and colour, with no auto-size and no ellipsis, so the faulty row is never hinted at.
  - The Health cover line reads "Valid to Shift N", "Expired" or "None". It's tinted amber when the cover doesn't pay, with the footer "Cover never decides admission. Without valid cover the claim is rejected (no Funding)."
  - ADMIT (green, "Enter") and REFER OUT (red, "R") call `Admit()`/`Refer()` first. A 0.22 s stamp mark and scale punch follow on the slip's own RectTransform, with raycasts off. Hotkeys come from `GameInput.StampAdmit` / `StampRefer`, read only while open.
  - Stamp buttons have `Navigation.Mode.None`, and the EventSystem selection is cleared on open and on stamp, so Enter (also UI Submit) can't press a selected button such as End Shift.
  - The slip closes itself if `Pending` changes underneath it (e.g. game over).
  - Static `IntakeSlip.IsOpen` matches `ChoicePrompt.IsOpen`. For cc-audio-specialist: `IntakeSlip.OnStampAnimationStarted(bool admitted)` fires as the stamp lands.
- **Added** `Assets/Scripts/UI/IntakeCoverBadge.cs`, put on the same bootstrap GameObject.
  - Subscribes to `OnIntakeStamped`. For admitted patients, emergencies included, it adds one world-space badge per card: a 9-sliced runtime sprite plus a `TextMeshPro` using the card's name font.
  - The badge sits top-right at local (0.95, 1.95), above the name and clear of stability and symptoms. It's on the card's sorting layer at orders 3 and 4.
  - It reads "Cover OK" (green), "Cover expired" (amber) or "No cover" (red) from `form.CoverPays(CurrentShift)`, and refreshes on `GameManager.OnShiftChanged` as cover runs out.
  - It's hidden on `OnRemoved` (the named handler is unsubscribed) and reused when the pooled card comes back. No card `localScale` is changed.
- **Not done:** the `TutorialManager` line. A modal `TutorialDialog` over a pending stamp would add a second blocking layer and a hotkey clash.
- **Glyphs:** ✓ isn't in LiberationSans SDF or Inter Bold SDF (checked with `HasCharacter`), so the badge uses plain text.
- **Checked:** `script recompile` completed with `compilationFailed: false` and no console errors. The only warning is UAC1001 on `PatientCardView.intakeForm`, which is the lead's file and not new from these scripts.
- **Not verified (needs play mode, lead):**
  - slip placement on the West and East beds at 16:9 and other aspect ratios;
  - row text fitting long complaints (two lines at 15 pt fit a 38 px row);
  - the badge overlapping the name on long names;
  - a ghost clone (patient in a department) carrying a translucent copy of the badge, which is expected and harmless.
- **For the lead:**
  - Analyser warning UAC1001 still flags `PatientCardView.intakeForm` (line 47), even though it's marked `[System.NonSerialized]`. It isn't from my files; whether to suppress it is your call.
  - `GameManager.HandleEscape` doesn't check `IntakeManager.IsAwaitingStamp`, so Escape opens the quit prompt over a pending slip. The slip ignores its hotkeys while `ChoicePrompt.IsOpen` or `PatientPicker.IsPicking`, so nothing gets stamped underneath. Whether Pause should be blocked during a stamp is up to you.
- **Also unverified:** the two-line stamp button labels (`lineSpacing = -18` with a 60% second line) may overlap; check in play mode.
- **Recompile after the Escape guard:** I added a one-line guard to `IntakeSlip.Update` (`ChoicePrompt.IsOpen || PatientPicker.IsPicking`), but couldn't recompile. The Editor's command queue was held by another command (504 timeouts), so the lead needs to run `script recompile` and check the console. The build before this edit compiled cleanly.

## cc-unity-qa-tester
- **Added** `Assets/Tests/EditMode/IntakeTests.cs` (namespace `ChiefComplaint.Tests.EditMode`, category `Intake`) with four fixtures:
  - `IntakeGeneratorTests`: pure generator and rules tests (seeded `System.Random`, `CreateInstance<IntakeRulesSO>()`):
    - defaults pinned;
    - `FaultChance` (0.20 / 0.25 / cap 0.30, shift 0 clamp);
    - at most one difference from the chart, and `fault` names it;
    - name misspelling is an adjacent swap that keeps the first letter;
    - age fault is 15–30 years off and within 16–95, and both directions occur when possible;
    - missing signature;
    - no faults on Ambulance or Trauma Flight;
    - fault rate and cover mix over 5000 seeds;
    - `CoverPays` boundaries;
    - complaint decoys (never the real one; never chosen when no usable decoy);
    - same seed gives the same form;
    - every real `PatientCardSO` generates without throwing or mutating the asset;
    - decoys never equal a real chief complaint (case-insensitive).
  - `IntakeManagerTests`: drives `IntakeManager` through `AdmissionGate.NotifyFirstAdmission` in EditMode, invoking `OnEnable`, `Start` and `OnDisable` by reflection and pre-assigning forms (the manager's RNG is unseeded). It covers:
    - pending and board lock;
    - End Shift blocked while pending;
    - genuine referral costs `genuineReferralPenalty`, faulty referral is free;
    - Admit sets `admittedWithFault`;
    - the StaffRoom audit adds `redTapePerFaultyAdmission` per faulty admission and resets each shift;
    - emergencies never pending (tested with a slip listening);
    - auto-admit with no listener;
    - game over clears pending.
  - `IntakeDischargeFundingTests`: `ResolveSurgery` pays Funding only when the cover pays. Reputation is always paid, and no form means it pays.
  - `IntakeSceneTests`: MainBoard has one `IntakeManager` with an `IntakeRules` asset that has non-blank decoys.
- Updated for the lead's mid-task changes (random age direction within 16–95, swap never moves a word's first letter, new default decoys).
- **Status: compiled cleanly (0 console errors), but the tests have NOT been run.**
  - `unity command test run --mode editor --filter Intake --filter_type category` timed out after 600 s, and no test started.
  - Since then the Editor's main thread has not responded (`unity status` shows "unreachable").
  - The window title shows MainBoard as unsaved (`*`). The likely cause is the Test Runner's modal "Scene(s) Have Been Modified, save?" prompt. I did not answer it, because saving the scene is the lead's call.
- **Expected failure (a latent bug, not fixed):** `NameMismatch_NeverMovesTheFirstLetterOfAnyWord("Jane Doe")` and `("Li Wu")`.
  - When the surname is under 4 letters, `Misspell` falls back to the whole name and only protects index 0. The surname's capital can therefore be swapped, e.g. "Jane Doe" becomes "Jane oDe" and "Li Wu" becomes "Li uW".
  - No current patient has a surname under 4 letters, so it isn't reachable with today's data.
  - Suggested fix: skip any index `i` where `i` or `i + 1` starts a word.
- **Open questions for the lead (behaviour pinned by tests, not asserted as bugs):**
  - With no slip listening, a faulty Walk-In is auto-admitted, marked `admittedWithFault` and still adds audit Red Tape, although the player never saw a slip.
  - A second `NotifyFirstAdmission` while one is pending is dropped: no form, never stamped.
  - Age fault for a chart age of 0 gives a stated age of 15, below the 16 floor. No current data is affected; the youngest patient is 19.
- **Testability gap (cc-card-engine-specialist):** `IntakeManager.rng` is unseeded and not injectable; tests work around it by pre-assigning `intakeForm`.
- **Needs PlayMode:** the real drag from Triage to Ward firing `AdmissionGate`, the slip UI and the Enter / R hotkeys.
- **Update after the lead's fixes:**
  - The no-slip test is now `NoSlipListening_FaultyWalkIn_IsWavedThroughWithNoPenalty`. It checks that the form is processed, `admittedWithFault` is false, `Pending` is null, `OnIntakeStamped(patient, form, true)` fires once and no Red Tape is added at the audit.
  - The `Misspell` short-surname fix is in, so `NameMismatch_NeverMovesTheFirstLetterOfAnyWord("Jane Doe" / "Li Wu")` should now pass.
  - Still not run: the lead will run the suite once the Editor dialog is cleared.

## Result (lead, 2026-11-21)
- Compile: clean, with no errors and no new warnings.
- Tests:
  - EditMode `Intake` category 85/85.
  - Full EditMode suite 545/545.
  - BalanceSim.Tests 208/208.
- Play mode, driven through the real `AdmissionGate` hook. The simulated pointer can't reach the game because the Game view doesn't have focus (Input System: "Pointers and keyboards respect game view focus"), so the drag was replayed by script.
  - **West bed, faulty Walk-In:** the slip opened beside the card, the board was locked, and REFER OUT freed the bed with Reputation unchanged.
  - **East bed, faulty Walk-In:** ADMIT showed the "Cover OK" badge, and End Shift added exactly 1 Red Tape.
- Not checked in play mode:
  - the real mouse drag and the Enter / R hotkeys (they need Game view focus, so the user's playtest covers them);
  - Ambulance waved through and the cover rejecting Funding (both covered by EditMode tests).
- BalanceSim report: `Tools/BalanceSim/reports/2026-11-21-intake-check.md`.
  - Win rates with the check, compared with the check off on the same checkout: smart 86.1% (90.3%), never-buy 27.9% (25.7%), random 5.4% (20.5%).
  - New bot `admitall` (never checks): 84.4%.
  - With `redTapePerFaultyAdmission` = 2: smart 86.0%, admitall 81.2%. Left at 1 pending the user's decision.
- Fixes made after the reviews:
  - `Misspell` never moves a word's first letter.
  - The age-mismatch direction is random.
  - The default decoy complaints match the data review.
  - With no slip in the scene, a Walk-In is waved through with no penalty.

## Update 2026-11-22: hotkeys removed
At the user's request the slip has no keyboard shortcuts: ADMIT and REFER OUT are clicked, and the key hints are gone from the buttons. The `StampAdmit` / `StampRefer` actions and their `GameInput` properties were deleted.
