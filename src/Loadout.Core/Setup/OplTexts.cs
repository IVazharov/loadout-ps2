using System.Globalization;
using Loadout.Apps;
using Loadout.Cards;

namespace Loadout.Setup;

/// <summary>
/// The words of PS2 Setup's OPL tab around a save: the question Save asks (Appendix B's "Save OPL's settings?") and the
/// statuses O5 and O11 to O18 of the spec's Appendix A, each a headline and a detail. The SMB password and any other
/// password in OPL's files never reach them: a password change reads "Password: changed".
/// </summary>
public static class OplTexts
{
    private const string OnlyBelow = "Only the settings below change; the rest stay as they are.";

    private const string OldKept = "The old file is kept on the PS2 and on this PC.";

    private const string OldFilesKept = "The old files are kept on the PS2 and on this PC.";

    private const string NextStart = "OPL uses the new settings the next time it starts.";

    private const string OnlyWay = "OPL's Apps tab is the only way to start Loadout Bay on this PS2, and it depends on this file: add Loadout Bay to a start-up menu first, and it starts whatever happens to this card.";

    private const string StayOn = " in the PS2, and the PS2 on, until Loadout says it's done.";

    private const string NothingChanged = "Nothing changed.";

    // A save that Cancel stopped while it waited for Loadout Bay: nothing was sent, and the tab keeps its changes.
    internal const string KeptOnCancel = "Nothing changed, and your changes are kept.";

    private const string PutBack = "Nothing changed. Put it back and choose Save again.";

    /// <summary>
    /// After "Memory card 1 isn't offered:", a memory card with a FreeMcBoot multi-install (O10's place, task 19): "FreeMcBoot is
    /// set up on it for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's
    /// saves can be changed on the Memory cards tab."
    /// </summary>
    public const string MultiInstallNotOffered = "FreeMcBoot is set up on it" + MultiInstallThere;

    // What Loadout leaves as it is on a memory card with a FreeMcBoot multi-install, and what it changes there.
    private const string MultiInstallThere =
        " for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. " + CardTexts.MultiInstallSavesThere;

    /// <summary>
    /// O10, the tab's settings file on a memory card with a FreeMcBoot multi-install (task 19): "FreeMcBoot is set up on memory
    /// card 1 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves
    /// can be changed on the Memory cards tab." <paramref name="card"/> is the card in a sentence, "memory card 1".
    /// </summary>
    public static string MultiInstallCard(string card) => "FreeMcBoot is set up on " + card + MultiInstallThere;

    /// <summary>The link that ends O2's note while two places or more are offered for a new settings file (P5).</summary>
    public const string PlaceLink = "Choose another place…";

    /// <summary>The title of the question the link opens.</summary>
    public const string PlaceTitle = "Where should OPL's settings go?";

    /// <summary>
    /// The question's body: the picker's places then say each when OPL reads it (<see cref="OplPlaceOffer.Line"/>), and
    /// the note under them the places not offered (<see cref="OplPlaces.NotOffered"/>).
    /// </summary>
    public const string PlaceBody = "OPL has no settings file yet. Choose where Save makes it.";

    /// <summary>The picker's label.</summary>
    public const string PlacePicker = "Place";

    /// <summary>The question's Confirm.</summary>
    public const string PlaceConfirm = "_Choose";

    private const string Arrow = " → ";

    private const string RestoreButton = "Restore previous settings…";

    /// <summary>Save's risk line, which the Restore dialog shows apart for a version that turns a start mode Off.</summary>
    public const string OffRisk = "A start mode turned off hides its games or apps in OPL until you turn it on again.";

    // The most change lines a status names before "and 2 more".
    private const int MostLines = 3;

    /// <summary>The page's line when Restore previous settings… finds no version to go back to: nothing on the PS2 or on this PC.</summary>
    public static (string Headline, string Detail) NoVersions { get; } =
        ("No previous settings to restore", "Loadout found no earlier version of OPL's settings on the PS2 or on this PC.");

    /// <summary>
    /// Warn, a Save confirmed while the page read the PS2 again (or was reading it): nothing was written, and the changes
    /// stay over the new read.
    /// </summary>
    public static (string Headline, string Detail) NotSavedMeanwhile { get; } =
        ("Nothing was saved", "Loadout read the PS2's setup again while it asked, and kept your changes. Check them and choose Save again.");

    /// <summary>Warn, a version chosen while the page read the PS2 again (or was reading it): nothing was written.</summary>
    public static (string Headline, string Detail) NotRestoredMeanwhile { get; } =
        ("Nothing was restored", "Loadout read the PS2's setup again while you chose. Choose " + RestoreButton + " again.");

    /// <summary>
    /// O12, Ok: the save is done (<paramref name="result"/>): "OPL's settings are saved" / "OPL uses them the next time it
    /// starts.", then what it made first (<see cref="SaveResult.Prepared"/>: "A new OPL folder with OPL's icon is on memory
    /// card 1.", "OPL's icon was added to memory card 1's OPL folder."), then "The old file is kept on the PS2 and on this
    /// PC.", "The old files are kept…" when it replaced two, and no such sentence when it only made new files, as the save
    /// found them when it wrote (<see cref="SaveResult.Replaced"/>, as O18 counts).
    /// </summary>
    public static (string Headline, string Detail) Saved(SaveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        const string Uses = "OPL uses them the next time it starts.";
        return ("OPL's settings are saved", Sentences(Uses, Made(result), result.Replaced.Count switch
        {
            0 => null,
            1 => OldKept,
            _ => OldFilesKept,
        }));
    }

    /// <summary>
    /// What a save or a restore made before its files (<see cref="SaveResult.Prepared"/>), once it is done: "A new OPL
    /// folder with OPL's icon is on memory card 1." for a memory card's OPL folder it made, "OPL's icon was added to memory
    /// card 1's OPL folder." for icon files it added to one there; null for nothing.
    /// </summary>
    internal static string? Made(SaveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var folder = result.Prepared.FirstOrDefault(path => !IsIcon(path) && IsCard(path + "/"));
        var icons = result.Prepared.Where(IsIcon).ToList();
        if (folder is not null)
        {
            return "A new OPL folder" + (icons.Count == 2 ? " with OPL's icon" : string.Empty) + " is on " + CardName(folder) + ".";
        }

        return icons.Count > 0 ? "OPL's icon was added to " + CardName(icons[0]) + "'s OPL folder." : null;
    }

    private static bool IsIcon(string path) => SetupSaver.NameOf(path) is "icon.sys" or "opl.icn";

    // Sentences, those that are null left out.
    private static string Sentences(params string?[] sentences) => string.Join(" ", sentences.OfType<string>());

    /// <summary>
    /// The headline of a Warn after a read that dropped the tab's changes (<see cref="Dropped"/>) and brought no news of
    /// its own.
    /// </summary>
    public const string DroppedHeadline = "Your changes to OPL's settings were dropped";

    /// <summary>
    /// What the status says once when a new read dropped <paramref name="before"/>'s changes, made for another settings
    /// file than <paramref name="after"/>'s, the form that read gave (<see cref="OplForm.Rebase"/>): "Your changes were for
    /// conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were
    /// dropped: Network games (ETH Start Mode): Off → Auto.", naming the changes dropped as Save's question does, a few
    /// and "and 2 more"; "OPL now has no settings file" when none is there; for a place chosen for a new file that the
    /// read no longer offers, "Your changes were for a new conf_opl.cfg on memory card 2, so they were dropped: …" and why
    /// ("Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL folder."); null when there were no changes (an address
    /// box left half empty counts, and then no change is named), or the file is the same (<see cref="OplForm.SameFile"/>).
    /// </summary>
    public static string? Dropped(OplForm before, OplForm after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (!before.CanUndo || before.SameFile(after.Choice) || (before.Choice.Path ?? before.Choice.NewPath) is not { } was)
        {
            return null;
        }

        var lines = PlaceLine(before).Select(Inline)
            .Concat(before.SettingsChanges.Select(change => Inline(Line(before, change.Key, before.Read, before.Now, null))))
            .Concat(before.NetworkChanges.Select(change => Inline(NetLine(change.Key, before.ReadNet, before.NowNet))))
            .ToList();
        var list = lines.Count > 0 ? ": " + Few(lines) + "." : ".";

        // A place chosen for a new file that the read no longer offers, while OPL still has no file: why it went.
        if (after.Choice.Path is null && before.NewPlace is { } place)
        {
            return "Your changes were for a new " + OplFiles.Named(OplFiles.SettingsName, was) + ", so they were dropped" + list
                + (after.Places.WhyNot.TryGetValue(place, out var whyNot) ? " " + whyNot : string.Empty);
        }

        var now = after.Choice.Path is { } read ? "OPL now reads " + OplFiles.Named(OplFiles.SettingsName, read) : "OPL now has no settings file";
        return "Your changes were for " + OplFiles.Named(OplFiles.SettingsName, was) + ". " + now + ", so they were dropped" + list;
    }

    /// <summary>
    /// The settings that changed on the PS2 between the read <paramref name="before"/> was made on and the one
    /// <paramref name="after"/> was (<see cref="OplForm.Rebase"/>, the same file), as Save's question names them,
    /// "Network games (ETH Start Mode): Auto → Manual", a few and "and 2 more"; empty when none the tab shows did.
    /// </summary>
    public static string ChangedThere(OplForm before, OplForm after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var lines = OplSettings.Changes(before.Read, after.Read, before.Builds.Numbering)
            .Where(change => change.Key != OplSettings.BdmHddKey || before.Builds.KnowsBdmHdd)
            .Select(change => Inline(Line(before, change.Key, before.Read, after.Read, null)))
            .Concat(OplSettings.NetChanges(before.ReadNet, after.ReadNet).Select(change => Inline(NetLine(change.Key, before.ReadNet, after.ReadNet))))
            .ToList();
        return lines.Count > 0 ? Few(lines) : string.Empty;
    }

    /// <summary>
    /// O14, Warn: the file changed on the PS2 since the read; Loadout read it again and kept the changes
    /// (<see cref="OplForm.Rebase"/>). <see cref="NotSaved"/> names what changed there before these words.
    /// </summary>
    public static (string Headline, string Detail) ChangedOnPs2 { get; } =
        ("OPL's settings changed on the PS2", "Loadout read them again and kept your changes. Check them and choose Save again.");

    /// <summary>O17, Error: the connection was lost while Loadout Bay was saving.</summary>
    public static (string Headline, string Detail) ConnectionLost { get; } =
        ("OPL's settings may not be saved whole", "The connection was lost while Loadout Bay was saving them. Connect again checks them and offers to restore the previous ones if needed.");

    /// <summary>
    /// O18, Ok: a version is restored (<paramref name="result"/>): "OPL's previous settings are restored" / with the
    /// version chosen (<paramref name="version"/>), "conf_opl.cfg on memory card 1 is back to how it was on 28 Nov 2026 at
    /// 10:12 (the copy on this PC).", then "OPL uses them the next time it starts." ("it" for one file), what it made first (<see
    /// cref="Made"/>), and "The ones they replaced are kept, on the PS2 and on this PC." ("The one it replaced is kept, …" for one
    /// file, "The one they replaced is kept, …" for one of two) only when the restore replaced a file
    /// (<see cref="SaveResult.Replaced"/>); one that only made files says nothing of kept ones, as O12.
    /// </summary>
    public static (string Headline, string Detail) Restored(SaveResult result, RestoreVersion? version = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        // One file restored is "it", one replaced "the one" (F34).
        var one = result.Written.Count == 1;
        return ("OPL's previous settings are restored", Sentences(
            version is null ? null : Back(version),
            one ? "OPL uses it the next time it starts." : "OPL uses them the next time it starts.",
            Made(result),
            result.Replaced.Count switch
            {
                0 => null,
                1 => one ? "The one it replaced is kept, on the PS2 and on this PC." : "The one they replaced is kept, on the PS2 and on this PC.",
                _ => "The ones they replaced are kept, on the PS2 and on this PC.",
            }));
    }

    /// <summary>
    /// The sentence that names the version a restore brought back: "conf_opl.cfg on memory card 1 is back to how it was on
    /// 28 Nov 2026 at 10:12 (the copy on this PC).", "… before the change of 28 Nov 2026 at 10:12 (the copy on the PS2)."
    /// for the backup on the PS2, "… before your last change (the copy on the PS2)." for one with no date; for one of two
    /// versions in the same minute, the side its label says (<see cref="RestoreVersion.Side"/>): "… just after the change of
    /// 28 Nov 2026 at 20:23 (the copy on the PS2).", "… just before the change of 28 Nov 2026 at 20:23 (the copy on this PC).".
    /// </summary>
    public static string Back(RestoreVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var paths = version.Files.Keys.ToList();
        var names = paths.Select(LauncherConfigs.FileName).Distinct(StringComparer.Ordinal).ToList();
        var places = paths.Select(LauncherConfigs.Place).Distinct(StringComparer.Ordinal).ToList();
        var files = places.Count == 1
            ? string.Join(" and ", names) + " " + places[0]
            : string.Join(" and ", paths.Select(path => LauncherConfigs.FileName(path) + " " + LauncherConfigs.Place(path)));
        var copy = version.OnPs2 ? " (the copy on the PS2)." : " (the copy on this PC).";
        var how = (version.Side, version.OnPs2, version.When) switch
        {
            (RestoreSide.JustAfter, _, { } saved) => "just after the change of " + SetupRestore.At(saved) + copy,
            (RestoreSide.JustBefore, _, { } saved) => "just before the change of " + SetupRestore.At(saved) + copy,
            (_, false, { } saved) => "on " + SetupRestore.At(saved) + copy,
            (_, true, { } saved) => "before the change of " + SetupRestore.At(saved) + copy,
            _ => "before your last change (the copy on the PS2).",
        };
        return files + (paths.Count > 1 ? " are" : " is") + " back to how it was " + how;
    }

    /// <summary>
    /// O5, the tab's card with no OPL on the PS2 and no settings file, and its button: with OPL's partition, "No OPL on the
    /// PS2" / "Install OPL on the Apps page, then set it up here." [Go to Apps]; without one, where Loadout can't install
    /// OPL, no button and how to go on.
    /// </summary>
    public static (string Headline, string Detail, string? Button) NoOpl(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.HasOplPartition
            ? ("No OPL on the PS2", "Install OPL on the Apps page, then set it up here.", "Go to Apps")
            : ("No OPL on the PS2",
                "Loadout installs OPL only into OPL's partition on a hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition. If you start OPL from a memory card or a USB stick, put it in the PS2 and choose Connect again.",
                null);
    }

    /// <summary>
    /// The question Save asks before <paramref name="form"/>'s files are written: one item per change, grouped under
    /// "In conf_opl.cfg:" and "In conf_network.cfg:" when it writes both, the body by where the files go, naming each file
    /// it writes (the card sentence for a memory card; settled open item 4's line when OPL's Apps tab, through this file
    /// on a memory card, is the only way to start Loadout Bay, <see cref="BayWays.OnlyOplApps"/>), a Warn with Cancel the
    /// default when BDM, HDD (APA) or Applications Start Mode goes Off, with its risk in one line. A start mode's item
    /// names it in plain words with OPL's own name ("USB games (BDM Start Mode): Off → Auto"); an Off that takes away a
    /// way to start Loadout Bay names the way that remains. <paramref name="gamesOnHardDisk"/> is the count of the hard
    /// disk's games when Installed Games has it this session, else null.
    /// </summary>
    /// <exception cref="InvalidOperationException">The form has nothing to save.</exception>
    public static SetupQuestion Save(OplForm form, SetupSnapshot snapshot, int? gamesOnHardDisk)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(snapshot);
        var files = form.Files();
        var choice = form.Choice;
        if (files.Count == 0 || (choice.Path ?? choice.NewPath) is not { } settingsPath)
        {
            throw new InvalidOperationException("OPL's settings have no change to save.");
        }

        var network = choice.NetworkPath is { } networkPath && files.ContainsKey(networkPath) ? networkPath : null;
        var networkLine = network is null ? null
            : choice.NetworkIsNew ? OplFiles.NetworkName + " is made beside it for the network settings."
            : choice.NetworkElsewhere ? "The network settings change in " + OplFiles.NetworkName + " " + LauncherConfigs.Place(network) + ", where OPL reads them."
            : null;
        var beside = network is not null && networkLine is null;
        var settingsWritten = files.ContainsKey(settingsPath);
        var sentences = new List<string?>();
        if (choice.Path is { } readPath)
        {
            // conf_network.cfg beside conf_opl.cfg is named as where the network settings are, never as OPL's settings file.
            var place = " " + LauncherConfigs.Place(readPath);
            var reads = !beside ? "OPL reads them from " + choice.Row + "."
                : settingsWritten ? "OPL reads them from " + OplFiles.SettingsName + ", and its network settings from " + OplFiles.NetworkName + "," + place + "."
                : "OPL reads its network settings from " + OplFiles.NetworkName + place + ".";
            sentences.AddRange(
            [
                reads,
                networkLine,
                OnlyBelow,
                Replaced(form) switch
                {
                    0 => null,
                    1 => OldKept,
                    _ => OldFilesKept,
                },
                NextStart,
            ]);
        }
        else
        {
            var place = OplFiles.PlaceOf(settingsPath);
            var makes = place switch
            {
                OplPlace.HardDisk or OplPlace.Stick => "Loadout makes " + OplFiles.Named(OplFiles.SettingsName, settingsPath) + OplFiles.ReadsWhen(snapshot, settingsPath, choice.Chosen),
                OplPlace.Card2 when choice.Chosen => "Loadout makes " + OplFiles.SettingsName
                    + (choice.NewFolder ? " in an OPL folder on memory card 2, with OPL's icon," : " in the OPL folder on memory card 2,")
                    + " which OPL reads first while memory card 1 has no OPL folder.",
                _ when choice.NewFolder => "Loadout makes " + OplFiles.SettingsName + " in an OPL folder " + LauncherConfigs.Place(settingsPath) + ", with OPL's icon, where OPL looks first.",
                _ => "Loadout makes " + OplFiles.SettingsName + " in the OPL folder " + LauncherConfigs.Place(settingsPath) + ", where OPL looks first.",
            };
            sentences.AddRange(
            [
                "OPL has no settings file yet.",
                makes,
                networkLine,
                "Every setting not shown here keeps OPL's own default.",
                place switch
                {
                    OplPlace.HardDisk => NextStart,
                    OplPlace.Stick => "The settings are there while this USB stick is in the PS2.",
                    _ => null,
                },
            ]);
        }

        if (files.Keys.FirstOrDefault(IsCard) is { } card)
        {
            sentences.Add("Loadout Bay writes " + CardName(card) + ". Leave the card" + StayOn);
        }

        if (choice.Path is { } path && files.ContainsKey(path) && IsCard(path) && BayWays.OnlyOplApps(snapshot))
        {
            sentences.Add(OnlyWay);
        }

        var warn = form.SettingsChanges.Any(change =>
            change.Key is OplSettings.BdmKey or OplSettings.HddKey or OplSettings.AppsKey
            && change.Value == ((int)OplStartMode.Off).ToString(CultureInfo.InvariantCulture));
        if (warn)
        {
            sentences.Add(OffRisk);
        }

        // An Off that takes away a way to start Loadout Bay (it is in OPL's Apps) says which way remains.
        var remaining = form.BayInApps ? BayWays.Remaining(snapshot, files) : [];
        var settingsItems = form.SettingsChanges.Select(change => Line(form, change.Key, form.Read, form.Now, (gamesOnHardDisk, remaining))).ToList();
        var networkItems = network is null ? [] : form.NetworkChanges.Select(change => NetLine(change.Key, form.ReadNet, form.NowNet)).ToList();
        List<string> items = settingsItems.Count > 0 && networkItems.Count > 0
            ? [.. PlaceLine(form), "In " + OplFiles.SettingsName + ":", .. settingsItems, "In " + OplFiles.NetworkName + ":", .. networkItems]
            : [.. PlaceLine(form), .. settingsItems, .. networkItems];
        return new SetupQuestion("Save OPL's settings?", string.Join(" ", sentences.OfType<string>()), items, "_Save", "Cancel", warn, warn);
    }

    /// <summary>
    /// O11, Busy: "Saving OPL's settings" / "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on,
    /// until Loadout says it's done.", naming each file the save writes by its place, and the USB stick for one there.
    /// </summary>
    public static (string Headline, string Detail) Saving(OplForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var paths = form.Files().Keys.ToList();
        if (paths.Count == 0 && (form.Choice.Path ?? form.Choice.NewPath) is { } settings)
        {
            paths.Add(settings);
        }

        return ("Saving OPL's settings", To(paths));
    }

    /// <summary>
    /// Busy while Restore previous settings… writes a version back, as O11 says a save's: "Restoring OPL's previous
    /// settings" / "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's
    /// done.", naming <paramref name="paths"/>, the version's files, by their place.
    /// </summary>
    public static (string Headline, string Detail) Restoring(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return ("Restoring OPL's previous settings", To([.. paths]));
    }

    /// <summary>
    /// The status when a save of <paramref name="form"/>'s files stopped (<paramref name="result"/>): O13 by the place of
    /// the file it is about, O14, O15 with the room the files not saved need there (<see cref="Room"/>), O16
    /// for the guard's reason, the save's own refusal on the PS2 as it is now (<see cref="SetupSaver.NoWayLeft"/>) as
    /// itself, O17, the copy on this PC not kept, another failure with its message, or a Cancel while it waited for
    /// Loadout Bay's turn ("Cancelled while waiting for Loadout Bay. Nothing changed, and your changes are kept."; a
    /// restore's, "… Nothing changed."). When a file was saved before it
    /// stopped (<see cref="SaveResult.Written"/>), "Nothing changed." gives way to "Only conf_opl.cfg on memory card 1 is
    /// saved."; when only a folder or OPL's icon was made (<see cref="SaveResult.Prepared"/>), it says that ("Only OPL's
    /// icon is added on memory card 1."). O15's room counts the files not saved there and what OPL's icon and its folder
    /// still need (<see cref="OplFiles.IconRoom"/>). <paramref name="after"/> is the form for the read after it, when there
    /// was one (<see cref="OplForm.Rebase"/>): when it dropped the changes (<see cref="Dropped"/>), O13 and O14 no longer
    /// ask to save again ("Nothing changed.", "Loadout read them again."), and the dropped words follow; else O14 names
    /// what changed on the PS2 since the read ("Changed there: Network games (ETH Start Mode): Auto → Manual.", or that
    /// only settings the page doesn't show did), and for changes kept while the file's memory card was out
    /// (<see cref="OplForm.Away"/>) says Loadout read the card again, not that the settings changed.
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is <see cref="SaveOutcome.Saved"/>.</exception>
    public static (string Headline, string Detail) NotSaved(SaveResult result, OplForm form, OplForm? after = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(form);
        var files = form.Files();
        var dropped = after is null ? null : Dropped(form, after);
        var (headline, detail) = Stopped(result, restore: false, dropped is not null, place => Room(result, files, form.Snapshot, place), form.Snapshot);
        if (result.Outcome == SaveOutcome.ChangedOnPs2 && dropped is null)
        {
            var there = after is null ? null : ChangedThere(form, after);
            (headline, detail) = form.Away is { } away
                ? ("Loadout read " + Device(away) + " again",
                    Capital(Device(away)) + (away == OplPlace.HardDisk ? " can be reached again" : " is back") + ", and your changes are kept."
                    + (there is { Length: > 0 } ? " Changed there since Loadout read it: " + there + "." : string.Empty)
                    + " Check them and choose Save again.")
                : (headline, there switch
                {
                    null => detail,
                    "" => "Only settings this page doesn't show changed there. " + detail,
                    _ => "Changed there: " + there + ". " + detail,
                });
        }

        return (headline, Then(detail, dropped));
    }

    // A device as a sentence names it: "memory card 1", "the USB stick", "the hard disk".
    private static string Device(OplPlace place) => place switch
    {
        OplPlace.Card1 => "memory card 1",
        OplPlace.Card2 => "memory card 2",
        OplPlace.Stick => "the USB stick",
        _ => "the hard disk",
    };

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // The change a place chosen for a new file makes, as Save's question names it first: "Settings file: on memory card
    // 2"; none for Loadout's own place.
    private static IEnumerable<string> PlaceLine(OplForm form) =>
        form.NewPlace is not null && form.Choice.NewPath is { } path ? ["Settings file: " + OplFiles.Where(path)] : [];

    // A change line as a status names it after its own colon, without one of its own: "Network games (ETH Start Mode)
    // Auto → Manual", "Password changed".
    private static string Inline(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        return colon < 0 ? line : line[..colon] + " " + line[(colon + 2)..];
    }

    /// <summary>
    /// The warning note of a restore version (<paramref name="version"/>) whose conf_opl.cfg turns USB games, Hard disk
    /// games or Apps Off against the file <paramref name="form"/> read, as Save warns of them: "This version turns USB
    /// games (BDM Start Mode) off."; empty when it turns none off, or has no conf_opl.cfg to put back.
    /// </summary>
    public static string RestoreOff(OplForm form, RestoreVersion version)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(version);
        var content = (form.Choice.Path ?? form.Choice.NewPath) is { } path
            ? version.Files.FirstOrDefault(file => string.Equals(file.Key, path, StringComparison.OrdinalIgnoreCase)).Value
            : null;
        if (content is null || OplConfigText.Parse(content) is not { } text)
        {
            return string.Empty;
        }

        var then = OplSettings.Read(text, form.Builds.Numbering);
        var off = new (string Row, OplStartMode Now, OplStartMode Then)[]
            {
                (nameof(OplForm.Bdm), form.Read.Bdm, then.Bdm),
                (nameof(OplForm.Hdd), form.Read.Hdd, then.Hdd),
                (nameof(OplForm.Apps), form.Read.Apps, then.Apps),
            }
            .Where(mode => mode.Now != OplStartMode.Off && mode.Then == OplStartMode.Off)
            .Select(mode => form.Named(mode.Row))
            .ToList();
        return off.Count == 0 ? string.Empty : "This version turns " + And(off) + " off.";
    }

    // A few change lines, and how many more: "A; B; C and 2 more".
    private static string Few(List<string> lines) =>
        lines.Count <= MostLines ? string.Join("; ", lines)
        : string.Join("; ", lines.Take(MostLines)) + " and " + (lines.Count - MostLines).ToString(CultureInfo.InvariantCulture) + " more";

    /// <summary>
    /// The status when Restore previous settings… didn't bring <paramref name="files"/>, the chosen version's, back
    /// (<paramref name="result"/>), as <see cref="NotSaved"/> words a save's, for a restore: "Choose Restore previous
    /// settings… again", "Nothing was restored", "Only conf_opl.cfg on memory card 1 is restored."; O15's room counts OPL's
    /// icon and its folder too, as <paramref name="snapshot"/> (the read restored over) has them, when given. The words of
    /// changes the read after it dropped (<paramref name="dropped"/>) follow.
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is <see cref="SaveOutcome.Saved"/>.</exception>
    public static (string Headline, string Detail) NotRestored(
        SaveResult result, IReadOnlyDictionary<string, byte[]?> files, SetupSnapshot? snapshot = null, string? dropped = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(files);
        var (headline, detail) = Stopped(result, restore: true, dropped: false, place => Room(result, files, snapshot, place), snapshot);
        return (headline, Then(detail, dropped));
    }

    /// <summary>
    /// A stop's detail once something was made or written before its files (<see cref="SaveResult.Prepared"/>) and none
    /// of them was: "Nothing changed." gives way to "Only OPL's icon is added on memory card 1.", "Only part of OPL's icon
    /// is added on memory card 1." (one of its two files, as when the card filled after the check before the save), "Only
    /// the rest of OPL's icon is added on memory card 1." (one file, the other one there already as
    /// <paramref name="snapshot"/> lists the folder, so the icon is whole now), "Only an OPL folder is made on memory card
    /// 1." or "Only an OPL folder with OPL's icon is made on memory card 1."; as it was otherwise. Without
    /// <paramref name="snapshot"/>, one file is part of the icon.
    /// </summary>
    internal static string WithPrepared(SaveResult result, string detail, SetupSnapshot? snapshot = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(detail);
        if (result.Written.Count > 0 || result.Prepared.Count == 0)
        {
            return detail;
        }

        var place = LauncherConfigs.Place(result.Prepared[0]);
        var folder = result.Prepared.FirstOrDefault(path => !IsIcon(path));
        var icons = result.Prepared.Where(IsIcon).ToList();
        var made = folder is null
            ? (icons.Count == 2 ? "Only OPL's icon is added " : OtherIconThere(snapshot, icons[0]) ? "Only the rest of OPL's icon is added " : "Only part of OPL's icon is added ") + place + "."
            : (SetupSaver.NameOf(folder).Equals("OPL", StringComparison.OrdinalIgnoreCase) ? "Only an OPL folder" : "Only a folder")
                + (icons.Count == 2 ? " with OPL's icon" : string.Empty) + " is made " + place + ".";
        return detail.Replace(NothingChanged, made, StringComparison.Ordinal);
    }

    // True when the folder of icon, one of OPL's two icon files written, held the other one as snapshot listed it.
    private static bool OtherIconThere(SetupSnapshot? snapshot, string icon)
    {
        var other = SetupSaver.NameOf(icon).Equals("icon.sys", StringComparison.OrdinalIgnoreCase) ? "opl.icn" : "icon.sys";
        return snapshot is not null
            && snapshot.Listings.TryGetValue(SetupSaver.FolderOf(icon), out var listed)
            && listed?.Any(entry => !entry.IsFolder && string.Equals(entry.Name, other, StringComparison.Ordinal)) == true;
    }

    // A detail and, after it, the words of changes a read dropped; as it was without.
    private static string Then(string detail, string? dropped) =>
        dropped is null ? detail : detail.Length == 0 ? dropped : detail + " " + dropped;

    // The room a stop still needs on place: what the check before the save counted, when it refused the save there
    // (SaveResult.RoomNeeded); else the files not written there, and for each memory card's OPL folder none of them went
    // into yet, what OPL's icon and the folder still take (OplFiles.IconRoom), as snapshot read them.
    private static long Room(SaveResult result, IReadOnlyDictionary<string, byte[]?> files, SetupSnapshot? snapshot, OplPlace place)
    {
        if (result.RoomNeeded is { } counted && result.Path is { } at && OplFiles.PlaceOf(at) == place)
        {
            return counted;
        }

        bool Written(string path) => result.Written.Contains(path, StringComparer.OrdinalIgnoreCase);
        var pending = files.Where(file => file.Value is not null && OplFiles.PlaceOf(file.Key) == place && !Written(file.Key)).ToList();
        var room = pending.Sum(file => OplFiles.Clusters(file.Value!.Length));
        return snapshot is null ? room : room + pending
            .Select(file => file.Key)
            .DistinctBy(SetupSaver.FolderOf, StringComparer.OrdinalIgnoreCase)
            .Where(path => !result.Written.Any(written => string.Equals(SetupSaver.FolderOf(written), SetupSaver.FolderOf(path), StringComparison.OrdinalIgnoreCase)))
            .Sum(path => OplFiles.IconRoom(snapshot, path, result.Prepared));
    }

    /// <summary>The status when the versions Restore previous settings… offers couldn't be read: Error, with the failure's message.</summary>
    public static (string Headline, string Detail) VersionsFailed(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ("Loadout couldn't read OPL's previous settings", message.Trim());
    }

    /// <summary>O13, Warn: the memory card (or the USB stick) a save goes to isn't in the PS2 any more.</summary>
    public static (string Headline, string Detail) CardOut(OplPlace place) => place switch
    {
        OplPlace.Card1 => ("Memory card 1 isn't in the PS2", PutBack),
        OplPlace.Card2 => ("Memory card 2 isn't in the PS2", PutBack),
        OplPlace.Stick => ("The USB stick isn't in the PS2", PutBack),
        _ => ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Save again."),
    };

    /// <summary>
    /// O15, Error: no room for the save on <paramref name="place"/>, which needs <paramref name="bytes"/> there
    /// (<see cref="Room"/>, through <see cref="NotSaved"/> and <see cref="NotRestored"/>), in whole KB, all they need, never as
    /// if it were the shortfall (the UX review's UX-029): "OPL's settings need 23 KB on memory card 1. Free some room —
    /// delete a save you don't need in the PS2's memory card browser — then choose Save again. Nothing changed."; on the
    /// USB stick or the hard disk "Free some room there, then …"; for a restore, <paramref name="again"/> names its button.
    /// </summary>
    public static (string Headline, string Detail) NoRoom(OplPlace place, long bytes, string again = "Save")
    {
        ArgumentNullException.ThrowIfNull(again);
        var kilobytes = Math.Max(1, (bytes + 1023) / 1024);
        var where = "on " + Device(place);
        var free = place is OplPlace.Card1 or OplPlace.Card2
            ? "Free some room — delete a save you don't need in the PS2's memory card browser — then choose " + again + " again."
            : "Free some room there, then choose " + again + " again.";
        return ("There isn't room " + where, "OPL's settings need " + kilobytes.ToString(CultureInfo.InvariantCulture) + " KB " + where + ". " + free + " " + NothingChanged);
    }

    /// <summary>O16, Error: Loadout Bay's guard refused the write, for <paramref name="reason"/>, which keeps its own last period.</summary>
    public static (string Headline, string Detail) Refused(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var text = reason.Trim();
        var detail = text.Length == 0 ? NothingChanged
            : text + (text[^1] is '.' or '!' or '?' ? " " : ". ") + NothingChanged;
        return ("Loadout Bay keeps this file as it is", detail);
    }

    // "To conf_opl.cfg on memory card 1.", each file by its place, and the card or the USB stick to leave in.
    private static string To(List<string> paths)
    {
        if (paths.Count == 0)
        {
            return string.Empty;
        }

        var to = string.Join(" and ", paths.GroupBy(OplFiles.Where, StringComparer.Ordinal)
            .Select(place => string.Join(" and ", place.Select(LauncherConfigs.FileName)) + " " + place.Key));
        var card = paths.Exists(IsCard);
        var stick = paths.Exists(path => OplFiles.PlaceOf(path) == OplPlace.Stick);
        var leave = card && stick ? "the card and the USB stick" : card ? "the card" : stick ? "the USB stick" : null;
        return "To " + to + "." + (leave is null ? string.Empty : " Leave " + leave + StayOn);
    }

    // Why a save or a restore stopped, by its outcome; roomOn gives the room the files not written need on a place. With
    // dropped, the changes are gone, so neither O13 nor O14 asks to save them again.
    private static (string Headline, string Detail) Stopped(SaveResult result, bool restore, bool dropped, Func<OplPlace, long> roomOn, SetupSnapshot? snapshot)
    {
        var not = restore ? "OPL's settings weren't restored" : "OPL's settings weren't saved";
        var place = result.Path is { } path ? OplFiles.PlaceOf(path) : OplPlace.HardDisk;
        (string Headline, string Detail) status = result.Outcome switch
        {
            SaveOutcome.PlaceGone when restore => (CardOut(place).Headline,
                (place == OplPlace.HardDisk ? "Nothing changed. Connect again, then choose " : "Nothing changed. Put it back and choose ") + RestoreButton + " again."),
            SaveOutcome.PlaceGone when dropped => (CardOut(place).Headline, NothingChanged),
            SaveOutcome.PlaceGone => CardOut(place),
            SaveOutcome.NoRoom => NoRoom(place, roomOn(place), restore ? RestoreButton : "Save"),
            SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.NoWayLeft, StringComparison.Ordinal) => (not, SetupSaver.NoWayLeft + " " + NothingChanged),
            SaveOutcome.Refused => Refused(result.Detail),
            SaveOutcome.ConnectionLost when restore => ("OPL's settings may not be restored whole", "The connection was lost while Loadout Bay was restoring them. Connect again checks them."),
            SaveOutcome.ConnectionLost => ConnectionLost,
            SaveOutcome.ChangedOnPs2 when restore => ChangedOnPs2 with { Detail = "Loadout read them again. Nothing was restored." },
            SaveOutcome.ChangedOnPs2 when dropped => ChangedOnPs2 with { Detail = "Loadout read them again." },
            SaveOutcome.ChangedOnPs2 => ChangedOnPs2,
            SaveOutcome.CopyFailed => SetupTexts.CopyFailed(result.Detail),
            SaveOutcome.Failed => (not, result.Detail.Trim()),
            SaveOutcome.Cancelled when restore => (not, Loadout.Bay.BayTurn.Cancelled + " " + NothingChanged),
            SaveOutcome.Cancelled => (not, Loadout.Bay.BayTurn.Cancelled + " " + KeptOnCancel),
            _ => throw new ArgumentException("The settings were " + (restore ? "restored." : "saved."), nameof(result)),
        };
        if (result.Written.Count == 0)
        {
            // A folder or OPL's icon made before the stop: not "Nothing changed." but what is.
            return status with { Detail = WithPrepared(result, status.Detail, snapshot) };
        }

        // A file written before the stop: not "Nothing changed." but which one is.
        var written = result.Written.Select(file => LauncherConfigs.FileName(file) + " " + LauncherConfigs.Place(file)).ToList();
        var only = "Only " + (written.Count == 1 ? written[0] : string.Join(", ", written.Take(written.Count - 1)) + " and " + written[^1])
            + (written.Count == 1 ? " is " : " are ") + (restore ? "restored." : "saved.");
        return status with { Detail = status.Detail.Replace(NothingChanged, only, StringComparison.Ordinal) };
    }

    /// <summary>
    /// A change of conf_opl.cfg's <paramref name="key"/> from <paramref name="was"/> to <paramref name="now"/> in Save's
    /// words, without what Save's question adds about a loss: for the Restore dialog's list (<see cref="RestorePreview"/>).
    /// </summary>
    internal static string ChangeLine(OplForm form, string key, OplValues was, OplValues now) => Line(form, key, was, now, null);

    /// <summary>
    /// A change of conf_network.cfg's <paramref name="key"/> in Save's words, the password only as "Password: changes",
    /// for the Restore dialog's list (<see cref="RestorePreview"/>).
    /// </summary>
    internal static string NetChangeLine(string key, OplNetValues was, OplNetValues now) =>
        key == OplSettings.PasswordKey ? "Password: changes" : NetLine(key, was, now);

    // One change of conf_opl.cfg from was to now: "Apps (Applications Start Mode): Manual → Auto"; with loss (Save's
    // question), what is lost when BDM, HDD (APA) or Applications Start Mode goes Off, the games Installed Games counted,
    // and when Loadout Bay is in OPL's Apps, that it is among them and the ways to start it that remain.
    private static string Line(OplForm form, string key, OplValues was, OplValues now, (int? Games, IReadOnlyList<string> Remaining)? loss)
    {
        var still = loss is { Remaining.Count: > 0 } left ? "; Loadout Bay still starts from " + And(left.Remaining) : string.Empty;
        var lost = loss is not null;
        return key switch
        {
            OplSettings.BdmKey => Mode(form.Named(nameof(OplForm.Bdm)), was.Bdm, now.Bdm, lost ? " · OPL won't list the games on USB drives" : string.Empty),
            OplSettings.ILinkKey => Switch(form.Label(nameof(OplForm.ILink)), was.ILink, now.ILink),
            OplSettings.Mx4sioKey => Switch(form.Label(nameof(OplForm.Mx4sio)), was.Mx4sio, now.Mx4sio),
            OplSettings.BdmHddKey => Switch(form.Label(nameof(OplForm.BdmHdd)), was.BdmHdd, now.BdmHdd),
            OplSettings.HddKey => Mode(form.Named(nameof(OplForm.Hdd)), was.Hdd, now.Hdd, !lost ? string.Empty
                : " · OPL won't list " + Games(loss!.Value.Games) + " on the hard disk" + (form.BayInApps ? ", Loadout Bay's among them" + still : string.Empty)),
            OplSettings.EthKey => Mode(form.Named(nameof(OplForm.Eth)), was.Eth, now.Eth, string.Empty),
            OplSettings.AppsKey => Mode(form.Named(nameof(OplForm.Apps)), was.Apps, now.Apps, !lost ? string.Empty
                : " · OPL won't show its Apps tab" + (form.BayInApps ? still : string.Empty)),
            OplSettings.DefaultMenuKey => form.Label(nameof(OplForm.DefaultMenu)) + ": " + OplForm.MenuName(was.DefaultMenu) + Arrow + OplForm.MenuName(now.DefaultMenu),
            OplSettings.RememberLastKey => Switch(form.Label(nameof(OplForm.RememberLast)), was.RememberLast, now.RememberLast),
            _ => throw new InvalidOperationException("A change of OPL's settings that Loadout doesn't name."),
        };
    }

    // Words joined: "A", "A and B", "A, B and C".
    private static string And(IReadOnlyList<string> words) =>
        words.Count == 1 ? words[0] : string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1];

    // One change of conf_network.cfg from was to now: "IP Address: 192.168.0.10 → 192.168.0.20"; the password only as changed.
    private static string NetLine(string key, OplNetValues was, OplNetValues now)
    {
        return key switch
        {
            OplSettings.DhcpKey => "IP Address Type: " + (was.Dhcp ? "DHCP" : "Static") + Arrow + (now.Dhcp ? "DHCP" : "Static"),
            OplSettings.IpKey => "IP Address: " + was.Ip + Arrow + now.Ip,
            OplSettings.MaskKey => "Mask: " + was.Mask + Arrow + now.Mask,
            OplSettings.GatewayKey => "Gateway: " + was.Gateway + Arrow + now.Gateway,
            OplSettings.DnsKey => "DNS Server: " + was.Dns + Arrow + now.Dns,
            OplSettings.NetBiosKey => "SMB Address Type: " + (was.NetBios ? "NetBIOS" : "IP") + Arrow + (now.NetBios ? "NetBIOS" : "IP"),
            OplSettings.SmbIpKey => "SMB Address: " + was.SmbIp + Arrow + now.SmbIp,
            OplSettings.SmbNameKey => "SMB Address: " + Shown(was.SmbName) + Arrow + Shown(now.SmbName),
            OplSettings.PortKey => "Port: " + was.Port.ToString(CultureInfo.InvariantCulture) + Arrow + now.Port.ToString(CultureInfo.InvariantCulture),
            OplSettings.ShareKey => "Share: " + Shown(was.Share) + Arrow + Shown(now.Share),
            OplSettings.UserKey => "User: " + Shown(was.User) + Arrow + Shown(now.User),
            OplSettings.PasswordKey => "Password: changed",
            _ => throw new InvalidOperationException("A change of OPL's network settings that Loadout doesn't name."),
        };
    }

    private static string Mode(string label, OplStartMode was, OplStartMode now, string lost) =>
        label + ": " + was + Arrow + now + (now == OplStartMode.Off ? lost : string.Empty);

    // "Remember Last Played Game: Off → On", as the start modes' values read.
    private static string Switch(string label, bool was, bool now) => label + ": " + (was ? "On" : "Off") + Arrow + (now ? "On" : "Off");

    // The old files a save of the form's files replaces, each kept: conf_opl.cfg when it is there and changes, and
    // conf_network.cfg when it is there and changes; not one the save makes.
    private static int Replaced(OplForm form)
    {
        var files = form.Files();
        var choice = form.Choice;
        var settings = choice.Path is { } read && files.ContainsKey(read) ? 1 : 0;
        var network = choice.NetworkPath is { } net && files.ContainsKey(net) && !choice.NetworkIsNew ? 1 : 0;
        return settings + network;
    }

    private static string Shown(string text) => text.Length == 0 ? "empty" : text;

    // What OPL won't list on the hard disk with HDD (APA) Start Mode Off: the games Installed Games counted, when it did.
    private static string Games(int? games) => games switch
    {
        null => "the games and apps",
        0 => "the apps",
        1 => "the 1 game and the apps",
        { } count => "the " + count.ToString(CultureInfo.InvariantCulture) + " games and the apps",
    };

    private static bool IsCard(string path) => OplFiles.PlaceOf(path) is OplPlace.Card1 or OplPlace.Card2;

    private static string CardName(string path) => OplFiles.PlaceOf(path) == OplPlace.Card1 ? "memory card 1" : "memory card 2";
}
