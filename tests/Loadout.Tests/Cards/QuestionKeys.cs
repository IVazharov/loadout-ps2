namespace Loadout.Cards;

/// <summary>
/// The access keys of a card question's box and buttons, as the QuestionDialog shows them: WPF's rule (an AccessText's key is
/// the letter after its first lone '_', and "__" shows one '_'), checked against WPF's own AccessText in a windowless probe.
/// </summary>
internal static class QuestionKeys
{
    /// <summary>The access key of <paramref name="label"/>, upper case; null for none.</summary>
    public static char? Of(string? label)
    {
        if (label is null)
        {
            return null;
        }

        for (var i = 0; i < label.Length - 1; i++)
        {
            if (label[i] != '_')
            {
                continue;
            }

            if (label[i + 1] == '_')
            {
                i++;
                continue;
            }

            return char.ToUpperInvariant(label[i + 1]);
        }

        return null;
    }

    /// <summary>
    /// Every way the question shows, with the labels that carry an access key at once: its box and its buttons,
    /// as it opens and for each option of its pickers with the box ticked and not.
    /// </summary>
    public static IEnumerable<IReadOnlyList<string?>> Shown(CardQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var box = question.Check?.Label;
        yield return [question.Confirm, question.Cancel, question.Alternate, box];
        var options = question.Picker?.Options.Count ?? 0;
        foreach (var ticked in new[] { false, true })
        {
            for (var option = 0; option < options; option++)
            {
                if (question.FirstPicker is { } first && question.ShowWith is { } showWith)
                {
                    for (var chosen = 0; chosen < first.Options.Count; chosen++)
                    {
                        yield return [showWith(chosen, option, ticked).Confirm, question.Cancel, question.Alternate, box];
                    }
                }
                else if (question.Show is { } show)
                {
                    yield return [show(option, ticked).Confirm, question.Cancel, question.Alternate, box];
                }
            }
        }
    }

    /// <summary>The access keys that two of the question's box and buttons share in one of the ways it shows; none when each is its own.</summary>
    public static IReadOnlyList<string> Twice(CardQuestion question) =>
        [.. Shown(question)
            .SelectMany(labels => labels.Where(label => Of(label) is not null).GroupBy(label => Of(label)).Where(group => group.Count() > 1))
            .Select(group => group.Key + ": " + string.Join(" / ", group))
            .Distinct(StringComparer.Ordinal)];
}
