Roland MT-32 ROM files go here, if you have them. With them the game plays its music as on a Roland MT-32: the
music written for the MT-32, on an emulated module (Munt's mt32emu, the libmt32emu library beside the program).
Without them the music plays on Windows' General MIDI synthesizer or on the program's own FM synthesizer instead.

No ROM files are included: they are Roland's, and you need your own copies (dumped from a module you own).

A module needs two files, its control ROM and its PCM ROM, named the usual way, for example

  MT32_CONTROL.ROM and MT32_PCM.ROM      (MT-32)
  CM32L_CONTROL.ROM and CM32L_PCM.ROM    (CM-32L, the module of the LAPC-1)

The program takes any .rom file whose name has "ctrl" or "control" in it for the control ROM and "pcm" for the PCM
ROM; a name with "cm32l" or "cm-32l" in it is a CM-32L file. Put them straight in this folder, or in a subfolder of
their own named MT32 or CM32L. An MT-32 pair is used before a CM-32L pair.

The launcher's "Music device" row shows whether the ROMs were found. Another folder can be chosen on the launcher's
Sound page (MT-32 ROMS: Change..., or Default for this folder), named in the settings file ("mt32Roms") or given
on the command line (--mt32-roms FOLDER); --music-device mt32 asks for the MT-32, and "auto"
(the default) uses it whenever the ROMs are here.

Unpacking a new version of the program over this one leaves this folder's ROM files alone.
