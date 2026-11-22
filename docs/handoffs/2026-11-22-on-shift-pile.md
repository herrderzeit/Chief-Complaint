# On Shift pile (2026-11-22)

Branch: `feature/on-shift-pile`. Plan approved by the user.

## Why
Mid-shift draws used to never reshuffle (`reshuffleDiscard: false`), to stop Licensed Doctor (0 AP, +2 AP, draw 1) and Chief of Medicine (0 AP, +3 AP, draw 1) from drawing each other forever. An empty draw pile then meant no card for the rest of the shift.

Now a played card goes to an **On Shift pile** until End Shift, and every draw may reshuffle the discard pile. The discard pile never holds this shift's played cards, so each card works at most once per shift.

## Lead (done)
- **`DeckManager`**
  - `onShiftPile` list and `OnShiftPile` (IReadOnlyList).
  - `PlayCardFromHand(card, exhausts)`: hand to On Shift, or gone if the card exhausts.
  - `ClockOffStaff()`: raises `OnStaffClockingOff(cards)` while the pile is still full, then moves it to the discard pile and raises `OnOnShiftChanged` (now empty).
  - `OnOnShiftChanged(IReadOnlyList<ActionCardSO>)` fires on every change. `InitializeDeck` clears the pile, and `CleanseRedTape` covers it.
  - `DrawCards(int)` returns the number drawn and always reshuffles the discard pile. The `reshuffleDiscard` parameter is gone.
- **`DraggableCard`** calls `PlayCardFromHand`. Other ways a card leaves the hand still go to the discard pile: a patient's DiscardCard trigger, Trash and `DiscardHand`.
- **`GameManager.EnterResearchDevelopment`**: `ClockOffStaff()`, then `DiscardHand()`, then the shift report.
- **`GameFeedback.NoCardDrawn`** = "All staff on shift: no card drawn". It replaces "Deck empty…".
- **`DeckUpgradeManager`** counts and upgrades On Shift cards too. The pile is empty between shifts anyway.
- **`StaffSynergyManager`** (Team Assessment is now a click):
  - `ReadyDoctor`, `ReadyNurse` (the strongest of each On Shift this shift), `TeamReady`, `ReadyTier`, `UsedThisShift`.
  - `OnTeamReady(doctor, nurse)` is raised when the pair forms, or when a stronger card replaces one of them.
  - `OnTeamSpent` is raised when the assessment is used, or when a ready team is reset on a phase or shift change.
  - `bool TryBeginTeamAssessment(Vector3 pos)` returns false, and stays ready, when:
    - the team isn't ready;
    - a prompt or picker is open;
    - `!CanInteract`;
    - no Ward patient can be assessed (warns "No one to assess").

    Otherwise it opens `PatientPicker`. On a pick it sets used, assesses and raises `OnTeamSpent`. Cancelling the picker leaves the team ready.
  - No more auto-start: `PendingTier` and `StartPendingAssessment` are gone. Cards that exhaust on use never join the team.
- **BalanceSim `Game.cs`** mirrors all of this: `OnShiftPile`, `ClockOffStaff`, `DrawCards(int)`, `OwnedCards`, upgrades, cleanse, and exhaust cards not counting for the synergy. The sim's Team Assessment stays automatic, since bots would always click.
  - 5000 runs: nobuy 26.3%, randombuy 61.3%, smart 86.6%.
  - Previous: 26.6%, 60.2%, 85.3%.

## UI (cc-ui-ux-specialist): to do
See the brief: the On Shift row, mini cards, hover preview, team link and clock-off.

## Tests (cc-unity-qa-tester): to do
See the brief: DeckManager, StaffSynergyManager, TeamAssessment and the BalanceSim tests.

## Tests (cc-unity-qa-tester): done
- **Compile fixes, coverage kept:**
  - `DeckManagerTests`: the two `reshuffleDiscard: false` tests now check a mid-shift reshuffle of the discard pile, and "take what's left, then reshuffle". Both assert the `DrawCards` return value, and a new test covers `DrawCards_ReturnsTheNumberDrawn`.
  - `StaffSynergyManagerTests` is rewritten for the click-to-start team (18 cases):
    - ready with no auto-start, the `ReadyTier` and `OnTeamReady`;
    - a stronger card replaces the weaker one and raises the event again; an equal card does not;
    - exhaust cards never join;
    - `TryBeginTeamAssessment` returns false and stays ready when there are no patients, only ineligible ones, another pick is open, or the phase isn't Shift;
    - an eligible patient: picker → pick → used, `OnTeamSpent`, symptom diagnosed. Cancel leaves the team ready;
    - phase and shift resets (Awake invoked by reflection, OnDestroy in TearDown).

    PatientPicker statics and its object are cleaned up in SetUp and TearDown.
- **New `Assets/Tests/EditMode/DeckManagerOnShiftTests.cs`** (11):
  - play → On Shift; exhaust → gone; a card not in the hand is ignored;
  - a reshuffle takes the discard pile only, never On Shift; both piles empty → fewer or 0 drawn;
  - the **loop guard**: 4 free draw-1 cards with a 2-card hand plus 2 in the discard pile, played in DraggableCard's order (draw, then play). Each card is played once, with a forced mid-shift reshuffle, the final draw returns 0, and the next shift deals again;
  - `ClockOffStaff`: event order and payload (snapshotted), discard untouched at `OnStaffClockingOff`, and no events when empty;
  - `InitializeDeck` clears the pile; `CleanseRedTape` cleans On Shift.
- **`ShiftReportFlowTests.EndShift_ClocksOffTheStaffBeforeTheReport`**: when `OnShiftReportReady` is raised, `onShiftPile` is empty and the discard pile holds the played cards plus the hand.
- **BalanceSim.Tests:**
  - `BalanceFixesEngineTests`: the reshuffle tests are rewritten, and the Licensed Doctor/Chief loop test now expects both On Shift.
  - `TrashEngineTests`: two `DoesNotContain(…, DiscardPile)` checks became `OwnedCards`, since a discard-pile check passed vacuously now.
  - New `OnShiftPileEngineTests.cs` (5): On Shift then back at End Shift; exhaust; the discard-only reshuffle; the loop guard; `OwnedCards` includes On Shift.
- **Results:**
  - EditMode 706/706 (was 682);
  - `dotnet test Tools/BalanceSim.Tests -c Release` 227/227 (was 222);
  - recompile clean (0 console errors).
- **Notes for the lead and UI:**
  - `OnStaffClockingOff` and `OnOnShiftChanged` pass the live `onShiftPile` list, which is cleared straight after `OnStaffClockingOff`. A subscriber that keeps the reference (for example to animate the cards later) sees an empty list, so copy it in the handler.
  - The `CleanseRedTape` XML summary still says "draw pile, hand and discard pile"; the code covers On Shift too.
- **Ordering (UI):** `DraggableCard` raises `OnCardPlayed` before `PlayCardFromHand`. As a result, `StaffSynergyManager.OnTeamReady` fires while the card that completes the pair is still in the hand, and its `OnOnShiftChanged` comes after that. A team-link listener that looks for both cards in the On Shift row inside `OnTeamReady` will find only one; defer it, or match it in `OnOnShiftChanged`. No test covers this, because it needs `DraggableCard.PointerUp`.

## UI (cc-ui-ux-specialist): done
- **New `Assets/Scripts/UI/OnShiftRow.cs`**: bootstraps on `sceneLoaded` the way `HandoverBadge` does, so no scene edits are needed. It subscribes in `Start`, because `StaffSynergyManager` is created in `AfterSceneLoad`, after `sceneLoaded`.
  - **Layout:** a world-space strip at y −4.95, z −1 (in front of the board, behind the hand at z −2). Tokens fill outward from the centre in play order: the 1st goes just West of centre, the 2nd just East, and so on. Spacing is 1.2, compressed so the row stays inside x ±8.3. The row rebuilds on every `OnOnShiftChanged`, reusing tokens from an `ObjectPool`, so a Red Tape cleanse is covered.
  - **Sorting:** the "Player Hand" layer at order −60.., below the hand's SortingGroup (order 0, 100 while hovered), so a lifted hand covers the row.
  - **Hover preview:** one full-size `ActionCardView`, instanced from `HandView.actionCardPrefab` at scale 1, on the "Dragging" layer, clamped to the camera. Its `DraggableCard`, every `Collider2D` and `CardTypeTooltip` are disabled, so it is never draggable, never a pointer target and never a drop target in `UpdateDragTarget`. A tag under it reads "Back at End Shift". On a glowing card the tag adds a line: "Team ready: click to assess (Tier N)". The preview hides on exit, on `OnCardDragStarted`, at clock-off, and while `HandView.isDraggingCard`.
  - **Team link:** `ApplyTeamLink()` reads `StaffSynergyManager.TeamReady`, `ReadyDoctor` and `ReadyNurse` after every rebuild and on `OnTeamReady`, and finds the latest-played token of each. Both tokens pulse a green glow, joined by a `LineRenderer` arc. Clicking a glowing token (press and release on it) calls `TryBeginTeamAssessment(tokenPos)`. `OnTeamSpent` clears the link. A one-time tip shows as a `GameFeedback` popup, with PlayerPrefs key `ChiefComplaint.Tip.TeamAssessment`. `TutorialManager` is a fixed welcome sequence with no one-off tips, and a modal mid-shift would interrupt play, so I didn't use it.
  - **Clock-off:** `OnStaffClockingOff` detaches the tokens at once (it never keeps the live list), then flies them with unscaled time to the HUD `DiscardCount_Text`: 0.08 s apart, 0.35 s each, cubic ease-in. They are released to the pool when they land. The empty `OnOnShiftChanged` that follows is a no-op.
  - **`public static float ClockOffSeconds`:** the animation time left.
  - **`public static bool ContainsPointer(Vector3 world)`:** see the HandView item below.
- **New `Assets/Scripts/UI/OnShiftMiniCard.cs`**: the pooled token, built in code with no prefab. It is 1.12 × 1.47, with every size set through `SpriteRenderer.size` in Sliced mode and no Transform scale. It has:
  - the hand card's `Card_Front` sprite and material, tinted with the type colour;
  - a dark top strip with the `CardTypeIconsSO` icon;
  - `cardArt` when the card has some (no card sets it yet);
  - a TMP name and a glow;
  - a `BoxCollider2D`, with `IBoardPointerHandler` for hover and click.
- **`ShiftReportDialog.cs`**: `Open` still sets `IsOpen` at once, so `GameManager` waits. It now waits `OnShiftRow.ClockOffSeconds` before a 0.2 s fade-in, using a `CanvasGroup` on the backdrop.
  - While hidden or fading, `interactable` is false, so Continue can't be clicked. `blocksRaycasts` stays on the whole time.
  - `OnShown` fires when the report starts to appear, which is the audio hook.
  - In EditMode, or when there is no delay outside play mode, it shows at once.
  - `Close`/`Hide` reset the state.
  - `test run --filter ShiftReport`: 65/65 passed.
- **`HandView.cs`**: the hand's lift trigger (`liftTriggerHeight` 0.3 = below world y −3.2) covered the whole row. A lifted hand at z −2 then won every raycast, so the tokens could never be hovered while you held cards. The hand now stays down while `OnShiftRow.ContainsPointer` is true, meaning the pointer is in the row band across the tokens' x range. The trade-off: you can't grab a lifted hand card by its top 2 units over the row band, but you can still grab it lower down.

### Verified (play mode, then stopped)
- **Recompile:** clean, 0 errors.
- **Hover and link:** I played 4 cards, then Medical Student and Nursing Student, through `DeckManager.PlayCardFromHand` and `StaffSynergyManager.RegisterPlayedCard` (DraggableCard's path).
  - `Temp/onshift.png`: six tokens under the wings, with the Doctor/Nurse pair glowing and linked.
  - `Temp/onshift-hover.png`: the preview, the tag and the team line.
- **Clock-off with a report:** the report opened at once, with `IsOpen` true, alpha 0 and not interactable, and `ClockOffSeconds` 0.59. Next check: alpha 1 and interactable (`Temp/onshift-report.png`).
- **Not checked:**
  - **Real pointer input.** `runtime simulate_pointer` didn't reach the player loop with the Editor unfocused: the device updated, but the `Point` action stayed at (0,0), even with the Input System focus settings changed for the session (restored afterwards). Instead I called the handlers directly:
    - `PointerEnter`/`PointerUp` on the glowing mini: `TryBeginTeamAssessment` ran. The Ward was empty, so it showed "No one to assess" and the team stayed ready.
    - `ContainsPointer`: true at (−0.6, −4.95), false at (0.13, −1.8).

    So the real-mouse feel, and HandView actually staying down, still need a hands-on check.
  - **The flight itself.** A capture takes longer than the 0.6 s animation, so I saw no frame of it.

### For the lead
- **An empty report hides the clock-off.** With nothing to report, `GameManager.EnterResearchDevelopment` calls `ContinueToResearchDevelopment()` straight away, so the R&D panel (Screen Space Overlay) covers the flying cards (`Temp/onshift-clockoff.png`). For the animation to show every shift, delay the R&D open by `OnShiftRow.ClockOffSeconds` in that branch, for example with a coroutine or invoke on GameManager. That is your file.
- QA's "Ordering (UI)" note no longer applies after your `DraggableCard` change. In any case, `ApplyTeamLink` runs on `OnTeamReady` and after every rebuild, so it doesn't depend on the order.
- Testing writes the one-time tip key: reset it with `PlayerPrefs.DeleteKey("ChiefComplaint.Tip.TeamAssessment")`. I cleared it after my checks.
- `StaffSynergyManager` already shows "Team ready: click the pair On Shift" at the play position, and the first time it also shows my one-time tip. Drop one of them if that is too much.

## Lead: final
- `DraggableCard` now moves the card On Shift **before** raising `OnCardPlayed`, so `OnTeamReady` listeners see both cards in the row (QA's ordering note no longer applies).
- `GameManager.EnterResearchDevelopment`: with nothing to report, R&D opens after `OnShiftRow.ClockOffSeconds` (Invoke), so the clock-off is visible every shift; `ContinueToResearchDevelopment` re-checks the phase.
- Verified: EditMode 706/706, PlayMode 7/7, BalanceSim.Tests 227/227, no console errors. In play mode, playing the whole hand then drawing reshuffled only the old discards (On Shift untouched), a draw with every card in hand or On Shift returned 0, and End Shift moved 5 On Shift cards to the discard pile and opened R&D 0.67 s later.
- Not verified: feel with a real mouse (hover, click the pair, hand staying down over the row), and the flight animation frames.
- Balance: Tools/BalanceSim/reports/2026-11-22-on-shift-pile.md.
