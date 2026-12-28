#include "look.h"

unsigned look_ms(u64 microseconds)
{
    return (unsigned)(microseconds / 1000u);
}

int look_since(unsigned now, unsigned then, unsigned milliseconds)
{
    return now - then >= milliseconds;
}

int look_reached(unsigned now, unsigned until)
{
    return (int)(now - until) >= 0;
}

enum status look_network(int link_up, int has_address)
{
    return !link_up ? STATUS_LINK_DOWN : !has_address ? STATUS_DHCP_WAIT : STATUS_READY;
}

void look_files_begin(struct look_files *files, enum look_work work, unsigned now)
{
    if (!files->worked || look_since(now, files->last, LOOK_READS_GAP_MS))
    {
        files->worked = 1;
        files->since = now;
    }

    files->changed |= work == LOOK_CHANGES;
    files->running = work == LOOK_CHANGES || look_since(now, files->since, LOOK_READS_MS);
}

void look_files_end(struct look_files *files, unsigned now)
{
    files->last = now;
    if (files->running)
    {
        files->running = 0;
        files->told = 1;
        files->told_at = now;
    }
}

int look_files_shown(const struct look_files *files, unsigned now)
{
    return files->running || (files->told && !look_since(now, files->told_at, LOOK_FILES_MS));
}
