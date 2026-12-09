# Tracing the C# back to the original

Every reconstructed operation says where it comes from, how sure we are, and where it
deliberately differs. The C# keeps readable names; the trace lives in short comments and in one shared
map. A reference to an address does **not** prove fidelity: only tests and oracles do, and the trace says
which ones cover the code.

## Coordinates

| Kind | Written as | Meaning |
|---|---|---|
| Function | `gff_read_range sub_34DA6 exe 0x2A1A6` | catalogue name (the project's catalogue of names), analysis name, start offset in DSUN.EXE |
| Data | `DS:12E2` | DGROUP offset |
| File data | `exe 0x49C42` | a file offset in DSUN.EXE |

Names are the project's own catalogue names; when a function has none yet, the analysis name
(`sub_XXXXX`) and the offset are enough.

## Source status

| Status | Meaning |
|---|---|
| `matched` | the original's code reconstructed as C that compiles to identical bytes (the byte-exact C reconstruction, a separate part of the project that is not published) |
| `functional` | C that behaves as the original and was checked against it, but is not byte-identical (the same reconstruction) |
| `asm` | known only as a named assembly listing (the same reconstruction) |
| `data` | a table or variable, not a function |

The status says what the author read when porting the function (the `// orig:` comments call it "matched C", "functional C" or "symbolic assembly"). It does not say how well the C# is tested: the tests and the oracle do (`oracle/README.md`). `SourceMapTests` checks the map.

## In the code

One comment per reconstructed operation (class, method or block), on the line above it:

```csharp
// orig: gff_segment_chunk sub_34C09 exe 0x2A009 matched; tests: GffArchiveTests
// orig: the block table DS:12E2 (sources, exe 0x49C42) and its lengths (exe 0x3EA20); tests: SaveGameTests
```

Further markers, each on its own line where it applies:

* `// DORMANT: …` a branch the original has but nothing reaches (kept; say why and under which state it would run).
* `// DIVERGENCE: …` the C# behaves differently on purpose (a bounds guard, a host difference) and what the
  original does instead.
* `// UNCERTAIN: …` the mapping or meaning is a guess (a field's name, an unread header word).
* `// C: …` a C-specific point the port had to honour: 16-bit wrap-around, signed/unsigned comparison or
  division, integer promotion, argument evaluation order (the order of random draws), aliasing, side
  effects inside expressions, uninitialised locals or stale globals the original reads.
* `// BUG: …` an original bug, reproduced as the original has it. Original bugs are kept by default for faithfulness
  (project decision, 2026-11-24): the Classic mode, the default, plays them.
* `// FIX(id): …` over the branch that corrects the bug `id` in the Fixed mode (`GameplayMode.Fixed`, chosen per saved game,
  project decision 2026-12-09); the Classic branch beside it is the original's step. Every FIX id is a register entry and a row of
  `OriginalFixes.All`, and the fix is tested in both modes (`OriginalFixesTests`).
* `// BUG (changed): …` an original bug the C# deliberately does not reproduce; the text says what the original does and
  what the C# does instead. Every `BUG` marker has an entry in `verification/original-bugs.json` (id, routine, effect,
  whether play can show it); `python a tool of the maintainers (not published)` checks the two agree and `--md` writes
  `verification/ORIGINAL_BUGS.md`. A read of uninitialised or out-of-range memory whose value the C# cannot know (stack
  residue, a table read past its end) stays a `DIVERGENCE`, `C:` or `UNCERTAIN` note; the ones the replays expose are listed
  in the register's `undefined_behaviour` section.

## Rules

1. **Every branch of the source is preserved**, dormant and odd paths included. A branch that truly cannot be
   expressed is a `DIVERGENCE` with its condition.
2. Read `matched` C as the specification; check `functional` C and `asm` against the disassembly where
   behaviour depends on it, and say so (`checked against asm`).
3. Review explicitly: arithmetic width and sign, evaluation order, aliasing, side effects. Note each case that
   matters with `// C:`.
4. Never simplify silently: an omission is a `DIVERGENCE`, a guess is `UNCERTAIN`.
5. Add the operation to `docs/source-map/map.csv`.
6. Never copy reconstructed source or game bytes; the rewrite re-expresses the rule in C#.

## The shared map

`docs/source-map/map.csv`, one row per reconstructed operation:

| Column | Content |
|---|---|
| `csharp` | `Type` or `Type.Member()` |
| `file` | the C# file that defines it (relative to ``) |
| `original` | every coordinate the operation reproduces, `;`-separated; each must appear in `file` |
| `coordinate` | the main coordinate |
| `status` | `matched` / `functional` / `asm` / `data` |
| `verified_by` | tests or oracle corpora covering it |
| `notes` | `dormant: …`, `divergence: …`, `uncertain: …` in short |
