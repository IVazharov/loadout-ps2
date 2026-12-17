using System.Globalization;
using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Cards;

/// <summary>
/// A FreeMcBoot multi-install card once its gate passed in PCSX2 (Memory cards, task 19): its own saves are added, copied to
/// and from it, moved, restored and deleted as on any card, while FreeMcBoot's folders (every <c>B?EXEC-*</c>,
/// <c>B?DATA-SYSTEM</c>, <c>SYS-CONF</c>, <c>BOOT</c> and <c>APPS</c>, whole), the entries the system-update folders share and
/// the card's root stay as they are through every action: Delete… and Restore… refuse them, Copy to… onto the card and Add
/// from a file… leave them out, and Format… is refused. Each runs on a card file in PCSX2's format and on a memory card in the
/// PS2, laid out as FreeMcBoot's installer lays out such a card (task 19a's card, made small), and on that real card where
/// this PC has it.
/// </summary>
public sealed class MultiInstallTests : IDisposable
{
    private const string Host = "127.0.0.1";
    private const string Vmc = "hdd0:+OPL/VMC";
    private const string OplCard = "SLUS_210.05_0";
    private const string Ordinary = "BASLUS-99901LOADOUT1";
    private const string Added = "BASLUS-99902LOADOUT2";
    private const string Copied = "BASLUS-99903LOADOUT3";
    private const string RootFile = "README.TXT";
    private const string Original = "BEEXEC-SYSTEM/osdmain.elf";
    private const string NeverPuts = " · left out: Loadout never puts files that start the PS2 on a card";
    private const string Theirs = "FreeMcBoot's installer put this folder on the card for several PS2 models.";
    private const string NoFormat =
        "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….";

    private const string Tip =
        "A FreeMcBoot multi-install: its files are shared between the copies for each PS2 model, so Loadout never changes FreeMcBoot's folders on this card. Saves can be added and deleted as on any card.";

    private static readonly CancellationToken None = CancellationToken.None;

    // When the installer made the card.
    private static readonly DateTimeOffset Made = new(2026, 12, 16, 14, 5, 0, TimeSpan.Zero);

    // FreeMcBoot's folders on the card, each locked whole there.
    private static readonly string[] FreeMcBoots = ["SYS-CONF", "BEEXEC-SYSTEM", "BIEXEC-SYSTEM", "BAEXEC-SYSTEM", "BCEXEC-SYSTEM", "BOOT", "APPS", "BADATA-SYSTEM"];

    // The 7 entries the installer points at BEEXEC-SYSTEM/osdmain.elf's clusters, without the write bit (task 19a's card).
    private static readonly string[] CrossLinks =
    [
        "BEEXEC-SYSTEM/osd130.elf",
        "BIEXEC-SYSTEM/osd130.elf",
        "BIEXEC-SYSTEM/osdmain.elf",
        "BAEXEC-SYSTEM/osd120.elf",
        "BAEXEC-SYSTEM/osd130.elf",
        "BAEXEC-SYSTEM/osdmain.elf",
        "BCEXEC-SYSTEM/osdmain.elf",
    ];

    // Folders named as FreeMcBoot's, as a save file may hold one, in other spellings too (the guard's "whatever the spelling").
    private static readonly string[] TheirNames = ["SYS-CONF", "BIEXEC-SYSTEM", "BADATA-SYSTEM", "BOOT", "Apps.", "BAEXEC-OSDMAIN"];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-multi-install-").FullName;
    private readonly StillClock _clock = new(SaveBackupsTests.NextMorning);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;
    private FakeLoadoutBay? _bay;

    public MultiInstallTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public static TheoryData<CardKind> Kinds => new() { CardKind.Pcsx2File, CardKind.Ps2Slot };

    private static SetupSnapshot Ps2 => SetupScenes.Snapshot(SetupScenes.PlusOplInfo);

    private string CardFile => Path.Combine(_root, "Mcd001.ps2");

    private string PlainFile => Path.Combine(_root, "Mcd002.ps2");

    public void Dispose()
    {
        _bay?.Dispose();
        TempDirectory.Delete(_root);
    }

    /// <summary>
    /// Whatever else is open or shut on the card, FreeMcBoot's folders are locked rows; Delete… and Restore… of them are
    /// refused; a save named as one of them is never written there by Add from a file… or Copy to…, even by a choice that names
    /// it; Format… is refused; and every entry of theirs, the shared ones with their clusters, and the root's file stay byte
    /// for byte where they were.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task FreeMcBootsFoldersTheSharedEntriesAndTheRootStayAsTheyAre(CardKind kind)
    {
        PutIn(kind, MultiInstallCard());
        File.WriteAllBytes(PlainFile, PlainCard());
        var kept = Kept(kind);
        var target = await TargetAsync(kind);
        var facts = target.Read.Facts!;

        // A choice made as if nothing had stopped it, which its job's own rules still judge.
        var anyway = target with { CantTake = null };

        Assert.True(facts.MultiInstall);
        foreach (var folder in FreeMcBoots.Concat(["boot", "Apps.", "BAEXEC-OSDMAIN"]))
        {
            Assert.Equal(SaveLockKind.Locked, CardRules.Lock(facts, folder).Kind);
        }

        Assert.Equal(SaveLockKind.None, CardRules.Lock(facts, Ordinary).Kind);

        // Delete…, of each alone and with the save beside them.
        foreach (var folder in FreeMcBoots)
        {
            foreach (var selected in new SaveRow[][] { [Row(target, folder)], [Row(target, Ordinary), Row(target, folder)] })
            {
                var delete = CardActions.PlanDelete(target, selected, _ => null);
                Assert.NotNull(delete.Refusal);
                Assert.Null(delete.Choice(0, false));
            }
        }

        // Restore… of a backup of each (Back up takes a locked row), and even a choice to put one back.
        foreach (var folder in FreeMcBoots)
        {
            _backups.BackUp(await ReadSaveAsync(target, folder), target.Card.Source, null);
            var restore = CardActions.PlanRestore(_backups, target, folder, target.Card.Source, _ => null);
            Assert.NotNull(restore.Refusal);
            Assert.Null(restore.Choice(0, false));
            await RunAsync(new RestoreChoice(anyway, _backups.Of(folder, target.Card.Source)[0]));
        }

        // Add from a file… and Copy to… onto it never write a folder of their names, nor does a choice that names one.
        var add = await CardActions.PlanAddAsync(target, [.. AddFiles()], _ => null, null, None);
        Assert.DoesNotContain((add.Choice(0, false) as AddChoice)?.Saves ?? [], save => IsFreeMcBoots(save.Folder));
        await RunAsync(new AddChoice(anyway, [.. TheirNames.Select(Game)]));
        var plain = await PlainAsync();
        var copy = await CardActions.PlanCopyAsync(new CopyFrom(plain, null), [.. plain.Read.Saves], [target], null, [], _ => null, null, None);
        Assert.DoesNotContain((copy.Choice(0, false) as CopyChoice)?.Saves ?? [], row => IsFreeMcBoots(row.Folder));
        await RunAsync(new CopyChoice(new CopyFrom(plain, null), anyway, [Row(plain, "BOOT"), Row(plain, "APPS")], DeleteAfter: false));

        // On a card file, even a delete of theirs handed to the job, or to the card, changes nothing: the card's driver refuses.
        if (kind == CardKind.Pcsx2File)
        {
            await RunAsync(new DeleteChoice(anyway, [.. FreeMcBoots.Select(folder => Row(target, folder))], []));
            foreach (var folder in FreeMcBoots)
            {
                await Assert.ThrowsAsync<McChangeException>(() => target.Card.ApplyAsync([new DeleteSave(folder)], null, None));
            }
        }

        // Format… is refused by the rules, at the control and by the card itself.
        var verdict = CardRules.Format(facts, kind == CardKind.Ps2Slot ? Ps2 : null, unformatted: false, unlistable: false, pcsx2Running: false);
        Assert.Equal(NoFormat, verdict.Refusal);
        Assert.Equal(NoFormat, CardActions.PlanFormat(target, verdict, _ => null).Refusal);
        if (kind == CardKind.Pcsx2File)
        {
            await Assert.ThrowsAsync<CardChangedException>(() => target.Card.FormatAsync(null, None));
        }

        Assert.Equal(kept, Kept(kind));
        Assert.Empty(ChangesToFreeMcBoots());
        Assert.Empty(_bay?.CardFormats ?? []);
    }

    /// <summary>
    /// The card's driver under every card image Loadout changes (PCSX2's card files, OPL's game cards on the hard disk and on a
    /// drive), as Loadout Bay's guard on a memory card in the PS2: on a multi-install card it deletes, replaces and writes none
    /// of FreeMcBoot's folders, in any spelling, nor a name of a file at the card's root, and formats no such card, whatever a
    /// change asks, each refused before anything changes; a save beside them still comes and goes. On the same card without
    /// FreeMcBoot's record (a single install), the same changes are made as on any card.
    /// </summary>
    [Fact]
    public void TheCardsDriverChangesNothingOfFreeMcBootsOnSuchACard()
    {
        const string OnlySaves = "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it.";
        var card = MultiInstallCard();
        (CardOp[] Ops, string Why)[] refused =
        [
            .. FoldersRefused,
            ([new DeleteSave(RootFile)], OnlySaves),
            ([new WriteSave(Game("readme.txt."))], OnlySaves),
        ];

        // With a file at the card's root and, as the installer's own card, without one.
        foreach (var (each, refusals) in new[] { (card, refused), (MultiInstallCard(rootFile: false), FoldersRefused) })
        {
            var before = (byte[])each.Clone();
            foreach (var (ops, why) in refusals)
            {
                Assert.Equal(why, Assert.Throws<McChangeException>(() => McChange.Apply(each, ops)).Message);
            }

            Assert.Equal(OnlySaves, Assert.Throws<McChangeException>(() => McChange.Format(each, Made)).Message);
            Assert.Equal(before, each);

            // A save beside them comes and goes, and one is replaced by a newer copy.
            var changed = McChange.Apply(each, [new WriteSave(Game(Added)), new DeleteSave(Ordinary), new WriteSave(Newer(Game(Ordinary)))]).Image;
            Assert.Equal(KeptOn(each), KeptOn(changed));
            Assert.Equal([Original, .. CrossLinks], Sharing(changed));
            Assert.Equal(Newer(Game(Ordinary)).ContentHash, McImage.Open(changed).ReadSave(Ordinary).ContentHash);
        }

        // A single install: FreeMcBoot's folders are changed only as the rules above the driver allow.
        var single = MultiInstallCard(multiInstall: false);
        foreach (var ops in refused.Select(each => each.Ops).Where(ops => ops is not [DeleteSave { Folder: RootFile }]))
        {
            var after = McImage.Open(McChange.Apply(single, ops).Image);
            Assert.True(after.Check.Ok);
        }

        Assert.Empty(McImage.Open(McChange.Format(single, Made)).List(string.Empty));
    }

    /// <summary>
    /// A system-update name of seven letters, "BXEXEC-", is FreeMcBoot's as the card's check and Loadout Bay's guard take it: on
    /// a multi-install it is a locked row, left out of a copy, and its delete is refused by the card's driver. Below that rule,
    /// the driver's own delete still refuses any folder whose clusters another shares.
    /// </summary>
    [Fact]
    public void ASevenLetterSystemUpdateFolderIsFreeMcBootsToo()
    {
        var edited = new CardEditor(CardFixtureBuilder.Saves);
        edited.Rename(CardFixtureBuilder.Save1, "BIEXEC-SYSTEM");
        edited.Rename(CardFixtureBuilder.Save2, "BXEXEC-");
        edited.Share("BIEXEC-SYSTEM", "BXEXEC-");
        var card = edited.Image;
        var facts = CardImage.Read(card, CardKind.Pcsx2File, null).Facts!;

        Assert.Equal(new McCheckResult(Ok: true, Problem: null, MultiInstall: true, CutWrite: false), McImage.Open(card).Check);
        Assert.Equal(SaveLockKind.Locked, CardRules.Lock(facts, "BXEXEC-").Kind);
        Assert.Equal(" · left out: it's locked on PCSX2's Mcd001", CardRules.LeftOut(facts, "PCSX2's Mcd001", "BXEXEC-", [], targetIsRealCard: false));
        Assert.Equal(Theirs, Assert.Throws<McChangeException>(() => McChange.Apply(card, [new DeleteSave("BXEXEC-")])).Message);

        foreach (var folder in new[] { "BIEXEC-SYSTEM", "BXEXEC-" })
        {
            Assert.Equal(
                "The folder shares clusters with another, as a FreeMcBoot multi-install's do, so deleting it could lose files.",
                Assert.Throws<McChangeException>(() => new McWriter((byte[])card.Clone()).Delete(folder)).Message);
        }
    }

    /// <summary>
    /// The gate open: nothing says the card is only read; Add from a file…, Copy to… onto it and off it (moved), Delete… and
    /// Restore… of its own saves go as on any card, each through its job, with folders of FreeMcBoot's names left out and
    /// said so; and afterwards FreeMcBoot's entries, the 8 sharing one file's clusters among them, and the root's file are
    /// where and as they were, and the card passes its check.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ItsOwnSavesAreAddedCopiedMovedDeletedAndRestoredAsOnAnyCard(CardKind kind)
    {
        PutIn(kind, MultiInstallCard());
        File.WriteAllBytes(PlainFile, PlainCard());
        var kept = Kept(kind);
        var name = kind == CardKind.Pcsx2File ? "PCSX2's Mcd001" : "memory card 1";
        var target = await TargetAsync(kind);

        Assert.Null(target.Read.ReadOnlyReason);
        Assert.Null(target.CantTake);
        Assert.Null(CardActions.ToolbarReason(target, [Row(target, Ordinary)], null, _ => null));
        Assert.Equal(
            "Loadout test SYS-CONF must stay on this card as it is. Leave it out of the selection.",
            CardActions.ToolbarReason(target, [Row(target, Ordinary), Row(target, "SYS-CONF")], null, _ => null));
        Assert.Equal(
            "Loadout test BOOT must stay on this card as it is. Leave it out of the selection.",
            CardActions.PlanDelete(target, [Row(target, Ordinary), Row(target, "BOOT")], _ => null).Refusal);

        // Add from a file…
        var add = await CardActions.PlanAddAsync(target, [.. AddFiles()], _ => null, null, None);
        Assert.Null(add.Refusal);
        Assert.Equal([Added], Assert.IsType<AddChoice>(add.Choice(0, false)).Saves.Select(save => save.Folder));
        Assert.Equal(
            [
                "SYS-CONF.psu" + NeverPuts,
                "BIEXEC-SYSTEM.psu" + NeverPuts,
                "BADATA-SYSTEM.psu" + NeverPuts,
                "BOOT.psu · left out: it's locked on " + name,
                "Apps..psu · left out: it's locked on " + name,
                "BAEXEC-OSDMAIN.psu · left out: it's locked on " + name,
                "readme.txt.psu · left out: a file at the top level of " + name + " has the same name",
            ],
            add.Question.Items.Where(item => item.Contains(" · left out: ", StringComparison.Ordinal)));
        await DoneAsync(add.Choice(0, false));

        // Copy to… onto it, from another card whose BOOT and APPS are folders like any other there.
        var plain = await PlainAsync();
        var copy = await CardActions.PlanCopyAsync(new CopyFrom(plain, null), [.. plain.Read.Saves], [await TargetAsync(kind)], null, [], _ => null, null, None);
        Assert.Null(copy.Refusal);
        Assert.Equal([Copied], Assert.IsType<CopyChoice>(copy.Choice(0, false)).Saves.Select(row => row.Folder));
        Assert.Contains("Loadout test BOOT · left out: it's locked on " + name, copy.Question.Items);
        Assert.Contains("Loadout test APPS · left out: it's locked on " + name, copy.Question.Items);
        Assert.Contains("Loadout test readme.txt · left out: a file at the top level of " + name + " has the same name", copy.Question.Items);
        await DoneAsync(copy.Choice(0, false));

        // Delete…, its backup first, and Restore… of that backup.
        target = await TargetAsync(kind);
        var delete = CardActions.PlanDelete(target, [Row(target, Ordinary)], _ => null);
        Assert.Null(delete.Refusal);
        await DoneAsync(delete.Choice(0, false));
        target = await TargetAsync(kind);
        Assert.DoesNotContain(target.Read.Saves, row => row.Folder == Ordinary);
        var restore = CardActions.PlanRestore(_backups, target, Ordinary, target.Card.Source, _ => null);
        Assert.Null(restore.Refusal);
        await DoneAsync(restore.Choice(0, false));

        // Copy to… off it with the box ticked: moved.
        target = await TargetAsync(kind);
        var move = await CardActions.PlanCopyAsync(new CopyFrom(target, null), [Row(target, Added)], [await PlainAsync()], null, [], _ => null, null, None);
        var moving = Assert.IsType<CopyChoice>(move.Choice(0, true));
        Assert.True(moving.DeleteAfter);
        await DoneAsync(moving);

        // Copy to… onto it of a newer copy of a save there: the one there backed up, then replaced.
        File.WriteAllBytes(PlainFile, McChange.Apply(File.ReadAllBytes(PlainFile), [new WriteSave(Newer(Game(Ordinary)))]).Image);
        plain = await PlainAsync();
        var replace = await CardActions.PlanCopyAsync(new CopyFrom(plain, null), [Row(plain, Ordinary)], [await TargetAsync(kind)], null, [], _ => null, null, None);
        Assert.Contains(replace.Question.Items, item => item.StartsWith("Loadout test 1 · ", StringComparison.Ordinal) && item.Contains(" · replaces the one there", StringComparison.Ordinal));
        await DoneAsync(replace.Choice(0, false));

        target = await TargetAsync(kind);
        Assert.Equal([Ordinary, Copied], target.Read.Saves.Select(row => row.Folder).Where(folder => !IsFreeMcBoots(folder)).Order(StringComparer.Ordinal));
        Assert.Equal(Newer(Game(Ordinary)).ContentHash, (await ReadSaveAsync(target, Ordinary)).ContentHash);
        Assert.Contains(_backups.Of(Ordinary, target.Card.Source), backup => backup.ContentHash == Game(Ordinary).ContentHash);
        Assert.Equal(Game(Copied).ContentHash, (await ReadSaveAsync(target, Copied)).ContentHash);
        Assert.Contains((await PlainAsync()).Read.Saves, row => row.Folder == Added);
        Assert.Equal(kept, Kept(kind));
        if (kind == CardKind.Pcsx2File)
        {
            var card = File.ReadAllBytes(CardFile);
            Assert.Equal(new McCheckResult(Ok: true, Problem: null, MultiInstall: true, CutWrite: false), McImage.Open(card).Check);
            Assert.Equal([Original, .. CrossLinks], Sharing(card));

            // The card's own driver deletes none of FreeMcBoot's folders, and the rules format no such card.
            foreach (var folder in FreeMcBoots)
            {
                Assert.Equal(
                    "FreeMcBoot's installer put this folder on the card for several PS2 models.",
                    (await Assert.ThrowsAsync<McChangeException>(() => target.Card.ApplyAsync([new DeleteSave(folder)], null, None))).Message);
            }

            Assert.Equal(NoFormat, (await Assert.ThrowsAsync<CardChangedException>(() => target.Card.FormatAsync(null, None))).Message);
            Assert.Equal(card, File.ReadAllBytes(CardFile));
        }
        else
        {
            Assert.Empty(ChangesToFreeMcBoots());
            Assert.Empty(_bay!.CardFormats);
        }
    }

    /// <summary>
    /// The card says its saves can be changed: memory card 1 in the card list without " · only read", its heading's line with
    /// the multi-install's words and tooltip; and OPL's card on the hard disk that holds such a card, read from at most a part
    /// of it, isn't only read either.
    /// </summary>
    [Fact]
    public async Task TheCardSaysItsSavesCanBeChanged()
    {
        PutIn(CardKind.Ps2Slot, MultiInstallCard());
        var read = (await TargetAsync(CardKind.Ps2Slot)).Read;
        var free = read.FreeKb!.Value.ToString("N0", CultureInfo.InvariantCulture) + " KB free";

        var item = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, Slots = [read, null] })[0].Items[0];
        Assert.Equal((free, false), (item.Detail, item.IsWarn));
        var view = CardPane.Of(new CardPaneInput
        {
            Kind = CardItemKind.MemoryCard,
            Name = "Memory card 1",
            Slot = 0,
            Card = new RealCard(_ => throw new InvalidOperationException("Nothing connects."), 0, SaveBackupsTests.Card1, _jobs, () => read),
            Read = read,
            Setup = Ps2,
            FolderShown = @"Documents\PS2 Saves",
        });
        Assert.Equal("FreeMcBoot starts the PS2 from this card, set up for several PS2 models · 9 saves · " + free, view.Line);
        Assert.Equal(Tip, view.Tip);
        Assert.Equal(NoFormat, view.Menu.Single(command => command.Command == CardCommand.Format).Reason);

        _bay!.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
        _bay.PathFiles[Vmc + "/" + OplCard + ".bin"] = CardFixtureBuilder.WithoutEcc(MultiInstallCard());
        using var client = await LoadoutBayClient.ConnectAsync(Host, _bay.Port);
        var opl = await Ps2CardReader.ReadOplCardAsync(client, Vmc, OplCard, None);
        Assert.Equal((true, (string?)null, (string?)null), (opl.Facts!.MultiInstall, opl.ReadOnlyReason, opl.Problem));
    }

    /// <summary>
    /// On the card FreeMcBoot 1.966's installer, rebuilt with multi-install on and MagicGate's binding skipped, made in PCSX2
    /// (task 19a), where this PC has it: it isn't only read, FreeMcBoot's folders are locked and Format… is refused; a save is
    /// written and deleted; every other entry, the 8 sharing one file's clusters among them, stays where and as it was, the
    /// card passing its check; and with no file at its root, the card's driver still refuses each of its folders.
    /// </summary>
    [LocalCardFixturesFact]
    public async Task OnTheCardFreeMcBootsInstallerMadeASaveComesAndGoesAndItsFilesStayPut()
    {
        foreach (var (path, _) in LocalCardFixturesFactAttribute.Found.Value.Where(card => card.Check == "multi-install"))
        {
            File.Copy(path, CardFile, overwrite: true);
            var before = File.ReadAllBytes(CardFile);
            var card = Pcsx2Card(CardFile, "Mcd001");
            var target = CardActions.Target(card, await card.ReadAsync(None), []);
            var facts = target.Read.Facts!;
            var shared = Sharing(before);

            Assert.Equal((true, (string?)null, (string?)null), (facts.MultiInstall, target.Read.ReadOnlyReason, target.CantTake));
            Assert.Equal(8, shared.Count);
            Assert.All(target.Read.Saves, row => Assert.Equal(SaveLockKind.Locked, CardRules.Lock(facts, row.Folder).Kind));
            Assert.All(target.Read.Saves, row => Assert.NotNull(CardActions.PlanDelete(target, [row], _ => null).Refusal));
            Assert.Equal(NoFormat, CardRules.Format(facts, null, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

            await card.ApplyAsync([new WriteSave(Game(Added))], null, None);
            Assert.Equal(Game(Added).ContentHash, (await ReadSaveAsync(CardActions.Target(card, await card.ReadAsync(None), []), Added)).ContentHash);
            await card.ApplyAsync([new DeleteSave(Added)], null, None);

            var after = File.ReadAllBytes(CardFile);
            Assert.Equal(new McCheckResult(Ok: true, Problem: null, MultiInstall: true, CutWrite: false), McImage.Open(after).Check);
            Assert.Equal(KeptOn(before), KeptOn(after));
            Assert.Equal(shared, Sharing(after));
            // The card has no file at its root: the driver refuses each of its folders' delete, and a write of each in another
            // spelling, all the same.
            Assert.DoesNotContain(McImage.Open(after).List(string.Empty), entry => !entry.IsFolder);
            foreach (var folder in target.Read.Saves.Select(row => row.Folder))
            {
                Assert.Equal(Theirs, (await Assert.ThrowsAsync<McChangeException>(() => card.ApplyAsync([new DeleteSave(folder)], null, None))).Message);
                Assert.Equal(Theirs, (await Assert.ThrowsAsync<McChangeException>(() => card.ApplyAsync([new WriteSave(Game(folder + "."))], null, None))).Message);
            }

            Assert.Equal(after, File.ReadAllBytes(CardFile));
        }
    }

    // A card as FreeMcBoot's installer leaves one in multi-install mode (task 19a's, made small): its settings and its record of
    // the install in SYS-CONF, the four system-update folders whose 8 entries share BEEXEC-SYSTEM/osdmain.elf's clusters, BOOT
    // and APPS; and beside them the PS2's own data, a file at the card's root and an ordinary save. Without the multi-install,
    // the same folders and files with no record and no shared clusters, as a single install of FreeMcBoot leaves them.
    private static byte[] MultiInstallCard(bool multiInstall = true, bool rootFile = true)
    {
        static SaveContent Folder(string folder, params (string Name, int Size)[] files) =>
            CardFixtureBuilder.Save(folder, Title(folder), [("icon.sys", 964), .. files]);
        var contents = new CardContents(
            [
                Folder("SYS-CONF", [("FREEMCB.CNF", 2_830), .. multiInstall ? [("FMCBUINST.dat", 472)] : Array.Empty<(string, int)>(), ("USBD.IRX", 2_000)]),
                Folder("BEEXEC-SYSTEM", ("osdmain.elf", 6_000), ("osd130.elf", 1)),
                Folder("BIEXEC-SYSTEM", ("osdmain.elf", 1), ("osd130.elf", 1)),
                Folder("BAEXEC-SYSTEM", ("osdmain.elf", 1), ("osd120.elf", 1), ("osd130.elf", 1)),
                Folder("BCEXEC-SYSTEM", ("osdmain.elf", 1)),
                Folder("BOOT", ("BOOT.ELF", 3_000)),
                Folder("APPS", ("OPNPS2LD.ELF", 4_000)),
                Folder("BADATA-SYSTEM", ("history", 100)),
                Game(Ordinary),
            ],
            rootFile ? [new SaveFile(RootFile, [.. "A file at the card's root."u8], 0x8417, Made.UtcDateTime, Made.UtcDateTime)] : []);
        var card = new CardEditor(McChange.BuildPs2(contents, Made));
        card.SetMode(card.Find(Original), 0x8497);
        foreach (var link in multiInstall ? CrossLinks : [])
        {
            card.Share(Original, link);
            card.SetMode(card.Find(link), 0x8415);
        }

        Assert.Equal(new McCheckResult(Ok: true, Problem: null, multiInstall, CutWrite: false), McImage.Open(card.Image).Check);
        return card.Image;
    }

    // Another card: a save, and folders named BOOT and APPS, and one named as the other card's root file in another case, which
    // are folders like any other there.
    private static byte[] PlainCard() => McChange.BuildPs2(new CardContents([Game(Copied), Game("BOOT"), Game("APPS"), Game("readme.txt")], []), Made);

    // A save of that folder, titled by it.
    private static SaveContent Game(string folder) => CardFixtureBuilder.Save(folder, Title(folder), ("icon.sys", 964), ("data.bin", 3_000));

    // The same save saved a day later, its data changed.
    private static SaveContent Newer(SaveContent save)
    {
        var at = save.Modified.AddDays(1);
        return save with
        {
            Modified = at,
            Files = [.. save.Files.Select(file => file.Name == "data.bin" ? file with { Data = [.. file.Data.Select(each => (byte)~each)], Modified = at } : file with { Modified = at })],
        };
    }

    // The driver's refusals of FreeMcBoot's folders on a multi-install: deletes, replaces and writes, in other spellings too.
    private static (CardOp[] Ops, string Why)[] FoldersRefused =>
    [
        ([new DeleteSave("SYS-CONF")], Theirs),
        ([new DeleteSave("BOOT")], Theirs),
        ([new DeleteSave("APPS")], Theirs),
        ([new DeleteSave("BADATA-SYSTEM")], Theirs),
        ([new DeleteSave("BCEXEC-SYSTEM")], Theirs),
        ([new DeleteSave(Ordinary), new DeleteSave("SYS-CONF")], Theirs),
        ([new DeleteSave("BOOT"), new WriteSave(Game("BOOT"))], Theirs),
        ([new DeleteSave("APPS"), new WriteSave(Game("apps."))], Theirs),
        ([new WriteSave(Game("BIEXEC-DVDPLAYER"))], Theirs),
        ([new WriteSave(Game("Boot "))], Theirs),
        ([new WriteSave(Game("badata-system"))], Theirs),
        ([new WriteSave(Game(Added)), new WriteSave(Game("BAEXEC-OSDMAIN"))], Theirs),
        ([new WriteSave(Game("BXEXEC-"))], Theirs),
    ];

    private static string Title(string folder) => folder switch
    {
        Ordinary => "Loadout test 1",
        Added => "Loadout test 2",
        Copied => "Loadout test 3",
        _ => "Loadout test " + folder,
    };

    // Add from a file…'s files: the save, folders of FreeMcBoot's names, and one named as the card's root file in another case.
    private static IEnumerable<(string FileName, SaveFileRead Read)> AddFiles() =>
        new[] { Added }.Concat(TheirNames).Append("readme.txt").Select(folder => (folder + ".psu", new SaveFileRead(Game(folder), null)));

    // One of FreeMcBoot's folders on such a card, in any spelling: every B?EXEC-*, B?DATA-SYSTEM, SYS-CONF, BOOT and APPS.
    private static bool IsFreeMcBoots(string folder) =>
        CardRules.NameIs(folder, "B?DATA-SYSTEM") || CardRules.NameIs(folder, "SYS-CONF") || CardRules.NameIs(folder, "BOOT")
        || CardRules.NameIs(folder, "APPS") || (folder.Length >= 7 && folder[0] is 'B' or 'b' && folder[2..7].Equals("EXEC-", StringComparison.OrdinalIgnoreCase));

    // Loadout Bay's guard on such a card, as task 19b built it: Never for FreeMcBoot's folders whole, the card's root and a file
    // at it.
    private static (BayPathClass Class, string Reason) Guard(string path) =>
        path.Length == 0 || path == RootFile
            ? (BayPathClass.Never, "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it.")
            : IsFreeMcBoots(path.Split('/')[0])
                ? (BayPathClass.Never, "FreeMcBoot's installer put this folder on the card for several PS2 models.")
                : (BayPathClass.Free, string.Empty);

    // The entries that share a cluster with another, by their paths, those of the one first written first: on the installer's
    // card, BEEXEC-SYSTEM/osdmain.elf and its 7 cross-links.
    private static List<string> Sharing(byte[] image)
    {
        var raw = new CardEditor(image);
        var card = McImage.Open(image);
        var files = card.List(string.Empty).Where(top => top.IsFolder)
            .SelectMany(top => card.List(top.Name).Where(entry => !entry.IsFolder && entry.Size > 0).Select(entry => top.Name + "/" + entry.Name))
            .Select(path => (Path: path, Entry: raw.Find(path), Mode: raw.Mode(raw.Find(path))))
            .ToList();
        return [.. files.Where(file => files.Count(other => other.Entry.First == file.Entry.First) > 1)
            .OrderBy(file => (file.Mode & 0x0002) == 0)
            .ThenBy(file => CrossLinks.Contains(file.Path) ? Array.IndexOf(CrossLinks, file.Path) : int.MaxValue)
            .ThenBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => file.Path)];
    }

    // Every entry of a card file but the ordinary saves' (whose names start with BASLUS-) and the root's own: each as its 512
    // bytes, where they are, and a file's bytes.
    private static SortedDictionary<string, string> KeptOn(byte[] image)
    {
        var raw = new CardEditor(image);
        var card = McImage.Open(image);
        var kept = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var top in card.List(string.Empty).Where(top => !top.Name.StartsWith("BASLUS-", StringComparison.Ordinal)))
        {
            Add(top.Name, top.IsFolder);
            foreach (var entry in top.IsFolder ? card.List(top.Name) : [])
            {
                Add(top.Name + "/" + entry.Name, entry.IsFolder);
            }
        }

        return kept;

        void Add(string path, bool isFolder)
        {
            var at = raw.Find(path);
            kept[path] = FormattableString.Invariant($"{at.Cluster}.{at.Offset}:{Convert.ToHexString(raw.Read(at.Cluster, at.Offset, 512))}")
                + (isFolder ? string.Empty : ":" + Convert.ToHexString(SHA256.HashData(card.ReadFile(path))));
        }
    }

    // The same of the memory card in the PS2: each entry's mode, times and bytes.
    private static SortedDictionary<string, string> KeptIn(FakeCard card)
    {
        var contents = card.Contents();
        var kept = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in contents.Folders.Where(folder => !folder.Folder.StartsWith("BASLUS-", StringComparison.Ordinal)))
        {
            kept[folder.Folder] = FormattableString.Invariant($"{folder.Mode:X4}|{folder.Created:O}|{folder.Modified:O}|{folder.Folders.Count}");
            foreach (var file in folder.Files)
            {
                kept[folder.Folder + "/" + file.Name] = Shown(file);
            }
        }

        foreach (var file in contents.RootFiles)
        {
            kept[file.Name] = Shown(file);
        }

        return kept;

        static string Shown(SaveFile file) =>
            FormattableString.Invariant($"{file.Mode:X4}|{file.Created:O}|{file.Modified:O}|{Convert.ToHexString(SHA256.HashData(file.Data))}");
    }

    private static SaveRow Row(CardTarget target, string folder) => target.Read.Saves.Single(row => row.Folder == folder);

    private static async Task<SaveContent> ReadSaveAsync(CardTarget target, string folder)
    {
        SaveRead? read = null;
        await target.Card.ReadSavesAsync([folder], each => Task.FromResult(read = each), None);
        return read?.Save ?? throw new InvalidOperationException(folder + " didn't read: " + read?.Problem);
    }

    private static ImageFileCard Pcsx2Card(string file, string name) =>
        new(file, new CardSource(CardSourceKind.Pcsx2, file, name, "PCSX2 " + name, "PCSX2's " + name), CardKind.Pcsx2File, () => false, false);

    // The multi-install card where Loadout finds one of that kind: PCSX2's Mcd001, or memory card 1 in the PS2.
    private void PutIn(CardKind kind, byte[] image)
    {
        if (kind == CardKind.Pcsx2File)
        {
            File.WriteAllBytes(CardFile, image);
            return;
        }

        var card = FakeCard.From(image);
        card.Places = Guard;
        _bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        _bay.Cards[0] = card;
    }

    // The card as the tab reads it, as a target: PCSX2's Mcd001, or memory card 1 with the PS2's setup.
    private async Task<CardTarget> TargetAsync(CardKind kind)
    {
        if (kind == CardKind.Pcsx2File)
        {
            var file = Pcsx2Card(CardFile, "Mcd001");
            return CardActions.Target(file, await file.ReadAsync(None), []);
        }

        var bay = _bay!;
        CardRead read;
        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            read = (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), Ps2, None)).Cards[0];
        }

        return CardActions.Target(new RealCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), 0, SaveBackupsTests.Card1, _jobs, () => read), read, []);
    }

    private async Task<CardTarget> PlainAsync()
    {
        var card = Pcsx2Card(PlainFile, "Mcd002");
        return CardActions.Target(card, await card.ReadAsync(None), []);
    }

    private SortedDictionary<string, string> Kept(CardKind kind) => kind == CardKind.Pcsx2File ? KeptOn(File.ReadAllBytes(CardFile)) : KeptIn(_bay!.Cards[0]!);

    // The changes asked of Loadout Bay on the card that name one of FreeMcBoot's folders, the root's file or the root.
    private List<string> ChangesToFreeMcBoots() =>
    [
        .. (_bay?.PathRequests ?? [])
            .Where(request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir
                or BayWire.CommandPathDelete or BayWire.CommandPathRename or BayWire.CommandPathSetInfo)
            .Select(request => request.Path)
            .Where(path => path.StartsWith("mc0:/", StringComparison.Ordinal) && Guard(path["mc0:/".Length..]).Class == BayPathClass.Never),
    ];

    // A choice run through its job, as the tab runs it, which asks nothing more.
    private Task<CardNews> RunAsync(CardChoice? choice) =>
        new CardJobRunner(_backups, _jobs, new OperationLog(), _clock).RunAsync(
            choice ?? throw new InvalidOperationException("The plan made no choice."),
            _ => throw new InvalidOperationException("No question was expected."),
            new InlineProgress<CardNews>(_ => { }),
            None);

    // The same for a choice whose job ends well.
    private async Task DoneAsync(CardChoice? choice)
    {
        var news = await RunAsync(choice);
        Assert.True(news.Kind == CardNewsKind.Ok, news.Headline + ": " + news.Detail);
    }
}
