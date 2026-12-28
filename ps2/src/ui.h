// Loadout Bay's screens: the main screen with the status panel, the address
// card, the hard disk and OPL's partition, and the network settings.
//
// The setters change what the screen shows, from any thread; the UI thread
// draws it and answers the controller.

#ifndef LOADOUT_UI_H
#define LOADOUT_UI_H

#include "look.h"
#include "status.h"

enum ui_link
{
    UI_LINK_UNKNOWN,
    UI_LINK_UP,
    UI_LINK_DOWN,
};

// Where the network settings came from.
enum ui_source
{
    UI_SOURCE_DEFAULT, // no loadout-bay.cfg, or the start folder is unknown: DHCP
    UI_SOURCE_FILE,    // loadout-bay.cfg
    UI_SOURCE_IGNORED, // loadout-bay.cfg has a mistake: DHCP
};

// Network settings as the settings screen saves them: DHCP, or a static
// address, its netmask, and the gateway, each in display order.
struct ui_settings
{
    int use_dhcp;
    unsigned char ip[4];
    unsigned char netmask[4];
    unsigned char gateway[4];
};

// Starts the UI thread, which reads the controller and draws the screen.
void ui_init(void);

// Called on the UI thread when the user leaves Loadout Bay; it does not return. The main thread's work has ended then
// (work.h), or, with forced, the user chose not to wait for it any longer.
void ui_set_exit_handler(void (*handler)(int forced));

// Sets the status, its detail line (NULL for the status's own), and progress.
void ui_status(enum status status, const char *detail, int permille);

// Loadout's command that reads or changes files begins, and ends: while they come, the first screen says so in place of
// STATUS_CONNECTED and STATUS_INSTALLED, and START and Network still work.
void ui_files_begin(enum look_work work);
void ui_files_end(void);

// No PC is connected any more, whatever the status still tells of its visit.
void ui_disconnected(void);

void ui_set_link(enum ui_link link);
void ui_set_network(int use_dhcp, enum ui_source source);

// Dotted addresses, or NULL while there is none yet.
void ui_set_address(const char *ip, const char *netmask, const char *gateway);

// The hard disk's size in GB, or 0 when there is none.
void ui_set_disk(unsigned size_gb);

// The part of the disk new games can go in: all of it, or only its first 128 GB (Sony's HDD Browser or the original
// PSBBN reads it) or the PS2's part of an APA-Jail disk.
enum ui_disk_part
{
    UI_DISK_WHOLE,
    UI_DISK_FIRST_128_GB,
    UI_DISK_PS2_PART
};

// The room still free for new games, in GB, of within_gb, the size of that part.
void ui_set_disk_free(unsigned free_gb, unsigned within_gb, enum ui_disk_part part);

// What is known of OPL's partition, where artwork, game settings, memory cards and Loadout Bay itself go.
enum ui_opl
{
    UI_OPL_UNKNOWN, // not read yet, or no hard disk
    UI_OPL_MISSING, // OPL hasn't made it yet
    UI_OPL_KNOWN,
};

// OPL's partition: its free bytes of its size in bytes, when known.
void ui_set_opl_space(enum ui_opl state, unsigned long long free_bytes, unsigned long long total_bytes);

// The mistake in loadout-bay.cfg, in one line for the network settings, or "" for none. While Loadout Bay is ready the first
// screen says that there is one.
void ui_set_note(const char *note);

// Where saving writes loadout-bay.cfg, in words such as "USB stick › APPS/loadout-bay.cfg",
// or NULL when Loadout Bay cannot save where it was started from.
void ui_set_settings_place(const char *place);

// On the main thread: takes the settings the user chose to save, once. Returns 1 when there are some.
int ui_take_settings(struct ui_settings *settings);

// On the main thread: how saving and applying them went; message says why it failed.
void ui_settings_saved(int ok, const char *message);

#endif
