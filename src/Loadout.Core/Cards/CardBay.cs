namespace Loadout.Cards;

/// <summary>
/// Which of the Memory cards tab's jobs need Loadout Bay (M21). A job on the PS2's memory cards or OPL's cards
/// on its hard disk does, as it reads and writes them through Loadout Bay, which a game's install or Installed Games' read
/// keeps busy; a job on this PC's cards (a drive's, PCSX2's, a whole-card backup) or on Backups on this PC doesn't, and runs
/// while a game installs. A press is refused (P8, P9) only when its job needs Loadout Bay: Copy to… needs it at its press for
/// its source alone, as its targets that need it are listed off while Loadout Bay is busy (<see cref="WhileBusy"/>); the job
/// it runs then needs Loadout Bay by its choice (<see cref="Needs(CardChoice)"/>).
/// </summary>
public static class CardBay
{
    /// <summary>True for the cards Loadout reads and changes through Loadout Bay: the PS2's memory cards and OPL's cards on its hard disk.</summary>
    public static bool Needs(CardKind kind) => kind is CardKind.Ps2Slot or CardKind.OplOnHdd;

    /// <summary>True when <paramref name="card"/> is one Loadout reads and changes through Loadout Bay; false for none.</summary>
    public static bool Needs(CardTarget? card) => card is not null && Needs(card.Card.Kind);

    /// <summary>
    /// Whether <paramref name="command"/> pressed on <paramref name="card"/> (null for Backups on this PC) starts a job that
    /// needs Loadout Bay: Back up, Back up the whole card, Export…, Copy to… (by its source), Restore…, Delete…, Add from a file…,
    /// Format…, Delete this card… and the ways out of a change that didn't finish when the card does (a way out changes only this PC, but closing
    /// a record of the PS2's cards must not race another page's put-right of it); never Delete backups…,
    /// Delete this backup…, nor what opens File Explorer or ejects a drive. Put it back… always, as its card goes to the PS2.
    /// </summary>
    public static bool AtPress(CardCommand command, CardTarget? card) => command switch
    {
        CardCommand.BackUp or CardCommand.BackUpWholeCard or CardCommand.Export or CardCommand.CopyTo or CardCommand.Restore
            or CardCommand.Delete or CardCommand.AddFromFile or CardCommand.Format or CardCommand.DeleteCard or CardCommand.WayOut => Needs(card),
        CardCommand.PutCardBack => true,
        _ => false,
    };

    /// <summary>
    /// Whether Copy to…'s job needs Loadout Bay as it begins, before its card is chosen: its source does
    /// (<see cref="AtPress"/>), or a card of the PS2 that can take the saves, as the plan reads the saves already there. While
    /// Loadout Bay is busy, <see cref="WhileBusy"/> lists those off, so a copy from this PC's cards or Backups on this PC
    /// begins.
    /// </summary>
    public static bool CopyNeeds(CardTarget? source, IReadOnlyList<CardTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return AtPress(CardCommand.CopyTo, source) || targets.Any(target => Needs(target) && target.CantTake is null);
    }

    /// <summary>
    /// Whether the job <paramref name="choice"/> runs needs Loadout Bay: when a card it reads or changes does (Copy to…'s
    /// source and target alike); never for Backups on this PC's deletes or a way out, which change only this PC.
    /// </summary>
    public static bool Needs(CardChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice switch
        {
            BackUpChoice backUp => Needs(backUp.From),
            BackUpWholeChoice whole => Needs(whole.Card),
            ExportChoice export => Needs(export.From),
            CopyChoice copy => Needs(copy.From.Card) || Needs(copy.To),
            AddChoice add => Needs(add.To),
            DeleteChoice delete => Needs(delete.On),
            RestoreChoice restore => Needs(restore.Card),
            PutBackChoice putBack => Needs(putBack.Card),
            FormatChoice format => Needs(format.Card),
            DeleteCardChoice or PutCardBackChoice => true,
            _ => false,
        };
    }

    /// <summary>
    /// Copy to…'s targets while Loadout Bay is busy, <paramref name="busy"/> the page's line for why (P8's or P9's headline):
    /// each card that needs it and could take saves is listed off, "Memory card 1 · Loadout Bay is busy", with why
    /// (<see cref="CardTexts.WaitsForBay"/>); the others as they were, so the cards of this PC take the saves.
    /// </summary>
    public static IReadOnlyList<CardTarget> WhileBusy(IReadOnlyList<CardTarget> targets, string busy)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentException.ThrowIfNullOrWhiteSpace(busy);
        return
        [
            .. targets.Select(target => Needs(target) && target.CantTake is null
                ? target with
                {
                    Option = CardTexts.TargetOptionOff(target.Card.Source.Name, CardTexts.BayBusyWhy),
                    CantTake = CardTexts.WaitsForBay(busy, target.Card.Source.SentenceName),
                }
                : target),
        ];
    }
}
