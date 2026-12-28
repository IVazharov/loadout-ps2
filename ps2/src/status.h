// What Loadout Bay is doing, as the status panel shows it.
//
// Each status has its own headline, colour, and icon on the screen
// (status_copy.c); the code that reports it adds a detail line, and a progress
// in thousandths when it knows one.

#ifndef LOADOUT_STATUS_H
#define LOADOUT_STATUS_H

enum status
{
    STATUS_STARTING,
    STATUS_LINK_WAIT,
    STATUS_LINK_DOWN,
    STATUS_DHCP_WAIT,
    STATUS_STATIC_WAIT,
    STATUS_DHCP_FAILED,
    STATUS_READY,
    STATUS_CONNECTED,
    STATUS_FILES, // shown in place of STATUS_CONNECTED and STATUS_INSTALLED while Loadout works on files (ui_files_begin)
    STATUS_INSTALLING,
    STATUS_CHECKING,
    STATUS_FINISHING,
    STATUS_INSTALLED,
    STATUS_INSTALL_FAILED,
    STATUS_CHECK_FAILED,
    STATUS_BENCH,
    STATUS_BENCH_DONE,
    STATUS_BENCH_FAILED,
    STATUS_UPDATING,
    STATUS_UPDATE_FAILED,
    // OPL's partition made bigger, or OPL switched to another one (opljob.h).
    STATUS_OPL_MAKE,
    STATUS_OPL_COPY,
    STATUS_OPL_CHECK,
    STATUS_OPL_SWITCH,
    STATUS_OPL_RESTART,
    STATUS_OPL_DONE, // its detail is the new size, "2 GB"
    STATUS_OPL_SWITCHED,
    STATUS_OPL_UNCHANGED,
    STATUS_OPL_STOPPED, // unchanged too, as the user stopped it
    STATUS_OPL_UNKNOWN,
    STATUS_OPL_REFUSED, // however it ended, the hard disk refused a write beside OPL's setting
    STATUS_FAILED_DRIVERS,
    STATUS_FAILED_NETWORK,
    STATUS_FAILED_SETTINGS,
    STATUS_FAILED_PORTS,
    STATUS_COUNT,
};

#define STATUS_NO_PROGRESS (-1)

// Once Loadout has left after a game that got onto the disk whole, and not before: until then it still makes that game's memory card, sends
// its artwork or goes on to the next game, and leaving would end that. START asks whether to leave, and OPL is started from the PS2's menu.
// It has the panel's one line (424 pixels in FONT_BODY; look_test measures it).
#define STATUS_PLAY_LINE "To play: press START, then open OPL."

// The others the first screen has in that line: how a connection ended (control.c), and what Network did (main.c). It is cut where it is
// too long, so look_test measures each, and one that is added belongs in STATUS_LINES.
#define STATUS_LEFT_LINE "Loadout left; Connect from the PC again."
#define STATUS_IDLE_LINE "Loadout was idle, so it was disconnected."
#define STATUS_STRANGER_LINE "A connection that is not Loadout was closed."
#define STATUS_LEAVING_LINE "The PS2 is being left."
#define STATUS_RESTARTING_LINE "Loadout Bay is starting again."
#define STATUS_SAVED_COPY_LINE "Loadout Bay is starting its saved copy again."
#define STATUS_NEW_BAY_LINE "Starting the new Loadout Bay..."
#define STATUS_NEW_NETWORK_LINE "The new network settings are in use."
#define STATUS_LINES \
    { \
        STATUS_PLAY_LINE, STATUS_LEFT_LINE, STATUS_IDLE_LINE, STATUS_STRANGER_LINE, STATUS_LEAVING_LINE, STATUS_RESTARTING_LINE, \
            STATUS_SAVED_COPY_LINE, STATUS_NEW_BAY_LINE, STATUS_NEW_NETWORK_LINE \
    }

// Reports a status with its detail line (NULL for none) and progress (0-1000, or STATUS_NO_PROGRESS).
typedef void (*status_report)(enum status status, const char *detail, int permille);

#endif
