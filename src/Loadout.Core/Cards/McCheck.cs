namespace Loadout.Cards;

/// <summary>
/// Whether a card is whole. <see cref="Ok"/> false means the card is only read, and <see cref="Problem"/> then says why (for
/// the log: it names no file). <see cref="MultiInstall"/>: FreeMcBoot is on it for several PS2 models, its folders' files
/// sharing their clusters. <see cref="CutWrite"/>: a write to the card was cut short, by its backup block's mark.
/// </summary>
public sealed record McCheckResult(bool Ok, string? Problem, bool MultiInstall, bool CutWrite);

/// <summary>
/// Checks a card from end to end: every chain ends, no cluster is in two (but for a multi-install's, between FreeMcBoot's
/// folders), sizes match their chains, entries are those MCMAN makes, the free clusters add up, the bad-block list is kept,
/// the ECC of the pages read matches, and no write was cut short. Each cluster is looked at once, whatever the entries say.
/// </summary>
internal sealed class McCheck
{
    internal const string EccProblem = "A page is damaged: its error-correcting bytes don't match.";

    private const string SharedProblem = "A cluster is in two files or folders.";

    private readonly McListing _card;

    // Each cluster's owner by its number from 1, 0 for none.
    private readonly int[] _owners;
    private readonly List<Owner> _all = [];
    private string? _problem;
    private bool _multiInstall;

    private McCheck(McListing card)
    {
        _card = card;
        _owners = new int[card.Fat.Count];
    }

    internal static McCheckResult Of(McListing card) => new McCheck(card).Run();

    private McCheckResult Run()
    {
        if (_card.CutWrite)
        {
            Fail("A write to the card was cut short.");
        }

        if (!_card.PlacesFit)
        {
            Fail("The FAT or a backup block isn't where a card keeps it.");
        }

        // MCMAN reads the root folder at cluster 0, whatever the superblock says.
        if (_card.Superblock.Root != 0)
        {
            Fail("The root folder isn't where a card keeps it.");
        }

        if (!_card.EccMatches)
        {
            Fail(EccProblem);
        }

        CheckFolders();
        CheckFat();

        // Each folder once: a damaged card may name one again and again.
        _multiInstall |= _card.Root.Items.Where(item => IsNamed(item, "SYS-CONF")).Select(item => item.Folder).Distinct()
            .Any(folder => folder?.Items.Any(file => IsNamed(file, "FMCBUINST.dat") || IsNamed(file, "uninstall.dat")) == true);
        return new McCheckResult(_problem is null, _problem, _multiInstall, _card.CutWrite);
    }

    private void CheckFolders()
    {
        var root = _card.Root;
        CheckReads(root);
        Claim(new Owner(_card.Superblock.Root, root.Count, IsFolder: true, FreeMcBoot: false), root.Chain);
        var folders = new Stack<(McFolder Folder, bool FreeMcBoot)>([(root, false)]);
        while (folders.TryPop(out var at))
        {
            foreach (var item in at.Folder.Items)
            {
                var freeMcBoot = at.FreeMcBoot || (at.Folder == root && item.Folder is not null && IsFreeMcBoots(item.Entry.Name));
                if (item.Folder is not null)
                {
                    // Also one whose clusters are another's, which Claim takes as a multi-install's.
                    CheckReads(item.Folder);
                }

                if (Claim(new Owner(item.First, item.Length, item.Folder is not null, freeMcBoot), item.Folder?.Chain) && item.Folder is not null)
                {
                    folders.Push((item.Folder, freeMcBoot));
                }
            }
        }
    }

    private void CheckReads(McFolder folder)
    {
        if (folder.Problem is not null || !folder.ReadsWhole)
        {
            Fail(folder.Problem ?? "A folder doesn't read whole.");
        }
    }

    // Takes a file's or folder's clusters for it (a folder's are followed already); false when its first one is another's.
    private bool Claim(Owner owner, McChain? folder)
    {
        if (owner.First < _owners.Length && _owners[(int)owner.First] is > 0 and var other)
        {
            if (owner.FreeMcBoot && owner == _all[other - 1])
            {
                _multiInstall = true;
            }
            else
            {
                Fail(SharedProblem);
            }

            return false;
        }

        _all.Add(owner);
        var chain = folder ?? McChain.Follow(_card.Fat, owner.First, owner.Needs + 1, _owners, _all.Count);
        if (chain.End is McChainEnd.MeetsAnother)
        {
            Fail(SharedProblem);
        }
        else if (chain.End is not (McChainEnd.Ends or McChainEnd.GoesOn))
        {
            Fail("A file's or folder's clusters don't end.");
        }
        else if (chain.End is McChainEnd.GoesOn || !owner.Fits(chain.Clusters.Count))
        {
            Fail(owner.IsFolder ? "A folder's entries and its clusters don't agree." : "A file's size and its clusters don't agree.");
        }

        foreach (var cluster in chain.Clusters)
        {
            if (_owners[cluster] != 0 && _owners[cluster] != _all.Count)
            {
                Fail(SharedProblem);
            }

            _owners[cluster] = _all.Count;
            if (_card.Superblock.IsBad(cluster))
            {
                Fail("The bad-block list isn't kept.");
            }
        }

        return true;
    }

    private void CheckFat()
    {
        for (var cluster = 0; cluster < _owners.Length; cluster++)
        {
            var entry = _card.Fat[cluster];
            var used = (entry & McLayout.InUse) != 0;
            var bad = _card.Superblock.IsBad(cluster);
            if (used && _owners[cluster] == 0 && !(bad && entry == McLayout.BadCluster))
            {
                Fail("The free clusters don't add up.");
            }

            if (!used && bad)
            {
                Fail("The bad-block list isn't kept.");
            }
        }
    }

    // The first problem is the one told.
    private void Fail(string problem) => _problem ??= problem;

    private static bool IsNamed(McItem item, string name) => string.Equals(item.Entry.Name, name, StringComparison.OrdinalIgnoreCase);

    // The folders FreeMcBoot's installer writes in a multi-install: every B?EXEC-*, B?DATA-SYSTEM, SYS-CONF, BOOT and APPS.
    private static bool IsFreeMcBoots(string folder) =>
        folder is "SYS-CONF" or "BOOT" or "APPS"
        || (folder.Length > 2 && folder[0] == 'B' && (folder[2..].StartsWith("EXEC-", StringComparison.Ordinal) || folder[2..] == "DATA-SYSTEM"));

    // Who has a cluster: a file or folder, by its first cluster and its size (a folder's is its entries). Two of FreeMcBoot's
    // that are the same in all of it share their clusters.
    private sealed record Owner(uint First, long Length, bool IsFolder, bool FreeMcBoot)
    {
        internal long Needs => McListing.ClustersFor(Length, IsFolder ? McLayout.EntriesPerCluster : McLayout.ClusterBytes);

        // MCMAN leaves a folder one cluster longer than its entries need when the card is full as it makes a folder in it, and
        // takes that cluster next.
        internal bool Fits(int clusters) => clusters == Needs || (IsFolder && clusters == Needs + 1);
    }
}
