# The script text window

How the original shows script text, menus and portraits, as the C# `TextWindow`,
`NarrationLayout` and `TextWindowRenderer` reproduce it. Specified on 2026-10-22 by
reading the unpublished C reconstruction (matched C of overlay 173, symbolic assembly of overlay
185); geometry and art were checked by drawing the game's own resources at the
traced coordinates. Not yet compared with captured screens of the running game.

## Calls

Script opcodes reach the window through overlay-173 wrappers (matched C), which all
call one command routine, `sub_84F23(command, text, argument)` (overlay 185):

| Script call | Wrapper | Commands |
|---|---|---|
| PrintText | exe 0x6B989 | 2 (append; mode not read), then a modal wait while busy |
| PrintValue | exe 0x6B9A6 | `ltoa`, then 2 |
| NewLine | exe 0x6B9D4 | 2 with "\n" |
| Menu line | exe 0x6B93B | 0 (line number not read) |
| Menu choice | exe 0x6BB7E | 3, then wait for a choice |
| Continue | exe 0x6B785 | 0 [PressContinue], 0 "Continue", 3, wait |
| AskYesNo | exe 0x6B7BD | 0 [AnswerYesNo], 0 "Yes", 0 "No", 3, wait; yes = choice 1 |
| ShowPicture / ClearPicture | exe 0x6B926 / 0x6B900 | 1 with the picture (0: none) |

- **Command 0:** the first line after a menu was shown is the next menu's title (at most
  50 characters, `strncpy`); the following ones are items. At most 10 items; an item over
  50 characters is cut to 49.
- **Command 1:** sets the portrait, `GPLDATA.GFF PORT/n` (0: `RESOURCE.GFF BMP 12000`
  frame 1, the empty frame).
- **Command 2:** appends to a 1 KB buffer (1023 characters; the rest is dropped). It draws
  nothing. Two texts are commands:
  - `"END"` shows the buffer and waits for the player to dismiss it (Esc, Enter, Space or a
    click). The text then stays on screen until it is replaced.
  - `"CLOSE"` closes both windows and forgets the buffer, the portrait and the menu.
  - Text beginning with "DEBUG" is shown only in the original's debugging mode.
- **Command 3:** shows the buffer and the menu, then waits. The result is the chosen item's
  number from 1. The buffer and the items are then cleared, but the window stays up.

The scripts print `"END"` 10 times and `"CLOSE"` once; most text reaches the player when
a menu (often Continue) opens.

## Geometry (320 x 200)

| Element | Where |
|---|---|
| Text panel | `RESOURCE.GFF BMP 3007` rows 0-57 at (0,0), text box `BMP 4002` at (58,6) |
| Portrait | frame `ICON 0x82A` at (8,6), portrait 32 x 32 at (16,13) |
| Text | from (58,6), 5 lines, 9 high (7 when a line draws nothing), wrapped at 228 px |
| Text arrows | up `ICON 0x82D` at (305,4), down `ICON 0x2F44` at (305,18) |
| Menu panel | `BMP 3007` rows 0-57 at (0,140) |
| Menu title | upper case at (6,144) |
| Menu items | strips `ICON 0x2F46..0x2F4A` and labels at (3,153+8k), five shown, unnumbered |
| Menu arrows | at (305,144) and (305,158) |

**Wrapping:**
- A character, a space included, fits while x plus its width stays within 228 (a
  space that overflows moves the word it ends to the next line: GPL 186's captured
  lines, `oracle/contracts/ebox-wrap-186.json`, replay exactly).
- On overflow the line breaks before the current word if a complete word precedes it on the
  line; otherwise it breaks before the character.
- CR and LF always break and begin the next line, so CR LF leaves an empty line.
- `%` and the character after it are a format code and are not drawn.
- A zero-width character ends the layout. At most 64 lines.

**Colours** (the region palette is active):
- Font `FONT/100` glyph pixels are 0 (transparent), 0xFE (body) and 0x14 (shadow).
- Text and items draw their body in 0x2D (an item under the mouse in 0x4D, a flashing chosen item in 0x2F), and
  their shadow in 0x11, like the title (body 0x2F). Captured: all 1,422 narration shadow pixels of a GPL 175 menu
  are 0x11.
- 6-bit palette values expand to 8 bits as `(v << 2) | (v >> 4)`, as DOSBox and the port's runtime show them, so
  screens compare exactly with captures.

**Buttons:** the arrows draw frame 2 when disabled (text that cannot scroll, a menu that cannot page), else frame
3 while pressed, 1 under the mouse, 0 otherwise (the button painter exe 0x3A5F6; captured: the disabled frame
matches the original with no pixel difference). The item strips have one frame only.

## Controls

| Context | Input | Effect |
|---|---|---|
| Shown text | Up / Down | scroll 1 line |
| | PgUp / PgDn | scroll 5 lines |
| | Home / End | jump to the top / bottom |
| | the text arrows | scroll 5 lines |
| Menus | `1`-`5` or a click | choose the shown item |
| | Y / N | choose Yes / No, when the title is [AnswerYesNo] |
| | Up / Down | page a menu of more than five items by five; otherwise scroll the text |
| | the menu arrows | page |

**Paging quirk (kept):** the paging position is never reset, so a menu opens at the
previous menu's page (clamped).

## Captured against the original (2026-10-22)

The recording track compared first-menu frames of GPL 175 and GPL 186 with the original
(`oracle/TEXT_WINDOW_FINDINGS.md`). That settled the shadow colour, the
arrow frames and the strips above. It also showed that text printed but never
shown survives a script's return: `vm_run_gpl` clears nothing, and the text waits
for the next END or menu (the hosts only report it).

## Open questions

- The chosen item's three flashes are drawn; their timing is not traced (60 ms
  steps here).
- Pixel equivalence is not established: after the fixes above, some text and panel
  pixels still differ in the captures.
