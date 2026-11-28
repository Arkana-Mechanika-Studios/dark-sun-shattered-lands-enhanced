# Third-party notices

Dark Sun Shattered Lands Enhanced is licensed under GPL-3.0-or-later (`LICENSE`). The components below are not part of this
repository's own code; each keeps its own licence. No part of *Dark Sun: Shattered Lands* is included: the
program reads the player's own installation.

| Component | Version | Licence | How it is used |
|---|---|---|---|
| SDL (Simple DirectMedia Layer) | 3.4.20 (any 3.x from 3.2) | zlib | Window, input and sound of `DarkSun.exe`. Not in the repository: on Windows the build copies `SDL3.dll` from `toolchain/sdl3/3.4.20/x86_64-w64-mingw32/bin/` of the checkout when it is there (from `SDL3-devel-3.4.20-mingw.zip` of <https://github.com/libsdl-org/SDL/releases/tag/release-3.4.20>); on Linux the system's `libSDL3` is loaded. The release packages carry it unchanged beside the program: `SDL3.dll` in the Windows zip, and in the Linux archive the `libSDL3.so.0` that the release build compiles from the unmodified source release `SDL3-3.4.20.tar.gz` (the same zlib licence, below). |
| .NET runtime and base libraries | 10.0 | MIT | The program runs on .NET; a self-contained publish, as the release packages are, carries the runtime and its libraries (their notices: <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT>). |
| xunit, xunit.runner.visualstudio | 2.9.3, 3.1.4 | Apache-2.0 | Test projects only (NuGet). |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | Test projects only (NuGet). |
| mt32emu (Munt) with Mt32emu.net | 1.0.0 | LGPL-2.1-or-later | The Roland MT-32 emulation the MT-32 music plays on: Munt's `libmt32emu` (<https://github.com/munt/munt>) through the .NET binding Mt32emu.net by Greg Divis (<https://github.com/gregdivis/mt32emu.net>), a NuGet package referenced by `DarkSun.Host.Sdl`; no source of either is included here. The release packages carry them unchanged as separate files beside the program, so they can be replaced: `Mt32emu.dll` and `libmt32emu.dll` (Windows) or `libmt32emu.so` (Linux). Their source: the links above. No MT-32 ROM is included: the player supplies their own in `MT32_ROMS`. |
| StbTrueTypeSharp | 1.26.12 | public domain or MIT | Draws the launcher's text (a C# port of the single-file TrueType rasteriser `stb_truetype`). A NuGet package referenced by `DarkSun.Host.Sdl`; no source is included here. The release packages carry it as `StbTrueTypeSharp.dll`. |
| Cinzel Decorative | 2012 | SIL Open Font License 1.1 | The launcher's title and headings (Regular, Bold and Black). Unmodified; embedded in `DarkSun.exe` and carried beside it as `OFL-CinzelDecorative.txt`. Copyright (c) 2012 Natanael Gama. Source: <https://github.com/google/fonts/tree/main/ofl/cinzeldecorative>. |
| Crimson Pro | 2018 | SIL Open Font License 1.1 | The launcher's text (Regular, Italic and SemiBold). Unmodified; embedded in `DarkSun.exe` and carried beside it as `OFL-CrimsonPro.txt`. Copyright 2018 The Crimson Pro Project Authors. Source: <https://github.com/Fonthausen/CrimsonPro>. |

The program draws its text in the game with the game's own fonts, read from the player's files. The launcher, which runs before a game folder is known,
draws its text with the two open fonts above (never modified; their licence texts are in the `OFL-*.txt` files beside the program and below). The fonts' reserved names
(Cinzel) are not used for any modified font, and the fonts are not sold on their own. No other fonts are bundled.

The FM music synthesizer (`OplChip.cs`, an emulation of the Yamaha YM3812 / OPL2 sound chip) and the driver on it (`FmMidiPort.cs`) were written for this project from the chip's
published documentation (register map, frequency formula, envelope rates and the depths of the tremolo and vibrato). They contain no code from any other OPL emulator (so no
other licence applies to them) and are GPL-3.0-or-later like the rest. The FM timbres the music plays with are read at run time from the player's own `STDPATCH.AD`.

The MT-32 driver on the emulation (`Mt32Driver.cs`) was written for this project from what the game's own driver sends an MT-32, recorded from the original; it holds
no code of mt32emu, which it calls as a library. The GNU Lesser General Public License v2.1 is at <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html>.

## SDL

```
Copyright (C) 1997-2026 Sam Lantinga <slouken@libsdl.org>

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```

## .NET

The .NET runtime and libraries are (c) .NET Foundation and Contributors, under the MIT licence:
<https://github.com/dotnet/runtime/blob/main/LICENSE.TXT>.

## Test libraries

xunit (c) .NET Foundation and Contributors, Apache License 2.0: <https://github.com/xunit/xunit/blob/main/LICENSE>.
Microsoft.NET.Test.Sdk (c) Microsoft Corporation, MIT: <https://github.com/microsoft/vstest/blob/main/LICENSE>.

## Fonts (SIL Open Font License 1.1)

Cinzel Decorative: Copyright (c) 2012 Natanael Gama (info@ndiscovered.com), with Reserved Font Name 'Cinzel'.
Crimson Pro: Copyright 2018 The Crimson Pro Project Authors (<https://github.com/Fonthausen/CrimsonPro>).

Both fonts are licensed under the SIL Open Font License, Version 1.1, which is copied in full in `OFL-CinzelDecorative.txt` and `OFL-CrimsonPro.txt` beside the program
(and at <https://openfontlicense.org>).

## StbTrueTypeSharp

StbTrueTypeSharp (<https://github.com/rds1983/StbSharp>) is a C# port of `stb_truetype.h` by Sean Barrett, which is in the public domain (the stb libraries are offered
as public domain or under the MIT licence, at the user's choice).
