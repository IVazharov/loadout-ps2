using Loadout.Bay;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// A random model of a change of a save on memory card 1 cut short (a copy, a replace, a delete) and of what happens before the
/// next Connect: the game saves there (a whole save of its own, or in place over what the cut left, often at its usual size),
/// another card goes in, another save is played, or nothing; and in some runs the card reads one of the save's files only
/// partway, with no error, for that Connect alone or for good (I1 and I2 of fix round 15's re-review). Its two rules, whatever
/// the order (fix round 13's brief): no save the user didn't choose is ever noted as incomplete or deleted, and a torn copy
/// Loadout itself wrote is never kept as a save's newest whole version. A question about a save of the game's own is answered
/// with its default, as a press of Enter does.
/// <para>
/// Its power cuts take their sizes from the same table as the rule (<see cref="BayWire.CardFileCuts"/>), so a wrong table wouldn't
/// show here: BayPathTests pins the table itself, as the card's driver leaves a file.
/// </para>
/// </summary>
public sealed partial class CardPutRightTests
{
    // Runs enough to reach every kind below (by run 41), and fix round 14's re-review's I2 twice (57 and 74); then those of the
    // first 2,000 that find fix round 15's re-review's I1, none of which comes sooner.
    private static readonly IEnumerable<int> ModelRuns = [.. Enumerable.Range(1, 80), 574, 724, 1016];

    [Fact]
    public async Task WhateverHappensAfterACutNoSaveOfAGamesIsNotedOrDeletedAndNoTornCopyIsKeptAsWhole()
    {
        var problems = new List<string>();
        var kinds = new Dictionary<string, int>();
        foreach (var seed in ModelRuns)
        {
            try
            {
                await ModelRunAsync(seed, problems, kinds);
            }
            finally
            {
                foreach (var folder in new[] { Data, Path.Combine(_root, "PS2 Saves") }.Where(Directory.Exists))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.All(
            [
                "not cut", "nothing", "other save played", "game saved", "another card", "in place, icon.sys kept", "in place, icon.sys last", "in place, no icon.sys",
                "read fault, the game's", "read fault, Loadout's own", "delete",
            ],
            kind => Assert.True(kinds.GetValueOrDefault(kind) > 0, kind));
    }

    // A KINGDOM HEARTS II save of the model's: its data and its icon.sys each their own by a seed.
    private static SaveContent ModelSave(int seed, int dataSize, int iconSeed, bool twoFiles)
    {
        var save = twoFiles
            ? Save(Kh2, Title, ("data.bin", dataSize), ("sys.dat", 700), ("icon.sys", 964))
            : Save(Kh2, Title, ("data.bin", dataSize), ("icon.sys", 964));
        return save with
        {
            Files = [.. save.Files.Select(file =>
            {
                var data = (byte[])file.Data.Clone();
                if (file.Name == "icon.sys")
                {
                    data[200] ^= (byte)iconSeed;
                }
                else
                {
                    for (var i = 0; i < Math.Min(8, data.Length); i++)
                    {
                        data[i] ^= (byte)((seed * 31) + i);
                    }
                }

                return file with { Data = data };
            })],
        };
    }

    private async Task ModelRunAsync(int seed, List<string> problems, Dictionary<string, int> kinds)
    {
        var random = new Random(seed);
        var third = Save(Save3, "Loadout test 3", ("icon.sys", 964), ("data.bin", 900));
        var others = random.Next(3);
        var card = new FakeCard();
        if (others >= 1)
        {
            card.WithSave(Other);
        }

        if (others >= 2)
        {
            card.WithSave(third);
        }

        // A save there before: replaced, or, one time in six, deleted.
        var replacing = random.Next(2) == 0;
        var deleting = replacing && random.Next(3) == 0;
        var twoFiles = random.Next(2) == 0;
        var old = ModelSave(1, 3_000, 1, twoFiles);
        var written = ModelSave(2, random.Next(3) switch { 0 => 3_000, 1 => 70_000, _ => 150_000 }, random.Next(2) == 0 ? 1 : 2, twoFiles);
        if (replacing)
        {
            card.WithSave(old);
        }

        using var bay = CardBay(card, new FakeCard());
        if (random.Next(2) == 0)
        {
            Backups().BackUp(written, Slot(bay, 1), Title);
        }

        // The change, cut at a random request of a random kind, done by Loadout Bay or not.
        var delete = replacing ? new DeleteSave(Kh2) { Title = Title, BackupFile = Backups().BackUp(old, Slot(bay), Title).File } : null;
        IReadOnlyList<CardOp> ops = delete is null ? [new WriteSave(written) { Title = Title }]
            : deleting ? [delete]
            : [delete, new WriteSave(written) { Title = Title }];
        uint[] commands = deleting ? [BayWire.CommandPathDelete]
            : replacing ? [BayWire.CommandPathWrite, BayWire.CommandPathSetInfo, BayWire.CommandPathDelete]
            : [BayWire.CommandPathWrite, BayWire.CommandPathSetInfo];
        var command = commands[random.Next(commands.Length)];
        var read = await ReadAsync(bay);
        var done = random.Next(3) == 0;
        bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command) + 1 + (command == BayWire.CommandPathDelete ? 0 : random.Next(3)));
        bay.HangUpAfterDoing = done;
        try
        {
            await Real(bay, read).ApplyAsync(ops, null, None);
            kinds["not cut"] = kinds.GetValueOrDefault("not cut") + 1;
            return;
        }
        catch (LoadoutBayException)
        {
            // Cut.
        }
        finally
        {
            Heal(bay);
        }

        // The PS2 going off leaves the file under way at its name: at a size a cut leaves it at (BayWire.CardFileCuts), the
        // driver reading it that far or, its size on the card before its bytes, not.
        string? underWay = null;
        var order = written.Files.OrderBy(file => file.Name == "icon.sys").ToList();
        if (card.Names(string.Empty).Contains(Kh2) && random.Next(2) == 0 && command == BayWire.CommandPathWrite
            && order.Find(file => card.File(Kh2 + "/" + file.Name) is null) is { } next)
        {
            var cuts = BayWire.CardFileCuts(next.Data.Length);
            var cut = cuts[random.Next(cuts.Count)];
            underWay = next.Name;
            if (random.Next(4) == 0 && cut > 0)
            {
                card.PutUnreadable(Kh2 + "/" + next.Name, cut, next.Data[..random.Next(Math.Min(64, cut))], DateTime.UtcNow);
            }
            else
            {
                card.Put(Kh2 + "/" + next.Name, next.Data[..cut], DateTime.UtcNow);
            }
        }

        // A folder's delete is a walk over its files: cut partway, its first ones are gone.
        if (command == BayWire.CommandPathDelete && !done && random.Next(3) > 0)
        {
            foreach (var name in card.Names(Kh2).Take(1 + random.Next(old.Files.Count - 1)).ToList())
            {
                card.Remove(Kh2 + "/" + name);
            }
        }

        var torn = card.Names(string.Empty).Contains(Kh2) ? OnCard(card, Kh2) : null;
        var tornIsPart = torn is { Files.Count: > 0 } && torn.ContentHash != written.ContentHash && torn.ContentHash != old.ContentHash;

        // What happens before the next Connect.
        SaveContent? real = null;
        var kind = "nothing";
        var action = random.Next(7);
        switch (action)
        {
            case 1 when others >= 1:
                card.Remove(Save2);
                card.WithSave(Other with { Modified = Other.Modified.AddDays(2) });
                kind = "other save played";
                break;
            case 2:
                // The game writes its own whole save: its own size, the same icon.sys or another.
                real = ModelSave(50 + seed, random.Next(4) switch { 0 => 900, 1 => 2_000, 2 => 3_000, _ => 70_000 }, random.Next(2) == 0 ? 2 : 7, random.Next(2) == 0);
                card.Remove(Kh2);
                card.WithSave(real);
                underWay = null;
                kind = "game saved";
                break;
            case 3:
                // Another card: the same other folders, at their times or not, and its own KINGDOM HEARTS II.
                real = ModelSave(90 + seed, random.Next(3) switch { 0 => 900, 1 => 3_000, _ => 150_000 }, random.Next(2) == 0 ? 2 : 1, random.Next(2) == 0);
                card = new FakeCard();
                if (others >= 1)
                {
                    card.WithSave(random.Next(2) == 0 ? Other : Other with { Modified = Other.Modified.AddDays(5) });
                }

                if (others >= 2)
                {
                    card.WithSave(third);
                }

                card.WithSave(real);
                bay.Cards[0] = card;
                underWay = null;
                kind = "another card";
                break;
            case 5 or 6 when torn is not null:
                // The game loads what is there and saves in place: its data file anew, often at the size it always has, its icon.sys
                // left (5) or written after (6).
                var data = new byte[random.Next(6) switch { 0 => 1_500, 1 => 3_000, 2 => 60_000, 3 => 70_000, _ => written.Files[0].Data.Length }];
                new Random(seed * 7).NextBytes(data);
                card.Put(Kh2 + "/data.bin", data, DateTime.UtcNow);
                underWay = underWay == "data.bin" || action == 6 ? null : underWay;
                if (action == 6)
                {
                    var icon = (byte[])written.Files[^1].Data.Clone();
                    icon[300] ^= 0x55;
                    card.Put(Kh2 + "/icon.sys", icon, DateTime.UtcNow);
                }

                real = OnCard(card, Kh2);
                kind = action == 6 ? "in place, icon.sys last" : "in place, " + (card.Names(Kh2).Contains("icon.sys") ? "icon.sys kept" : "no icon.sys");
                break;
        }

        Count(kind);
        if (deleting)
        {
            Count("delete");
        }

        // The mark of a file closed after its last byte, on a card in a PS2 whose driver sets it: never on the one under way.
        var names = card.Names(string.Empty).Contains(Kh2) ? card.Names(Kh2) : [];
        var marks = random.Next(2) == 0;
        foreach (var name in names)
        {
            card.Find(Kh2 + "/" + name)!.Mode = marks && name != underWay ? Closed : FakeCard.FileMode;
        }

        // A read fault in one of the save's files: a dirty contact, gone once the put-right has read it, or a bad page.
        string? fault = null;
        if (names.Count > 0 && random.Next(5) < 2 && names[random.Next(names.Count)] is var bad && card.File(Kh2 + "/" + bad)!.Length is > 0 and var length)
        {
            fault = "mc0:/" + Kh2 + "/" + bad;
            bay.FailReads(fault, random.Next(2) == 0 ? random.Next(Math.Min(60, length)) : random.Next(length), times: random.Next(2) == 0 ? 2 : int.MaxValue);
            Count(real is null ? "read fault, Loadout's own" : "read fault, the game's");
        }

        // The next Connect: the put-right, then the automatic backup of what the card gives, then an answer to each question; and
        // once more, its contact clean.
        var keptUnread = false;
        for (var connect = 1; connect <= 2; connect++)
        {
            var found = await FindAsync(bay);
            if (card.Names(string.Empty).Contains(Kh2) && await ReadSaveAsync() is { } save)
            {
                Backups().BackUpUnlessKept(save, Slot(bay), Title);
            }

            foreach (var finding in found.Where(each => each.Question is not null))
            {
                var confirmed = real is null ? random.Next(2) == 0 : !finding.Question!.CancelIsDefault;
                try
                {
                    await CardPutRight.ResolveAsync(finding, confirmed, Connect(bay), Jobs(), Backups(), None);
                }
                catch (CardChangedException) when (fault is not null)
                {
                    // The card gave the file whole now, or no more: nothing changed, and the next Connect asks.
                }

                keptUnread |= fault is not null && !confirmed;
            }

            if (fault is not null)
            {
                bay.FailReads(fault, 0, times: 0);
            }
        }

        var run = $"seed {seed} ({kind}, {(deleting ? "delete" : replacing ? "replace" : "copy")}, {others} others, {string.Join(" + ", torn?.Files.Select(file => file.Name + " " + file.Data.Length) ?? ["nothing"])}, fault {fault ?? "none"}): ";
        var versions = Backups().Of(Kh2, Slot(bay)).Where(each => !each.Incomplete).Select(each => each.ContentHash);
        if (versions.Except([old.ContentHash, written.ContentHash, real?.ContentHash, torn?.ContentHash]).Any())
        {
            problems.Add(run + "a part the card gave of a save kept as a whole version");
        }

        if (real is not null)
        {
            if (Backups().IsIncomplete(real))
            {
                problems.Add(run + "the game's save noted as incomplete");
            }

            if (!card.Names(string.Empty).Contains(Kh2) || OnCard(card, Kh2).ContentHash != real.ContentHash)
            {
                problems.Add(run + "the game's save gone from the card");
            }
        }
        else if (tornIsPart && !keptUnread && versions.Contains(torn!.ContentHash))
        {
            // One the user chose to keep while the card gave only a part of it is noted by that part alone.
            problems.Add(run + "the torn copy kept as a whole version");
        }

        void Count(string what) => kinds[what] = kinds.GetValueOrDefault(what) + 1;

        async Task<SaveContent?> ReadSaveAsync()
        {
            using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
            return (await Ps2CardReader.ReadSaveAsync(client, 0, new SaveRow(Kh2, null, 0, null, [], null), None)).Save;
        }
    }
}
