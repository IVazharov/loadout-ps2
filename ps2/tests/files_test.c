// Tests of files.c's pure part built for the PC: `make -C ps2 test`. FILE_LIST's page from a folder in memory.

#include "files.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

static int failures;

static void check(const char *name, int condition)
{
    if (!condition)
    {
        printf("FAIL %s\n", name);
        failures++;
    }
}

static void expect_status(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

// One of OPL's folders: its entries, and from which one its read fails (-1 for never) with what.
static struct
{
    const char *names[16];
    int regular[16];
    int count;
    int next;
    int fails_at;
    int fails_with;
} folder;

static int folder_next(void *context, char *name, size_t name_size, int *regular, u32 *size)
{
    (void)context;
    if (folder.fails_at >= 0 && folder.next >= folder.fails_at)
        return folder.fails_with;
    if (folder.next >= folder.count)
        return 0;
    snprintf(name, name_size, "%s", folder.names[folder.next]);
    *regular = folder.regular[folder.next];
    *size = 1000u + (u32)folder.next++;
    return 1;
}

static void folder_reset(void)
{
    static const char *const names[] = {"SLUS_200.62_COV.png", "a folder", "SLES_503.30_COV.png", "bad name!.png",
                                        "SCUS_971.02_ICO.png"};
    memset(&folder, 0, sizeof(folder));
    for (int i = 0; i < 5; i++)
    {
        folder.names[i] = names[i];
        folder.regular[i] = i != 1;
    }
    folder.count = 5;
    folder.fails_at = -1;
}

static u8 out[8 * FILES_ENTRY_BYTES];

static u32 size_at(const u8 *entry)
{
    const u8 *at = entry + FILES_NAME_BYTES;
    return (u32)at[0] | (u32)at[1] << 8 | (u32)at[2] << 16 | (u32)at[3] << 24;
}

int main(void)
{
    u32 total = 99, count = 99;

    // The regular files whose names keep the rules, in order, with their sizes.
    folder_reset();
    expect_status("the whole folder", files_page(folder_next, NULL, 0, out, &total, &count), 0);
    check("three files", total == 3 && count == 3);
    check("in order", strcmp((const char *)out, "SLUS_200.62_COV.png") == 0
                          && strcmp((const char *)out + 2 * FILES_ENTRY_BYTES, "SCUS_971.02_ICO.png") == 0);
    check("with its size", size_at(out) == 1000 && size_at(out + FILES_ENTRY_BYTES) == 1002);

    // From the second file on.
    folder_reset();
    expect_status("a page", files_page(folder_next, NULL, 1, out, &total, &count), 0);
    check("a page: two of three", total == 3 && count == 2 && strcmp((const char *)out, "SLES_503.30_COV.png") == 0);

    // The disk's driver fails in the middle of the folder: that is the page's status, never the folder's end.
    folder_reset();
    folder.fails_at = 3;
    folder.fails_with = -EIO;
    expect_status("a folder that fails part-way", files_page(folder_next, NULL, 0, out, &total, &count), -EIO);
    folder_reset();
    folder.fails_at = 0;
    folder.fails_with = -EIO;
    expect_status("a folder that fails at once", files_page(folder_next, NULL, 0, out, &total, &count), -EIO);

    if (failures)
    {
        printf("files: %d failure(s)\n", failures);
        return 1;
    }
    printf("files: all passed\n");
    return 0;
}
