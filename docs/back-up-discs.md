# Back up discs

This page covers the **Back up discs** page: how a copy is made and checked, scratched discs, and how the copies are kept. Back to the [README](../README.md).

You need only Loadout and a DVD drive; no PS2.

## Copy a disc

Put an original PS2 disc, DVD or CD, in the PC's drive, open **Back up discs** (Ctrl+3) and press **Back up this disc**. The first time, Loadout asks where to keep the copies, suggesting `Documents\PS2 Backups`.

- Loadout checks the copy against [Redump](http://redump.org)'s list of verified discs, so you know it's exact, and names it as Redump does.
- A disc that OPL's list of game titles doesn't have takes the name Redump gives a disc of its size, or else its label. When neither is a name, Loadout asks for one before it starts.
- For a pile of discs, tick **Keep going**: each finished disc comes out, and the next one you put in starts by itself.
- CDs with audio tracks are not supported yet.

## A scratched disc

A scratched disc is read in passes that go back to its weak spots, which can take minutes or hours. A map of the disc shows where the trouble is, and Loadout tells you when cleaning would help.

**Stop** keeps what has been read, and **Resume this disc** goes on later, after cleaning the disc or in another drive too.

## Install the game too

Tick **Also install on PS2** and the game goes to the PS2 as it's copied, or to the USB stick or SD card picked on the Install page, which the box then names. **INSTALLS** says what an install from this page adds to a game, and its **Change ▾** has the artwork, a memory card and the check.

## When a copy doesn't match Redump

- It may be another printing of the game: **Back up again** reads the disc once more, and two equal copies point to that. It asks whether to keep both copies or replace the earlier one.
- A copy made without the internet is checked by itself later, once Loadout has Redump's list, unless its file was changed meanwhile.

## How copies are kept

A DVD's copy is kept as a CHD, about 40% smaller, and a CD's as a BIN and CUE, as Redump keeps it. **Change ▾** beside **NEW COPIES** chooses otherwise: a DVD as an ISO, a CD as a CHD.

- A copy kept as a CHD is made as an ISO or BIN, checked against Redump, then compressed while the next disc is copied. Its ISO or BIN is deleted once the CHD reads back the same.
- Under **More ▾**, **Convert to CHD** compresses copies you already have, and **Convert to ISO/BIN** turns CHDs back into the ISO, or the BIN and CUE, they were made from. Each is read back to be sure it's the same before the form it replaces goes to the Recycle Bin.
- Changing how DVDs or CDs are kept offers to convert the copies kept the other way. A conversion that closing Loadout stopped goes on at the next start; Settings can turn that off.

## The list of copies

Pick several copies with Ctrl or Shift: **Delete…**, both conversions and **Install on PS2** take them all.

**Delete…** sends copies you no longer want to the Recycle Bin. A drive without one, such as a USB stick, deletes them for good, and Loadout says so before it does.
