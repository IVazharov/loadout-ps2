# What Loadout downloads

This page lists every place Loadout goes online for, and what the two downloads of each release hold. Back to the [README](../README.md).

Loadout goes online for six things only:

- Game titles come from the [PS2-OPL-CFG-Database](https://github.com/Thecat1080/PS2-OPL-CFG-Database) by Thecat1080.
- Artwork comes from the [psx-ps2-opl-art-database](https://github.com/Luden02/psx-ps2-opl-art-database) by Luden02, when you press **Download artwork**, when you install games with **Send each game's artwork** ticked, as it is at first, and for the cover of each game whose saves the **Memory cards** tab lists, unless this PC has it already. The images belong to their owners.
- Back up discs checks each copy against [Redump](http://redump.org)'s list of verified PS2 discs. Loadout downloads the list (about 1.3 MB) when it has none yet, or one more than 30 days old, and checks a copy, names a disc that the game title data doesn't have, or shows **Back up discs** for the first time since it started with a copy there that isn't checked yet. It keeps the list in its data folder. redump.org offers it over plain HTTP only.
- When Loadout starts, and when you press **Check for updates** on the About page, Loadout reads its list of releases from GitHub. A newer version is downloaded only when you press **Update now**. Settings, **Updates**, turns the check at start off.
- For a drive set up for NHDDL, NHDDL and the Neutrino it comes with come from their authors' releases on GitHub ([pcm720/nhddl](https://github.com/pcm720/nhddl), [rickgaiser/neutrino](https://github.com/rickgaiser/neutrino)) when you choose to get them. Loadout checks each file against the SHA-256 GitHub gives for it and copies them onto the drive unchanged. While the update check is on, it also reads NHDDL's latest release once a run, to say when a drive has older ones.
- For the **Apps** page, the apps you install or update there, and any app you add with **From GitHub…**, from the releases of the project you give. The next section says more.

## Apps for the PS2

wLaunchELF and Open PS2 Loader come from their releases on GitHub ([ps2homebrew/wLaunchELF](https://github.com/ps2homebrew/wLaunchELF), [ps2homebrew/Open-PS2-Loader](https://github.com/ps2homebrew/Open-PS2-Loader)), and NHDDL and Neutrino as above. An older NHDDL release that ships no Neutrino comes with Neutrino's last release from before it, not today's.

- Loadout takes only the files of a release, a PS2 program or a zip or 7z archive holding one, never the source code archives GitHub adds to each release, and reads anonymously what GitHub shows anyone. It puts each program on the PS2 unchanged, in its own folder.
- It checks each file against the SHA-256 GitHub gives for it, and OPL 1.1, whose release gives none, against the SHA-256 Loadout carries for it. A file that GitHub gives no SHA-256 for, such as NHDDL 1.1.2's, is checked only by its size and as a PS2 program, and the version dialog or the update's question says so before it is chosen.
- While the update check is on, the Apps page also reads, once a run, the list of releases of each app on the PS2, test builds included, to say when a newer one is out. With it off, **Update…** or **Versions…** reads it when you press it.
- **What's new** opens release notes or a list of changes in your browser.

The game data, Redump's list, the artwork, NHDDL, Neutrino, wLaunchELF, Open PS2 Loader and the apps you add are not part of Loadout or under its licence.

## The two downloads of a release

You need only the first.

- `Loadout-PS2-<version>-win-x64.zip` holds `LoadoutPS2.exe` and the README, without its pictures. Its licence texts are on its About page.
- `Loadout-Bay-PS2-<version>.zip` holds `loadout-bay.elf`, an example network settings file, a short readme, and the licence texts. It is for copying Loadout Bay by hand, such as to a memory card. Loadout carries the same file.

Official releases are only those on the [releases page](https://github.com/IVazharov/loadout-ps2/releases).
