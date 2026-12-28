// Tests of look.c built for the PC: `make -C ps2 test`.

#include "look.h"

#include <stdio.h>
#include <string.h>

#include "font.h"
#include "status_copy.h"

#define MINUTE 60000000ull // in microseconds
#define SETTLE 250u

static int failures;

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

// As gfx.c's: the canvas's 512 pixels across are 576 on the frame, on PAL as on NTSC, and the glyphs keep their size.
static int fits(enum font_style_id style, const char *text, int canvas_pixels)
{
    const struct font_style *font = &font_styles[style];
    int width = -font->tracking;
    while (*text != '\0')
    {
        int ellipsis = strncmp(text, "\xE2\x80\xA6", 3) == 0;
        width += font->glyphs[(ellipsis ? FONT_ELLIPSIS : *text) - FONT_FIRST].advance + font->tracking;
        text += ellipsis ? 3 : 1;
    }

    return width * 512 <= canvas_pixels * 576;
}

// What the panel says of a status by itself (status_copy.c): one line, and never how to play. A game is installed while Loadout still makes
// its memory card, sends its artwork and goes on to the next one, so START would end the queue: that line comes with Loadout's leaving
// alone (control.c, which session_test asks).
static void says_of_each_status(void)
{
    for (int i = 0; i < STATUS_COUNT; i++)
    {
        const struct status_copy *said = &status_copy[i];
        char name[80];
        snprintf(name, sizeof(name), "status %d has a headline", i);
        expect(name, said->headline != NULL && said->headline[0] != '\0' && said->detail != NULL, 1);
        if (said->headline == NULL || said->detail == NULL)
        {
            continue;
        }

        // The panel ends at 576, with the headline from 128 (draw_status).
        snprintf(name, sizeof(name), "'%.40s' fits the panel", said->headline);
        expect(name, fits(FONT_HEADLINE, said->headline, 432), 1);
        snprintf(name, sizeof(name), "'%.40s' fits its line", said->headline);
        expect(name, fits(FONT_BODY, said->detail, 424), 1);
        snprintf(name, sizeof(name), "'%.40s' tells nobody to leave", said->headline);
        expect(name, strstr(said->detail, "START") != NULL || strstr(said->detail, "play") != NULL, 0);
        // A second line is for the end of a change of OPL's partition alone, which ui.c takes away by it once a button leaves the
        // first screen. It is drawn whole, never cut, so it keeps to the first one's width.
        snprintf(name, sizeof(name), "'%.40s' has a second line", said->headline);
        expect(name, said->more != NULL, i >= STATUS_OPL_DONE && i <= STATUS_OPL_REFUSED);
        if (said->more != NULL)
        {
            snprintf(name, sizeof(name), "'%.40s' says that Loadout Bay is ready", said->headline);
            expect(name, strncmp(said->more, status_copy[STATUS_READY].headline, strlen(status_copy[STATUS_READY].headline)), 0);
            snprintf(name, sizeof(name), "'%.40s' fits its second line", said->headline);
            expect(name, fits(FONT_BODY, said->more, 424), 1);
            snprintf(name, sizeof(name), "'%.40s' tells nobody to leave there", said->headline);
            expect(name, strstr(said->more, "START") != NULL || strstr(said->more, "play") != NULL, 0);
        }
    }

    expect("a game installed is ready for the next", strcmp(status_copy[STATUS_INSTALLED].detail, "Ready for the next one."), 0);
}

// That Loadout works on files: a change is told at once, a read once reading has gone on for a while, as a Connect reads small
// files too, and both until nothing came for LOOK_FILES_MS.
static void tells_of_files(void)
{
    // Across 2^32 ms, where the clock starts over.
    unsigned start = 0xFFFFFFFFu - 5000;
    struct look_files files = {0};
    expect("nothing yet", look_files_shown(&files, 5), 0);

    look_files_begin(&files, LOOK_CHANGES, start);
    expect("a change is told as it begins", look_files_shown(&files, start), 1);
    expect("and for as long as it takes", look_files_shown(&files, start + 120000), 1);
    look_files_end(&files, start + 120000);
    expect("and between two", look_files_shown(&files, start + 120000 + LOOK_FILES_MS - 1), 1);
    expect("until nothing comes", look_files_shown(&files, start + 120000 + LOOK_FILES_MS), 0);

    // A Connect: small files one after the other, for less than LOOK_READS_MS.
    files = (struct look_files){0};
    unsigned t = start;
    for (; t - start < LOOK_READS_MS; t += 100)
    {
        look_files_begin(&files, LOOK_READS, t);
        expect("reads that just began", look_files_shown(&files, t), 0);
        look_files_end(&files, t + 90);
        expect("reads that just began, between two", look_files_shown(&files, t + 90), 0);
    }

    // A copy to the PC, which goes on.
    look_files_begin(&files, LOOK_READS, t);
    expect("reads that go on", look_files_shown(&files, t), 1);
    look_files_end(&files, t + 90);
    expect("reads that go on, between two", look_files_shown(&files, t + LOOK_FILES_MS), 1);
    expect("until none comes", look_files_shown(&files, t + 90 + LOOK_FILES_MS), 0);

    // A look every few seconds, for minutes.
    files = (struct look_files){0};
    for (int i = 0; i < 100; i++)
    {
        look_files_begin(&files, LOOK_READS, start + (unsigned)i * 3500);
        look_files_end(&files, start + (unsigned)i * 3500 + 100);
        expect("a look every few seconds", look_files_shown(&files, start + (unsigned)i * 3500 + 100), 0);
    }

    // What a connection reads after a change doesn't keep the line on.
    files = (struct look_files){0};
    look_files_begin(&files, LOOK_CHANGES, start);
    look_files_end(&files, start + 100);
    for (int i = 1; i <= 50; i++)
    {
        look_files_begin(&files, LOOK_READS, start + (unsigned)i * 100);
        look_files_end(&files, start + (unsigned)i * 100 + 90);
    }

    expect("a change, then a short read", look_files_shown(&files, start + 100 + LOOK_FILES_MS), 0);
}

int main(void)
{
    // A dialog opened after 60 minutes; the buttons at 71.6 minutes, where 32 bits of microseconds start over, and after.
    unsigned opened = look_ms(60 * MINUTE);
    expect("just opened", look_since(look_ms(60 * MINUTE + 249999), opened, SETTLE), 0);
    expect("settled", look_since(look_ms(60 * MINUTE + 250000), opened, SETTLE), 1);
    for (u64 at = 0xFFFFFFFFull - 2000000; at < 0xFFFFFFFFull + 70 * MINUTE; at += 60000000)
    {
        expect("a button after 71.6 minutes", look_since(look_ms(at), opened, SETTLE), 1);
    }

    // Opened just before it, and settled just after.
    opened = look_ms(0xFFFFFFFFull - 100000);
    expect("just opened at 71.6 minutes", look_since(look_ms(0xFFFFFFFFull + 100000), opened, SETTLE), 0);
    expect("settled at 71.6 minutes", look_since(look_ms(0xFFFFFFFFull + 151000), opened, SETTLE), 1);

    // 2^32 milliseconds: the clock starts over.
    u64 over = 4294967296000ull;
    opened = look_ms(over - 100000);
    expect("it starts over", (int)look_ms(over), 0);
    expect("just opened at 2^32 ms", look_since(look_ms(over + 100000), opened, SETTLE), 0);
    expect("settled at 2^32 ms", look_since(look_ms(over + 150000), opened, SETTLE), 1);
    unsigned until = look_ms(over - 100000) + 3000;
    expect("a notice across 2^32 ms stays", look_reached(look_ms(over + 2899000), until), 0);
    expect("and goes", look_reached(look_ms(over + 2900000), until), 1);

    // A PS2 on for weeks: 25 and 40 days after the dialog opened.
    opened = look_ms(5 * MINUTE);
    expect("a button after 25 days", look_since(look_ms(25 * 1440 * MINUTE), opened, SETTLE), 1);
    expect("a button after 40 days", look_since(look_ms(40 * 1440 * MINUTE), opened, SETTLE), 1);

    expect("no cable", look_network(0, 1), STATUS_LINK_DOWN);
    expect("no cable, no address", look_network(0, 0), STATUS_LINK_DOWN);
    expect("no address", look_network(1, 0), STATUS_DHCP_WAIT);
    expect("ready", look_network(1, 1), STATUS_READY);

    // The status panel's line (ui.c's draw_status).
    static const char *const lines[] = STATUS_LINES;
    for (unsigned i = 0; i < sizeof(lines) / sizeof(lines[0]); i++)
    {
        char name[80];
        snprintf(name, sizeof(name), "'%s' fits its line", lines[i]);
        expect(name, fits(FONT_BODY, lines[i], 424), 1);
    }

    expect("a line of 453 pixels doesn't", fits(FONT_BODY, "Loadout was idle, so the connection was closed.", 424), 0);
    says_of_each_status();
    tells_of_files();
    printf("look: %d failure(s)\n", failures);
    return failures != 0;
}
