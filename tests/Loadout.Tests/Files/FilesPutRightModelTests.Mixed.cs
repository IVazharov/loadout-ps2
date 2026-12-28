using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>
/// The same with all that may come between: two PCs with records of their own, two memory cards or USB sticks in turn, changes on top of
/// finds nobody answered, a name typed in another case, the PS2 writing a file itself, and a Restore cut again and again. No content is
/// lost, no Connect writes, no other file changes, no find is sure of another card, and in the end no record stays open.
/// </summary>
public sealed partial class FilesPutRightModelTests
{
    public static TheoryData<string, int> MixedCases()
    {
        var cases = new TheoryData<string, int>();
        foreach (var root in new[] { Disk, Stick, Card })
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                cases.Add(root, seed);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(MixedCases))]
    public async Task WhateverComesBetweenNothingIsLostAndNoRecordStays(string root, int seed)
    {
        using var rig = new PutRightRig();
        await new Mixed(rig, root, seed).RunAsync();
    }

    private sealed class Mixed(PutRightRig rig, string root, int seed)
    {
        private readonly Random _random = new((seed * 104_729) + root.Length);

        // Every content that was whole under a name once, and wasn't written over by the PS2 itself.
        private readonly List<byte[]> _ever = [];
        private readonly Dictionary<(int Medium, string Name), byte[]> _others = [];

        // The media: what each stick holds, and the cards; and which of them each PC's records are of.
        private readonly Dictionary<string, byte[]>[] _sticks = [[], []];
        private readonly HashSet<string>[] _folders = [[], []];
        private readonly FakeCard?[] _cards = [null, null];
        private readonly Dictionary<(int Pc, long Id), int> _of = [];

        // The two names a user's rename left on one chain, and the PC that knows it.
        private (int Pc, int Medium, string From, string To)? _pair;
        private string _did = string.Empty;
        private int _medium;
        private int _made;

        private string Where => root + " seed " + seed + ": " + _did;

        private int Media => root == Disk ? 1 : 2;

        public async Task RunAsync()
        {
            rig.MayBeOff = true;
            rig.Bay.KeepsAsBak = path => path.EndsWith("K.ELF", StringComparison.OrdinalIgnoreCase);
            rig.Bay.DeletePlacesAReply = 2;
            for (var medium = 0; medium < Media; medium++)
            {
                PutIn(medium);
                foreach (var name in new[] { "other", "Z/A.BIN" })
                {
                    rig.Set(root + name, _others[(medium, name)] = Fresh());
                }

                foreach (var name in Names.Concat(["CFG/a", "CFG/b", "CFG/c"]))
                {
                    rig.Set(root + name, Ever(Fresh()));
                }
            }

            for (var i = _random.Next(5, 9); i > 0; i--)
            {
                rig.Rig.Pc = _random.Next(2);
                PutIn(_random.Next(Media));
                _did += " | PC " + rig.Rig.Pc + (Media > 1 ? " on " + _medium : string.Empty) + ":";
                await ChangeAsync();
                AssertAllThere();
                if (_random.Next(2) == 0)
                {
                    await ConnectAsync(cuts: true);
                    AssertAllThere();
                }
            }

            // Each PC meets each card or stick until nothing is left.
            for (var again = 0; Open().Count > 0; again++)
            {
                Assert.True(again < 8, Where + " / left open: " + string.Join(", ", Open()));
                for (var pc = 0; pc < 2; pc++)
                {
                    for (var medium = 0; medium < Media; medium++)
                    {
                        rig.Rig.Pc = pc;
                        PutIn(medium);
                        _did += " || PC " + pc + " meets " + medium + ":";
                        await ConnectAsync(cuts: false);
                        AssertAllThere();
                    }
                }
            }
        }

        private List<FilesRecord> Open()
        {
            var before = rig.Rig.Pc;
            var open = new List<FilesRecord>();
            for (var pc = 0; pc < 2; pc++)
            {
                rig.Rig.Pc = pc;
                open.AddRange(rig.Open);
            }

            rig.Rig.Pc = before;
            return open;
        }

        private void PutIn(int medium)
        {
            if (root == Card)
            {
                _cards[_medium] = rig.Bay.Cards[0] ?? _cards[_medium];
                rig.Bay.Cards[0] = _cards[medium] ??= new FakeCard();
            }
            else if (root == Stick)
            {
                _sticks[_medium] = rig.All(Stick);
                _folders[_medium] = [.. rig.Bay.PathFolders.Where(folder => folder.StartsWith(Stick, StringComparison.Ordinal))];
                foreach (var path in _sticks[_medium].Keys)
                {
                    rig.Bay.PathFiles.Remove(path);
                }

                rig.Bay.PathFolders.ExceptWith(_folders[_medium]);
                foreach (var (path, bytes) in _sticks[medium])
                {
                    rig.Bay.PathFiles[path] = bytes;
                }

                rig.Bay.PathFolders.UnionWith(_folders[medium]);
                rig.Rig.PutIn(medium == 0 ? CopyRig.Stick : CopyRig.AnotherStick);
            }

            _medium = medium;
        }

        private byte[] Fresh() => Made(Math.Max(1, Sizes[_random.Next(Sizes.Length)]), (seed * 1000) + ++_made);

        private byte[] Ever(byte[] bytes)
        {
            _ever.Add(bytes);
            return bytes;
        }

        // A file by its name in any case, as the stick finds it.
        private string? There(string name) => rig.All(root).Keys.FirstOrDefault(path => path.Equals(root + name, StringComparison.OrdinalIgnoreCase));

        private async Task ChangeAsync()
        {
            // Another PC can't know of a pair: Windows checks the stick first there.
            if (_pair is { } pair && pair.Medium == _medium && pair.Pc != rig.Rig.Pc)
            {
                Check(pair.From, pair.To);
            }

            var there = Names.Where(name => There(name) is not null).ToList();
            var name = Names[_random.Next(Names.Length)];
            var path = root + name;
            var spelled = root == Stick && _random.Next(3) == 0 ? root + name.ToLowerInvariant() : path;
            var what = _random.Next(8);
            var before = rig.Open.Select(record => record.Id).ToHashSet();
            var cut = _random.Next(5) == 0 ? int.MaxValue : _random.Next(1, 14);
            if (what == 7 && There(name) is { } written)
            {
                // A game or a launcher writes the file itself; what it had is that program's to lose.
                _did += " the PS2 writes " + name;
                var old = rig.Get(written)!;
                Array.ForEach(rig.All(root).Where(file => ReferenceEquals(file.Value, old)).Select(file => file.Key).ToArray(), file => rig.Set(file, [.. old]));
                rig.Set(written, Ever(Fresh()));
                _ever.RemoveAll(each => each.AsSpan().SequenceEqual(old));
                return;
            }

            _did += " cut @" + (cut == int.MaxValue ? "never" : cut);
            FilesResult result;
            string? from = null;
            string? to = null;
            if (what == 6 && rig.All(root).Keys.Any(file => file.StartsWith(root + "CFG/", StringComparison.Ordinal)))
            {
                _did += " delete CFG";
                rig.Bay.CutAfterSteps(cut);
                result = await rig.DeleteAsync(root + "CFG");
            }
            else if (what == 5 && there.Count > 0)
            {
                from = There(there[_random.Next(there.Count)])!;
                _did += " delete " + from[root.Length..];
                rig.Bay.CutAfterSteps(cut);
                result = await rig.DeleteAsync(from);
                from = null;
            }
            else if (what == 4 && there.Count is > 0 and < 3)
            {
                from = There(there[_random.Next(there.Count)])!;
                to = root + Names.Except(there).First();
                _did += " rename " + from[root.Length..] + " to " + to[root.Length..];
                rig.Bay.CutAfterSteps(cut);
                result = await rig.RenameAsync(from, to[root.Length..]);
            }
            else
            {
                var bytes = Fresh();
                _did += " send " + spelled[root.Length..] + " " + bytes.Length;
                rig.Bay.CutAfterSteps(cut);
                result = await rig.SendAsync(spelled, bytes);
                if (There(name) is { } now && rig.Get(now)!.AsSpan().SequenceEqual(bytes))
                {
                    Ever(bytes);
                }
            }

            rig.NoCut();
            _did += " (" + result.News.Kind + ")";
            foreach (var record in rig.Open.Where(record => !before.Contains(record.Id)))
            {
                _of[(rig.Rig.Pc, record.Id)] = _medium;
            }

            if (from is not null && rig.IsTwin(from, to!))
            {
                _pair = (rig.Rig.Pc, _medium, from, to!);
            }
        }

        // Windows' check gives each of two names clusters of its own.
        private void Check(string one, string other)
        {
            if (rig.IsTwin(one, other))
            {
                rig.Set(other, [.. rig.Get(other)!]);
            }

            _pair = null;
        }

        private async Task ConnectAsync(bool cuts)
        {
            var before = rig.All(root);
            var finds = await rig.FindAsync();
            var after = rig.All(root);
            Assert.True(
                rig.Changes() == 0 && before.Count == after.Count && before.All(file => ReferenceEquals(after[file.Key], file.Value)), Where + " / a Connect wrote");
            foreach (var find in finds)
            {
                Assert.True(find.Check is null, Where);
                var mine = root != Card || _of[(rig.Rig.Pc, find.Record.Id)] == _medium;
                Assert.True(mine || find.Unsure, Where + " / sure of another card: " + find.News);
                if (!mine || (cuts && _random.Next(3) == 0))
                {
                    _did += " > no";
                    continue;
                }

                await AnswerAsync(find, cuts);
                AssertAllThere();
            }
        }

        private async Task AnswerAsync(FilesFind find, bool cuts)
        {
            _did += " > " + find.News.Headline;
            if (find.Pair)
            {
                var (one, other) = (find.Record.Ps2Path, find.Record.NewPath);
                foreach (var name in other is null ? new[] { one + ".bak", one + ".part" } : [other])
                {
                    if (There(one[root.Length..]) is { } a && There(name[root.Length..]) is { } b)
                    {
                        Check(a, b);
                    }
                }

                await rig.Runner.LeaveFindAsync(find);
            }
            else if (find.RestoresVersion)
            {
                rig.Bay.CutAfterSteps(cuts && _random.Next(2) == 0 ? _random.Next(1, 14) : int.MaxValue);
                var result = await rig.RestoreAsync(find);
                rig.NoCut();
                _did += " " + result.News.Kind;
            }
            else if (find.Restore is not null)
            {
                rig.Bay.CutAfterSteps(cuts && _random.Next(2) == 0 ? _random.Next(1, 14) : int.MaxValue);
                var before = rig.Open.Select(record => record.Id).ToHashSet();
                var result = await rig.PutBackAsync(find);
                rig.NoCut();
                _did += " " + result.News.Kind;
                foreach (var record in rig.Open.Where(record => !before.Contains(record.Id)))
                {
                    _of[(rig.Rig.Pc, record.Id)] = _medium;
                }
            }
            else if (find.Unsure)
            {
                await rig.Runner.LeaveFindAsync(find);
            }
        }

        private void AssertAllThere()
        {
            var there = rig.All(root).Values.ToList();
            if (root != Disk)
            {
                var medium = _medium;
                PutIn(1 - medium);
                there.AddRange(rig.All(root).Values);
                PutIn(medium);
            }

            there.AddRange(rig.KeptOn(0).Concat(rig.KeptOn(1)).Select(File.ReadAllBytes));
            Assert.All(_ever, bytes => Assert.True(there.Exists(each => each.AsSpan().SequenceEqual(bytes)), Where + " / lost one of " + bytes.Length));
            foreach (var ((medium, name), bytes) in _others)
            {
                Assert.True(medium != _medium || rig.Get(root + name)?.AsSpan().SequenceEqual(bytes) == true, Where + " / " + name);
            }
        }
    }
}
