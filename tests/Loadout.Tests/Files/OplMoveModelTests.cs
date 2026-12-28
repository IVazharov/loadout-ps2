using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// What a year with OPL's partition may be, sixty times at random: it moves and goes back, games save in it, the start-up menu is edited, old
/// partitions go, OPL's setting is lost, reset or can't be read, and the PS2, the network or this PC go off in the middle of anything. On some
/// PS2s the new partitions lie past 128 GiB, and on some of those the start-up menu can't read them; some have that menu on a memory card, which is
/// taken out now and then. After each step and the Connect that follows
/// it, nothing that was ever OPL's is gone unasked, what was said is so, and that very menu starts Loadout Bay and OPL.
/// </summary>
public sealed partial class OplMoveModelTests
{
    private const int Runs = 60;
    private const int Steps = 16;

    [Fact]
    public async Task WhateverHappensNothingOfOplsIsLost()
    {
        var failed = new ConcurrentQueue<string>();
        await Parallel.ForEachAsync(Enumerable.Range(1, Runs), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (seed, _) =>
        {
            using var life = new Life(seed);
            try
            {
                await life.LiveAsync(Steps);
            }
            catch (Exception ex)
            {
                failed.Enqueue($"Seed {seed}, after {string.Join(", ", life.Did)}: {ex.Message.ReplaceLineEndings(" ")} LOG {string.Join(" / ", life.Log.TakeLast(5))}\n{ex}");
            }
        });
        Assert.True(
            failed.IsEmpty, $"{failed.Count} of {Runs} went wrong.\n" + string.Join('\n', failed.Select(each => each.Split('\n')[0].TrimEnd())) + "\n\n" + failed.FirstOrDefault());
    }

    // One PS2 and its owner.
    private sealed partial class Life(int seed) : IDisposable
    {
        private readonly OplLookRig _rig = new();
        private readonly Random _random = new(seed);

        // What each partition that is or was OPL's holds. One is here from when it is whole until its removal was asked for.
        private readonly Dictionary<string, IReadOnlyList<string>> _whole = new(StringComparer.Ordinal);

        // What one of them held at some time: a copy is of then, though a game saved again before the PS2 was connected.
        private readonly List<IReadOnlyList<string>> _ever = [];

        // The one OPL uses, or used before its setting was lost.
        private string _home = "+OPL";

        // OPL's partition and all partitions there as the last move or switch was asked for: one that never began has no record on the disk to go by.
        private (string Home, HashSet<string> Partitions) _asked = ("+OPL", []);
        private int _made;

        // Whether the new partitions lie past 128 GiB; whether the start-up menu's launcher reads those, and whether it started the Loadout Bay that runs.
        private readonly bool _far = seed % 2 == 0;
        private bool _reachesAll = true;
        private bool _byTheMenu = true;

        // Whether the start-up menu is on a memory card, and what is on that while it is out.
        private readonly bool _onCard = seed % 5 is 1 or 2;
        private Dictionary<string, byte[]>? _out;

        public List<string> Did { get; } = [];

        public IReadOnlyList<string> Log => _rig.Opl.Rig.Log.Recent;

        private FakeLoadoutBay Bay => _rig.Bay;

        public void Dispose() => _rig.Dispose();

        public async Task LiveAsync(int steps)
        {
            _rig.Opl.RestartWait = TimeSpan.FromMilliseconds(400);
            Bay.WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"));
            if (_far)
            {
                Bay.Disk = new BayFreeSpace(300UL << 21, 0);
                Bay.Partitions!.Add(new("PP.SLUS-20312..GAME", 140 * 1024, FakePartitionKind.Game));
                _reachesAll = seed % 4 == 0;
                Did.Add(_reachesAll ? "past 128 GiB" : "past 128 GiB, which the menu can't read");
            }

            // Loadout Bay keeps the partition it runs from.
            var verdicts = Bay.PartitionVerdicts;
            Bay.PartitionVerdicts = name => Bay.BayFile?.StartsWith("hdd0:" + name + "/", StringComparison.Ordinal) == true
                ? new BayVerdict(BayPathClass.Never, "Loadout Bay runs from this partition, so Loadout keeps it.") : verdicts(name);
            if (_onCard)
            {
                var launcher = "launcher=fmcb|" + FreeHdBootCnf + "\n";
                Bay.WithCard(1).WithFile(OplRunRig.CardMenu, Bay.PathFiles[FreeHdBootCnf]);
                Bay.PathFiles.Remove(FreeHdBootCnf);
                Assert.Contains(launcher, Bay.ConsoleInfo, StringComparison.Ordinal);
                Bay.ConsoleInfo = Bay.ConsoleInfo.Replace(launcher, CardLauncher, StringComparison.Ordinal);
                Did.Add("started by a memory card");
            }

            Holds("+OPL");
            for (var step = 0; step < steps; step++)
            {
                await ActAsync();
                await ConnectAsync();
            }

            // In the end the PS2 is on, its disk is read, and one Connect more finds nothing left to clear up.
            Bay.OplSettingUnreadable = false;
            await ConnectAsync(calm: true);
            Assert.False((await _rig.InfoAsync()).OplMove?.Now is OplMoveNow.Stopped or OplMoveNow.Switched, "A cut change isn't cleared up.");
        }

        private async Task ActAsync()
        {
            Bay.OplSettingUnreadable = false;
            _rig.Opl.Rig.Clock.Advance(TimeSpan.FromDays(_random.Next(5)));
            var finding = _rig.Look.FindingOf((await _rig.InfoAsync()).ConsoleKey);
            if (finding is { Act: not OplFindingAct.None } && _random.Next(2) == 0)
            {
                await AnswerAsync(finding);
                return;
            }

            if (_onCard && _random.Next(4) == 0)
            {
                TakeCard(_out is null);
            }

            // Past 128 GiB it is about how the PS2 was started, and what goes on the word of a person.
            if (_far && _whole.Keys.Count(Has) > 1 && _random.Next(3) > 0)
            {
                if (_random.Next(2) == 0)
                {
                    StartByHand();
                }
                else
                {
                    await RemoveAsync(null);
                }

                return;
            }

            switch (_random.Next(17))
            {
                case <= 2:
                    await MoveAsync();
                    break;
                case 3:
                    await SwitchAsync(null);
                    break;
                case 4 or 5:
                    Save();
                    break;
                case 6:
                    await LoadoutWritesAsync();
                    break;
                case 7:
                    EditMenu();
                    break;
                case 8 or 12 or 13 or 14:
                    await RemoveAsync(null);
                    break;
                case 15:
                    StartByHand();
                    break;
                case 9:
                    LoseSetting();
                    break;
                case 10:
                    Did.Add("the setting can't be read");
                    Bay.OplSettingUnreadable = true;
                    await LoadoutWritesAsync();
                    break;
                default:
                    Did.Add("the PS2 off and on");
                    PowerOn();
                    break;
            }
        }

        // ---- What a person does ----

        private async Task MoveAsync()
        {
            Did.Add("move");
            await _rig.Opl.ReadAsync();
            OplMovePlan plan;
            using (var bay = await _rig.Opl.Rig.ConnectAsync())
            {
                plan = await OplMovePlans.PlanAsync(bay, _rig.Opl.Context, 0, false, OplMovePlans.LookAtMenus, null, CancellationToken.None);
            }

            if (plan.Refusal is { } refusal)
            {
                Did.Add("refused: " + refusal.News.Detail);
                return;
            }

            Asks();
            await RunAsync(ct => _rig.Opl.MoveAsync(plan, plan.Sizes[0], ct: ct));
        }

        private async Task SwitchAsync(string? to)
        {
            to ??= _whole.Keys.Where(name => name != _home).OrderBy(_ => _random.Next()).FirstOrDefault();
            if (to is null)
            {
                return;
            }

            Did.Add("switch to " + to);
            var plan = await _rig.Opl.PlanSwitchAsync(to);
            if (plan.Refusal is { } refusal)
            {
                Did.Add("refused: " + refusal.News.Detail);
                return;
            }

            Asks();
            await RunAsync(ct => _rig.Opl.SwitchAsync(plan, ct));
        }

        private void Asks() => _asked = (_home, [.. Bay.Partitions!.Select(partition => partition.Name)]);

        // A run as the Files tab makes one, which goes to its end, or in which the PS2, the connection or Loadout ends at a random step, or
        // the person presses Cancel.
        private async Task RunAsync(Func<CancellationToken, Task<FilesResult>> run)
        {
            using var stop = new CancellationTokenSource();
            using var closes = new CancellationTokenSource();
            var how = _random.Next(6);
            var at = _random.Next(1, 70);
            Did.Add(how switch { 0 or 1 => "to its end", 2 or 3 => "the PS2 off at " + at, 4 => "Loadout closed at " + at, _ => "the connection lost or Cancel at " + at });
            var lost = _random.Next(2) == 0;
            if (how is 2 or 3)
            {
                Bay.CutOplJobAfter(at);
            }
            else if (how >= 4)
            {
                Bay.AfterOplStep = _ =>
                {
                    if (--at == 0)
                    {
                        if (how == 4)
                        {
                            closes.Cancel();
                        }
                        else if (lost)
                        {
                            Bay.DropConnection();
                        }
                        else
                        {
                            stop.Cancel();
                        }
                    }
                };
            }

            _byTheMenu = false;
            _rig.Opl.Leaves = closes.Token;
            var key = _rig.Opl.Setup!.Info.ConsoleKey;
            var result = await run(stop.Token);
            (_rig.Opl.Leaves, Bay.AfterOplStep) = (CancellationToken.None, null);
            Did.Add("\"" + result.News.Headline + "\"");
            if (how == 4)
            {
                // The PS2 goes on alone, and the next Loadout knows of it only by a Connect.
                _rig.Restart();
                Bay.StepOplJob(100_000);
            }
            else
            {
                _rig.Look.Ran(key, result);
            }

            Bay.CutOplJobAfter(int.MaxValue);
            if (how != 4 && Bay.OplJobRuns)
            {
                // It goes on without this PC. A Connect meanwhile says so, and changes nothing.
                Did.Add("it goes on");
                _rig.Clear();
                var meanwhile = await _rig.LookAsync(_rig.Opl.Setup.Info with { OplMove = OplMoveRecord.Parse("unread") });
                Assert.True(meanwhile == OplFinding.Running || !Bay.OplJobRuns, "The PS2 changes OPL's partition, and Loadout says " + meanwhile);
                Assert.Empty(_rig.Settles());
                if (_random.Next(2) == 0)
                {
                    Bay.StepOplJob(100_000);
                }
                else
                {
                    Bay.StepOplJob(_random.Next(1, 40));
                    PowerOn();
                }
            }
            else if (how is 2 or 3 || _random.Next(3) == 0)
            {
                PowerOn();
            }
        }

        // The button of what the Connect found.
        private async Task AnswerAsync(OplFinding finding)
        {
            Did.Add(finding.Act.ToString());
            switch (finding.Act)
            {
                case OplFindingAct.SwitchTo:
                    await SwitchAsync(finding.To);
                    break;
                case OplFindingAct.TryAgain:
                    await (finding.To is { } to ? SwitchAsync(to) : MoveAsync());
                    break;
                case OplFindingAct.Finish:
                    var plan = await _rig.Opl.PlanFinishAsync();
                    if (plan.Refusal is not null)
                    {
                        // The last Connect couldn't look, as while a game installs: by the next one it isn't offered any more.
                        await ConnectAsync(calm: true);
                        Assert.True(_rig.Look.FindingOf((await _rig.InfoAsync()).ConsoleKey)?.Act != OplFindingAct.Finish, "Finish was offered, and is refused: " + plan.Refusal.News.Detail);
                        break;
                    }

                    await RunAsync(ct => _rig.Opl.FinishAsync(plan, ct));
                    break;
                case OplFindingAct.Choose:
                    await _rig.Opl.ReadAsync();
                    var key = _rig.Opl.Setup!.Info.ConsoleKey;
                    var choice = await _rig.Opl.Runner.PlanChooseOplAsync(_rig.Opl.Context, _rig.Look.LastOf(key), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
                    Assert.True(choice.Refusal is null, "The choice was offered, and is refused: " + choice.Refusal?.News.Detail);

                    // The one with the newest saves is the one it proposes.
                    Assert.Equal(_home, choice.Partitions[0]);
                    var result = await _rig.Opl.Runner.ChooseOplAsync(_rig.Opl.Context, choice, _home, new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
                    Assert.Equal(CardNewsKind.Ok, result.News.Kind);
                    _rig.Look.Ran(key, result);
                    break;
                case OplFindingAct.RemoveOld when _random.Next(3) > 0:
                    await RemoveAsync(finding.To);
                    break;
                default:
                    _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);
                    break;
            }
        }

        // A game saves on its card, in the partition OPL itself goes by.
        private void Save()
        {
            var name = "VMC/SLUS_200.0" + _random.Next(1, 4) + "_0.bin";
            if (!Has(OplsOwn) || !_whole.ContainsKey(OplsOwn))
            {
                return;
            }

            Did.Add("a save in " + OplsOwn);
            Bay.PathFiles["hdd0:" + OplsOwn + "/" + name] = FakeLoadoutBay.MadeBytes(++_made, 2_000);
            Holds(OplsOwn);
        }

        // A game's settings, as the Installed Games page writes them: into the partition OPL uses, or not at all.
        private async Task LoadoutWritesAsync()
        {
            var name = "SLUS_200.0" + _random.Next(1, 4) + ".cfg";
            Did.Add("Loadout writes " + name);
            using var bay = await _rig.Opl.Rig.ConnectAsync();
            var path = "hdd0:" + (await bay.GetConsoleInfoAsync()).OplPartition + "/CFG/" + name;
            try
            {
                await bay.WritePathAsync(path, Encoding.ASCII.GetBytes("$DMA=" + (++_made) + "\r\n"), confirmed: true);
            }
            catch (LoadoutBayException ex) when (ex.WaitsForOpl)
            {
                Did.Add("waits");
                return;
            }

            Assert.True(path.StartsWith("hdd0:" + _home + "/", StringComparison.Ordinal), "Loadout wrote " + path + " while OPL is on " + _home + ".");
            Holds(_home);
        }

        // Another program orders the menu anew, or puts an old partition's programs in it again. An item starts something that is there.
        private void EditMenu()
        {
            string Any(string file) => _whole.Keys.Where(name => Bay.PathFiles.ContainsKey("hdd0:" + name + file) && Reads(name)).OrderBy(_ => _random.Next()).First();
            var bay = "Loadout Bay|hdd0:" + Any(OplRunRig.BayPath) + ":pfs:" + OplRunRig.BayPath;
            var opl = "Open PS2 Loader|hdd0:" + Any("/APPS/OPL/OPNPS2LD.ELF") + ":pfs:/APPS/OPL/OPNPS2LD.ELF";
            Did.Add("the menu: " + bay);
            TakeCard(false);
            Bay.PathFiles[_onCard ? OplRunRig.CardMenu : FreeHdBootCnf] = Latin1(MenuText(_random.Next(2) == 0 ? [bay, opl] : [opl, bay]));
        }

        private const string CardLauncher = "launcher=fmcb|" + OplRunRig.CardMenu + "\n";

        // The memory card that starts the PS2 is taken out, or put back in.
        private void TakeCard(bool takesOut)
        {
            if (!_onCard || takesOut == _out is not null)
            {
                return;
            }

            Did.Add(takesOut ? "the card out" : "the card in");
            if (_out is { } card)
            {
                foreach (var (path, content) in card)
                {
                    Bay.WithFile(path, content);
                }

                Bay.ConsoleInfo += CardLauncher;
                _out = null;
                return;
            }

            _out = Bay.PathFiles.Where(file => file.Key.StartsWith("mc0:", StringComparison.Ordinal)).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
            foreach (var path in _out.Keys)
            {
                Bay.PathFiles.Remove(path);
            }

            Bay.PathFolders.RemoveWhere(path => path.StartsWith("mc0:", StringComparison.Ordinal));
            Assert.Contains(CardLauncher, Bay.ConsoleInfo, StringComparison.Ordinal);
            Bay.ConsoleInfo = Bay.ConsoleInfo.Replace(CardLauncher, string.Empty, StringComparison.Ordinal);
        }

        private async Task RemoveAsync(string? name)
        {
            var names = Bay.Partitions!.Select(partition => partition.Name).Where(each => each.StartsWith("+OPL", StringComparison.Ordinal)).ToList();
            var others = names.Where(each => each != _home).ToList();
            name ??= others.Count > 0 && _random.Next(6) > 0 ? others[_random.Next(others.Count)] : names[_random.Next(names.Count)];
            Did.Add("remove " + name);
            await _rig.Opl.ReadAsync();
            var (place, lines, runner) = (new Place(PlaceKind.Partition, name), new InlineProgress<CardNews>(_ => { }), _rig.Opl.Runner);
            if (OldOplRemoval.IsOld(name, _rig.Opl.Setup!.Info))
            {
                await RemoveOldAsync(name);
                return;
            }

            var plan = await runner.PlanRemovePartitionAsync(place, _rig.Opl.Context, lines, CancellationToken.None, null);
            if (plan.Question is null)
            {
                Did.Add("refused: " + (plan.Off ?? plan.Refusal?.News.Detail));
                return;
            }

            var saves = SavesIn(name);
            Removed(name, saves, await runner.RemovePartitionAsync(plan, new FileAnswer(0, 0, string.Empty), lines, CancellationToken.None));
            if (Started("Open PS2 Loader", "/APPS/OPL/OPNPS2LD.ELF") is null)
            {
                // Its question named the item that starts from there, and the person starts OPL from another one.
                Assert.Contains("Open PS2 Loader", string.Join('\n', plan.Question.Items ?? []), StringComparison.Ordinal);
                EditMenu();
            }
        }

        // One that OPL left: asked how the PS2 was started, the person says what is so, or that they aren't sure; and the run goes to its end, or
        // the PS2, the connection or the person ends it at any of its commands.
        private async Task RemoveOldAsync(string name)
        {
            var plan = await _rig.Opl.PlanRemoveOldAsync(name);
            while (plan.StartQuestion is { } question)
            {
                Did.Add(_byTheMenu ? "by the menu" : "not by the menu");
                var said = _random.Next(4) == 0 ? FilesTexts.StartNotSure : _byTheMenu ? FilesTexts.StartedAsThePs2Started : FilesTexts.StartedFromAProgram;
                plan = await _rig.Opl.PlanRemoveOldAsync(name, plan, new FileAnswer(0, question.Choices.ToList().IndexOf(said), string.Empty));
            }

            if (plan.Removal.Question is null)
            {
                Did.Add("refused: " + (plan.Removal.Off ?? plan.Removal.Refusal?.News.Detail));
                return;
            }

            var (saves, how, at) = (SavesIn(name), _random.Next(5), _random.Next(1, 120));
            using var stop = new CancellationTokenSource();
            Did.Add(how switch { 0 => "the PS2 off at command " + at, 1 => "the connection lost at command " + at, 2 => "Cancel at command " + at, _ => "to its end" });
            Bay.BeforeCommand = how > 2 ? null : _ =>
            {
                if (--at == 0)
                {
                    (how switch { 0 => PowerOn, 1 => Bay.DropConnection, _ => (Action)stop.Cancel })();
                }
            };
            var result = await _rig.Opl.RemoveOldAsync(plan, stop.Token);
            Bay.BeforeCommand = null;
            Removed(name, saves, result);
        }

        private List<KeyValuePair<string, byte[]>> SavesIn(string name) =>
            [.. Bay.PathFiles.Where(file => file.Key.StartsWith("hdd0:" + name + "/VMC/SLUS_", StringComparison.Ordinal))];

        private void Removed(string name, List<KeyValuePair<string, byte[]>> saves, FilesResult result)
        {
            Did.Add("\"" + result.News.Headline + "\"");
            _rig.Look.Ran(_rig.Opl.Setup!.Info.ConsoleKey, result);
            if (Has(name))
            {
                Assert.True(result.Removed is null, "It is told as removed, and is there.");
                return;
            }

            Assert.True(name != _home, "The partition OPL uses is gone.");
            Assert.All(saves, save => Assert.Equal(save.Value, File.ReadAllBytes(Path.Combine(result.ShowOnPc!, "VMC", save.Key[(save.Key.LastIndexOf('/') + 1)..]))));
            _whole.Remove(name);
        }

        // From wLaunchELF, whose driver reads the whole disk: a start that looks like the menu's own.
        private void StartByHand()
        {
            var name = _whole.Keys.Where(each => Bay.PathFiles.ContainsKey("hdd0:" + each + OplRunRig.BayPath)).OrderBy(_ => _random.Next()).First();
            Did.Add("Loadout Bay in " + name + " by wLaunchELF");
            Bay.StartedBy(BayStart.Launcher, name);
            _byTheMenu = Reads(name) && MenusBay == name;
        }

        // OPL writes its settings itself, or the disk loses them.
        private void LoseSetting()
        {
            var how = _random.Next(3);
            Did.Add(how switch { 0 => "OPL back on +OPL", 1 => "the setting gone", _ => "the setting empty" });
            if (how == 1)
            {
                Bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);
                return;
            }

            Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes(how == 0 ? "hdd_partition=+OPL\r\n" : "\r\n");
            if (how == 0 && !Has("+OPL"))
            {
                // OPL makes the partition it uses where there is none.
                Bay.Partitions!.Add(new("+OPL", 128));
                Bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/ART", "hdd0:+OPL/CFG", "hdd0:+OPL/VMC"]);
                Holds("+OPL");
            }
        }

        // The PS2's menu starts the first Loadout Bay of its item that is there.
        private void PowerOn()
        {
            TakeCard(false);
            Assert.True(MenusBay is not null, "No menu item starts Loadout Bay any more.");
            Bay.StartedBy(BayStart.Launcher, MenusBay);
            _byTheMenu = true;
        }

        // ---- The PS2 ----

        private string? Named => Bay.PathFiles.TryGetValue(FakeLoadoutBay.OplSettingPath, out var text) ? FakeOplRules.Partition(text) : null;

        // Where OPL itself keeps its files: what its setting names, else +OPL.
        private string OplsOwn => Named ?? "+OPL";

        private string? MenusBay => Started("Loadout Bay", OplRunRig.BayPath);

        // The partition of the first path of a menu item that its launcher reads and that holds the file.
        private string? Started(string item, string file) => Paths(item).Select(path => MenuPartition().Match(path)).Where(found => found.Success)
            .Select(found => found.Groups[1].Value).FirstOrDefault(name => Reads(name) && Bay.PathFiles.ContainsKey("hdd0:" + name + file));

        // The menu's paths for an item, also while its card is out.
        private string[] Paths(string item)
        {
            var menu = _onCard ? MenuFile.Parse(MenuFamily.FreeMcBoot, (_out ?? (IDictionary<string, byte[]>)Bay.PathFiles)[OplRunRig.CardMenu]) : MenuFile.Parse(MenuFamily.FreeHdBoot, Bay.PathFiles[FreeHdBootCnf]);
            return [.. menu.Items.Single(each => each.Name == item).Paths];
        }

        // Whether the menu's launcher reads a partition: all of it within the first 128 GiB, or with a driver of now.
        private bool Reads(string name)
        {
            var at = Bay.Partitions!.FindIndex(partition => partition.Name == name);
            return at >= 0 && (_reachesAll || Bay.Partitions.Take(at + 1).Sum(partition => (long)partition.Megabytes) <= 128 * 1024);
        }

        private void Holds(string name) => _ever.Add(_whole[name] = OplDisk.Of(Bay, name));

        private bool Has(string name) => Bay.Partitions!.Exists(partition => partition.Name == name);

        // ---- The Connect, and what has to hold after it ----

        // Sometimes another PC installs a game meanwhile, or the PS2 goes off in the clear-up; not where it is to be a calm one.
        private async Task ConnectAsync(bool calm = false)
        {
            Bay.InstallOpen = !calm && _random.Next(8) == 0;
            var cut = !calm && _random.Next(5) == 0 ? _random.Next(1, 12) : 0;
            if (cut > 0)
            {
                Bay.CutOplJobAfter(cut);
            }

            _rig.Clear();
            var cuts = Bay.WasCut;
            await _rig.ConnectAsync();
            Assert.Empty(_rig.Changes());
            Bay.CutOplJobAfter(int.MaxValue);
            if (cut > 0 && Bay.WasCut && !cuts)
            {
                Did.Add("off in the clear-up");
            }

            if (cut > 0)
            {
                PowerOn();
                await _rig.ConnectAsync();
            }

            Bay.InstallOpen = false;
            _home = Named ?? _home;
            var info = await _rig.InfoAsync();
            var finding = _rig.Look.FindingOf(info.ConsoleKey);
            IsWhole(info);
            if (finding is not null)
            {
                IsTrue(finding, info);
            }

            if (_random.Next(6) == 0)
            {
                Did.Add("Loadout again");
                _rig.Restart();
            }
        }

        private void IsWhole(BayConsoleInfo info)
        {
            // Each partition that was ever whole is there with all it had, and OPL's own is one of them.
            foreach (var (name, had) in _whole)
            {
                Assert.True(Has(name), name + " is gone, and nobody asked for that.");
                Assert.True(had.SequenceEqual(OplDisk.Of(Bay, name)), name + " isn't what it was:\n" + string.Join('\n', had.Except(OplDisk.Of(Bay, name)).Concat(OplDisk.Of(Bay, name).Except(had).Select(line => "+ " + line))));
            }

            foreach (var name in Bay.Partitions!.Select(partition => partition.Name).Where(name => name.StartsWith("+OPL", StringComparison.Ordinal) && !_whole.ContainsKey(name)).ToList())
            {
                var has = OplDisk.Of(Bay, name);
                if (name != _home && !(info.OplMove is { Now: OplMoveNow.Ended, NewOne: OplNewPartition.Kept } kept && kept.To == name))
                {
                    // One that OPL never used and nobody is offered: what a cut left, until it is cleared up.
                    continue;
                }

                Assert.True(_ever.Any(has.SequenceEqual), "The copy in " + name + " isn't whole, and OPL uses it or may.");
                _whole[name] = has;
            }

            Assert.True(_whole.ContainsKey(_home), "OPL uses " + _home + ", which isn't whole.");
            Assert.True(info.OplSetting != OplSetting.Named || info.OplPartition == _home, "Loadout goes by " + info.OplPartition + ", and OPL's files are in " + _home + ".");
            Assert.True(MenusBay is not null, "No menu item starts Loadout Bay any more.");
            Assert.True(Started("Open PS2 Loader", "/APPS/OPL/OPNPS2LD.ELF") is not null, "No menu item starts OPL any more.");
        }

        private void IsTrue(OplFinding finding, BayConsoleInfo info)
        {
            var (headline, detail, record) = (finding.News.Headline, finding.News.Detail, info.OplMove);
            var said = headline + ". " + detail;
            void So(string part, Func<bool> so) => Assert.True(!said.Contains(part, StringComparison.Ordinal) || so(), "It isn't so: " + said + "\n" + record);
            So("the unfinished copy is gone", () => !Has(record!.To));
            So(" is ready: switch OPL to it", () => _whole.ContainsKey(record!.To));
            So("OPL's partition wasn't changed", () => _home == (finding.Asked is null ? record!.From : _asked.Home));
            So("before the PS2 changed anything", () => finding.Asked is not null && _home == _asked.Home && Bay.Partitions!.All(partition => _asked.Partitions.Contains(partition.Name)));
            So("OPL still uses its old partition", () => _home == record!.From);
            So("OPL uses its new partition", () => _home == info.OplPartition && info.OplLeft.Count > 0);
            So("OPL's partition is ", () => _home == record!.To && record.End == OplMoveEnd.Done);
            So("OPL is back on its old partition", () => _home == info.OplPartition && _home != record!.To);
            So("can't tell where OPL keeps its files", () => Bay.OplSettingUnreadable);
            So("OPL's old partition can go", () => finding.To is { } old && old != _home && _whole.ContainsKey(old) && Bay.PathFiles.ContainsKey("hdd0:" + _home + OplRunRig.BayPath));
            So("OPL's setting is lost", () => Named is null && !Bay.OplSettingUnreadable);
            foreach (Match name in PartitionName().Matches(said))
            {
                var unfinished = said.Contains("The unfinished copy, " + name.Value + ", is still there", StringComparison.Ordinal);
                Assert.True(
                    Has(name.Value) && (unfinished != _whole.ContainsKey(name.Value) || said.Contains("begins with", StringComparison.Ordinal)), name.Value + " isn't there as told: " + said);
            }

            Assert.True(finding.To is null || _whole.ContainsKey(finding.To), "OPL is offered " + finding.To + ", which isn't whole.");
            Assert.Equal(finding.Act == OplFindingAct.Choose, info.OplSetting == OplSetting.Lost);
        }

        [GeneratedRegex(@"^hdd0:(\+[^:]+):pfs:/APPS/")]
        private static partial Regex MenuPartition();

        [GeneratedRegex(@"\+OPL\d*")]
        private static partial Regex PartitionName();
    }
}
