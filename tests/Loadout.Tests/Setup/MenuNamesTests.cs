namespace Loadout.Setup;

public sealed class MenuNamesTests
{
    [Fact]
    public void AccentsBecomePlainLettersAndTheNoteSaysSo()
    {
        Assert.Equal(("Pokemon", "Changed for the PS2's menu: \u00E9 \u2192 e."), MenuNames.Fit("Pok\u00E9mon"));

        // Each change once, in the order they come; a letter and its accent typed apart are one letter.
        Assert.Equal(("Eleve Ecole", "Changed for the PS2's menu: \u00C9 \u2192 E, \u00E8 \u2192 e."), MenuNames.Fit("\u00C9l\u00E8ve E\u0301cole"));
    }

    [Fact]
    public void OtherCharactersGo()
    {
        Assert.Equal(("OPL", "Changed for the PS2's menu: \u2605 left out."), MenuNames.Fit("OPL \u2605"));
        Assert.Equal("OPL Beta", MenuNames.Fit("OPL \u2605 Beta").Name);
        Assert.Equal("OPL", MenuNames.Fit("\u2605 OPL").Name);

        // A space typed last stays, so a name can be typed word by word; other white space is a space.
        Assert.Equal(("Open ", string.Empty), MenuNames.Fit("Open "));
        Assert.Equal("Open PS2 Loader", MenuNames.Fit("Open\u00A0PS2\tLoader").Name);
    }

    [Fact]
    public void ALoneSurrogateIsLeftOut()
    {
        // Half of a pair pasted on its own: Unicode normalization can't take it, and the PS2's menu can't show it.
        Assert.Equal(("OPL", "Changed for the PS2's menu: \uFFFD left out."), MenuNames.Fit("OPL " + (char)0xD800));
        Assert.Equal("AB", MenuNames.Fit("A" + (char)0xDC00 + "B").Name);
    }

    [Fact]
    public void ANameIsCutTo79()
    {
        var fitted = MenuNames.Fit(new string('a', 100));

        Assert.Equal(79, MenuNames.MaxLength);
        Assert.Equal(new string('a', 79), fitted.Name);
        Assert.Equal("Changed for the PS2's menu: cut to 79 characters.", fitted.Note);
        Assert.Equal(("Caf" + new string('e', 76), "Changed for the PS2's menu: \u00E9 \u2192 e, cut to 79 characters."), MenuNames.Fit("Caf" + new string('\u00E9', 80)));
    }

    [Fact]
    public void AWholeNameWithSeveralChangesNamesEach()
    {
        Assert.Equal(
            ("Loadout test 27", "Changed for the PS2's menu: \u00F3 \u2192 o, \u00E9 \u2192 e, \u2122 left out."),
            MenuNames.Fit("L\u00F3adout t\u00E9st 27\u2122"));

        // A change past the cut isn't in the name shown, so the note doesn't name it.
        Assert.Equal("Changed for the PS2's menu: cut to 79 characters.", MenuNames.Fit(new string('a', 80) + "\u00E9").Note);
    }

    [Fact]
    public void TypingANameNamesEveryChangeInTheNameShown()
    {
        // Typed a character at a time, as a box takes it: each step's box is the name shown, with what was typed after it.
        var name = TypedName.Empty;
        foreach (var letter in "L\u00F3adout t\u00E9st 27\u2122")
        {
            name = name.Edit(name.Name + letter);
        }

        Assert.Equal("Loadout test 27", name.Name);
        Assert.Equal("Changed for the PS2's menu: \u00F3 \u2192 o, \u00E9 \u2192 e, \u2122 left out.", name.Note);

        // Typed on after it, the left-out character stays named; the whole name typed over, nothing was changed.
        var more = name.Edit(name.Name + "!");
        Assert.Equal(("Loadout test 27!", "Changed for the PS2's menu: \u00F3 \u2192 o, \u00E9 \u2192 e, \u2122 left out."), (more.Name, more.Note));
        var canon = TypedName.Empty.Edit("Ca\u00F1on");
        Assert.Equal(("Canon", "Changed for the PS2's menu: \u00F1 \u2192 n."), (canon.Name, canon.Note));
        var plain = canon.Edit("P");
        foreach (var letter in "lain name")
        {
            plain = plain.Edit(plain.Name + letter);
        }

        Assert.Equal(("Plain name", string.Empty), (plain.Name, plain.Note));

        // Backspace takes the changed letter away, and its note with it; another changed letter is named in its place.
        var back = canon.Edit("Ca");
        Assert.Equal(("Ca", string.Empty), (back.Name, back.Note));
        var other = back.Edit("Ca\u00E7");
        Assert.Equal(("Cac", "Changed for the PS2's menu: \u00E7 \u2192 c."), (other.Name, other.Note));

        // A letter typed in the middle keeps the others' changes, as does one taken out beside them.
        Assert.Equal(("Canyon", "Changed for the PS2's menu: \u00F1 \u2192 n."), (canon.Edit("Canyon").Name, canon.Edit("Canyon").Note));
        Assert.Equal(("Caon", string.Empty), (canon.Edit("Caon").Name, canon.Edit("Caon").Note));

        // Pasted whole, it is fitted whole; a paste too long is cut, and stays named so until the name's end is edited.
        var pasted = TypedName.Empty.Edit("\u00C9cole " + string.Concat(Enumerable.Range(0, 90).Select(at => (char)('a' + (at % 26)))));
        Assert.Equal(79, pasted.Name.Length);
        Assert.Equal("Changed for the PS2's menu: \u00C9 \u2192 E, cut to 79 characters.", pasted.Note);
        var inside = pasted.Edit(pasted.Name.Remove(6, 1));
        Assert.Equal(78, inside.Name.Length);
        Assert.Equal(pasted.Note, inside.Note);
        Assert.Equal(pasted.Name, inside.Edit(inside.Name.Insert(6, "a")).Name);
        var end = pasted.Edit(pasted.Name[..^1]);
        Assert.Equal("Changed for the PS2's menu: \u00C9 \u2192 E.", end.Note);

        // The same text again is no edit; a box emptied has no note.
        Assert.Same(canon, canon.Edit("Canon"));
        Assert.Equal((string.Empty, string.Empty), (canon.Edit(string.Empty).Name, canon.Edit(string.Empty).Note));
    }

    [Fact]
    public void ALeadingDollarIsRefused()
    {
        Assert.Equal("A name can't start with $, which the launcher reads as a command.", MenuNames.Refusal("$CDVD"));
        Assert.Equal("A name can't start with $, which the launcher reads as a command.", MenuNames.Refusal("  $!Games"));
        Assert.Null(MenuNames.Refusal("Games for $5"));
        Assert.Null(MenuNames.Refusal("OPL"));
    }

    [Fact]
    public void APlainNameHasNoNote()
    {
        Assert.Equal(("Open PS2 Loader", string.Empty), MenuNames.Fit("Open PS2 Loader"));
        Assert.Equal((string.Empty, string.Empty), MenuNames.Fit(string.Empty));
        Assert.Equal(("wLaunchELF 4.43x_isr [HDD] (1)", string.Empty), MenuNames.Fit("wLaunchELF 4.43x_isr [HDD] (1)"));
    }
}
