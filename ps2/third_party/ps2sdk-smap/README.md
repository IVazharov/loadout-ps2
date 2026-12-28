# ps2sdk SMAP network adapter driver

The driver for the PS2's network adapter that Loadout Bay loads, built as `loadout-smap.irx` in place of ps2sdk's `smap.irx`.

- Source: [ps2sdk](https://github.com/ps2dev/ps2sdk) commit `47f6b2e276cba202999d3f24081f56c844ee30aa` (2026-11-16), the same ps2sdk as the `ps2dev/ps2dev` image that builds Loadout Bay (the image of that day, pinned by its digest in CI).
- Files: `iop/network/smap/src/*` copied into `src/` and `iop/network/smap/include/smap_modular.h` into `include/`, unchanged apart from the one change below.
- Licence: AFL-2.0, in `LICENSE` (ps2sdk's licence file).
- The `Makefile` sets the switches of ps2sdk's own `smap.irx`: for netman, for lwIP with DHCP, and receiving several frames by polling. Built without the change, it makes a file byte for byte the same as the image's `smap.irx`.

## The one change: the transmit FIFO is refilled at every event

In `src/smap.c`, marked `Loadout:`, the driver's thread first takes back the frames the adapter has sent and then puts queued frames into the room that frees, each time it wakes up. ps2sdk's driver did the second only on an XMIT event (a new frame from the network stack) or a TXDNV interrupt.

The adapter's transmit FIFO holds 4 KiB, two full frames. When the stack hands the driver a burst of three or more full frames, as every Loadout Bay reply of more than about 3 KB is, the third waits in the queue for room. On a console, TXDNV comes once the adapter has sent the frames before it, and the driver sends the third then. PCSX2's emulated adapter (2.8.2; `pcsx2/DEV9/smap.cpp`, `tx_process`) raises TXEND after it sends, never TXDNV. So the third frame could wait until the stack sent another frame, lwIP's retransmission of it, 1.5 s later in the PS2's time: 250 ms at PCSX2's 6x speed. Replies of three full frames or more could wait so, and every one of 16 KiB or more did. An 8 MB OPL memory card read in 16 KiB requests took 128 s.

With the change, the PC's acknowledgement of the first two frames wakes the thread, which sends the third at once. In PCSX2 the same card reads in 64 KiB requests in 0.64 s, with no frame sent twice. On a console the thread finds the queue already empty, or sends what TXDNV would have sent a moment later.
