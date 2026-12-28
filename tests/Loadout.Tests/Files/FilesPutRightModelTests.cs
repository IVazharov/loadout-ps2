using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>
/// Random changes of a few files, each cut short at a random step, then a Connect, then every find's Restore (cut short too, at
/// times): whatever happens, no content a file ever had is lost, the news say what is so, no other file changes, and a restored
/// name holds its old bytes. The seed of a case that fails is in its message.
/// </summary>
public sealed partial class FilesPutRightModelTests
{
    private const string Folder = "CFG";

    private static readonly string[] Names = ["A.BIN", "B.BIN", "K.ELF"];

    // The same size often, as two versions of a memory card's image have it.
    private static readonly int[] Sizes = [0, 900, 5000, 5000, 5000, 70_000, 70_000, 100_000];

    public static TheoryData<string, int> Cases()
    {
        var cases = new TheoryData<string, int>();
        foreach (var root in new[] { Disk, Stick, Card })
        {
            for (var seed = 1; seed <= 35; seed++)
            {
                cases.Add(root, seed);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task WhateverIsCutNothingIsLostAndTheNewsAreTrue(string root, int seed)
    {
        using var rig = new PutRightRig();
        await new Case(rig, root, seed).RunAsync();
    }

    private sealed class Case(PutRightRig rig, string root, int seed)
    {
        private readonly Random _random = new((seed * 7919) + root.Length);
        private readonly List<byte[]> _ever = [];
        private readonly Dictionary<string, byte[]> _others = [];
        private readonly Dictionary<string, byte[]?> _now = [];

        // What is in the folder, which only its own delete touches.
        private readonly Dictionary<string, byte[]> _folder = [];
        private byte[]? _sent;
        private string _did = string.Empty;
        private string _last = string.Empty;
        private int _made;

        public async Task RunAsync()
        {
            rig.Bay.KeepsAsBak = path => path.EndsWith("K.ELF", StringComparison.Ordinal);
            rig.Bay.DeletePlacesAReply = 2;
            foreach (var name in new[] { "other", "A", "Z/A.BIN" })
            {
                rig.Set(root + name, _others[root + name] = Fresh());
            }

            foreach (var name in Names.Where(_ => _random.Next(4) != 0))
            {
                rig.Set(root + name, Ever(Fresh()));
            }

            for (var i = 0; i < 4; i++)
            {
                var path = root + Folder + "/f" + i;
                rig.Set(path, _folder[path] = Made(30 + i, (seed * 1000) + ++_made));
            }

            for (var i = _random.Next(3, 6); i > 0; i--)
            {
                await ChangeAsync();
                AssertAllThere();
                await ConnectAsync();
                AssertAllThere();
                Assert.All(_others, file => Assert.True(Is(rig.Get(file.Key), file.Value), Where + " / " + file.Key));
            }
        }

        private string Where => root + " seed " + seed + ": " + _did;

        private static bool Is(byte[]? now, byte[]? bytes) => now is null || bytes is null ? now is null && bytes is null : now.AsSpan().SequenceEqual(bytes);

        private byte[] Fresh() => Made(Sizes[_random.Next(Sizes.Length)], (seed * 1000) + ++_made);

        private byte[] Ever(byte[] bytes)
        {
            _ever.Add(bytes);
            return bytes;
        }

        private async Task ChangeAsync()
        {
            foreach (var each in Names)
            {
                _now[root + each] = rig.Get(root + each);
            }

            var there = Names.Where(each => _now[root + each] is not null).ToList();
            var cut = _random.Next(5) == 0 ? int.MaxValue : _random.Next(1, 14);
            var name = Names[_random.Next(Names.Length)];
            var what = _random.Next(6);
            FilesResult result;
            if (what == 5 && _folder.Keys.All(path => rig.Get(path) is not null))
            {
                Doing("delete " + Folder, cut);
                result = await rig.DeleteAsync(root + Folder);
            }
            else if (what == 3 && there.Count > 0)
            {
                name = there[_random.Next(there.Count)];
                Doing("delete " + name, cut);
                result = await rig.DeleteAsync(root + name);
            }
            else if (what == 4 && there.Count is > 0 and < 3)
            {
                name = there[_random.Next(there.Count)];
                var to = Names.Except(there).First();
                Doing("rename " + name + " " + to, cut);
                result = await rig.RenameAsync(root + name, to);
            }
            else
            {
                var bytes = Fresh();
                Doing("send " + name + " " + bytes.Length, cut);
                _sent = bytes;
                result = await rig.SendAsync(root + name, bytes);
                if (Is(rig.Get(root + name), bytes))
                {
                    Ever(bytes);
                }
            }

            rig.NoCut();
            _did += " (" + result.News.Kind + ")";
        }

        private void Doing(string what, int cut)
        {
            _last = what + " ";
            _did += " | " + what + (cut == int.MaxValue ? string.Empty : " @" + cut);
            rig.Bay.CutAfterSteps(cut);
        }

        private async Task ConnectAsync()
        {
            for (var again = 0; ; again++)
            {
                Assert.True(again < 12, Where + " / never ends");
                if (root == Card && _random.Next(4) == 0)
                {
                    await WithAnotherCardAsync();
                }

                if (root == Stick && _random.Next(5) == 0)
                {
                    rig.Rig.PutIn(CopyRig.AnotherStick);
                    Assert.Empty(await rig.FindAsync());
                    rig.Rig.PutIn(CopyRig.Stick);
                }

                var before = rig.All(root);
                var finds = await rig.FindAsync();
                var after = rig.All(root);
                Assert.True(
                    rig.Changes() == 0 && before.Count == after.Count && before.All(file => ReferenceEquals(after[file.Key], file.Value)), Where + " / a Connect wrote");
                AssertTrue(finds);
                if (finds.Count == 0)
                {
                    Assert.True(rig.Open.Count == 0, Where + " / left open: " + string.Join(", ", rig.Open));
                    return;
                }

                foreach (var find in finds)
                {
                    await AnswerAsync(find);
                }
            }
        }

        private async Task AnswerAsync(FilesFind find)
        {
            var path = find.Record.Ps2Path;
            _did += " > " + find.News.Headline;
            Assert.True(find.Check is null, Where);
            if (find.RestoresVersion)
            {
                var cut = _random.Next(2) == 0 ? _random.Next(1, 14) : int.MaxValue;
                rig.Bay.CutAfterSteps(cut);
                var result = await rig.RestoreAsync(find);
                rig.NoCut();
                _did += ", restored " + result.News.Kind + (cut == int.MaxValue ? string.Empty : " @" + cut);
                Assert.True(cut < int.MaxValue || result.News.Kind == CardNewsKind.Ok, Where + " / " + result.News);
                Assert.True(result.News.Kind != CardNewsKind.Ok || Is(rig.Get(path), _now[path]), Where + " / not the old bytes");
            }
            else if (find.Restore is not null)
            {
                var result = await rig.PutBackAsync(find);
                Assert.True(result.News.Kind == CardNewsKind.Ok && _folder.All(file => Is(rig.Get(file.Key), file.Value)), Where + " / " + result.News);

                // The files that were there still are kept as .bak, as in any replace.
                foreach (var bak in _folder.Keys.Select(each => each + ".bak"))
                {
                    rig.Remove(bak);
                }
            }
            else if (find.News.Detail.Contains("It lists one file as ", StringComparison.Ordinal))
            {
                // Windows' check gives each name its own clusters; then the user deletes the second.
                rig.Remove(find.Record.NewPath ?? (rig.IsTwin(path, path + ".bak") ? path + ".bak" : path + ".part"));
            }
            else if (find.News.Detail.Contains("Delete only ", StringComparison.Ordinal))
            {
                rig.Remove(path);
            }
            else if (find.News.Detail.Contains("beside it, which may be unfinished", StringComparison.Ordinal))
            {
                rig.Remove(find.Record.NewPath!);
            }
            else
            {
                Assert.Fail(Where + " / unexpected: " + find.News);
            }
        }

        // The news against the PS2's own files; and what isn't whole is always told.
        private void AssertTrue(IReadOnlyList<FilesFind> finds)
        {
            foreach (var find in finds)
            {
                var path = find.Record.Ps2Path;
                var (now, detail) = (rig.Get(path), find.News.Detail);
                if (detail.Contains("It lists one file as ", StringComparison.Ordinal))
                {
                    Assert.True(
                        find.Record.NewPath is { } to ? rig.IsTwin(path, to) : rig.IsTwin(path, path + ".bak") || rig.IsTwin(path, path + ".part"), Where + " / no pair");
                }
                else if (find.News.Headline.StartsWith("Copying ", StringComparison.Ordinal))
                {
                    Assert.True(now is null || (!Is(now, _now[path]) && !Is(now, _sent)), Where + " / it is whole");
                    Assert.True(!detail.EndsWith("should still be on the PS2.", StringComparison.Ordinal) || Is(rig.Get(path + ".bak"), _now[path]), Where + " / not still there");
                }
                else if (find.News.Headline.StartsWith("Renaming ", StringComparison.Ordinal))
                {
                    Assert.True(Is(now, _now[path]) && rig.Get(find.Record.NewPath!) is not null, Where + " / not both there");
                }
                else if (find.Restore is not null)
                {
                    var left = _folder.Keys.Count(each => rig.Get(each) is not null);
                    Assert.True(
                        // An empty folder of a card may be another card's, which is only asked.
                        root == Card && left == 0 ? find.News.Kind == CardNewsKind.Info
                        : left is > 0 and < 4 ? detail.StartsWith(left + " of its 4 file", StringComparison.Ordinal) : left == 0 && detail.Contains("none of its 4 files", StringComparison.Ordinal),
                        Where + " / " + left + " left: " + detail);
                }
            }

            foreach (var name in Names)
            {
                var path = root + name;
                var now = rig.Get(path);
                var told = finds.Any(find => find.Record.Ps2Path == path || find.Record.NewPath == path);
                Assert.True(now is null || told || _ever.Exists(each => Is(now, each)), Where + " / " + name + " isn't whole, and nothing says so");
                Assert.True(
                    now is not { Length: > 0 } || told || !new[] { path + ".bak", path + ".part" }.Concat(Names.Select(other => root + other)).Any(other => rig.IsTwin(path, other)),
                    Where + " / " + name + " has a twin, untold");
                Assert.True(
                    now is not null || told || _now[path] is null || !_last.StartsWith("send " + name + " ", StringComparison.Ordinal), Where + " / " + name + " is gone, untold");
            }

            var inFolder = _folder.Keys.Count(path => rig.Get(path) is not null);
            Assert.True(inFolder is 0 or 4 || finds.Any(find => find.Record.Ps2Path == root + Folder), Where + " / a part of the folder is left, untold");
        }

        // Another card in the slot, with files of the same names: nothing on it is called cut short, and nothing is closed for it
        // but a file's delete, whose copy is on this PC.
        private async Task WithAnotherCardAsync()
        {
            var (mine, open) = (rig.Bay.Cards[0], rig.Open);
            var other = new FakeCard().WithFolder(Folder).WithFile(Folder + "/theirs", Fresh());
            foreach (var name in Names.Where(_ => _random.Next(2) == 0))
            {
                // Never empty: an empty file is the same on every card.
                other.WithFile(name, Made(800 + _made, (seed * 1000) + ++_made));
            }

            rig.Bay.Cards[0] = other;
            var finds = await rig.FindAsync();
            Assert.All(finds, find => Assert.True(find is { News.Kind: CardNewsKind.Info, Question: not null, Restore: null }, Where + " / another card: " + find.News));
            Assert.True(
                open.All(record => record.Change == FilesChange.Delete || rig.Open.Any(each => each.Id == record.Id)), Where + " / closed for another card");
            rig.Bay.Cards[0] = mine;
        }

        private void AssertAllThere()
        {
            var there = rig.All(root).Values.Concat(rig.KeptHere().Select(File.ReadAllBytes)).ToList();
            Assert.All(_ever.Concat(_folder.Values), bytes => Assert.True(there.Exists(each => Is(each, bytes)), Where + " / lost one of " + bytes.Length));
        }
    }
}
