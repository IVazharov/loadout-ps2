using System.Diagnostics.CodeAnalysis;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>
/// A save cut short that the next Connect found (P12): the file (<see cref="Ps2Path"/>), what it is in words
/// (<see cref="What"/>: "OPL's settings on memory card 1", "Free HDBoot's menu on the hard disk"), the status's
/// <see cref="Headline"/> and <see cref="Detail"/>, the button's label, which names the file ("Restore memory card 1's
/// settings…", "Restore Free HDBoot's menu…"), and what that button writes back (<see cref="Restore"/>: the backup on the PS2, else the newest copy on this
/// PC), through <see cref="SetupSaver.SaveAsync"/> with <see cref="SaveRequest.AfterCutShort"/>, which the refuse rule
/// doesn't judge.
/// </summary>
public sealed record CutShortFind(string Ps2Path, string What, string Headline, string Detail, string Button, IReadOnlyDictionary<string, byte[]?> Restore);

/// <summary>
/// Finds the saves cut short through an address (the spec's "A save cut short"): for each note of a write
/// <see cref="SetupCopyStore.Pending"/> still has, the file is read again. A file whose size and SHA-256 are the note's
/// was written whole; one with the size and SHA-256 the record of the note's own save's copy on this PC has, and that its
/// kind reads whole, is the file from before, which the write never replaced; and one that reads whole, as when OPL
/// rewrote it on the TV, is a whole file too: each clears the note. A file missing, shorter than what was sent (only its
/// start arrived) or that its kind's strict parse can't read every line of, while its backup or its <c>.part</c> is
/// there, is a find, restored from the file from before that save (the backup with its copy's SHA-256, else that copy),
/// else from the backup or a copy on this PC its kind reads whole; with neither backup nor
/// <c>.part</c>, or nothing whole to restore, it isn't one a restore could put right, so the note goes too. A memory card
/// or USB stick that isn't in, or a file Loadout Bay can't read now, leaves the note for a later Connect. A note of
/// another address is never looked at, nor one of another PS2 at this address (by its console key); a copy on this PC is
/// restored only onto the PS2 it came from. A copy or a note without a console key (one kept before Loadout kept it, or
/// from a Loadout Bay that gives none) counts as this PS2's.
/// </summary>
public static class CutShort
{
    private const string Detail = "The PS2 went off or the card came out while they were saved.";

    /// <summary>
    /// The saves cut short through <paramref name="host"/>, oldest first, on a connection of its own that is made only
    /// when a note of that address is there; <paramref name="whole"/>, when given, gets each file, in words ("OPL's
    /// settings on memory card 1", once each), whose note this cleared as it reads back as it was sent: saved whole after all.
    /// </summary>
    /// <exception cref="LoadoutBayException">Loadout Bay couldn't be reached, or the connection was lost.</exception>
    public static async Task<IReadOnlyList<CutShortFind>> CheckAsync(
        string host, SetupCopyStore store, CancellationToken cancellationToken, int port = BayWire.Port, ICollection<string>? whole = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(store);
        if (store.Pending(host).Count == 0)
        {
            return [];
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        return await CheckAsync(bay, host, store, cancellationToken, whole).ConfigureAwait(false);
    }

    /// <summary>
    /// The saves cut short through <paramref name="host"/>, oldest first, read through <paramref name="bay"/>, a connection
    /// to that address; <paramref name="whole"/> as for the other overload.
    /// </summary>
    /// <exception cref="LoadoutBayException">The connection was lost.</exception>
    public static async Task<IReadOnlyList<CutShortFind>> CheckAsync(
        LoadoutBayClient bay, string host, SetupCopyStore store, CancellationToken cancellationToken, ICollection<string>? whole = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(store);
        var notes = store.Pending(host);
        if (notes.Count == 0)
        {
            return [];
        }

        BayConsoleInfo info;
        try
        {
            info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.NeedsNewerBay)
        {
            // A Loadout Bay without the path commands reads no file: the notes wait for one that has them.
            return [];
        }

        var finds = new List<CutShortFind>();
        foreach (var note in notes)
        {
            if (!SetupCopies.SameConsole(note.ConsoleKey, info.ConsoleKey))
            {
                // Another PS2 has this address now: its note waits for it, and nothing of this one is read for it.
                continue;
            }

            try
            {
                if (await FindAsync(bay, info, store, note, whole, cancellationToken).ConfigureAwait(false) is { } find)
                {
                    finds.Add(find);
                }
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                // Loadout Bay couldn't read it now: the note waits for a later Connect.
            }
        }

        return finds;
    }

    // The find a note leads to, or null, the note cleared unless its file couldn't be looked at.
    private static async Task<CutShortFind?> FindAsync(
        LoadoutBayClient bay, BayConsoleInfo info, SetupCopyStore store, PendingWrite note, ICollection<string>? whole, CancellationToken cancellationToken)
    {
        var path = note.Ps2Path;
        if (!BayWire.IsPath(path))
        {
            Clear(store, note);
            return null;
        }

        if (SetupSaver.DeviceRoot(path) is { } root && (await SetupSaver.ListAsync(bay, root, deviceRoot: true, cancellationToken).ConfigureAwait(false)).Gone)
        {
            return null;
        }

        var listing = await SetupSaver.ListAsync(bay, SetupSaver.FolderOf(path), deviceRoot: false, cancellationToken).ConfigureAwait(false);
        if (listing.Gone)
        {
            return null;
        }

        var name = SetupSaver.NameOf(path);

        // As far as it reads, at the second try when the first is short: a write to a memory card cut short may leave a file
        // listed longer than it reads, which is what this looks for.
        var content = listing.File(name) is { } there ? await SetupSaver.ReadOrNullAsync(bay, path, there.Size, whole: false, cancellationToken).ConfigureAwait(false) : null;
        var sha = content is null ? null : SetupSaver.Sha256(content);

        // Only this PS2's copies, by its console key (the note's when its Loadout Bay gives none): another PS2's file of
        // the same path is never put back here. A copy or a note without a key counts as this PS2's.
        var key = info.ConsoleKey ?? note.ConsoleKey;
        var copies = SetupCopies.Restorable(store, path, key);
        var kind = Kind(info, path);

        // The record of the copy the note's own save kept, as SetupSaver stamps the copies and the notes of one save with
        // one time: the file as it was right before that write, by its size and SHA-256, even once the user deleted the
        // copy's file. A file with those bytes, which its kind reads whole, is that file: the write never replaced it. A
        // copy from another save, which may be of a broken file, says nothing; nor does the own copy of a broken file, as
        // when P12's restore over it was cut short before its commit.
        var own = store.For(path).FirstOrDefault(copy => copy.Saved == note.Started && SetupCopies.SameConsole(copy.ConsoleKey, key));
        var sent = content is not null && content.LongLength == note.Size && string.Equals(sha, note.Sha256, StringComparison.OrdinalIgnoreCase);
        var unchanged = own is not null && content is not null && content.LongLength == own.Size && string.Equals(own.Sha256, sha, StringComparison.OrdinalIgnoreCase) && Readable(kind, content);
        var cut = !sent && !unchanged && (content is null || content.LongLength < note.Size || !Readable(kind, content));
        var hasBak = listing.Has(name + ".bak");
        if (!cut || !(hasBak || listing.Has(name + ".part")))
        {
            // A file that reads back as it was sent was saved whole after all: the caller hears of it, once per file.
            if (sent && whole is not null && Named(kind, path).What is var file && !whole.Contains(file))
            {
                whole.Add(file);
            }

            Clear(store, note);
            return null;
        }

        // What to restore: with the note's own save on record, the backup when it has that save's copy's SHA-256 (Loadout
        // Bay made the old file the backup), else the own copy; a backup with other bytes is an older save's, or one cut
        // short, even at a line's end. Then, as the best there is, the backup when its kind reads it whole (a card can
        // leave one empty, or cut short while the old file was copied to it), then the newest other copy so read. A backup that
        // reads less far than it lists is none.
        var listedBak = listing.File(name + ".bak");
        var bak = listedBak is null ? null : await SetupSaver.ReadOrNullAsync(bay, path + ".bak", listedBak.Size, whole: false, cancellationToken).ConfigureAwait(false);
        bak = bak is not null && bak.Length < listedBak!.Size ? null : bak;
        var ownCopy = own is null ? null : copies.FirstOrDefault(copy => copy.Saved == own.Saved);
        var ownBytes = ownCopy is null ? null : SetupRestore.Bytes(ownCopy);
        var restore =
            own is not null && Restorable(kind, bak) && string.Equals(SetupSaver.Sha256(bak), own.Sha256, StringComparison.OrdinalIgnoreCase) ? bak
            : Restorable(kind, ownBytes) ? ownBytes
            : Restorable(kind, bak) ? bak
            : copies.Where(copy => copy != ownCopy).Select(SetupRestore.Bytes).FirstOrDefault(bytes => Restorable(kind, bytes));
        if (restore is null)
        {
            Clear(store, note);
            return null;
        }

        var (what, plural, _) = Named(kind, path);
        return new CutShortFind(
            path,
            what,
            what + (plural ? " weren't saved whole" : " wasn't saved whole"),
            Detail,
            Button(kind, path),
            new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase) { [path] = restore });
    }

    // P12's button, which names the file it restores, so it never reads as the save bar's Restore of another file: OPL's
    // settings by their place as the page names it ("Restore memory card 1's settings…", "Restore the hard disk's
    // settings…"), a menu by its launcher ("Restore Free HDBoot's menu…"), PS2BBL's buttons as such.
    private static string Button(FileKind kind, string path)
    {
        if (!kind.Opl)
        {
            var named = Named(kind, path).What;
            var place = " " + LauncherConfigs.Place(path);
            return "Restore " + (named.EndsWith(place, StringComparison.Ordinal) ? named[..^place.Length] : named) + "…";
        }

        return OplFiles.PlaceOf(path) switch
        {
            OplPlace.Card1 => "Restore memory card 1's settings…",
            OplPlace.Card2 => "Restore memory card 2's settings…",
            OplPlace.Stick => "Restore the USB stick's settings…",
            _ => "Restore the hard disk's settings…",
        };
    }

    // What a file is: OPL's settings, a launcher's menu or PS2BBL's buttons, by its name and CONSOLE_INFO's launchers.
    private static FileKind Kind(BayConsoleInfo info, string path)
    {
        var name = LauncherConfigs.FileName(path);
        if (OplFiles.IsOplsFile(path))
        {
            return new FileKind(Opl: true, null);
        }

        var launcher = info.Launchers.FirstOrDefault(each => string.Equals(each.ConfigPath, path, StringComparison.OrdinalIgnoreCase)) is { } known
            ? LauncherConfigs.LauncherName(known.Kind, path)
            : name.ToUpperInvariant() switch
            {
                "FREEHDB.CNF" or "FREEMCB.CNF" or "OSDMENU.CNF" => LauncherConfigs.LauncherName("fmcb", path),
                "FUNTUNA.CNF" => "FunTuna",
                "CONFIG.INI" or "PS2BBL.INI" => "PS2BBL",
                _ => null,
            };
        return new FileKind(Opl: false, launcher);
    }

    // True when the file's kind reads every line of it; a file of a kind Loadout doesn't know is judged by its size alone.
    private static bool Readable(FileKind kind, byte[] content)
    {
        if (kind.Opl)
        {
            return OplConfigText.Parse(content) is not null;
        }

        MenuFamily? family = kind.Launcher switch
        {
            "Free HDBoot" => MenuFamily.FreeHdBoot,
            "FreeMcBoot" => MenuFamily.FreeMcBoot,
            "FunTuna" => MenuFamily.FunTuna,
            "OSDMenu" or "HOSDMenu" => MenuFamily.OsdMenu,
            _ => null,
        };
        return family is { } rules ? MenuFile.Parse(rules, content).Strict
            : kind.Launcher == "PS2BBL" ? Ps2bblFile.Parse(content).Strict
            : true;
    }

    // True for bytes a restore can put back: some, all of which the file's kind reads.
    private static bool Restorable(FileKind kind, [NotNullWhen(true)] byte[]? content) => content is { Length: > 0 } && Readable(kind, content);

    // The file in words, as P12 names it, whether it speaks in the plural, and whether it is a menu.
    private static (string What, bool Plural, bool Menu) Named(FileKind kind, string path)
    {
        var place = " " + LauncherConfigs.Place(path);
        return kind.Opl ? ("OPL's settings" + place, true, false)
            : kind.Launcher == "PS2BBL" ? ("PS2BBL's buttons" + place, true, true)
            : kind.Launcher is { } launcher ? (launcher + "'s menu" + place, false, true)
            : (LauncherConfigs.FileName(path) + place, false, true);
    }

    // Clears a note; one that stays is looked at again at the next Connect.
    private static void Clear(SetupCopyStore store, PendingWrite note)
    {
        try
        {
            store.Clear(note.Host, note.Ps2Path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Left for the next Connect.
        }
    }

    private sealed record FileKind(bool Opl, string? Launcher);
}
