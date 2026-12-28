# Loadout Bay

Loadout Bay is the PS2 side of Loadout. It runs on a fat PS2 with a network adapter and an internal hard disk formatted for the PS2.

You also need a way to start homebrew and run an ELF, such as FreeMcBoot or Free HDBoot with wLaunchELF, and Open PS2 Loader (OPL) to play the games. Loadout Bay includes none of these. The full list is at https://github.com/IVazharov/loadout-ps2/blob/main/docs/requirements.md.

## Start it

1. In Loadout, press **Put Loadout Bay on a USB stick…** on Installed Games, or, once a PS2 has connected, **Put on a USB stick…** in Settings. Choose the stick and press **Copy**. You can also copy `loadout-bay.elf` to a FAT32 stick yourself. A memory card also works, but updates sent from Loadout can't be saved there.
2. On the PS2, start `loadout-bay.elf` with your homebrew launcher, such as wLaunchELF. Any launcher that tells it where it was started from will do: it saves its settings there, and its updates over `loadout-bay.elf`, so keep the file's name.

The screen shows what Loadout Bay is doing, the console's address and network settings, the hard disk's free space, and the free space in OPL's partition, where artwork, game settings, memory cards and Loadout Bay itself go. That turns amber below 8 MB, when another 8 MB memory card no longer fits, and says "Not made yet" until OPL has made the partition.

Press Triangle for the network settings: an automatic address, which your router gives (DHCP), or a fixed one, set with the controller. Save writes `loadout-bay.cfg` next to `loadout-bay.elf` and uses the new settings at once; the screen shows the address to give Loadout on the PC.

Press START to leave Loadout Bay. It restarts the PS2 into its main menu, or FreeMcBoot's or Free HDBoot's when the PS2 boots one. While a game installs or a speed test runs, the controls wait until it is done. While Loadout Bay changes OPL's partition, leaving and the network settings wait for it, and it goes on without the PC. While Loadout Bay writes something else, such as a save or a file, leaving waits for that write and says so on the TV; after a minute it asks whether to keep waiting.

### From the hard disk

Once Loadout Bay runs, **Put on the hard disk…** on Loadout Bay's row of Loadout's Apps page copies it into `APPS/Loadout-Bay` in OPL's partition, with a `title.cfg`. OPL's partition is the one named in OPL's `conf_hdd.cfg`, or `+OPL` without one. OPL then lists it in its Apps menu when Settings → Applications Start Mode is on, and the USB stick is no longer needed. A `loadout-bay.cfg` for a fixed address goes in the same folder; the network settings on the console (Triangle) save it there.

## Network settings

Without a settings file, Loadout Bay gets its address from your router (DHCP). The network settings on the console (Triangle) write the file for you. To write it by hand instead, copy `loadout-bay.example.cfg` next to `loadout-bay.elf`, rename it to `loadout-bay.cfg`, and edit it:

```
dhcp=off
ip=192.168.1.50
netmask=255.255.255.0
gateway=192.168.1.1
```

To leave for another program instead of the PS2's menu, name its ELF in an `exit=` line, such as `exit=mc0:/APPS/OPNPS2LD.ELF`, or `exit=hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF` for an ELF on the hard disk. If it cannot be started, Exit returns to the PS2's menu.

With `dhcp=on`, the addresses are ignored. A file without a `dhcp` line uses the fixed address. Lines starting with `#` are comments. If the file has a mistake, the screen says "File not used", its network settings (Triangle) name the line, and Loadout Bay gets its address from your router. **Save** there replaces the file with the settings the screen shows.

## Licences

The source code written for Loadout Bay is under the MIT licence, in `LICENSE`. The ELF also contains other projects' code under their own licences: see `THIRD-PARTY-NOTICES.txt` and the `third_party` folder of this download.
