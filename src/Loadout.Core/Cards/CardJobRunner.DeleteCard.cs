namespace Loadout.Cards;

/// <summary>The card job runner's jobs on OPL's whole card on the PS2's hard disk: Delete this card…, and Put it back after it.</summary>
public sealed partial class CardJobRunner
{
    private Task<CardNews> DeleteCardAsync(DeleteCardChoice choice, Run run) =>
        choice.Card.Card is OplHddCard card
            ? card.DeleteAsync(choice, FolderShown(), run.Tell, ex => run.Note(card, ex), run.Ct)
            : throw new ArgumentException("Only OPL's game card on the PS2's hard disk is deleted.", nameof(choice));

    // No Cancel: between the write's start and its end the card is on the PS2 under no name OPL knows.
    private static Task<CardNews> PutCardBackAsync(PutCardBackChoice choice, Run run) =>
        choice.Card.PutBackAsync(choice.Back, run.Tell, ex => run.Note(choice.Card, ex));
}
