# Open PS2 Loader's memory card icon

The icon Open PS2 Loader puts in the `OPL` folder it makes on a memory card, so that the PS2's browser shows the folder as OPL's rather than as broken data. Loadout writes the same two files into an `OPL` folder it makes for OPL's settings, as OPL does (util.c `checkMCFolder`), and never replaces them where they are there.

- Source: [Open PS2 Loader](https://github.com/ps2homebrew/Open-PS2-Loader) `gfx/icon.sys` and `gfx/opl.icn` at commit `b3a2199795fe89ba7e2dd7b843354472dff2c3eb`, byte for byte.
- Files: `icon.sys` (964 bytes, SHA-256 `2f36d915d8be9ff13cc4540084f705091380013ff5b0855f10942d7a7b133cfa`) and `opl.icn` (21,744 bytes, SHA-256 `167f474094320e119a65ce4bf06af642cdfebbf9b6d26e8ff3baa8f9d6b61145`).
- Licence: AFL-3.0, Open PS2 Loader's licence, in `../OplVmcGroups/LICENSE`.
