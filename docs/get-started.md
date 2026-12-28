# Get started

This page has every step from the first start to playing, for a PS2 with a hard disk and for a USB stick or SD card, and what helps when something doesn't work. Back to the [README](../README.md).

[What you need](requirements.md) lists what the PC and the PS2 need first.

## A PS2 with a hard disk

1. Turn on OPL's hard disk games. Start OPL on the PS2, set its **Settings → HDD Device Start Mode** (**HDD (APA) Start Mode** in OPL 1.2) so it lists games from the hard disk, choose **Save Changes** in OPL's menu, and open that list once. This makes the partition that artwork, game settings, and memory cards go in. OPL makes it 128 MB: room for about ten 8 MB memory cards beside the artwork and Loadout Bay.
2. Get Loadout. Download `Loadout-PS2-<version>-win-x64.zip` from the [releases page](https://github.com/IVazharov/loadout-ps2/releases), unzip it anywhere you can write and run `LoadoutPS2.exe`. It keeps its settings and caches next to the executable. It's signed, and runs with Smart App Control on. The certificate is new, so Windows may still warn you about it.
3. Put Loadout Bay on a USB stick. Plug a stick into the PC. On **Installed Games**, press **Put Loadout Bay on a USB stick…**, or, once a PS2 has connected, **Put on a USB stick…** in Settings. Choose the stick and press **Copy**. Nothing on it is erased. The PS2 needs it to be FAT32; Loadout says so if it isn't.
4. Start it on the PS2. Plug the stick into the PS2 and start wLaunchELF, which the PS2's menu may call LaunchELF or uLaunchELF. Open FileBrowser, then `mass:`, then `loadout-bay.elf`; the circle button opens. The TV shows "Ready for the PC" and the PS2's address. This is the only time Loadout Bay needs the stick.
5. Connect. On **Installed Games**, press **Connect**. Loadout finds the PS2 on your network and keeps its address in Settings. If it finds none, enter the address from the TV there. Have more than one PS2? Connect to each once and give it a name; then choose it under GAMES ON.
6. Put Loadout Bay on the hard disk. On **Apps**, press **Connect**, pick Loadout Bay in the list, then **Put on the hard disk…**. The next section says more.
7. Install your games. On **Install**, add ISO, BIN and CUE, or CHD files, or a folder with them, then press **Install on PS2**. [Install games](install-games.md) says more, also about a game straight from its disc.
8. Play. Press START on the PS2 to leave Loadout Bay, and start OPL. It lists the games from its hard disk section. To see their artwork, turn on **Cover Art** in OPL's Display Settings.

### Loadout Bay on the hard disk

It goes into OPL's partition, and in OPL, with **Settings → Applications Start Mode** on, it is in the Apps menu. Start it from there from now on, with no USB stick. The same row on **Apps** then offers to add Loadout Bay to your launcher's menu, so it starts even when OPL doesn't.

This is the setup Loadout is made for: after Loadout updates itself, its next Connect brings the Loadout Bay on the hard disk to the same version, asking first if you turned off the update check in Settings. That needs about 5 MB free in OPL's partition, where the old version's backup, `loadout-bay.elf.bak`, counts as free; with less, Connect says so and changes nothing. [From the hard disk](../ps2/README.md#from-the-hard-disk) has the details, such as a fixed address.

### When OPL's partition gets full

If a memory card, artwork or an app doesn't fit in OPL's partition, the message says so, with **Make OPL's partition bigger…** beside it. That moves OPL to a bigger partition, saves included; 1 GB holds cards for about a hundred games. [Change the size of OPL's partition](ps2-setup.md#change-the-size-of-opls-partition) has the details.

Where Loadout can't do that, delete memory cards no game uses on PS2 Setup's **Memory cards** tab, each backed up to your PC first, or remove apps you don't need.

## A USB stick or SD card

You need only Loadout itself (step 2).

1. Plug the drive into the PC and pick it at the top of **Install**. The first time, say what the PS2 reads it through and which loader starts its games.
2. A drive the PS2 can't read as it is can be prepared for it with **Prepare for PS2**, which erases it.
3. Add games and press the install button, which then names the drive's letter.
4. When it's done, press **Eject**, plug the drive into the PS2 and start the loader. For OPL, [turn on USB games](requirements.md#turn-on-usb-games-in-opl) once.

## Lists and keys

- Most lists have a right-click menu for the picked rows; the menu key and Shift+F10 open it too.
- Ctrl+A picks every row and Esc none. Ctrl+C copies the picked rows as text with the column names.
- Enter opens a row. Del removes the picked rows, asking first if that deletes anything. F5 reads the list again.
- From ten games on, **Find a game** on **Installed Games**, **Install** and **Artwork** shows only those whose title or disc ID holds what you type; Ctrl+F brings it in a shorter list. [Find a game](installed-games.md#find-a-game) says more.
- On **Artwork**, **Download artwork** and **Send to PS2** act on the picked games, or on every game shown when none is picked.

## If something goes wrong

**Save as a file…** on **Logs** (Ctrl+8) saves what Loadout did since it started, to send with your question on the [issues page](https://github.com/IVazharov/loadout-ps2/issues). Game titles, file names and the PS2's address on your network are in it; your Windows user name isn't.
