# Event lockstep: the C# host's side

Agreed by the rewrite track on 2026-10-22, answering the proposal in the maintainers' notes (not published) ("Host agreement pending"). The recording track
owns the original's side (DOSBox-X) and the comparison; the rewrite track owns this host. A change to a schema name or to the
meaning of a field needs a new version.

## Invocation

`dsun-headless lockstep REQUEST.json RESPONSE.json` (the existing command). The request's `schema` selects the
protocol: `dsun.lockstep-request.v1` keeps the loaded-save checkpoint protocol;
`dsun.lockstep-events.v1` is the event protocol below. Exit code 0 when every event ran, 1 when an event failed (the
response is still written), 2 for a request the host rejects (no response).

## Request: `dsun.lockstep-events.v1`

```json
{
  "schema": "dsun.lockstep-events.v1",
  "projection": "dsun.world-state.v1",
  "exe_sha256": "7bbd84f1...",
  "save": {"path": "build/.../SAVE01.SAV", "sha256": "...", "bank": 0},
  "archives": {"GPLDATA.GFF": "<sha256>", "RGN02.GFF": "<sha256>"},
  "random_state": 12345,
  "events": [
    {"id": "e1", "type": "gpl", "chunk": 62, "entry": 2717,
     "inputs": {"menu": [1, 2], "yes_no": [1], "strings": ["NAME"], "numbers": [3]}}
  ]
}
```

* Paths are relative to the project folder. The host verifies every hash before running anything (mismatch: exit 2).
* `random_state` is the Borland generator's 32-bit state when the save is loaded (`BorlandRandom.State`). Time is the
  game's own (name slot 0x29); there is no wall clock.
* Events run in order on one world: the save is loaded once, and each event's changes stay for the next. An event
  is `ScriptMachine.Run(chunk, entry, type)`.
* `inputs` answer the script's questions in order, per kind. A question with no answer left fails the event
  ("input exhausted"), never a default.

## Response: `dsun.lockstep-events-actual.v1`

```json
{
  "schema": "dsun.lockstep-events-actual.v1",
  "projection": "dsun.world-state.v1",
  "request_sha256": "...",
  "events": [
    {"id": "e1", "status": "ran", "state": {"...": "..."}, "text": ["...page..."], "services": ["music 3"]},
    {"id": "e2", "status": "unsupported", "reason": "opcode 5E Teleport", "state": {"...": "..."}}
  ]
}
```

* Every request event appears, in order. `status` is `ran`, `unsupported` (the C# lacks something: the reason names
  it), `fatal` (a condition the original treats as fatal) or `input exhausted`. After a failed event the remaining
  events are reported `skipped`; the harness counts all of them as failures.
* `state` is the projection after the event, also after a failed one (so the harness can see how far it got).
* `text` (the pages the text window showed) and `services` (the host services called: music, sound, fights, waits)
  are presentation, outside the projection; the harness may compare them separately.

## Projection `dsun.world-state.v1`

The names and widths are those of the oracle fixtures (the maintainers' notes (not published), the maintainers' notes (not published),
the maintainers' notes (not published)), so a recorded original state compares field for field:

* `name_20` .. `name_2c`;
* `global_flags`, `global_words`, `global_longs`, `global_strings` (and the `local_*` cells after the event);
* `object_catalog` (hex, three bytes per handle) and every pool's records (`pool_1` .. `pool_5`, hex);
* `actor_<n>_<field>` for the 320 actors' typed fields; `visible_<n>_actor`;
* `order_<n>_<field>` for the 48 order records, `active_order_head`, `free_lists`, `catalog_counts`;
* `effects` (hex, the 192 ten-byte records) and `effect_count`;
* `map_flags` (hex, the two bitplanes in the SAVE/9 layout);
* `party_guest_joined`, `party_guest_handle`, `random_state`.

A field the C# does not model yet is omitted and listed in the response's top-level `unmodelled` array; the harness
treats an omitted field as a failure unless the comparison scope excludes it explicitly.

## How to run (implementation notes)

Implemented in `DarkSun.Host.Headless`: `EventRequest` (validation), `EventInput` (the answers), `EventLockstep` (verification, the
run, the response) and `WorldStateProjection`. Tests: `tests/DarkSun.Host.Tests`.

```
dotnet publish src/DarkSun.Host.Headless -o build/tmp/headless
set DSUN_GAME=C:\Games\Dark Sun            (or the "game" key of dsun.local.json)
dotnet build/tmp/headless/dsun-headless.dll lockstep docs/lockstep-events.example.json build/tmp/response.json
```

`docs/lockstep-events.example.json` is a request with four events on a saved game (copy the save to
the maintainers' saved game SAVE01.SAV (not published); the hashes in it are of the author's files). Which entries run to their end from a save: `dsun-headless
script survey --save SAVE`.

Details the protocol text leaves open, as implemented:

* Paths are resolved as given if absolute, else relative to the working folder, the request's folder, or a folder enclosing
  either. `archives` must name `GPLDATA.GFF` and the save's region archive (`RGN<region in hex>.GFF`, the region being block 17: region
  42 is `RGN2A.GFF`); every named file is hashed first. Any mismatch, unknown input kind, repeated event id or malformed field is exit 2.
* `inputs.menu` answers are item numbers from 1. `inputs.yes_no`: 1 is Yes, 0 or 2 is No (the question is a two-item menu).
  Any other value, or a menu item the menu does not have, fails the event as `unsupported` ("invalid input"), never a default.
  `strings` and `numbers` are accepted, but the machine asks for neither yet: they are reported in the event's `unused_inputs`
  (as are menu or yes/no answers left over), which the harness may treat as a sign the scripts diverged.
* An event ends `ran`, `unsupported` (a port gap, an invalid input, or the 10,000,000-instruction limit the host sets because the
  original has none), `fatal` (`ScriptFatalException`) or `input exhausted`. A failed event has `reason` and `last_opcode`; its `state`
  is still the projection. Events after it are `skipped` and have no `state`.
* Encodings: scalars and the `global_*`/`local_*`, `free_lists` and `catalog_counts` arrays are JSON integers (arrays of integers, bytes
  unsigned, words and longs signed as the fixtures give them); `object_catalog`, `pool_1`..`pool_5`, `effects` and `map_flags` are
  lower-case hex. `random_state` is the generator's 32-bit state after the event.
* Top-level `unmodelled` lists the fields the C# cannot produce (none for the world state now; `free_lists[3]` is the item records' head, DS:4D76). `load_divergences` is additional: what a load does not reproduce yet. The save loader reads the saved heads, counts, registers (blocks 38 to 49), active order head and trigger table (blocks 37, 50 to 60) as saved and, when the request names `SEGOBJEX.GFF`, rebuilds the actors as the original does (`SavedWorld.Restore`). The loader replay showed the original's values at the bank return equal the saved ones (free heads, counts, time); the differences region02-load.json shows come from scripts run about 40 s after the load, not from a scene rebuild. What a load still does not reproduce is listed in `load_divergences`.

## Frame-scheduled v2: `dsun.lockstep-events.v2` (accepted in principle 2026-10-22)

The project lead accepted the recording track's proposal. Same command, `dsun-headless lockstep REQUEST RESPONSE`; v1 is unchanged (a v1 request gives byte-identical responses to before). The response schema is `dsun.lockstep-events-actual.v2`, the projection stays `dsun.world-state.v1`.

**Request.** As v1, plus `clock` `{"mode": "manual-96hz", "initial_tick": u32, "initial_tick_pending": bool, "initial_palette_due": bool}` (all explicit; set once after the load, saved game time untouched) and these events:

* `{"id", "type": "frame", "ticks": n}`: `n` timer callbacks (`WorldUpdate.Tick`, exe 0x25D18), then one frame (`WorldUpdate.Frame`, exe 0x1CA61), then the projection. No inputs.
* `gpl`/`mas` events as v1, but every answer is an object `{"value": ..., "before_answer": [{"ticks": n}, ...]}` (menu, yes_no, strings, numbers; the array explicit, `[]` for an immediate answer). A plain v1 value is rejected (exit 2).
* The archives must name `SEGOBJEX.GFF` and `RESOURCE.GFF` besides GPLDATA and the region archive for frames to run (animations, bitmap sizes). Without them a frame is `unsupported` ("Frames need ...") and the timing fields are listed as `timing.<field>` in `unmodelled`.

**Clock.** Nothing ticks by itself. Ticks wrap as uint32. There is one Borland generator, seeded once by `random_state`, shared by scripts and frames (the world's frame code has no random source of its own). `TickPending` (DS:1F7E) and `PaletteDue` (DS:1194) are seeded and reported; the host never clears `PaletteDue`.

**Questions.** A question reserves its answer when it opens (an answer index per kind; a script fired by a frame that asks too takes the next one), checks it (invalid: `unsupported` "invalid input", no frame runs), runs the answer's `before_answer` frames in order (each: its ticks, then one frame) and delivers the answer whole (a string line is returned in one piece, lower-cased and cut to 40 bytes by ReadText). A question with no answer left fails `input exhausted` at that boundary, before any frame. Answers never asked are `unused_inputs`.

**Response event** (besides v1's fields) `timing`:
`start_tick`, `end_tick`, `start_tick_pending`, `end_tick_pending`, `start_palette_due`, `end_palette_due` (flags as 0/1), `scheduled_frames` (frames of opened questions plus 1 for a frame event), `completed_frames`, `answers` `{menu, yes_no, strings, numbers}` (answers reserved), and `frames`: one row per frame run, `{kind: "menu"|"yes_no"|"strings"|"numbers"|"event", index (the question's index within its kind, 0 for an event), ordinal (1-based within that question), ticks, before_tick, after_tick, completed (0 if a script it fired stopped)}`. Also `nested_scripts` (when any): each script a frame started while an outer script was paused, `{chunk, entry, type, during, outer_chunk, outer_context_depth, outer_ip_slot, outer_ip}`. Top level: `clock` `{mode}` and `dialog_divergences` (below).

**Nested scripts.** The original's `vm_run_gpl` saves nothing of an outer script: it resets stop, trace, context depth, IP slot, if and compare depths, installs its context at ring slot 1 and clears only stop at the end. The machine's fields are those cells and a nested `ScriptMachine.Run` clobbers them the same way, so the C# reproduces the original's behaviour, not a managed suspend/resume: after a nested run the outer script continues on the nested script's IP and chunk (usually ending at once or running garbage). Only the host's instruction limit count is kept across the nesting, and ReadText reads its destination cell before the dialog opens as the original does (sub_7493D(ptr, 0x28)). Reporting this as a gap against the proposal's "preserve the suspended outer VM context": the original does not preserve it either; the proposal's sentence should be corrected unless the native run shows otherwise.

**The dialog guard (2026-10-22).** A question suspends the scene as the original does, so the idle pump does nothing while it is open and no nested script fires. Opening (sub_84F23, exe 0x7CE83: commands 2 "END", 3 menu/Continue/yes-no, 4 ReadText) calls `sub_27B2A` (`GameWorld.SuspendScene`, only when the scene mode DS:0BC9 is not 0 or 2): the animation resources are released (`sub_2E0E8`: each visible actor's cache slot becomes its negated resource, the cache is emptied, DS:1F82 = 0), DS:0BB6 = 0, the input mode is saved and cleared (`sub_2814C(0)`: DS:4C25 = DS:11B8, DS:11B8 = 0) and DS:0BC9 = 2; DS:11B2 = 1. The string dialog's end (`sub_856F5`, exe 0x7D655, from `sub_74975`) and the text "CLOSE" resume the scene (`sub_27CC9`: DS:1F82 = 1, DS:11B8 = DS:4C25, DS:0BB6 = 1, DS:0BC9 = 1); ReadText also sets DS:11B4 = 1 and a menu's answer only clears DS:11B2 (`sub_859A9` calls `sub_856C0`, not the resume), so a script's world stays suspended from its first window to its "CLOSE". The words live on the world (`GameWorld.Dialog.cs`: `WorldEnabled`, `SceneMode`, `TextWait`, `StringReady`; `WorldUpdate.Running` and `SceneMode` read and write them); `ScriptHost.Text` wraps every text window in `DialogText`, which calls `IScriptWorld.OpenDialog/CloseDialog`. The headless v2 host sets the scene mode to 1 after the load (the native table shows the scene suspends, which `sub_27B2A` does only for mode 1; the recording track to confirm DS:0BC9 = 1 at the native scene boundary). Tests: `EventLockstepV2DialogTests`.

Result on `scene-dialog-two-modes` (native run recorded in this checkout with `the recorder (not published)`, compared with `the recorder (not published)`): both frames complete, no nested script, the timing equals the native one field for field (end tick 66, tick-pending 1, palette-due 1), and the strict comparison falls from 288 differences (1ed0942) to 32: 30 `actor_N_bitmap_cache_index` (the original has them from its scene draw at the load; the native world has them before the event too), 1 `map_flags` byte, and the declared `dialog_divergences`; game time (name 0x29) is an excluded load difference.

**Not reproduced (`dialog_divergences`).** The display work of the dialog: the redraw and display buffers, the hold counter DS:0BB8, DS:0BBF/0BBD, the cursor and portrait resources, the F_3e60 record flags, and the window objects. The menu, Continue and yes/no dialogs follow the original's code but have no native trace (only ReadText's words were captured). The host does not clear `palette_due`. Combat (the sub_26BB6 branch of the idle callback) runs as ported.

### Questions for the recording track

1. Confirm the answer object for menu and yes_no (`{"value": 1, "before_answer": []}`) and the `timing` names and shapes above (flags as 0/1, `frames` rows incl. `completed`, `answers` counted at reservation, `nested_scripts` and `dialog_divergences` outside the comparison).
2. Invalid answers are checked when the question opens, before its frames. Is that what the native adapter can do, or only on delivery?
3. What does the original dialog do to DS:11B8/4C25 (and anything else) for each question kind (menu, Continue, yes/no, ReadText) at open and close? Please give a native trace; the host needs it for the world effects, and it decides whether an idle or visibility script can fire while a question is open at all.
4. Does the idle callback 0x1CA61 clear DS:1194 (palette work), or does something else? The host leaves it set.
5. Does the native run, for a frame that fires a script while a question is open, show the outer script resuming normally or clobbered as `vm_run_gpl` implies? One native case decides it.
6. The C# assumes after the load: input mode 1, scene mode 0, world running (the clock-proof receipt shows input mode 1, scene mode 0). Please confirm for the party save.
7. The party save's first frame fires the arena announcer (idle script, chunk 2 entry 1) which stops at Request 14 (story fight, not ported): every frame on this save is `unsupported` in C# until combat is ported. Is the native run the same?

## Explicit PrintText acknowledgements (v2 extension, 2026-10-22)

Adopted from the maintainers' notes (not published) ("Explicit PrintText acknowledgements"). A v2 `gpl`/`mas` event may carry `inputs.acknowledgements`, a list of
`{"value": 1, "before_answer": [{"ticks": n}, ...]}` (only the integer 1; anything else, a plain value or a missing `before_answer` is exit 2). v1 requests and
frame events reject the key (exit 2).

* A text page that waits (`TextWindow` calls `WaitForDismiss` only when "END" shows text: not an empty buffer, not a "DEBUG" page) reserves the event's next
  acknowledgement at the wait, runs its `before_answer` frames while the text dialog is open (world suspended, so no nested script), then returns. A
  nonblocking page consumes none. No answer left: `input exhausted` ("acknowledgement") at the wait, before any frame; the page is already in `text`.
* In a v2 event a waiting page without an answer fails the same way, also when the event has no key (and in a frame event, which takes no inputs: a script it
  fires that prints a page stops there). v1 dismisses text without input as before. This is a change from the first v2 host, which dismissed every page.
* `timing.answers.acknowledgements` (frames of kind `"acknowledgements"`) is reported exactly when the event carries the key, even empty; the other events keep
  the four counters. Unasked answers are `unused_inputs.acknowledgements`.
* The world's `Random` is now the host's one generator (seeded by `random_state`): combat (turn order, attacks, deaths) draws from `world.Random`, which was
  a separate generator seeded 1 before.
* Replays of `manual96-announcer-zero.json` and `-two.json`: `tests/DarkSun.Host.Tests/EventLockstepV2Manual96ReplayTests.cs`. The announcer event's
  timing (clock, flags, frames, five counters) and unused inputs equal the original's exactly; of the projected cells (11,569 compared) 481 differ, every one
  with a declared cause (load: animation cache slots, camera, combat scratch, game time; announcer: the twelve extra actors the original has after Request 14,
  and the draw's cache slots, widths and heights). combat-frame-1 is NOT EQUIVALENT: the original stops in `sub_8A13E` (overlay 192, exe 0x8269E) at its
  40-tick wait (a declared native limit) with a mid-frame state; the C# has no such wait (the overlay is not ported) and completes the frame; everything of
  the timing but `completed` is equal. combat-frame-2..8 are skipped natively, so NOT REPLAYABLE (the C# runs them).

## The scene opening at a v2 load (2026-10-23)

The native load of a numbered save does more before its first idle boundary than the bank restore and the numbered-save wrapper: the scene opens (`region_open_scene`
sub_277F3, exe 0x1CBF3). A v2 request now runs the same on the C# world (`GameSetup.OpenSceneAfterLoad`, called by `EventLockstep.Execute` after the
restore, before the manual clock and the Borland generator are seeded; v1 keeps the loaded-save protocol and does not):

* the region's wall art takes the bitmap cache's first slots (sub_2F243 exe 0x24643: WALL 100 * region + i until one is missing), then the combatants are placed (sub_6C3A2
  and `ActorPlacer` sub_6C65F exe 0x62B0F: footprints cleared and set, each centred on its tile: map flag bits 64 and 32), the bitmap of every visible record is loaded in
  record order (sub_315E0 exe 0x269E0) and the view is centred and drawn (the draw prepares the bitmaps of the actors still without a slot). Together they give the actors'
  `bitmap_cache_index` the numbers of the native cache (no per-field exclusion is left for them);
* the tile event of the party handles 0..3 runs in order (priority 0 for the selected member, else 1). The last member writes the event registers (names 0x21, 0x22 =
  its tile, 0x26, 0x27, 0x28 = the actor). This is the root cause of the desert GPL114:225 mismatch (the native load leaves Target = 3, the saved value is 45, and the script
  decrements word 85 only for Target 3): it is not the placer and not a decrement rule. The party members of the probe saves stand off the map at tile (132,102), outside
  the 128 x 98 grid, where no trigger matches;
* the headless setup connects the tile events of creation as well (`GameSetup.ConnectEvents`: the actor creation's arrival reaches the move-tile event, as sub_2E48A
  exe 0x2388A does for a combatant), which the SDL host did only in its play command. Note for the SDL host: its loaded game still sets scene mode 1 itself and never
  opens the scene; it should call `PlayedGame.OpenScene()` before that.

Result on the 12 events of the recording track's three-save probe: the strict `dsun.world-state.v1` hash and the whole timing object equal the native ones for all 12 (test
`EventLockstepSweepProbeTests`; `the recorder (not published) --run-host` reports every state/timing equal; its only error is the host's non-empty `dialog_divergences`).
On the two manual 96 Hz combat cases the declared differences fell from 481 cells to 1 (game time 99 against 115/122, the pre-manual clock, which the frozen-load protocol
removes); the Request 14 actor count and the animation cache slots now equal the original's.

### The v2 world is the game's own setup (2026-10-23)

A v2 request that names SEGOBJEX.GFF and RESOURCE.GFF now builds its world with `GameSetup.Load` (as the playthrough host does) instead of `SavedWorld.Restore` alone: the
executable's tables are loaded (skill tables, roll modifiers, power and AI tables: 54 sweep events failed "tables not loaded" before), PartyTport / Teleport run the region
transition over the save's banks (they were silent no-ops: 93 sweep events ended in other states), the resources of every region are available, and creation and
movement run the region's tile events. v1 requests and hosts without the folder keep the earlier construction. `load_divergences` is unchanged otherwise.

### The full plan run on the C# alone (2026-10-23)

No native result exists for the 3,414 requests of `contracts/sweep/full-plan.json` (recording track's capture is pending; only the 12-event probe is recorded), so there is nothing to
compare: this is what the C# does with each request (one process per request, the plan's default answers: 16 each of menu 1, no, "oracle", acknowledgement 1). **ran 3,258,
fatal 95, input exhausted 52, unsupported 9** (arena 1,096 ran, desert 1,083, whitesands 1,079). The stops, by reason, are the sweep's list of port gaps and answer limits:

| stop | events (distinct entries x 3 saves) | meaning |
|---|---:|---|
| fatal: "The line of sight reaches the map point 131,101, outside the region" (LineOfSight 0x10) | 73 (33 entries) | the original reads the map byte past the 128 x 98 grid without a bound; the bytes past it are the executable's data segment (DS:0556 + y*128 + x, string literals at 0x3856..), identical in the three native images. Port gap: model them from DSUN.EXE |
| unsupported: "Request 3 is not ported yet" | 9 (GPL 28:1, 38:435, 71:5141) | the Request 3 service |
| input exhausted (menu 49, string 3) | 52 | the script asks more than the plan's 16 answers: a limit of the plan's default answers (the native event ends the same way), not a C# gap |
| fatal: "Script global calls nest deeper than 16 contexts" | 12 (4 entries: 14:1581, 14:1587, 114:2702, 114:2708) | runaway CallGlobal recursion under the default answers; the original's context ring has the same 16 slots (check against the native capture) |
| fatal: "Script menu has no enabled item" | 6 (69:1, 72:1) | a menu the save's state leaves empty |
| fatal: "Object handle 32766 lies outside the catalog" (Give) | 3 (62:5749) | a script naming a handle that the state does not hold |
| fatal: "Visible object -1 lies outside the allocation" (VisibleTrigger 0x1B) | 1 (arena 51:5487) | the opcode with an unset object after the region change |

Strict comparison awaits the recording track's native capture of the plan.

## The map's neighbourhood (v2 extension, 2026-10-24)

LineOfSight (opcode 0x10) walks its ray through the far map pointer DS:0556 and reads `pointer offset + y * 128 + x` (16-bit wrap) without a bound. A point outside the 128 x 98 grid therefore reads heap memory next to the map's allocation, which depends
on the load history and differs per save (native follow-up: arena (131,101) = 20, desert (131,102) = 31, Whitesands (132,101) = 221). The C# world holds
those bytes as `GameWorld.MapNeighbourhood`; a read of a byte it does not hold ends the event `unsupported` ("... outside the grid ..."), never a guess.

A v2 request may carry them (a v1 request with the key is exit 2):

```json
"map_neighbourhood": {"pointer_offset": 4, "bytes": [{"offset": 13063, "value": 20}, {"offset": 12934, "value": 125}]}
```

`offset` is the segment offset the native read reached (the recorder's `read_offset`), `pointer_offset` the map pointer's offset (`map_pointer.offset`).
Unknown fields, a repeated offset or an out-of-range number are exit 2. Replay: `EventLockstepSweepFollowupTests` (contracts/sweep/native-followup): the six
returned LineOfSight events (GPL12:1 and 41:1227 on the three saves) equal the native strict state hash and timing with the recorded `outside_map_reads`; the
desert save's three returns after 49 nested contexts are a declared divergence (the C# stops at the 16th context; the original overruns its context arrays
into the IP ring, segment 3781); the twelve wall-bounded attempts are not replayable. For the recording track: the full sweep comparison can pass each event's
`outside_map_reads` as `map_neighbourhood`.
