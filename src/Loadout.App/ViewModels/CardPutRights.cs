using System.IO;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The put-right at a Connect, for the three pages that connect:
/// Installed Games (after its Connect, on a connection of its own in the turn <see cref="BayUse.PutRight"/>), the Apps page
/// and PS2 Setup (after their read, on its connection and in their turn). <see cref="FindAsync"/> runs Core's
/// <see cref="CardPutRight.FindAsync"/> there, before anything else writes to OPL's partition, only with an open record for
/// the console's key: OPL's card on the hard disk is put right without a question, and a memory card's save that may not be
/// whole is found to ask about. <see cref="AnswerAsync"/> then asks those questions, once the read is on screen and the
/// page's turn is released, and makes each answer in a turn of its own (<see cref="CardPutRight.ResolveAsync"/>), its busy
/// line saying to leave the card in the PS2 (C17-8); it gives the news the page that connected shows, the most pressing of
/// them, each logged.
/// </summary>
/// <param name="jobs">The card jobs' records.</param>
/// <param name="backups">Backups on this PC.</param>
/// <param name="turn">Loadout Bay's turn, which each answer takes for its connections.</param>
/// <param name="log">The log, which gets each news line once.</param>
/// <param name="confirm">Asks a question; true for its Confirm button (closing it is its Cancel: "Keep it", "Restore it").</param>
public sealed class CardPutRights(CardJobs jobs, SaveBackups backups, BayTurn turn, OperationLog log, Func<Question, bool> confirm)
{
    private const string NotChecked = "Loadout couldn't check the PS2's cards for a change that didn't finish: ";

    // The address whose put-right Installed Games' Connect has just run (F6), and the answers being made now (F7).
    private string? _ranFor;
    private int _answering;

    // OPL's card whose backup the put-right is writing back now (J2), set from the put-right's thread.
    private string? _puttingBack;

    /// <summary>
    /// True while answers to the put-right's questions are being asked and made, which may change a memory card: closing
    /// Loadout says so (<see cref="CardTexts.ClosingWhilePuttingRight"/>), and an update's restart waits (F7).
    /// </summary>
    public bool Answering => _answering > 0;

    /// <summary>
    /// OPL's card on the PS2's hard disk whose backup a Connect's put-right is writing back now, as a sentence names it; null
    /// while none is. Closing Loadout says so first (<see cref="CardTexts.ClosingWhilePuttingBack"/>), and an update's restart
    /// waits, as for the answers.
    /// </summary>
    public string? PuttingBack => Volatile.Read(ref _puttingBack);

    /// <summary>Hears of OPL's card whose delete a Connect finished, so Installed Games' rows follow; null for nobody.</summary>
    public Action<OplCardNow>? OplCardChanged { get; set; }

    /// <summary>
    /// Installed Games' Connect has run the put-right through <paramref name="host"/> (null once the reads that follow it have
    /// begun): the page read it opens, on PS2 Setup or the Apps page, doesn't run it again for that Connect (F6).
    /// </summary>
    public void RanAtConnect(string? host) => _ranFor = host;

    /// <summary>
    /// True when a page's read through <paramref name="host"/> is to run the put-right: not as it follows Installed Games'
    /// Connect, which just ran it there (F6). The read asks it as it begins, before its first wait.
    /// </summary>
    public bool ShouldFind(string host) => !string.Equals(_ranFor, host?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True while a PS2's card has an open record: a Connect that hasn't read the console's key (Installed Games') connects
    /// for the put-right only then. A record store that can't be read says none, logged.
    /// </summary>
    public bool AnyOpen()
    {
        try
        {
            return jobs.AnyOpenOnAPs2();
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            log.Add(NotChecked + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// On the page's connection, in its turn, right after its read: the console's records put right or found to ask about;
    /// none without the console's setup (an older Loadout Bay), a key or a record. A lost connection or a failure of this PC
    /// keeps what was found before it, logged; the rest waits for the next Connect.
    /// </summary>
    public async Task<IReadOnlyList<CardFinding>> FindAsync(LoadoutBayClient bay, BayConsoleInfo? info)
    {
        ArgumentNullException.ThrowIfNull(bay);
        if (info is null)
        {
            return [];
        }

        try
        {
            // J2: from the moment OPL's card's backup goes back until the put-right ends, closing Loadout asks first.
            return await CardPutRight.FindAsync(bay, info, jobs, backups, CancellationToken.None, card => Volatile.Write(ref _puttingBack, card.SentenceName));
        }
        catch (CardPutRightCutException ex)
        {
            log.Add(NotChecked + LoadoutBayException.LogTextOf(ex.InnerException ?? ex) + " The next Connect checks the rest.");
            return ex.Found;
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or SaveBackupException)
        {
            log.Add(NotChecked + LoadoutBayException.LogTextOf(ex) + " The next Connect checks them.");
            return [];
        }
        finally
        {
            Volatile.Write(ref _puttingBack, null);
        }
    }

    /// <summary>
    /// After the page's read is on screen and its turn released: each finding's question asked, and its answer made through
    /// <paramref name="host"/> in a turn of its own, <paramref name="busy"/> telling its busy line while it changes the card;
    /// an answer refused as the card changed since, or that failed, keeps its record for the next Connect and says so. Gives
    /// the most pressing news (an Error before a Warn before an Ok), each logged once; null for none. With <paramref name="asks"/> false, as
    /// after the Connect as Loadout starts, nothing is asked: the news says that a question waits, its record as it was for the next Connect.
    /// </summary>
    public async Task<CardNews?> AnswerAsync(string host, IReadOnlyList<CardFinding> found, Action<CardNews> busy, bool asks = true)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(busy);
        var news = new List<CardNews>();
        _answering++;
        try
        {
            foreach (var finding in found)
            {
                if (finding.News is { } told)
                {
                    news.Add(told);
                    if (told.OplCard is { } card)
                    {
                        OplCardChanged?.Invoke(card);
                    }

                    continue;
                }

                if (finding.Question is not { } question || finding.Job.Source.Slot is not { } slot)
                {
                    continue;
                }

                if (!asks)
                {
                    news.Add(CardTexts.PutRightWaits(question));
                    continue;
                }

                // Keep it changes nothing and needs no connection; every other answer changes the card.
                var confirmed = confirm(CardQuestions.ToQuestion(question));
                if (confirmed || finding.Job.Kind == CardJobKind.DeleteRealCard)
                {
                    busy(CardTexts.PuttingRight(slot));
                }

                // Its question may have stood long: the answer goes to the PS2 the record is of, whichever answers at the address by now, and OPL's card by
                // the folder the record names (OplHddCard).
                var ps2 = ListedPs2.WithoutOpl(host, finding.Job.Source.ConsoleKey);
                CardNews? answered;
                try
                {
                    using (await turn.TakeAsync(BayUse.PutRight, CancellationToken.None))
                    {
                        answered = await CardPutRight.ResolveAsync(finding, confirmed, ct => ps2.ConnectAsync(host, BayWire.Port, ct), jobs, backups, CancellationToken.None);
                    }
                }
                catch (OtherPs2Exception ex)
                {
                    answered = CardTexts.AnotherPs2(ex);
                }
                catch (CardChangedException)
                {
                    answered = CardTexts.PutRightChanged(slot);
                }
                catch (Exception ex) when (CardFailure.Is(ex) || ex is Microsoft.Data.Sqlite.SqliteException)
                {
                    // The record kept (or, when it couldn't be closed, open still) for the next Connect (F9).
                    answered = CardTexts.PutRightFailed(slot, ex.Message);
                }

                if (answered is not null)
                {
                    news.Add(answered);
                }
            }
        }
        finally
        {
            _answering--;
        }

        foreach (var each in news)
        {
            log.AddOnce(PageStatus.Of(each).LogLine);
        }

        return news.OrderBy(each => each.Kind switch
        {
            CardNewsKind.Error => 0,
            CardNewsKind.Warn => 1,
            _ => 2,
        }).FirstOrDefault();
    }
}
