using Loadout.Artwork;
using Loadout.Core;

namespace Loadout.Bay;

/// <summary>An installed game the Artwork page sends art for.</summary>
public sealed record ArtworkGame(DiscId DiscId, string Title);

/// <summary>One file to send: a cached image under one of the names OPL looks for in its ART folder.</summary>
public sealed record ArtworkFile(ArtworkGame Game, string RemoteName, CachedArtwork Cached);

/// <summary>What a send would do: the files to send, how many the PS2 already has, and the games with nothing cached.</summary>
public sealed record ArtworkPlan(IReadOnlyList<ArtworkFile> ToSend, int AlreadyOnPs2, IReadOnlyList<ArtworkGame> WithoutArt)
{
    public long Bytes => ToSend.Sum(file => (long)file.Cached.Content.Length);

    /// <summary>
    /// How many pictures have nothing to send, as they are there. A person counts pictures, and the first screenshot is one, under its two names
    /// (<see cref="OplArtNames.UploadFileNames"/>).
    /// </summary>
    public int PicturesThere { get; init; }

    /// <summary>
    /// How many pictures of <see cref="ToSend"/> go over another one that is there, the person's own not counted; one of the very size is the same.
    /// </summary>
    public int Replaces { get; init; }

    /// <summary>
    /// The files there that are own pictures the person has taken away since they were sent, where nothing on this PC goes in their place under that name.
    /// </summary>
    public IReadOnlyList<ArtworkGone> ToTakeAway { get; init; } = [];

    /// <summary>The pictures there that a person's own goes over and that this PC has nothing of: they are kept here first (<see cref="ArtworkBeneath"/>).</summary>
    public IReadOnlyList<ArtworkThere> ToKeep { get; init; } = [];

    /// <summary>The pictures there of kinds this PC has nothing of, neither the person's own nor another: nothing goes over them, and they stay.</summary>
    public IReadOnlyList<ArtworkThere> ThereStill { get; init; } = [];
}

/// <summary>A picture on the PS2 or a drive that isn't from here, by its files, the one OPL reads first.</summary>
public sealed record ArtworkThere(ArtworkGame Game, OplArtKind Kind, IReadOnlyList<string> RemoteNames);

/// <summary>A file on the PS2 or a drive that was an own picture sent from here, and is no longer the game's.</summary>
public sealed record ArtworkGone(ArtworkGame Game, OplArtKind Kind, string RemoteName);

public sealed record ArtworkSendProgress(int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, string CurrentFile);

/// <summary>What a send did: the files sent, and each file Loadout Bay refused, with the reason.</summary>
public sealed record ArtworkSendResult(IReadOnlyList<ArtworkFile> Sent, IReadOnlyList<ArtworkSendFailure> Failed, ArtworkPlan Plan)
{
    /// <summary>The same in pictures: how many were sent whole, of how many, and how many weren't.</summary>
    public (int Sent, int Of, int Failed) Pictures
    {
        get
        {
            var of = Plan.ToSend.Select(PictureOf).Distinct().Count();
            var failed = Failed.Select(failure => PictureOf(failure.File)).Distinct().Count();
            return (of - failed, of, failed);

            static (DiscId, OplArtKind) PictureOf(ArtworkFile file) => (file.Game.DiscId, file.Cached.Kind);
        }
    }

    /// <summary>The bytes of those that found no room there; 0 for none.</summary>
    public long NoRoomBytes => Failed.Where(failure => failure.NoRoom).Sum(failure => (long)failure.File.Cached.Content.Length);

    /// <summary>The same in pictures.</summary>
    public int NoRoomPictures => Failed.Where(failure => failure.NoRoom).Select(failure => (failure.File.Game.DiscId, failure.File.Cached.Kind)).Distinct().Count();

    /// <summary>How many pictures of <see cref="ArtworkPlan.ToTakeAway"/> are gone there.</summary>
    public int TakenAway { get; init; }

    /// <summary>Those that couldn't be deleted there, each with the reason.</summary>
    public IReadOnlyList<string> NotTakenAway { get; init; } = [];

    /// <summary>The PS2 it went to, asked for only where something found no room there; null otherwise, for a drive, and where it didn't answer that.</summary>
    public ArtworkSentTo? SentTo { get; init; }
}

/// <summary>A PS2 that artwork was sent to, as it told of itself then: whether its OPL partition can be made bigger goes by that.</summary>
public sealed record ArtworkSentTo(ListedPs2 Ps2, string BayVersion, BayConsoleInfo Info);

public sealed record ArtworkSendFailure(ArtworkFile File, string Reason)
{
    /// <summary>True where the place it was to go to has no room for it.</summary>
    public bool NoRoom { get; init; }

    /// <summary>For a person, why the one there stays, which couldn't be kept on this PC first; null for any other reason.</summary>
    public string? StaysFirst { get; init; }
}

/// <summary>Reading covers from the PS2: how far it is, and the disc whose picture just arrived, if one did.</summary>
public sealed record CoverReadProgress(int Done, int Total, string? ReadDiscId);

/// <summary>
/// Sends cached artwork to OPL's ART folder through Loadout Bay, and reads back the covers the PC lacks.
/// The PS2's own listing decides what it has, so nothing is kept on the PC about what was sent before.
/// </summary>
public static class BayArtwork
{
    /// <summary>
    /// The cached files of these games that the PS2 does not have under their OPL names, or every
    /// cached file with <paramref name="replaceExisting"/>. Files of other games are never touched. <paramref name="onPs2"/> is what is there, with
    /// each file's size; with <paramref name="only"/> it is about that kind alone.
    /// </summary>
    public static ArtworkPlan Plan(
        IReadOnlyList<ArtworkGame> games, ArtworkCache cache, IReadOnlyDictionary<string, long> onPs2, bool replaceExisting, OplArtKind? only = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(onPs2);
        var send = new List<ArtworkFile>();
        var withoutArt = new List<ArtworkGame>();
        var gone = new List<ArtworkGone>();
        var keep = new List<ArtworkThere>();
        var still = new List<ArtworkThere>();
        var (already, there, replaces) = (0, 0, 0);
        foreach (var game in games)
        {
            var any = false;
            foreach (var kind in OplArtCatalog.Kinds.Where(kind => only is null || kind == only))
            {
                var cached = cache.TryGet(game.DiscId, kind);

                // Where an own one is that was taken away, what was there before it goes back.
                if (cached is { IsOwn: false }
                    && OplArtNames.UploadFileNames(game.DiscId, kind, ArtworkFormat.Png).Any(name => onPs2.TryGetValue(name, out var size) && cache.Own.WasTakenAway(game.DiscId, kind, size)))
                {
                    cached = cache.Beneath(game.DiscId, kind) ?? cached;
                }

                var names = cached is null ? [] : OplArtNames.UploadFileNames(game.DiscId, kind, cached.Format);

                // An own picture is always a PNG: once taken away it is replaced under its name, or else deleted, also where the one beneath is a JPG. While
                // another program has the person's own picture open there is nothing to send, and nothing is gone either.
                if (cached is not null || !cache.Own.Has(game.DiscId, kind))
                {
                    gone.AddRange(OplArtNames.UploadFileNames(game.DiscId, kind, ArtworkFormat.Png)
                        .Where(name => !names.Contains(name) && onPs2.TryGetValue(name, out var size) && cache.Own.WasTakenAway(game.DiscId, kind, size))
                        .Select(name => new ArtworkGone(game, kind, name)));
                }

                if (cached is null)
                {
                    List<string> stay = cache.Own.Has(game.DiscId, kind) ? []
                        : [.. ArtworkBeneath.NamesOf(game.DiscId, kind).Where(name => onPs2.ContainsKey(name) && !gone.Exists(each => each.RemoteName == name))];
                    if (stay.Count > 0)
                    {
                        still.Add(new ArtworkThere(game, kind, stay));
                    }

                    continue;
                }

                any = true;
                var sends = false;
                var over = new List<(string Name, long Size)>();
                foreach (var name in names)
                {
                    var isThere = onPs2.TryGetValue(name, out var size);
                    if (isThere && !replaceExisting && !IsOutdated(cache.Own, game.DiscId, cached, size))
                    {
                        already++;
                        continue;
                    }

                    send.Add(new ArtworkFile(game, name, cached));
                    sends = true;
                    if (isThere && size != cached.Content.Length)
                    {
                        over.Add((name, size));
                    }
                }

                // What the person chose themselves replaces what they had there: nothing to ask.
                there += sends ? 0 : 1;
                replaces += over.Count > 0 && !cached.IsOwn ? 1 : 0;

                // But one that is only there is kept on this PC first.
                List<string> theirs = !cached.IsOwn ? []
                    : [.. over.Where(old => ArtworkBeneath.IsSomebodys(cache.Own, game.DiscId, kind, old.Size) && !cache.HasCopyOf(game.DiscId, kind, old.Size)).Select(old => old.Name)];
                if (theirs.Count > 0)
                {
                    keep.Add(new ArtworkThere(game, kind, theirs));
                }
            }

            if (!any)
            {
                withoutArt.Add(game);
            }
        }

        return new ArtworkPlan(send, already, withoutArt) { PicturesThere = there, Replaces = replaces, ToTakeAway = gone, ToKeep = keep, ThereStill = still };
    }

    // Whether the file there gives way without being asked: one's own picture goes where another one is, told by its size, and the downloaded one goes
    // where an own one is that was taken away here since.
    private static bool IsOutdated(OwnArtwork own, DiscId discId, CachedArtwork cached, long size) =>
        size != cached.Content.Length && (cached.IsOwn || own.WasTakenAway(discId, cached.Kind, size));

    /// <summary>
    /// Lists OPL's ART folder, plans, and sends every planned file over one connection. Each file
    /// replaces the PS2's copy only once all of it is there. A file Loadout Bay refuses does not stop the others. <paramref name="ps2"/> is
    /// the PS2 the list of games was read from: nothing goes to another (<see cref="OtherPs2Exception"/>). With <paramref name="only"/> it sends
    /// that kind alone, as for a picture just chosen or taken away.
    /// </summary>
    public static async Task<ArtworkSendResult> SendAsync(
        string host,
        IReadOnlyList<ArtworkGame> games,
        ArtworkCache cache,
        bool replaceExisting,
        IProgress<ArtworkSendProgress>? progress = null,
        int port = BayWire.Port,
        ListedPs2? ps2 = null,
        OplArtKind? only = null,
        CancellationToken cancellationToken = default)
    {
        using var bay = await ConnectAsync(host, port, ps2, cancellationToken).ConfigureAwait(false);
        cache = cache.For(ps2?.ConsoleKey);
        var onPs2 = await ListAsync(bay, cancellationToken).ConfigureAwait(false);
        var plan = Plan(games, cache, onPs2, replaceExisting, only);
        var stays = await KeepFirstAsync(bay, plan, cache, onPs2, cancellationToken).ConfigureAwait(false);
        var sent = new List<ArtworkFile>();
        var failed = new List<ArtworkSendFailure>();
        long done = 0;
        for (var i = 0; i < plan.ToSend.Count; i++)
        {
            var file = plan.ToSend[i];
            var before = done;
            var index = i;
            if (stays.TryGetValue((file.Game.DiscId, file.Cached.Kind), out var why))
            {
                failed.Add(why.Of(file));
                done += file.Cached.Content.Length;
                continue;
            }

            progress?.Report(new ArtworkSendProgress(i, plan.ToSend.Count, done, plan.Bytes, file.RemoteName));
            try
            {
                await bay.WriteFileAsync(
                    BayFolder.Art,
                    file.RemoteName,
                    file.Cached.Content,
                    new Relay(bytes => progress?.Report(new ArtworkSendProgress(index, plan.ToSend.Count, before + bytes, plan.Bytes, file.RemoteName))),
                    cancellationToken).ConfigureAwait(false);
                sent.Add(file);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.Add(new ArtworkSendFailure(file, ex.Message) { NoRoom = ex.Status == BayWire.StatusNoSpace });
            }

            done = before + file.Cached.Content.Length;
        }

        var stay = new List<string>();
        var away = new HashSet<(DiscId, OplArtKind)>();
        foreach (var gone in plan.ToTakeAway)
        {
            try
            {
                await bay.DeleteFileAsync(BayFolder.Art, gone.RemoteName, cancellationToken).ConfigureAwait(false);
                away.Add((gone.Game.DiscId, gone.Kind));
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                stay.Add(gone.RemoteName + " wasn't deleted. " + ex.Message);
            }
        }

        progress?.Report(new ArtworkSendProgress(plan.ToSend.Count, plan.ToSend.Count, plan.Bytes, plan.Bytes, ""));
        var full = failed.Exists(failure => failure.NoRoom);
        return new ArtworkSendResult(sent, failed, plan) { TakenAway = away.Count, NotTakenAway = stay, SentTo = full ? await SentToAsync(bay, host, cancellationToken).ConfigureAwait(false) : null };
    }

    // Only for a link beside the news: a PS2 that doesn't tell keeps nothing of them back.
    private static async Task<ArtworkSentTo?> SentToAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        try
        {
            var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
            return new ArtworkSentTo(ListedPs2.Of(host, info), bay.Hello.Version, info);
        }
        catch (LoadoutBayException)
        {
            return null;
        }
    }

    /// <summary>
    /// How many pictures on the PS2 a send of these games' artwork that replaces what is there would write over, for the question before it.
    /// </summary>
    public static async Task<int> CountReplacedAsync(
        string host, IReadOnlyList<ArtworkGame> games, ArtworkCache cache, int port = BayWire.Port, ListedPs2? ps2 = null, CancellationToken cancellationToken = default)
    {
        using var bay = await ConnectAsync(host, port, ps2, cancellationToken).ConfigureAwait(false);
        return Plan(games, cache.For(ps2?.ConsoleKey), await ListAsync(bay, cancellationToken).ConfigureAwait(false), replaceExisting: true).Replaces;
    }

    // Every connection that sends artwork, or asks what a send would do: another PS2 at that address has artwork of its own, which it would replace. And
    // where it isn't known which partition OPL uses, nothing is asked or sent.
    private static async Task<LoadoutBayClient> ConnectAsync(string host, int port, ListedPs2? ps2, CancellationToken cancellationToken)
    {
        var bay = await (ps2 is null ? LoadoutBayClient.ConnectAsync(host, port, cancellationToken) : ps2.ConnectAsync(host, port, cancellationToken)).ConfigureAwait(false);
        try
        {
            await bay.ThrowIfOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return bay;
        }
        catch
        {
            bay.Dispose();
            throw;
        }
    }

    /// <summary>What is in OPL's ART folder, each file with its size.</summary>
    internal static async Task<Dictionary<string, long>> ListAsync(LoadoutBayClient bay, CancellationToken cancellationToken) =>
        (await bay.ListFilesAsync(BayFolder.Art, cancellationToken).ConfigureAwait(false)).ToDictionary(file => file.Name, file => (long)file.Size, StringComparer.Ordinal);

    /// <summary>
    /// Copies what OPL's ART folder has of these kinds of a game's artwork to this PC, which has none of them (<see cref="ArtworkBeneath.FindAsync"/>).
    /// </summary>
    public static async Task<string?> ReadKindsAsync(
        string host, DiscId disc, IReadOnlyList<OplArtKind> kinds, ArtworkCache cache, int port = BayWire.Port, ListedPs2? ps2 = null, CancellationToken cancellationToken = default)
    {
        using var bay = await ConnectAsync(host, port, ps2, cancellationToken).ConfigureAwait(false);
        var there = await ListAsync(bay, cancellationToken).ConfigureAwait(false);
        return await ArtworkBeneath.FindAsync(disc, kinds, cache.For(ps2?.ConsoleKey), there, Reads(bay, there, cancellationToken)).ConfigureAwait(false);
    }

    // What an own picture goes over and only the PS2 has: on this PC first, or the own one isn't sent.
    private static Task<IReadOnlyDictionary<(DiscId, OplArtKind), ArtworkStays>> KeepFirstAsync(
        LoadoutBayClient bay, ArtworkPlan plan, ArtworkCache cache, IReadOnlyDictionary<string, long> onPs2, CancellationToken cancellationToken) =>
        ArtworkBeneath.KeepAsync(plan, cache, "the PS2", Reads(bay, onPs2, cancellationToken));

    // Each at the size it is listed with: a read that ends short is no picture, and would pass for one that nobody loses.
    private static Func<string, Task<byte[]>> Reads(LoadoutBayClient bay, IReadOnlyDictionary<string, long> onPs2, CancellationToken cancellationToken) =>
        name => WholeFile.ReadAsync(bay, BayFolder.Art, new BayFile(name, (uint)onPs2[name]), cancellationToken);

    /// <summary>
    /// Sends one game's cached files that <paramref name="onPs2"/> does not name, over a connection already
    /// open, and adds what it sent to <paramref name="onPs2"/>. A file Loadout Bay refuses does not stop the
    /// others. A lost connection throws, with status 0.
    /// </summary>
    internal static async Task<ArtworkSendResult> SendGameAsync(
        LoadoutBayClient bay,
        ArtworkGame game,
        ArtworkCache cache,
        Dictionary<string, long> onPs2,
        CancellationToken cancellationToken)
    {
        var plan = Plan([game], cache, onPs2, replaceExisting: false);
        var stays = await KeepFirstAsync(bay, plan, cache, onPs2, cancellationToken).ConfigureAwait(false);
        var sent = new List<ArtworkFile>();
        var failed = new List<ArtworkSendFailure>();
        foreach (var file in plan.ToSend)
        {
            if (stays.TryGetValue((file.Game.DiscId, file.Cached.Kind), out var why))
            {
                failed.Add(why.Of(file));
                continue;
            }

            try
            {
                await bay.WriteFileAsync(BayFolder.Art, file.RemoteName, file.Cached.Content, cancellationToken: cancellationToken).ConfigureAwait(false);
                sent.Add(file);
                onPs2[file.RemoteName] = file.Cached.Content.Length;
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.Add(new ArtworkSendFailure(file, ex.Message));
            }
        }

        return new ArtworkSendResult(sent, failed, plan);
    }

    /// <summary>
    /// Copies the picture the game list shows from OPL's ART folder into the cache, for each disc that has
    /// none cached: its cover, or its icon without one. Nothing connects when every disc has one. A file
    /// Loadout Bay refuses or that is not a usable image is passed over. Returns how many discs got a picture.
    /// </summary>
    public static async Task<int> ReadCoversAsync(
        string host,
        IReadOnlyList<DiscId> discs,
        ArtworkCache cache,
        IProgress<CoverReadProgress>? progress = null,
        int port = BayWire.Port,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discs);
        ArgumentNullException.ThrowIfNull(cache);
        var missing = discs.Distinct().Where(disc => cache.CoverOrIconPath(disc.Canonical) is null).ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var onPs2 = (await bay.ListFilesAsync(BayFolder.Art, cancellationToken).ConfigureAwait(false))
            .ToDictionary(file => file.Name, file => file.Size, StringComparer.Ordinal);
        var read = 0;
        for (var i = 0; i < missing.Count; i++)
        {
            var got = await ReadCoverAsync(bay, missing[i], cache, onPs2, cancellationToken).ConfigureAwait(false);
            read += got ? 1 : 0;
            progress?.Report(new CoverReadProgress(i + 1, missing.Count, got ? missing[i].Canonical : null));
        }

        return read;
    }

    private static async Task<bool> ReadCoverAsync(
        LoadoutBayClient bay, DiscId disc, ArtworkCache cache, Dictionary<string, uint> onPs2, CancellationToken cancellationToken)
    {
        (OplArtKind Kind, ArtworkFormat Format)[] choices =
            [(OplArtKind.Cover, ArtworkFormat.Png), (OplArtKind.Cover, ArtworkFormat.Jpeg), (OplArtKind.Icon, ArtworkFormat.Png)];
        foreach (var (kind, format) in choices)
        {
            var name = OplArtNames.FileName(disc, kind, format);
            if (!onPs2.TryGetValue(name, out var size) || size > ArtworkImages.MaxBytes || cache.Own.WasTakenAway(disc, kind, size))
            {
                continue;
            }

            try
            {
                var content = await bay.ReadFileAsync(BayFolder.Art, name, cancellationToken).ConfigureAwait(false);
                if (cache.Store(disc, kind, content).Status == ArtworkInspectionStatus.Valid)
                {
                    return true;
                }
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                // Refused: the next choice may still be there.
            }
        }

        return false;
    }

    // Reports on the sender's thread, so the totals stay in order.
    private sealed class Relay(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
