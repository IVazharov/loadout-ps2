using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public sealed partial class FilesRunner
{
    /// <summary>
    /// Puts the version picked in <paramref name="plan"/>'s question in the file's place, as
    /// <see cref="SendAsync(CopyToPs2Plan, FileAnswer?, IProgress{CardNews}, CancellationToken)"/> sends one file: this PC keeps a
    /// copy of the one it replaces first, but of one of 4 GiB or more, and the PS2 keeps it as <c>.bak</c>. The PS2's
    /// <c>.bak</c> comes to this PC whole first and stays there, as the PS2 loses it then; one of a content this PC's records don't
    /// know is sent only where the question said so, and never on a memory card. A copy on this PC is read once more before it is
    /// sent; one that changed gives way to the <c>.bak</c> it is a copy of. Nothing is changed unless the PS2 lists the file, its
    /// <c>.bak</c> and its <c>.part</c> as the question knew them, and can list both. Another program's <c>.part</c> comes to this
    /// PC first too. Where the file asks for a reason the question didn't tell, the
    /// question comes once more (<see cref="FilesResult.AgainVersion"/>).
    /// </summary>
    public async Task<FilesResult> RestoreVersionAsync(VersionsPlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Off is not null || plan.Question is null)
        {
            throw new InvalidOperationException("This restore is off.");
        }

        var version = plan.Versions[answer.Option];
        plan = plan with { Picked = answer.Option };
        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        if (version is { IsBak: true, Copy: { } twin } && !await Task.Run(() => StillWhole(twin), CancellationToken.None).ConfigureAwait(false))
        {
            version = version with { Copy = null };
        }

        PcCopyTarget? bak = null;
        try
        {
            FilesResult? refused;
            CopyToPs2Plan? send = null;
            try
            {
                using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
                (send, refused) = await ToSendAsync(bay, plan, version, target => bak = target, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                refused = new FilesResult(FilesTexts.RestoreStopped);
            }
            catch (PcCopyException ex)
            {
                refused = new FilesResult(FilesTexts.NothingRestored(ex.Message));
            }
            catch (LoadoutBayException ex)
            {
                var place = plan.In.Place;
                var reason = ex is BayReadStoppedException || ex.Message == LoadoutBayClient.ReadFailed(ex.Path).Message ? FilesTexts.ErrorAtFile(place) : ex.Message;
                refused = new FilesResult(CopyToPcEnd.StopOf(ex) is CopyStop.Lost or CopyStop.None
                    ? FilesTexts.NothingRestored(reason) : FilesTexts.AsRestore(FilesTexts.NotPlanned(place, CopyToPcEnd.StopOf(ex), string.Empty, reason)))
                {
                    ReadAgain = true,
                };
            }

            // Another program may have changed the copy since; the .bak's was read as it was written.
            if (refused is null && version.Copy is { } copy && !await Task.Run(() => StillWhole(copy), CancellationToken.None).ConfigureAwait(false))
            {
                refused = new FilesResult(FilesTexts.CopiesChangedBeforeRestore);
            }

            if (refused is not null || send is null)
            {
                if (refused!.AgainVersion is null)
                {
                    Log(refused.News, clock.GetElapsedTime(started));
                }

                return refused;
            }

            var way = plan.TooBig ? OnPs2Already.ReplaceOnly : OnPs2Already.ReplaceWithCopy;
            return await SendAsync(send, new FileAnswer(send.Answers.ToList().IndexOf(way), 0, string.Empty), progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // It stays once the change was about to begin (PcCopies.MarkUsed).
            if (bak is not null)
            {
                await Task.Run(() => copies.Drop(bak), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // What to send for a version, or why nothing is.
    private async Task<(CopyToPs2Plan? Send, FilesResult? Refused)> ToSendAsync(
        LoadoutBayClient bay, VersionsPlan plan, FileVersion version, Action<PcCopyTarget> reading, IProgress<CardNews> progress, CancellationToken ct)
    {
        var (place, item, context) = (plan.In.Place, plan.Item, plan.Context!);
        var shown = BayWire.NameText(item.Name);
        progress.Report(FilesTexts.RestoringVersion(shown));
        var key = (await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false)).ConsoleKey;
        if (key != context.Setup.Info.ConsoleKey)
        {
            return (null, new FilesResult(FilesTexts.AsRestore(FilesTexts.AnotherPs2(Ps2Texts.AnswersAt(context.Setup.Host, key, context.Setup.Info.ConsoleKey)))) { ReadAgain = true });
        }

        var changed = new FilesResult(FilesTexts.AsRestore(FilesTexts.ChangedSinceRead(place))) { ReadAgain = true };
        BayBrowse browse;
        try
        {
            browse = await bay.BrowseAsync(place.PathOf(plan.In.Inner), ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
        {
            return (null, changed);
        }

        var now = plan.In with { Browse = browse, Mark = PlaceMark.Of(browse.Stick) };
        if (FolderStale.Find(plan.In, now, [item.Name, item.Name + ".bak", item.Name + ".part"]) is not null || FileVersions.Hidden(now, item, context, copies) is not null)
        {
            return (null, changed);
        }

        // By this listing, not the question's: a launcher may start it since.
        var current = browse.Entries.First(entry => entry.Name == item.Name);
        if (current.Verdict.Class == BayPathClass.Never)
        {
            return (null, new FilesResult(FilesTexts.NothingRestored(FilesTexts.NeverRestored(shown, current.Verdict.Reason))));
        }

        if (RenameFiles.AsksBy(place, current.Verdict) is { } asks && asks != plan.Asks)
        {
            return (null, AgainFor(asks, plan with { In = now, Item = current }));
        }

        PcCopyTarget? kept = null;
        if (version.Copy is not { } copy)
        {
            // Read as a copy of its own: the PS2 deletes the .bak as the file takes its name.
            var here = new PcWork(bay);
            var inner = Place.Of(RenameFiles.PathOf(plan.In, plan.Bak!.Wire))!.Value.Inner;
            kept = await here.DoAsync(() => copies.Start(PcCopyKind.Replaced, place, inner, folder: false, key, plan.In.Mark)).ConfigureAwait(false);
            reading(kept);
            copy = await ReadBakAsync(bay, here, kept, plan.Bak, place, place.PathOf(inner), shown, progress, ct).ConfigureAwait(false);

            // From whatever stick or card it was read: these are the bytes of a version. The copy to the PS2 looks at the place itself.
            if (!version.Unknown && !plan.Known.Contains(copy.Sha256))
            {
                var unknown = version with { IsBak = false, Unknown = true };
                return (null, place.Slot is not null ? new FilesResult(FilesTexts.NotAKnownVersion(BayWire.NameText(plan.Bak.Name)))
                    : AgainFor(FilesTexts.NoRecordOf(shown), plan with { Versions = [.. plan.Versions.Select((each, at) => at == plan.Picked ? unknown : each)] }));
            }
        }

        var items = new PcItems([new PcItem(-1, copy.File, shown, false, copy.Size, version.Modified)], []) { Kept = [copy] };
        var send = await CopyToPs2.PlanAsync(bay, now, items, context, copies, time, limits, null, ct, FreeBytes, Unfinished(now, context)).ConfigureAwait(false);
        if (send.Refusal is { } refusal)
        {
            return (null, refusal with { News = FilesTexts.AsRestore(refusal.News) });
        }

        if (send.LeftOut.Count > 0)
        {
            return (null, new FilesResult(FilesTexts.NothingRestored(send.LeftOut[0].Reason)));
        }

        // The plan's own question told what Loadout Bay asks now, and this one what it asked then.
        if (send.Files is not [{ Replaces: not null } file] || file.OldTooBig != plan.TooBig || (file.Confirmed && place.Slot is null && plan.Asks is null))
        {
            return (null, changed);
        }

        var way = plan.TooBig ? OnPs2Already.ReplaceOnly : OnPs2Already.ReplaceWithCopy;
        var view = send.Question!.Show!(new FileAnswer(send.Answers.ToList().IndexOf(way), 0, string.Empty));
        return view.CanConfirm ? (send with { Restores = true, Version = FilesTexts.VersionRestored(version, shown), KeptFirst = kept }, null)
            : (null, new FilesResult(FilesTexts.NothingRestored(view.Note)));
    }

    private FilesResult AgainFor(string reason, VersionsPlan plan) =>
        new(FilesTexts.NothingRestored(reason) with { Kind = CardNewsKind.Warn }) { AgainVersion = FileVersions.Asked(plan, time) };

    private async Task<FileCopy> ReadBakAsync(
        LoadoutBayClient bay, PcWork here, PcCopyTarget target, BayBrowseEntry bak, Place place, string path, string shown, IProgress<CardNews> progress, CancellationToken ct)
    {
        var file = await here.DoAsync(() => copies.Add(target, string.Empty, bak.Size, bak.Modified)).ConfigureAwait(false);
        await using var to = here.Write(file);
        var told = clock.GetTimestamp();
        await bay.ReadPathToAsync(path, bak.Size, to, new Bytes(read =>
        {
            if (clock.GetElapsedTime(told) >= CopyMeter.Between)
            {
                told = clock.GetTimestamp();
                progress.Report(FilesTexts.RestoringVersion(shown, read, bak.Size));
            }
        }), ct, BayWaits.Read(place)).ConfigureAwait(false);
        return await here.DoAsync(() => copies.KeepAsync(file)).ConfigureAwait(false);
    }
}
