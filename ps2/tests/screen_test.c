// Tests of the TV's screens as ui.c and netscreen.c draw them, built for the PC with the font's own widths and the controller's
// buttons as a script (`make -C ps2 test`): what stands on the first screen, and on Network, in which state.

#include "ui.h"
#include "bench.h"
#include "config.h"
#include "opljob.h"
#include "pad.h"
#include "status_copy.h"

#include <kernel.h>
#include <libpad.h>
#include <math.h>
#include <setjmp.h>
#include <stdio.h>
#include <string.h>

static int failures;
static char scene[80];

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %s: %d, expected %d\n", scene, name, got, expected);
        failures++;
    }
}

// --- The frame: its texts, and the icons of the kinds ---

#define MOST_TEXTS 64
static struct
{
    float y;
    char text[120];
} texts[MOST_TEXTS];
static int text_count;
static int icons[KIND_ERROR + 1];
static int frames;

void gfx_init(void) {}

void gfx_begin(void)
{
    frames++;
    text_count = 0;
    memset(icons, 0, sizeof(icons));
}

void gfx_end(void) {}
int gfx_frame_height(void) { return GFX_HEIGHT; }
int gfx_frame_top(void) { return 0; }
void gfx_rect(float x, float y, float w, float h, unsigned rgb, int alpha) { (void)x, (void)y, (void)w, (void)h, (void)rgb, (void)alpha; }
void gfx_panel(float x, float y, float w, float h, float chamfer, unsigned rgb, int alpha) { (void)x, (void)y, (void)w, (void)h, (void)chamfer, (void)rgb, (void)alpha; }
void gfx_outlined_panel(float x, float y, float w, float h, float chamfer, float thickness, unsigned fill, unsigned line) { (void)x, (void)y, (void)w, (void)h, (void)chamfer, (void)thickness, (void)fill, (void)line; }
void gfx_gradient(float x, float y, float w, float h, unsigned top, unsigned bottom) { (void)x, (void)y, (void)w, (void)h, (void)top, (void)bottom; }
void gfx_gradient_across(float x, float y, float w, float h, unsigned rgb, int alpha_left, int alpha_right) { (void)x, (void)y, (void)w, (void)h, (void)rgb, (void)alpha_left, (void)alpha_right; }
void gfx_triangle(float x1, float y1, float x2, float y2, float x3, float y3, unsigned rgb, int alpha) { (void)x1, (void)y1, (void)x2, (void)y2, (void)x3, (void)y3, (void)rgb, (void)alpha; }
void gfx_line(float x1, float y1, float x2, float y2, float width, unsigned rgb, int alpha) { (void)x1, (void)y1, (void)x2, (void)y2, (void)width, (void)rgb, (void)alpha; }
void gfx_disc(float cx, float cy, float radius, unsigned rgb, int alpha) { (void)cx, (void)cy, (void)radius, (void)rgb, (void)alpha; }
void gfx_ring(float cx, float cy, float radius, float width, unsigned rgb, int alpha) { (void)cx, (void)cy, (void)radius, (void)width, (void)rgb, (void)alpha; }

// As gfx.c's: the canvas's 512 pixels across are 576 on the frame, on PAL as on NTSC, and the glyphs keep their size. A letter
// from outside ASCII counts as the ellipsis, the only one these screens have in a line that is fitted.
int gfx_text_width(enum font_style_id style, const char *text)
{
    const struct font_style *font = &font_styles[style];
    int width = 0;
    while (*text != '\0')
    {
        int length = (unsigned char)*text >= 0xE0 ? 3 : (unsigned char)*text >= 0xC0 ? 2 : 1;
        width += font->glyphs[(length > 1 ? FONT_ELLIPSIS : *text) - FONT_FIRST].advance;
        text += length;
        width += *text != '\0' ? font->tracking : 0;
    }

    return (int)ceilf(width * 512 / 576.0f);
}

int gfx_text(enum font_style_id style, float x, float y, const char *text, unsigned rgb, enum gfx_align align)
{
    (void)x, (void)rgb, (void)align;
    if (text_count < MOST_TEXTS)
    {
        texts[text_count].y = y;
        snprintf(texts[text_count++].text, sizeof(texts[0].text), "%s", text);
    }

    return gfx_text_width(style, text);
}

void __real_widget_icon(enum kind kind, float x, float y, unsigned t);
void __wrap_widget_icon(enum kind kind, float x, float y, unsigned t)
{
    icons[kind]++;
    __real_widget_icon(kind, x, y, t);
}

static int said(const char *text)
{
    for (int i = 0; i < text_count; i++)
    {
        if (strcmp(texts[i].text, text) == 0)
        {
            return 1;
        }
    }

    return 0;
}

static int said_with(const char *part)
{
    for (int i = 0; i < text_count; i++)
    {
        if (strstr(texts[i].text, part) != NULL)
        {
            return 1;
        }
    }

    return 0;
}

// --- The console ---

void *_gp;
static void (*screen_thread)(void *argument);
static jmp_buf turn_over;
static unsigned buttons;
static u64 now = 1000000;
static int ends_seen;

int CreateSema(ee_sema_t *semaphore) { return semaphore->init_count; }
int WaitSema(int semaphore) { return semaphore; }
int SignalSema(int semaphore) { return semaphore; }
int GetThreadId(void) { return 1; }
int SleepThread(void) { return 0; }
int StartThread(int thread, void *argument) { return argument == NULL ? thread : 0; }

int ReferThreadStatus(int thread, ee_thread_status_t *status)
{
    status->current_priority = 64;
    return thread;
}

int CreateThread(ee_thread_t *thread)
{
    memcpy(&screen_thread, &thread->func, sizeof(screen_thread));
    return 2;
}

// The screen's thread waits: its turn is over.
int DelayThread(int microseconds)
{
    (void)microseconds;
    longjmp(turn_over, 1);
}

u64 bench_now_microseconds(void) { return now; }
unsigned pad_buttons(void) { return buttons; }
void opljob_end_seen(void) { ends_seen++; }

static void turn(void)
{
    now += 600000;
    if (setjmp(turn_over) == 0)
    {
        screen_thread(NULL);
    }
}

// So many milliseconds, a turn of the screen's every 20, with a command of work on files in each of them, when there is one.
static void pass(int milliseconds, enum look_work work)
{
    for (int at = 0; at < milliseconds; at += 20)
    {
        now += 20000;
        if (work != LOOK_LISTS)
        {
            ui_files_begin(work);
            ui_files_end();
        }

        if (setjmp(turn_over) == 0)
        {
            screen_thread(NULL);
        }
    }
}

static void press(unsigned button)
{
    buttons = button;
    turn();
    buttons = 0;
    turn();
}

// Loadout connects, says what it does there, and leaves.
static void session(enum status status, const char *detail)
{
    ui_status(STATUS_CONNECTED, "From 192.168.1.5", STATUS_NO_PROGRESS);
    ui_status(status, detail, STATUS_NO_PROGRESS);
}

// --- The scenes ---

#define READY "Ready for the PC"
#define NO_NEWS "Open Loadout on the PC and connect."

// How a change of OPL's partition ended stays on the first screen, with the address and that Loadout Bay is ready, after the
// program that made it has left, until a button leads somewhere else.
static void test_ends(void)
{
    for (int status = STATUS_OPL_DONE; status <= STATUS_OPL_REFUSED; status++)
    {
        for (int button = 0; button < 2; button++)
        {
            snprintf(scene, sizeof(scene), "end %d, %s", status, button ? "START" : "Triangle");
            const struct status_copy *c = &status_copy[status];
            const char *headline = status == STATUS_OPL_DONE ? "OPL's partition is 1 GB now" : c->headline;
            ends_seen = 0;
            session((enum status)status, status == STATUS_OPL_DONE ? "1 GB" : NULL);
            turn();
            expect("told while the PC is there", said(headline) && said(c->detail), 1);
            expect("not ready for another then", said_with(READY), 0);
            press(PAD_TRIANGLE);
            press(PAD_CIRCLE);
            expect("still told", said(headline), 1);
            expect("nobody has read it for good", ends_seen, 0);

            ui_disconnected();
            turn();
            expect("told after it left", said(headline) && said(c->detail), 1);
            expect("ready", said_with(READY), 1);
            expect("the address", said("192.168.1.20"), 1);
            expect("its icon", icons[c->kind], 1);
            press(PAD_UP);
            press(PAD_CROSS);
            expect("a button that leads nowhere", said(headline) && ends_seen == 0, 1);

            press(button ? PAD_START : PAD_TRIANGLE);
            expect("elsewhere", said(button ? "The PC can't reach this PS2" : "Address mode"), 1);
            press(PAD_CIRCLE);
            expect("not told again", said(headline), 0);
            expect("only ready", said(READY) && said(NO_NEWS), 1);
            expect("told no later either", ends_seen, 1);
        }
    }

    // Nothing else goes with a button.
    strcpy(scene, "a game installed");
    ends_seen = 0;
    session(STATUS_INSTALLED, NULL);
    ui_disconnected();
    press(PAD_TRIANGLE);
    press(PAD_CIRCLE);
    expect("still told", said(status_copy[STATUS_INSTALLED].headline) && ends_seen == 0, 1);
}

#define FILES "Loadout is copying or changing files"
#define LEAVE_ON "Leave the PS2 on."
#define CONNECTED "Loadout connected"
#define FROM "From 192.168.1.5"

static void connect_loadout(void)
{
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    ui_status(STATUS_CONNECTED, FROM, STATUS_NO_PROGRESS);
    pass(1000, LOOK_LISTS);
}

// While Loadout works on files, the first screen says so in place of "Loadout connected", and goes back by itself.
static void test_files(void)
{
    strcpy(scene, "files are changed");
    connect_loadout();
    expect("connected first", said(CONNECTED) && said(FROM), 1);
    ui_files_begin(LOOK_CHANGES);
    pass(400, LOOK_LISTS);
    expect("told at once", said(FILES) && said(LEAVE_ON), 1);
    expect("in place of the other", said(CONNECTED) || said(FROM), 0);
    expect("its icon", icons[KIND_BUSY] == 1 && icons[KIND_CONNECTED] == 0, 1);
    expect("the controls don't wait", said("BUSY: CONTROLS WAIT"), 0);
    pass(120000, LOOK_LISTS);
    expect("one command that takes long", said(FILES), 1);
    ui_files_end();
    pass(LOOK_FILES_MS - 1000, LOOK_LISTS);
    expect("between two", said(FILES), 1);
    pass(1400, LOOK_LISTS);
    expect("back by itself", said(CONNECTED) && said(FROM) && !said(FILES) && !said(LEAVE_ON), 1);

    strcpy(scene, "files are copied to the PC");
    connect_loadout();
    pass(5000, LOOK_READS);
    expect("a Connect's reads", said(CONNECTED) && !said(FILES), 1);
    pass(LOOK_READS_MS, LOOK_READS);
    expect("reads that go on", said(FILES), 1);

    // Drawn once a second, as during an install, whatever comes.
    frames = 0;
    pass(20000, LOOK_CHANGES);
    int drawn = frames;
    ui_status(STATUS_INSTALLING, NULL, 0);
    pass(1000, LOOK_LISTS);
    frames = 0;
    for (int i = 0; i < 20; i++)
    {
        ui_status(STATUS_INSTALLING, NULL, i);
        pass(1000, LOOK_LISTS);
    }

    expect("drawn as seldom as an install", drawn <= frames && drawn >= 19 && frames <= 21, 1);

    strcpy(scene, "START while files are changed");
    connect_loadout();
    ui_files_begin(LOOK_CHANGES);
    pass(400, LOOK_LISTS);
    press(PAD_START);
    expect("asks, with what goes on", said("Leave Loadout Bay?") && said("Loadout is working on files.") && said("Leaving stops it."), 1);
    press(PAD_CROSS);
    expect("Stay is chosen first", said("Leave Loadout Bay?"), 0);
    expect("and stays", said(FILES), 1);
    press(PAD_TRIANGLE);
    expect("Network opens", said("Address mode"), 1);
    press(PAD_CIRCLE);
    ui_files_end();

    strcpy(scene, "the PC leaves");
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    expect("ready", said(READY) && !said(FILES), 1);
    ui_status(STATUS_CONNECTED, FROM, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    expect("the next connection starts plain", said(CONNECTED), 1);

    strcpy(scene, "an install that didn't end well");
    ui_status(STATUS_INSTALL_FAILED, NULL, STATUS_NO_PROGRESS);
    pass(400, LOOK_CHANGES);
    expect("stays", said(status_copy[STATUS_INSTALL_FAILED].headline) && !said(FILES), 1);
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
}

// Once a game is installed, Loadout makes its memory card and sends its artwork on the same connection: the PS2 is ready for the
// next one only after that.
static void test_after_an_install(void)
{
    const char *installed = status_copy[STATUS_INSTALLED].headline, *next = status_copy[STATUS_INSTALLED].detail;
    strcpy(scene, "a game installed");
    connect_loadout();
    pass(400, LOOK_CHANGES);
    ui_status(STATUS_INSTALLING, NULL, 0);
    pass(1000, LOOK_LISTS);
    ui_status(STATUS_INSTALLED, NULL, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    expect("told, whatever was removed before it", said(installed) && said(next) && !said(FILES), 1);
    pass(400, LOOK_CHANGES);
    expect("its memory card is made", said(FILES) && said(LEAVE_ON), 1);
    expect("ready for nothing yet", said(installed) || said(next), 0);
    pass(60000, LOOK_CHANGES);
    expect("for as long as it takes", said(FILES), 1);
    press(PAD_START);
    expect("START says so", said("Loadout is working on files."), 1);
    press(PAD_CIRCLE);
    pass(LOOK_FILES_MS, LOOK_LISTS);
    expect("then it is told again", said(installed) && said(next) && !said(FILES), 1);

    strcpy(scene, "the next game of the queue");
    pass(400, LOOK_CHANGES);
    ui_status(STATUS_INSTALLING, NULL, 0);
    pass(400, LOOK_LISTS);
    expect("takes the place at once", said(status_copy[STATUS_INSTALLING].headline) && !said(FILES), 1);
    ui_status(STATUS_INSTALLED, "Not checked: the check was skipped.", STATUS_NO_PROGRESS);
    pass(400, LOOK_CHANGES);
    pass(LOOK_FILES_MS, LOOK_LISTS);
    expect("its own line comes back", said(installed) && said("Not checked: the check was skipped."), 1);
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
}

// OPL's partition changed, told as Loadout Bay starts again: Loadout connects within a second.
static void end_and_connect(void)
{
    ui_status(STATUS_STARTING, NULL, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    ui_status(STATUS_OPL_DONE, "1 GB", STATUS_NO_PROGRESS);
    pass(600, LOOK_LISTS);
    ui_status(STATUS_CONNECTED, FROM, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
}

// How a change of OPL's partition ended can be read, whoever connects.
static void test_end_stays(void)
{
    static const char done[] = "OPL's partition is 1 GB now", use[] = "You can use the PS2 again.";
    strcpy(scene, "an end, and Loadout connects");
    end_and_connect();
    expect("the end stays", said(done) && said(use) && !said(CONNECTED), 1);
    expect("not ready for another then", said_with(READY), 0);
    pass(3000, LOOK_LISTS);
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    ui_disconnected();
    pass(400, LOOK_LISTS);
    expect("and when it leaves", said(done) && said(use), 1);
    ui_status(STATUS_CONNECTED, FROM, STATUS_NO_PROGRESS);
    pass(LOOK_END_MS - 5000, LOOK_READS);
    expect("nearly 20 seconds, while Loadout reads", said(done), 1);
    pass(1000, LOOK_LISTS);
    expect("then what is so", said(done), 0);

    strcpy(scene, "an end, for 20 seconds");
    end_and_connect();
    pass(LOOK_END_MS - 1000 - 200, LOOK_LISTS);
    expect("still", said(done), 1);
    pass(600, LOOK_LISTS);
    expect("then what is so", said(CONNECTED) && said(FROM) && !said(done), 1);

    strcpy(scene, "an end told long before");
    ui_status(STATUS_OPL_DONE, "1 GB", STATUS_NO_PROGRESS);
    pass(LOOK_END_MS * 3, LOOK_LISTS);
    expect("it stays while no PC comes", said(done), 1);
    ui_status(STATUS_OPL_DONE, "1 GB", STATUS_NO_PROGRESS);
    ui_status(STATUS_CONNECTED, FROM, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    expect("and goes with the first", said(CONNECTED), 1);

    static const unsigned presses[] = {PAD_CROSS, PAD_START, PAD_TRIANGLE};
    for (int i = 0; i < 3; i++)
    {
        snprintf(scene, sizeof(scene), "an end, and button %d", i);
        end_and_connect();
        press(presses[i]);
        press(i == 0 ? PAD_UP : PAD_CIRCLE);
        expect("read", said(CONNECTED) && !said(done), 1);
    }

    // Loadout goes on with the start-up menus a moment after the change: the PS2 can't be used yet, and then it can.
    for (int stays = 0; stays < 2; stays++)
    {
        snprintf(scene, sizeof(scene), "an end, and the start-up menu is changed, with Loadout %s", stays ? "staying" : "leaving");
        end_and_connect();
        pass(400, LOOK_CHANGES);
        expect("the change is told", said(FILES) && said(LEAVE_ON) && !said(done), 1);
        pass(LOOK_END_MS, LOOK_CHANGES);
        expect("for as long as it takes", said(FILES) && !said(done), 1);
        if (stays)
        {
            pass(LOOK_FILES_MS, LOOK_LISTS);
        }
        else
        {
            ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
        }

        pass(400, LOOK_LISTS);
        expect("then the end", said(done) && said(use), 1);
        pass(LOOK_END_MS - 1000, LOOK_LISTS);
        expect("to be read as long", said(done), 1);
        pass(1000, LOOK_LISTS);
        expect("and then what is so", said(stays ? CONNECTED : READY) && !said(done), 1);
        pass(400, LOOK_CHANGES);
        ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
        pass(400, LOOK_LISTS);
        expect("not told once more", said(done), 0);
    }

    strcpy(scene, "an end, and a game installs");
    end_and_connect();
    ui_status(STATUS_INSTALLING, NULL, 0);
    pass(400, LOOK_LISTS);
    expect("something new", said(status_copy[STATUS_INSTALLING].headline), 1);
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    pass(400, LOOK_LISTS);
    expect("not told again", said(READY) && !said(done), 1);
}

// The settings can be saved once the PC has left, however the first screen stands then.
static void test_save_after(void)
{
    strcpy(scene, "saving after a change was stopped");
    session(STATUS_OPL_STOPPED, NULL);
    ui_disconnected();
    press(PAD_TRIANGLE);
    press(PAD_RIGHT);
    press(PAD_START);
    struct ui_settings settings;
    expect("to be saved", ui_take_settings(&settings), 1);
    ui_settings_saved(1, NULL);
    press(PAD_CIRCLE);
}

#define PLACE "USB stick \xE2\x80\xBA loadout-bay.cfg"

static void open_network(void)
{
    press(PAD_TRIANGLE);
    expect("Network", said("Address mode"), 1);
}

// A mistake in loadout-bay.cfg: the first screen says so in a line that fits, whatever the file holds, and where the whole of
// it is; there it is whole, or cut in the value alone.
static void test_mistake(void)
{
    static const char *const files[] = {"ip=999.1.1.1\n", "ip=192.168.100.300\n", "exit=APPS/OPNPS2LD.ELF\n", "ip\n", "colour=red\n", "dhcp=off\n",
                                        "ip=WWWWWWWWWWWWWWWWWWWWWWWW\n", "WWWWWWWWWWWWWWWWWWWWWWWW=1\n"};
    for (int i = 0; i < (int)(sizeof(files) / sizeof(files[0])); i++)
    {
        snprintf(scene, sizeof(scene), "a mistake: %.*s", (int)strcspn(files[i], "\n"), files[i]);
        FILE *file = fopen("build/test/screen.cfg", "w");
        fputs(files[i], file);
        fclose(file);
        struct net_config config;
        char mistake[WIDGET_TEXT_LENGTH] = "";
        expect("the file", config_load("build/test/screen.cfg", &config, mistake, sizeof(mistake)), CONFIG_INVALID);
        ui_set_network(1, UI_SOURCE_IGNORED);
        ui_set_note(mistake);
        ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
        turn();
        expect("the first screen", said("Mistake in loadout-bay.cfg. See Network."), 1);
        expect("a warning", icons[KIND_WARN] == 1 && icons[KIND_READY] == 0, 1);
        expect("nothing cut", said_with("\xE2\x80\xA6"), 0);

        open_network();
        expect("an error", icons[KIND_ERROR], 1);
        if (i < 6)
        {
            expect("whole there", said(mistake), 1);
        }
        else
        {
            expect("what is wrong, whole there", said_with(i == 6 ? "Line 1 has a wrong value: 'WWWW" : "Line 1 has an unknown setting: 'WWWW"), 1);
        }

        press(PAD_CIRCLE);
    }

    ui_set_note("");
}

// What the button that saves says at the left of the row at the bottom, whatever the hints below it say.
static int button_says(const char *text)
{
    for (int i = 0; i < text_count; i++)
    {
        if (texts[i].y == 308 && strcmp(texts[i].text, text) == 0)
        {
            return 1;
        }
    }

    return 0;
}

// A file with a mistake can be saved over as the screen shows the settings, with nothing changed first.
static void test_saving_over_a_mistake(void)
{
    struct ui_settings settings;
    strcpy(scene, "a mistake saved over");
    ui_set_network(1, UI_SOURCE_IGNORED);
    ui_set_note("Line 2 has a wrong value: '999.1.1.1'.");
    open_network();
    expect("the button", button_says("Save"), 1);
    press(PAD_UP);
    press(PAD_CROSS);
    expect("to be saved, as shown", ui_take_settings(&settings) && settings.use_dhcp, 1);
    ui_settings_saved(0, "The file could not be written. Is the drive full?");
    pass(400, LOOK_LISTS);
    press(PAD_CROSS);
    expect("again after a failure", ui_take_settings(&settings) && settings.use_dhcp, 1);
    ui_set_network(1, UI_SOURCE_FILE);
    ui_set_note("");
    ui_settings_saved(1, NULL);
    pass(400, LOOK_LISTS);
    press(PAD_CROSS);

    strcpy(scene, "a good file once more");
    open_network();
    expect("the button", button_says("No changes"), 1);
    press(PAD_START);
    expect("nothing to save", ui_take_settings(&settings), 0);
    press(PAD_CIRCLE);

    strcpy(scene, "a mistake, and another choice");
    ui_set_network(1, UI_SOURCE_IGNORED);
    open_network();
    press(PAD_RIGHT);
    expect("the button", button_says("Save and apply"), 1);
    press(PAD_LEFT);
    expect("taken back", button_says("Save"), 1);
    press(PAD_CIRCLE);
    expect("left without a question", said("Discard changes?") || said("Address mode"), 0);

    strcpy(scene, "a mistake, and nowhere to save");
    ui_set_settings_place(NULL);
    open_network();
    expect("the button", button_says("No changes"), 1);
    press(PAD_START);
    expect("nothing to save", ui_take_settings(&settings), 0);
    press(PAD_CIRCLE);
    ui_set_settings_place(PLACE);
    ui_set_note("");
}

// Where the settings come from is no warning; that they can't be saved is.
static void test_notices(void)
{
    strcpy(scene, "no file");
    ui_set_network(1, UI_SOURCE_DEFAULT);
    open_network();
    expect("told", said("No loadout-bay.cfg: automatic address."), 1);
    expect("no triangle", icons[KIND_WARN] + icons[KIND_ERROR], 0);
    press(PAD_CIRCLE);

    strcpy(scene, "a good file");
    ui_set_network(1, UI_SOURCE_FILE);
    open_network();
    expect("told", said("Using loadout-bay.cfg."), 1);
    expect("no triangle", icons[KIND_WARN] + icons[KIND_ERROR], 0);
    press(PAD_CIRCLE);

    strcpy(scene, "nowhere to save");
    ui_set_settings_place(NULL);
    open_network();
    expect("told", said("Can't save where Loadout Bay was started."), 1);
    expect("a warning", icons[KIND_WARN], 1);
    press(PAD_CIRCLE);
}

int main(void)
{
    ui_init();
    ui_set_settings_place(PLACE);
    ui_set_link(UI_LINK_UP);
    ui_set_address("192.168.1.20", "255.255.255.0", "192.168.1.1");
    ui_status(STATUS_READY, NULL, STATUS_NO_PROGRESS);
    test_ends();
    test_files();
    test_after_an_install();
    test_end_stays();
    test_save_after();
    test_mistake();
    test_saving_over_a_mistake();
    test_notices();
    printf("screen: %d failure(s)\n", failures);
    return failures != 0;
}
