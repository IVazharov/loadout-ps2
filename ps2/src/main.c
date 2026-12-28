// Loadout Bay: the PS2 side of Loadout.
//
// Brings up the network adapter, shows the console's address, and serves
// Loadout and the speed test. The address comes from loadout-bay.cfg next to
// the ELF, or from DHCP when that file is missing or says dhcp=on.

#include <iopcontrol.h>
#include <delaythread.h>
#include <iopheap.h>
#include <kernel.h>
#include <libcdvd.h>
#include <loadfile.h>
#include <netman.h>
#include <ps2ip.h>
#include <ps2sdkapi.h>
#include <sbv_patches.h>
#include <sifrpc.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

// With this defined, fopen goes through fileXio, which reaches USB drives too.
#define NEWLIB_PORT_AWARE
#include <fileXio_rpc.h>

#include "bench.h"
#include "config.h"
#include "control.h"
#include "discovery.h"
#include "disk.h"
#include "files.h"
#include "install.h"
#include "look.h"
#include "modules.h"
#include "opljob.h"
#include "pad.h"
#include "setup.h"
#include "ui.h"
#include "upgrade.h"
#include "work.h"

#define IRX(name)                    \
    extern unsigned char name##_irx[]; \
    extern unsigned int size_##name##_irx

IRX(iomanX);
IRX(fileXio);
IRX(bdm);
IRX(loadout_fatfs);
IRX(usbd);
IRX(usbmass_bd);
IRX(ps2dev9);
IRX(netman);
IRX(loadout_smap);
IRX(ps2atad);
IRX(loadout_hdd);
IRX(ps2fs);

#define LOAD_IRX(name) SifExecModuleBuffer(name##_irx, size_##name##_irx, 0, NULL, NULL)

#define DEVICE_WAIT_SECONDS 5
#define LINK_WAIT_SECONDS 10
#define DHCP_WAIT_SECONDS 20
// How often the screen's link and address are looked at while no PC is connected.
#define NETWORK_LOOK_MICROSECONDS 1000000u

// s_addr is in network byte order, so its bytes are already in display order.
static const char *format_address(char *text, int size, const struct in_addr *address)
{
    const unsigned char *bytes = (const unsigned char *)&address->s_addr;
    snprintf(text, size, "%u.%u.%u.%u", bytes[0], bytes[1], bytes[2], bytes[3]);
    return text;
}

static void fail(enum status status)
{
    ui_status(status, NULL, STATUS_NO_PROGRESS);
}

// Marks the main thread's work, which Exit waits for (work.h). While the PS2 is being left it touches nothing more.
static void begin_work(void)
{
    if (work_begin() < 0)
    {
        for (;;)
        {
            SleepThread();
        }
    }
}

static void reset_iop(void)
{
    SifInitRpc(0);
    while (!SifIopReset("", 0))
    {
    }
    while (!SifIopSync())
    {
    }
    SifInitRpc(0);
    SifInitIopHeap();
    SifLoadFileInit();
    sbv_patch_enable_lmb();
}

// Loads one group of modules (modules.h). -1 when Loadout Bay can't go on without it.
static int load_group(enum modules_group group)
{
    switch (group)
    {
    case MODULES_CARDS:
        // Memory cards, so loadout-bay.cfg can be read where the ELF was started.
        if (SifLoadModule("rom0:SIO2MAN", 0, NULL) < 0
            || SifLoadModule("rom0:MCMAN", 0, NULL) < 0
            || SifLoadModule("rom0:MCSERV", 0, NULL) < 0)
        {
            fail(STATUS_FAILED_DRIVERS);
            return -1;
        }

        // The controllers, on the same SIO2MAN. Without them Loadout Bay still serves the PC.
        pad_init();
        return 0;
    case MODULES_USB:
        // The USB stick. Without it Loadout Bay goes on: a module that doesn't load leaves the ones after it out, and the
        // stick's commands get -ENODEV, as with no stick in.
        if (LOAD_IRX(bdm) >= 0 && LOAD_IRX(loadout_fatfs) >= 0 && LOAD_IRX(usbd) >= 0)
        {
            LOAD_IRX(usbmass_bd);
        }

        return 0;
    case MODULES_NETWORK:
        if (LOAD_IRX(ps2dev9) < 0 || LOAD_IRX(netman) < 0 || LOAD_IRX(loadout_smap) < 0)
        {
            fail(STATUS_FAILED_NETWORK);
            return -1;
        }

        return 0;
    case MODULES_DISK:
        break;
    default:
        return 0;
    }

    // The hard disk shares the expansion bay with the network adapter, so its
    // drivers load after DEV9. Without a disk, Loadout Bay still runs.
    // The cache holds partition headers, 1 KB each. Opening a partition walks the
    // disk's chain of them, and a chain longer than the cache empties it on the way:
    // 138 partitions with a cache of 20 took 18 s to list 51 games, against 0.3 s
    // with room for them all. It comes out of the IOP's 2 MB: in PCSX2, 512 passed,
    // 640 failed writing to the disk, and at 896 the network no longer came up.
    static const char hdd_args[] = "-o\0" "4\0" "-n\0" "384";
    if (LOAD_IRX(ps2atad) < 0
        || SifExecModuleBuffer(loadout_hdd_irx, size_loadout_hdd_irx, sizeof(hdd_args), hdd_args, NULL) < 0
        || disk_init() < 0)
    {
        ui_set_disk(0);
    }
    else
    {
        // PFS, for OPL's art and game settings: 4 open files and 20 buffers, in the
        // same form as the hard disk driver's arguments. With its defaults (2 and 8)
        // it warns that it may need 12 buffers. Two mounts: pfs0: is the commands' own, and
        // pfs1: only for the copy of OPL's partition into a bigger one; both share the 4
        // open files. Without PFS, games still install.
        static const char pfs_args[] = "-m\0" "2\0" "-o\0" "4\0" "-n\0" "20";
        SifExecModuleBuffer(ps2fs_irx, size_ps2fs_irx, sizeof(pfs_args), pfs_args, NULL);
        ui_set_disk(disk_size_gb());
        disk_show_free();
        files_show_space();
    }

    return 0;
}

static void wait_for_device(const char *elf_path);

// The modules in modules_order's order: unless Loadout Bay started from the stick, the USB stick's come last, so a USB
// driver that fails, never returns from its start or takes the IOP's memory comes after the network adapter's, the hard
// disk's and PFS's.
static int load_modules(const char *start_path)
{
    if (LOAD_IRX(iomanX) < 0 || LOAD_IRX(fileXio) < 0 || fileXioInit() < 0)
    {
        fail(STATUS_FAILED_DRIVERS);
        return -1;
    }

    // A copy ELF_RUN started holds the saved Loadout Bay it gives back (upgrade.h), read while nothing new runs: right after
    // the group of modules that holds its file's device, before the groups after it, whatever their order, so none of
    // their drivers can keep it unread; from PCSX2's host:, which needs none, before them all.
    int read_after = upgrade_way_back_read_after(start_path);
    if (read_after == UPGRADE_READ_FIRST)
    {
        upgrade_way_back_read(NULL);
    }

    enum modules_group order[MODULES_GROUPS];
    modules_order(start_path, order);
    for (int i = 0; i < MODULES_GROUPS; i++)
    {
        // The hard disk's drivers may write as they start: a change a power cut left half done is finished then.
        if (order[i] == MODULES_DISK)
        {
            begin_work();
        }

        int loaded = load_group(order[i]);
        work_end();
        if (loaded < 0)
        {
            return -1;
        }

        if ((int)order[i] == read_after)
        {
            // The stick appears a moment after its modules load.
            begin_work();
            upgrade_way_back_read(order[i] == MODULES_USB ? wait_for_device : NULL);
            work_end();
        }
    }

    return 0;
}

static int file_there(const char *path)
{
    FILE *file = fopen(path, "rb");
    if (file == NULL)
    {
        return 0;
    }

    fclose(file);
    return 1;
}

// A USB drive appears a moment after its modules load. The ELF itself is on
// the start device, so once it opens, a missing config file is really missing.
// A start path a launcher gave in code page 869 opens by its UTF-8 form, which
// takes its place then (upgrade_start_settle), whichever of the way back's read
// and the settings' comes first.
static void wait_for_device(const char *elf_path)
{
    (void)elf_path;
    for (int second = 0; second < DEVICE_WAIT_SECONDS; second++)
    {
        if (file_there(upgrade_start_path()) || upgrade_start_settle(file_there) == 1)
        {
            return;
        }

        sleep(1);
    }
}

static char exit_elf[CONFIG_PATH_LENGTH];

// Where the settings screen saves loadout-bay.cfg: its path, and on the hard
// disk the partition to mount first. Empty when it cannot be saved.
static char settings_path[256];
static char settings_partition[40];

// The settings in use.
static struct net_config current;

// Says where loadout-bay.cfg is saved in the words the screen uses, such as
// "USB stick › APPS/loadout-bay.cfg"; a device Loadout Bay cannot write leaves it unsaved.
static void set_settings_place(const char *path, const char *partition)
{
    char place[96];
    const char *colon = strchr(path, ':');
    const char *rest = colon != NULL ? colon + 1 + strspn(colon + 1, "/") : path;
    if (partition[0] != '\0')
    {
        snprintf(place, sizeof(place), "Hard disk \xE2\x80\xBA %s \xE2\x80\xBA %s", partition, rest);
    }
    else if (strncmp(path, "mass", 4) == 0)
    {
        snprintf(place, sizeof(place), "USB stick \xE2\x80\xBA %s", rest);
    }
    else if (strncmp(path, "mc0:", 4) == 0 || strncmp(path, "mc1:", 4) == 0)
    {
        snprintf(place, sizeof(place), "Memory card %c \xE2\x80\xBA %s", path[2] + 1, rest);
    }
    else
    {
        return;
    }

    snprintf(settings_path, sizeof(settings_path), "%s", path);
    snprintf(settings_partition, sizeof(settings_partition), "%s", partition);
    ui_set_settings_place(place);
}

// Exit: the ELF named in exit=, or the PS2's menu (the browser, or the launcher the PS2 boots). The screen calls it once the
// main thread's work has ended (work.h), or, with forced, when somebody chose not to wait for it any longer.
static void leave(int forced)
{
    // Nothing else runs from here on: the IOP is about to be reset under the other threads.
    ChangeThreadPriority(GetThreadId(), 0);
    // The user leaves, so the way back stands down; one already starting the saved Loadout Bay goes on, and only if it
    // can't, or takes too long (upgrade.h), does leaving go on.
    while (upgrade_way_back_end() < 0)
    {
        DelayThread(100 * 1000);
    }

    pad_close();
    // Work that never ended may hold the drivers the ELF is read with, and would hold this up for good as well.
    if (exit_elf[0] != '\0' && !forced)
    {
        // In the forms of argv[0]; returns only if it cannot be started.
        sbv_patch_disable_prefix_check();
        upgrade_start_file(exit_elf);
    }

    // The IOP goes back to the BIOS's own modules first, as before starting a new
    // Loadout Bay: that also stops the network adapter writing into EE memory, which
    // would overwrite the menu as it loads. Starting OSDSYS without arguments gives
    // the main menu, FreeMcBoot's or Free HDBoot's on a PS2 that boots one. Exit would
    // ask for the Browser screen instead, so it is only what is left if this returns.
    SifIopReset("", 0);
    while (!SifIopSync())
    {
    }

    SifInitRpc(0);
    LoadExecPS2("rom0:OSDSYS", 0, NULL);
    Exit(0);
}

static void choose_config(int argc, char *argv[], struct net_config *config)
{
    memset(config, 0, sizeof(*config));
    config->use_dhcp = 1;
    if (argc < 1 || argv[0] == NULL || argv[0][0] == '\0')
    {
        ui_set_network(1, UI_SOURCE_DEFAULT);
        return;
    }

    char path[256];
    char partition[40];
    char inner[200];
    char note[72] = "";
    enum config_result result = CONFIG_MISSING;
    ui_status(STATUS_STARTING, "Reading " CONFIG_FILE_NAME ".", STATUS_NO_PROGRESS);
    if (config_split_hdd_path(argv[0], partition, sizeof(partition), inner, sizeof(inner)))
    {
        // Started by OPL from the hard disk, whose partition is no longer mounted.
        if (files_mount_partition(partition, 0) == 0)
        {
            char elf[sizeof(inner) + 8];
            snprintf(elf, sizeof(elf), "pfs0:%s", inner);
            config_path_beside(elf, path, sizeof(path));
            result = config_load(path, config, note, sizeof(note));
            files_close();
            set_settings_place(path, partition);
        }
    }
    else
    {
        // The start path, in UTF-8 once that opens where a launcher gave it in code page 869 (upgrade_start_settle): the
        // settings are read and saved beside the file that is there.
        wait_for_device(argv[0]);
        config_path_beside(upgrade_start_path(), path, sizeof(path));
        result = config_load(path, config, note, sizeof(note));
        set_settings_place(path, "");
    }

    switch (result)
    {
    case CONFIG_LOADED:
        ui_set_network(config->use_dhcp, UI_SOURCE_FILE);
        break;
    case CONFIG_MISSING:
        ui_set_network(1, UI_SOURCE_DEFAULT);
        break;
    case CONFIG_INVALID:
        config->use_dhcp = 1;
        ui_set_network(1, UI_SOURCE_IGNORED);
        ui_set_note(note);
        break;
    }
}

// Shows a finished speed test on the status line as "TCP 7.85 MB/s" or "UDP 9.12 MB/s · 0.3% lost".
static void on_bench_report(enum status status, const char *detail, const struct bench_result *result)
{
    char speed[72] = "";
    if (status == STATUS_BENCH_DONE && result != NULL && result->transport != NULL)
    {
        char rate[24];
        bench_format_rate(rate, sizeof(rate), result->bytes, result->microseconds);
        int length = snprintf(speed, sizeof(speed), "%s %s", result->transport, rate);
        if (result->packets_sent > 0 && length > 0 && length < (int)sizeof(speed))
        {
            u32 lost = result->packets_sent > result->packets_received ? result->packets_sent - result->packets_received : 0;
            u32 tenths = (u32)((u64)lost * 1000u / result->packets_sent);
            snprintf(speed + length, sizeof(speed) - length, " \xC2\xB7 %u.%u%% lost", tenths / 10u, tenths % 10u);
        }
    }

    ui_status(status, detail != NULL ? detail : speed, STATUS_NO_PROGRESS);
}

static int link_is_up(void)
{
    return NetManIoctl(NETMAN_NETIF_IOCTL_GET_LINK_STATUS, NULL, 0, NULL, 0) == NETMAN_NETIF_ETH_LINK_STATE_UP;
}

static int wait_for_link(void)
{
    for (int second = 0; second < LINK_WAIT_SECONDS; second++)
    {
        if (link_is_up())
        {
            return 0;
        }

        sleep(1);
    }

    return link_is_up() ? 0 : -1;
}

static int apply_config(const struct net_config *config)
{
    t_ip_info info;
    if (ps2ip_getconfig("sm0", &info) < 0)
    {
        return -1;
    }

    // Going over to DHCP drops the old address first, so the wait below sees the new one.
    if (config->use_dhcp && !info.dhcp_enabled && info.ipaddr.s_addr != 0)
    {
        info.ipaddr.s_addr = info.netmask.s_addr = info.gw.s_addr = 0;
        ps2ip_setconfig(&info);
    }

    info.dhcp_enabled = config->use_dhcp;
    if (!config->use_dhcp)
    {
        info.ipaddr.s_addr = config->ip.addr;
        info.netmask.s_addr = config->netmask.addr;
        info.gw.s_addr = config->gateway.addr;
    }

    return ps2ip_setconfig(&info);
}

static int wait_for_address(t_ip_info *info)
{
    for (int second = 0; second <= DHCP_WAIT_SECONDS; second++)
    {
        if (ps2ip_getconfig("sm0", info) >= 0 && info->ipaddr.s_addr != 0)
        {
            return 0;
        }

        sleep(1);
    }

    return -1;
}

// Asks the drive controller for the console's i.LINK ID, once (setup_read_ilink).
static int read_ilink(unsigned char ilink[8])
{
    u32 result = 1;
    return sceCdRI(ilink, &result) == 1 && result == 0;
}

static void ilink_pause(void)
{
    DelayThread(100 * 1000);
}

// The console's ID and the PS2 clock's time now, which CONSOLE_INFO tells as console_id= and bay_started=: read as
// Loadout Bay starts (after NetManInit, for the MAC). The ID is the drive controller's i.LINK ID, which every PS2 has, asked
// up to three times, else the network adapter's MAC (setup_console_id).
static void read_console(void)
{
    unsigned char ilink[8] = {0};
    unsigned char clock[8] = {0};
    unsigned char mac[6] = {0};
    int ilink_read = 0;
    int clock_read = 0;
    if (sceCdInit(SCECdINoD) == 1)
    {
        ilink_read = setup_read_ilink(read_ilink, ilink_pause, ilink);
        sceCdCLOCK now;
        memset(&now, 0, sizeof(now));
        clock_read = sceCdReadClock(&now) == 1;
        if (clock_read)
        {
            const unsigned char fields[8] = {now.stat, now.second, now.minute, now.hour, now.pad, now.day, now.month, now.year};
            memcpy(clock, fields, sizeof(clock));
        }
    }

    int mac_read = NetManIoctl(NETMAN_NETIF_IOCTL_ETH_GET_MAC, NULL, 0, mac, sizeof(mac)) == 0;
    char id[SETUP_CONSOLE_ID_BYTES + 1];
    setup_console_id(ilink, ilink_read, mac, mac_read, id);
    setup_set_console(id, clock_read ? setup_clock_seconds(clock) : 0);
}

// The address and the link the screen shows.
static t_ip_info shown;
static int link_shown;

static void show_address(const t_ip_info *info)
{
    shown = *info;
    char ip[16], netmask[16], gateway[16];
    if (info->ipaddr.s_addr == 0)
    {
        ui_set_address(NULL, NULL, NULL);
        return;
    }

    ui_set_address(format_address(ip, sizeof(ip), &info->ipaddr), format_address(netmask, sizeof(netmask), &info->netmask),
                   format_address(gateway, sizeof(gateway), &info->gw));
}

static void show_link(int up)
{
    link_shown = up;
    ui_set_link(up ? UI_LINK_UP : UI_LINK_DOWN);
}

// Once a second while no PC is connected: shows a cable that was pulled or put back, and an address the router changed, as
// the screen is where the address to type in Loadout is read. A link counts as changed at the second look that says so.
static void look_at_network(void)
{
    static u64 looked;
    static int changed;
    u64 now = bench_now_microseconds();
    if (now - looked < NETWORK_LOOK_MICROSECONDS)
    {
        return;
    }

    looked = now;
    int said = 0;
    int up = link_is_up();
    changed = up != link_shown ? changed + 1 : 0;
    if (changed >= 2)
    {
        changed = 0;
        show_link(up);
        said = 1;
    }

    t_ip_info info;
    if (ps2ip_getconfig("sm0", &info) >= 0
        && (info.ipaddr.s_addr != shown.ipaddr.s_addr || info.netmask.s_addr != shown.netmask.s_addr
            || info.gw.s_addr != shown.gw.s_addr))
    {
        // An address lost, or there again. One the router only changed leaves the status, which may tell of the last install.
        said |= (info.ipaddr.s_addr == 0) != (shown.ipaddr.s_addr == 0);
        show_address(&info);
    }

    if (said)
    {
        // How a change of OPL's partition ended is told again once the cable and the address are back.
        enum status status = look_network(link_shown, shown.ipaddr.s_addr != 0);
        if (status != STATUS_READY || !opljob_show(ui_status))
        {
            ui_status(status, NULL, STATUS_NO_PROGRESS);
        }
    }
}

// Applies the settings and waits for the address. Returns 0 once there is one, 1 when the router gave none in time, which
// may still come, or -1 when the settings can't be applied.
static int bring_up_address(const struct net_config *config)
{
    ui_set_address(NULL, NULL, NULL);
    if (apply_config(config) < 0)
    {
        fail(STATUS_FAILED_SETTINGS);
        return -1;
    }

    ui_status(config->use_dhcp ? STATUS_DHCP_WAIT : STATUS_STATIC_WAIT, NULL, STATUS_NO_PROGRESS);
    t_ip_info info;
    if (wait_for_address(&info) < 0)
    {
        fail(STATUS_DHCP_FAILED);
        return 1;
    }

    show_address(&info);
    return 0;
}

// Writes loadout-bay.cfg where Loadout Bay was started. NULL, or what went wrong in the screen's words.
static const char *write_settings(const struct ui_settings *settings)
{
    char text[CONFIG_SAVED_BYTES];
    int length = snprintf(text, sizeof(text), "# Loadout Bay network settings, saved on the console.\n");
    if (settings->use_dhcp)
    {
        length += snprintf(text + length, sizeof(text) - length, "dhcp=on\n");
    }
    else
    {
        const unsigned char *a = settings->ip, *m = settings->netmask, *g = settings->gateway;
        length += snprintf(text + length, sizeof(text) - length,
                           "dhcp=off\nip=%u.%u.%u.%u\nnetmask=%u.%u.%u.%u\ngateway=%u.%u.%u.%u\n", a[0], a[1], a[2], a[3],
                           m[0], m[1], m[2], m[3], g[0], g[1], g[2], g[3]);
    }

    if (exit_elf[0] != '\0')
    {
        length += snprintf(text + length, sizeof(text) - length, "exit=%s\n", exit_elf);
    }

    return files_save_settings(settings_partition, settings_path, text, length);
}

// Saves settings from the settings screen and makes them current. Returns 0 when they were saved.
static int save_settings(const struct ui_settings *settings)
{
    // Somebody at the PS2 saves settings, a greeting as a PC's is; while the way back starts the saved Loadout Bay,
    // nothing is written, as its reset would cut the write.
    if (upgrade_way_back_greet() < 0)
    {
        ui_settings_saved(0, "Loadout Bay is starting its saved copy again.");
        return -1;
    }

    const char *message = write_settings(settings);
    if (message != NULL)
    {
        ui_settings_saved(0, message);
        return -1;
    }

    current.use_dhcp = settings->use_dhcp;
    const unsigned char *a = settings->ip, *m = settings->netmask, *g = settings->gateway;
    IP4_ADDR(&current.ip, a[0], a[1], a[2], a[3]);
    IP4_ADDR(&current.netmask, m[0], m[1], m[2], m[3]);
    IP4_ADDR(&current.gateway, g[0], g[1], g[2], g[3]);
    ui_set_network(current.use_dhcp, UI_SOURCE_FILE);
    ui_set_note("");
    ui_settings_saved(1, NULL);
    return 0;
}

static int take_settings(const struct ui_settings *settings)
{
    begin_work();
    int status = save_settings(settings);
    work_end();
    return status;
}

// Brings up an address with the current settings, and with any the user saves
// on the settings screen until one works. The network goes on asking the router
// meanwhile, so one that starts later, as after a power cut, gives an address too.
static void bring_up_until_address(void)
{
    int status;
    while ((status = bring_up_address(&current)) != 0)
    {
        struct ui_settings settings;
        while (!ui_take_settings(&settings) || take_settings(&settings) < 0)
        {
            t_ip_info info;
            if (status > 0 && ps2ip_getconfig("sm0", &info) >= 0 && info.ipaddr.s_addr != 0)
            {
                show_address(&info);
                return;
            }

            DelayThread(100 * 1000);
        }
    }
}

// The C library's startup would otherwise initialize pthreads, which Loadout Bay
// does not use, and that would link the pthread library into the ELF.
PS2_DISABLE_AUTOSTART_PTHREAD();

int main(int argc, char *argv[])
{
    upgrade_init(argc, argv);
    // Before anything that could stop: a copy ELF_RUN started counts its 3 minutes from here (upgrade.h).
    upgrade_way_back_start();
    reset_iop();
    ui_init();
    ui_set_exit_handler(leave);
    ui_status(STATUS_STARTING, NULL, STATUS_NO_PROGRESS);

    if (load_modules(upgrade_start_path()) < 0)
    {
        SleepThread();
    }

    struct net_config config;
    // Reads from the hard disk mount its partition, which may write.
    begin_work();
    choose_config(argc, argv, &config);
    work_end();
    snprintf(exit_elf, sizeof(exit_elf), "%s", config.exit_elf);
    current = config;

    NetManInit();
    read_console();
    struct ip4_addr none;
    IP4_ADDR(&none, 0, 0, 0, 0);
    ps2ipInit(config.use_dhcp ? &none : &config.ip,
              config.use_dhcp ? &none : &config.netmask,
              config.use_dhcp ? &none : &config.gateway);

    ui_status(STATUS_LINK_WAIT, NULL, STATUS_NO_PROGRESS);
    while (wait_for_link() < 0)
    {
        show_link(0);
        ui_status(STATUS_LINK_DOWN, NULL, STATUS_NO_PROGRESS);
    }

    show_link(1);
    bring_up_until_address();
    if (control_open() < 0 || install_open() < 0 || bench_open() < 0 || discovery_open() < 0)
    {
        fail(STATUS_FAILED_PORTS);
        SleepThread();
    }

    // One loop serves Loadout, the speed test and discovery, one connection at a time.
    begin_work();
    // Started by the change of OPL's partition: how that ended, until a PC greets, or nobody at the TV would learn it.
    if (!upgrade_moved() || !opljob_show_last(ui_status))
    {
        ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    }

    work_end();
    for (;;)
    {
        // The change of OPL's partition (opljob.h) goes on by itself with nobody connected. Its work stays marked from the
        // request that began it to its end, so that Exit never finds a moment between two of its steps.
        if (opljob_running())
        {
            if (work_leaving())
            {
                // Leave was chosen as the job began: it ends first, and nothing resets the I/O processor under it.
                opljob_leave(ui_status);
            }
            else
            {
                opljob_tick(ui_status);
                opljob_restart(ui_status);
            }

            if (!opljob_running())
            {
                work_end();
            }
        }

        int working = opljob_running();
        fd_set readable;
        FD_ZERO(&readable);
        int highest = control_add_fd(&readable);
        int bench = bench_add_fds(&readable);
        int discovery = discovery_add_fd(&readable);
        highest = bench > highest ? bench : highest;
        highest = discovery > highest ? discovery : highest;
        // A short wait, so settings saved on the console are taken soon.
        struct timeval wait = {0, opljob_wait_ms(100) * 1000};
        int ready = lwip_select(highest + 1, &readable, NULL, NULL, &wait);
        struct ui_settings settings;
        if (ui_take_settings(&settings))
        {
            if (working)
            {
                ui_settings_saved(0, "OPL's partition is changing.");
                continue;
            }

            if (take_settings(&settings) == 0)
            {
                bring_up_until_address();
                ui_status(STATUS_READY, STATUS_NEW_NETWORK_LINE, STATUS_NO_PROGRESS);
            }

            continue;
        }

        if (ready <= 0)
        {
            // What the screen says of the job is no word on the network.
            if (!working)
            {
                look_at_network();
            }

            continue;
        }

        if (!working)
        {
            begin_work();
        }

        control_serve_ready(&readable, ui_status);
        ui_disconnected();
        // Not after a connection that ended as the PS2 is being left.
        if (!work_leaving())
        {
            bench_serve_ready(&readable, on_bench_report);
        }

        discovery_serve_ready(&readable);
        if (!opljob_running())
        {
            work_end();
        }
    }

    return 0;
}
