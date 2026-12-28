using System.Reflection;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Within one question, no access key twice among its box and its buttons, so Alt and a letter
/// never lands on a button the user didn't mean, such as Copy to…'s "_Delete from …" while unticking its box. Every question
/// CardTexts builds is asked here, with each kind, card and case it takes; CardActions' plans, which add pickers, boxes and
/// what each option shows, are asked in CardActionsTests.
/// </summary>
public sealed class QuestionKeysTests
{
    private const string Card = "memory card 1";
    private const string Folder = @"Documents\PS2 Saves";

    private static readonly DateTimeOffset Made = new(2026, 11, 27, 14, 5, 0, TimeSpan.Zero);

    private static readonly string[] One = ["KINGDOM HEARTS II"];

    private static readonly string[] Two = ["KINGDOM HEARTS II", "FINAL FANTASY X"];

    [Fact]
    public void AccessKeysAreReadAsWpfReadsThem()
    {
        // As WPF's AccessText read them in the probe: the first lone '_' gives the key, "__" is a '_' shown.
        Assert.Equal('E', QuestionKeys.Of("D_elete it from Mcd_p3 once copied"));
        Assert.Equal('P', QuestionKeys.Of("Co_py to…"));
        Assert.Equal('Y', QuestionKeys.Of("__x _Y"));
        Assert.Equal('C', QuestionKeys.Of("a__b_c"));
        Assert.Equal('D', QuestionKeys.Of("_Delete from PCSX2's Mcd_001"));
        Assert.Null(QuestionKeys.Of("Cancel"));
        Assert.Null(QuestionKeys.Of(null));
    }

    [Fact]
    public void EveryQuestionCardTextsBuildsIsAsked()
    {
        var builders = typeof(CardTexts).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(CardQuestion))
            .Select(method => method.Name)
            .Concat(typeof(CardTexts).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(property => property.PropertyType == typeof(CardQuestion)).Select(property => property.Name))
            .Concat(typeof(CardTexts).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.FieldType == typeof(CardQuestion)).Select(field => field.Name))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(builders.Order(StringComparer.Ordinal), Questions().Select(asked => asked.Builder).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void NoQuestionHasAnAccessKeyTwice()
    {
        var twice = Questions().SelectMany(asked => QuestionKeys.Twice(asked.Question).Select(clash => asked.Builder + " " + clash)).Distinct(StringComparer.Ordinal);
        Assert.Empty(twice);
    }

    [Fact]
    public void CopyTosBoxIsClearOfItsButtons()
    {
        // The delete-only move's button keeps D, the box another.
        Assert.Equal('D', QuestionKeys.Of(CardTexts.DeleteFromConfirm("PCSX2's Mcd-p3i-1")));
        var box = QuestionKeys.Of(CardTexts.DeleteAfterBox(1, "PCSX2's Mcd-p3i-1"));
        Assert.NotNull(box);
        Assert.DoesNotContain(box, new[] { CardTexts.CopyConfirm, CardTexts.MoveConfirm, CardTexts.DeleteFromConfirm("memory card 1") }.Select(QuestionKeys.Of));
        Assert.Equal(box, QuestionKeys.Of(CardTexts.DeleteAfterBox(2, "memory card 1")));
    }

    // Every builder with each kind, card and case it takes. A builder that takes another question is asked with each it is given.
    private static IEnumerable<(string Builder, CardQuestion Question)> Questions()
    {
        var kinds = Enum.GetValues<CardKind>();
        yield return (nameof(CardTexts.AutoBackupQuestion), CardTexts.AutoBackupQuestion());
        yield return (nameof(CardTexts.MoveBackupsRefused), CardTexts.MoveBackupsRefused("It's on the same drive."));
        yield return (nameof(CardTexts.MoveBackupsLater), CardTexts.MoveBackupsLater("it is being prepared for the PS2"));
        yield return (nameof(CardTexts.MoveBackupsFailed), CardTexts.MoveBackupsFailed("The disk is full.", Folder));
        yield return (nameof(CardTexts.MoveBackupsQuestion), CardTexts.MoveBackupsQuestion(12, 4_000_000, Folder));
        yield return (nameof(CardTexts.CopyQuestion), CardTexts.CopyQuestion(Two, CardTexts.CopyFromBackupsBody(2)));
        foreach (var kind in kinds)
        {
            foreach (var replaces in new[] { false, true })
            {
                yield return (nameof(CardTexts.AddQuestion), CardTexts.AddQuestion(Two, Card, kind, replaces, ["KINGDOM HEARTS II · 184 KB"]));
            }

            yield return (nameof(CardTexts.DeleteQuestion), CardTexts.DeleteQuestion(One, Card, kind, ["KINGDOM HEARTS II · 184 KB"]));
            yield return (nameof(CardTexts.RestoreQuestion), CardTexts.RestoreQuestion("KINGDOM HEARTS II", Card, kind, onCard: true));
            yield return (nameof(CardTexts.RestoreQuestion), CardTexts.RestoreQuestion("KINGDOM HEARTS II", Card, kind, onCard: false));
            yield return (nameof(CardTexts.AsPutBack), CardTexts.AsPutBack(CardTexts.RestoreQuestion("KINGDOM HEARTS II", Card, kind, onCard: false)));
            yield return (nameof(CardTexts.PutBackQuestion), CardTexts.PutBackQuestion(2, 3, Card, kind, ["KINGDOM HEARTS II · 184 KB", "FINAL FANTASY X · left out: it's on memory card 1 again"]));
            yield return (nameof(CardTexts.PutBackQuestion), CardTexts.PutBackQuestion(1, 1, Card, kind, ["KINGDOM HEARTS II · 184 KB"]));
            yield return (nameof(CardTexts.FormatUnformattedQuestion), CardTexts.FormatUnformattedQuestion(Card, kind));
            yield return (nameof(CardTexts.FormatImageQuestion), CardTexts.FormatImageQuestion(Card, kind, 3, 600, ["KINGDOM HEARTS II · 184 KB"]));
        }

        foreach (var perGame in new[] { false, true })
        {
            yield return (nameof(CardTexts.AddNoRoom), CardTexts.AddNoRoom(2, 600, Card, 300, perGame));
            yield return (nameof(CardTexts.RestoreNoRoom), CardTexts.RestoreNoRoom(Card, "KINGDOM HEARTS II", 600, 300, perGame));
        }

        yield return (nameof(CardTexts.AddCantRead), CardTexts.AddCantRead(["kh2.psu isn't a PS2 save Loadout can read."]));
        foreach (var (holdsFolder, wholeCardKeeps) in new[] { (false, false), (true, false), (true, true), (false, true) })
        {
            var forGood = CardTexts.DeleteForGoodQuestion(Two, 600, holdsFolder, ["KINGDOM HEARTS II · 184 KB"], wholeCardKeeps);
            yield return (nameof(CardTexts.DeleteForGoodQuestion), forGood);
            yield return (nameof(CardTexts.ForGoodWithWholeBackup), CardTexts.ForGoodWithWholeBackup(forGood, Card, Made));
            yield return (nameof(CardTexts.ForGoodNotInWholeBackup), CardTexts.ForGoodNotInWholeBackup(forGood, ["KINGDOM HEARTS II"], ["FINAL FANTASY X"], Card, Made));
        }

        yield return (nameof(CardTexts.FormatQuestion), CardTexts.FormatQuestion(Card, 3, 600, ["KINGDOM HEARTS II · 184 KB"]));
        yield return (nameof(CardTexts.FormatUnformattedHoldingQuestion), CardTexts.FormatUnformattedHoldingQuestion(Card, 600));
        yield return (nameof(CardTexts.FormatAnywayQuestion), CardTexts.FormatAnywayQuestion(Card, 2, 3, ["FINAL FANTASY X"]));
        yield return (nameof(CardTexts.DeleteBackupsQuestion), CardTexts.DeleteBackupsQuestion(Two, 4, ["FINAL FANTASY X"], 2, 1));
        yield return (nameof(CardTexts.DeleteBackupsQuestion), CardTexts.DeleteBackupsQuestion(One, 1, []));
        yield return (nameof(CardTexts.KeepQuestion), CardTexts.KeepQuestion("KINGDOM HEARTS II"));
        foreach (var reason in Enum.GetValues<WholeCardReason>())
        {
            yield return (nameof(CardTexts.DeleteWholeCardQuestion), CardTexts.DeleteWholeCardQuestion("Memory card 1 · 2026-11-27 14.05.ps2", Card, reason));
        }

        foreach (var empty in new[] { false, true })
        {
            yield return (nameof(CardTexts.DeleteCardQuestion), CardTexts.DeleteCardQuestion(new CardDeleteAsk(Card, 8, [], [], null, empty, !empty, CantRead: false, [])));
        }

        yield return (nameof(CardTexts.PutCardBackQuestion), CardTexts.PutCardBackQuestion(Card, 3, []));
        yield return (nameof(CardTexts.CardBackNoRoom), CardTexts.CardBackNoRoom(Card, 8, 2_000_000));
        yield return (nameof(CardTexts.CardBackNotYet), CardTexts.CardBackNotYet(Card, "OPL's setting is lost. First choose the partition that has OPL's files."));
        yield return (nameof(CardTexts.CardBackNewCard), CardTexts.CardBackNewCard("Kingdom Hearts II"));
        yield return (nameof(CardTexts.CardBackNewCard), CardTexts.CardBackNewCard("Kingdom Hearts II", saves: false));
        yield return (nameof(CardTexts.CardBackNoName), CardTexts.CardBackNoName(Card));
        yield return (nameof(CardTexts.CardBackChangeFirst), CardTexts.CardBackChangeFirst(Card));
        yield return (nameof(CardTexts.CardBackConnectAgain), CardTexts.CardBackConnectAgain(Card));
        yield return (nameof(CardTexts.CardBackNoBackup), CardTexts.CardBackNoBackup(Card));
        yield return (nameof(CardTexts.CardBackBackupBusy), CardTexts.CardBackBackupBusy(Card, "Another program has the backup open"));
        yield return (nameof(CardTexts.StopWritingQuestion), CardTexts.StopWritingQuestion(Card));
        foreach (var cancel in Enum.GetValues<CardCancelKind>())
        {
            if (CardTexts.StopQuestion(Card, cancel) is { } stop)
            {
                yield return (nameof(CardTexts.StopQuestion), stop);
            }
        }

        yield return (nameof(CardTexts.WaitBeforeClosing), CardTexts.WaitBeforeClosing(CardTexts.WaitFormatting(Card)));
        foreach (var allThere in new[] { false, true })
        {
            yield return (nameof(CardTexts.AddNothing), CardTexts.AddNothing(2, Card, allThere, ["KINGDOM HEARTS II · already there, the same"]));
        }

        yield return (nameof(CardTexts.Refused), CardTexts.Refused("Copy KINGDOM HEARTS II to another card", "Loadout Bay is busy."));
        foreach (var (incomplete, still, backedUp) in new[] { (false, (int?)null, false), (true, (int?)1, true), (false, (int?)0, true) })
        {
            yield return (nameof(CardTexts.HalfWritten), CardTexts.HalfWritten("KINGDOM HEARTS II", 0, Made.UtcDateTime, incomplete, still, backedUp));
            yield return (nameof(CardTexts.HalfWritten), CardTexts.HalfWritten("KINGDOM HEARTS II", 1, null, incomplete, still, backedUp));
        }

        yield return (nameof(CardTexts.HalfDeleted), CardTexts.HalfDeleted("KINGDOM HEARTS II", 0));
        yield return (nameof(CardTexts.HalfDeleted), CardTexts.HalfDeleted("KINGDOM HEARTS II", 1, backupIncomplete: true));
        yield return (nameof(CardTexts.UseAsItIsQuestion), CardTexts.UseAsItIsQuestion(Card));
        yield return (nameof(CardTexts.UseAsItIsDeleteQuestion), CardTexts.UseAsItIsDeleteQuestion(Card));
        foreach (var backup in Enum.GetValues<AbandonBackup>())
        {
            yield return (nameof(CardTexts.UseAsItIsMissingQuestion), CardTexts.UseAsItIsMissingQuestion(Card, backup));
        }

        yield return (nameof(CardTexts.LeaveAsItIsQuestion), CardTexts.LeaveAsItIsQuestion("KINGDOM HEARTS II", Card));
        yield return (nameof(CardTexts.LeaveFormatAsItIsQuestion), CardTexts.LeaveFormatAsItIsQuestion(Card));
    }
}
