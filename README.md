# Loadout for PS2

Loadout looks after your PlayStation 2 from a Windows PC. Back up your discs, install games over the network or on a USB stick, keep your saves safe, and manage the PS2's apps, files, settings and start-up menu.

It has two parts:

- **Loadout for PS2** is the Windows app.
- **Loadout Bay for PS2** runs on a PS2 with a hard disk and does there what the app asks. Loadout puts it on a USB stick for you.

Your games are played by Open PS2 Loader (OPL), or by NHDDL from a USB stick.

<!-- showcase:start -->
![Loadout for PS2 on Windows and Loadout Bay on the PS2, showing the same install](docs/images/hero.png)

### Back up your discs

Put a PS2 disc in your PC's drive. Loadout copies it and checks the copy against [Redump](http://redump.org)'s list of verified discs, so you know it's exact. It goes back to the weak spots of a scratched disc, shows you where they are, and says when cleaning would help. More: [Back up discs](docs/back-up-discs.md)

![Back up discs copying a scratched disc: the disc map as a bar and as rings on a picture of the disc, with a cloth where it was cleaned](docs/images/backup.png)

### Install games

Drop ISO, BIN and CUE, or CHD files onto the **Install** page. Loadout sends them to the PS2 with their artwork, gives each game its own memory card if you like, and checks each one afterwards. More: [Install games](docs/install-games.md)

### See what's on the PS2

**Installed Games** shows your games with their covers, sizes and memory cards, and how much room is left. Change a game's title, or OPL's modes for several games at once, and remove games. More: [See what's on the PS2](docs/installed-games.md)

![The Installed Games page, zoomed in on its titles, sizes, memory cards and free space](docs/images/covers.png)

### Artwork for your games

Loadout finds covers and screenshots for your games, and **Change picture…** puts your own in their place.

![The Artwork page, with the window where you choose a picture of your own for a game's cover](docs/images/artwork.png)

### USB sticks and SD cards

No hard disk in your PS2, or a slim model? Pick a USB stick or SD card in your PC instead. Loadout puts games on it the way OPL and NHDDL read them, and can prepare it for the PS2 first, which erases it. More: [A USB stick or SD card in this PC](docs/installed-games.md#a-usb-stick-or-sd-card-in-this-pc)

![The Installed Games page with a USB stick picked, and the window that asks how the PS2 reads it](docs/images/drive.png)

### Saves and memory cards

See the saves on both memory cards, on the cards OPL gives each game, and on PCSX2's. Back them up, copy them from card to card, or bring back an earlier version. Loadout keeps a copy on your PC before it deletes or replaces a save, and asks first about one it can't read. More: [Saves and memory cards](docs/memory-cards.md)

![PS2 Setup's Memory cards tab with the saves on a memory card, zoomed in on the buttons that back up, copy, restore and delete them](docs/images/cards.png)

### Apps on the PS2

Put wLaunchELF, OPL, NHDDL or any other PS2 program on the PS2. Loadout says when there's a newer version, and can go back to the one before. More: [Apps on the PS2](docs/apps.md)

![The Apps page, zoomed in on the version of each app on the PS2 and the latest one](docs/images/apps.png)

### OPL's settings and the start-up menu

Change OPL's settings in plain words, and the menu your PS2 starts with, such as Free HDBoot's or FreeMcBoot's. Loadout asks before each change and keeps the old file, so you can go back. More: [Set up the PS2](docs/ps2-setup.md)

![PS2 Setup's tab with OPL's settings, and the items of its Start-up menu tab enlarged](docs/images/setup.png)

### The PS2's files

Browse the hard disk, both memory cards and the USB stick in the PS2, and copy files both ways. When OPL's partition gets full, Loadout can move OPL to a bigger one; so far, that has been tested only in the PCSX2 emulator. More: [The Files tab](docs/ps2-setup.md#files-tab)

![PS2 Setup's Files tab, showing the folders in OPL's partition, zoomed in on the hard disk's partitions](docs/images/files.png)

### On the TV

Loadout Bay shows its address, how an install is going, and the free space.

![Loadout Bay's screen on the PS2, its install progress, and its network settings](docs/images/tv.png)

### Light or dark

Choose a theme, or follow Windows.

![The Installed Games page split diagonally between the dark and light themes](docs/images/themes.png)
<!-- showcase:end -->

## What you need

- A PC with 64-bit Windows 11 or 10, and Microsoft's free [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
- To back up discs: a DVD drive, built in or USB. No PS2 needed.
- To install over the network: a fat PS2 with a network adapter and a hard disk formatted for the PS2.
- To play from a USB stick or SD card: any PS2, slim ones too.
- To play either way: a way to start homebrew on the PS2, such as FreeMcBoot or Free HDBoot, and [OPL](https://github.com/ps2homebrew/Open-PS2-Loader). For a stick or card, use OPL 1.2, still a beta, or NHDDL, which Loadout can put there.

[What you need, in detail](docs/requirements.md)

## Get started

For a PS2 with a hard disk:

1. On the PS2, start OPL, turn on its hard disk games in **Settings → HDD Device Start Mode** (**HDD (APA) Start Mode** in OPL 1.2), choose **Save Changes** in its menu, and open that list once.
2. On the PC, download `Loadout-PS2-<version>-win-x64.zip` from the [releases page](https://github.com/IVazharov/loadout-ps2/releases), unzip it and run `LoadoutPS2.exe`.
3. On **Installed Games**, press **Put Loadout Bay on a USB stick…** and choose a stick. Nothing on it is erased.
4. Plug the stick into the PS2 and start `loadout-bay.elf` on it with wLaunchELF.
5. In Loadout, press **Connect**. **Put on the hard disk…** on the **Apps** page then saves Loadout Bay on the PS2, so you need the stick only once.
6. On **Install**, add your games and press **Install on PS2**.
7. On the PS2, press START to leave Loadout Bay, open OPL, and play.

For a USB stick or SD card, plug it into the PC, pick it at the top of **Install**, add your games and press the install button, which names the drive's letter. Press **Eject** when it's done, and plug it into the PS2. In OPL, [turn on USB games](docs/requirements.md#turn-on-usb-games-in-opl) once.

To back up a disc, open **Back up discs** and press **Back up this disc**.

[Each step in detail](docs/get-started.md)

## Good to know

- Loadout is a prerelease. It writes to your PS2's hard disk, and so far it has been tested on one real PS2 and in the PCSX2 emulator, so back up anything you can't replace. [What has been tested](docs/requirements.md#what-has-been-tested)
- It never changes the files your PS2 needs to start, and asks before it changes a start-up menu.
- It goes online for game titles, artwork, Redump's list, and the programs and updates it offers you. [What it downloads, and from where](docs/downloads.md)
- Something wrong, or an idea? Tell us on the [issues page](https://github.com/IVazharov/loadout-ps2/issues).

## Docs

- Using Loadout: [Get started](docs/get-started.md), [Back up discs](docs/back-up-discs.md), [Install games](docs/install-games.md), [See what's on the PS2](docs/installed-games.md), [Apps](docs/apps.md), [Set up the PS2](docs/ps2-setup.md), [Saves and memory cards](docs/memory-cards.md)
- Facts: [What you need](docs/requirements.md), [What Loadout downloads](docs/downloads.md), [Loadout Bay and its network settings](ps2/README.md), [Speed test](docs/speed-test.md), [Changelog](CHANGELOG.md)
- For developers: [Contributing](CONTRIBUTING.md), [Protocol](docs/bay-protocol.md)

## Licence

The source code is under the MIT licence: see [LICENSE](LICENSE). The downloads also contain other projects' code, under the licences in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which you accept by using or passing on the downloads. If you publish a changed version, please give it another name and say that it is not the official Loadout.

Maintained by Ivan Vazharov.

## Notice

Loadout backs up discs you own, and works with disc images you made from them. It does not include or download games, BIOS files, or Sony code, and the project gives no help finding them. PlayStation and PS2 are trademarks of Sony Interactive Entertainment; this project is independent, and not affiliated with or endorsed by Sony.
