namespace Loadout.Core;

/// <summary>What the boxes that find go by, Find a save and Find a game: words, whatever their case and accents, and a disc ID in any of its forms.</summary>
public sealed class FindTextTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("pokemon", true)] // without the accent
    [InlineData("POKÉMON", true)]
    [InlineData("poke colosseum", true)] // each word somewhere
    [InlineData("poke tekken", false)] // and every one
    [InlineData("SLUS-21005", true)] // the disc ID as the app shows it
    [InlineData("SLUS_210.05", true)] // as it is on the disc
    [InlineData("slus21005", true)] // and without its signs
    [InlineData("slus 21005", true)]
    [InlineData("SLUS_21005", true)]
    [InlineData("21005", true)]
    [InlineData("210.05", true)]
    [InlineData("slus-21006", false)]
    [InlineData("-", true)] // a part of the disc ID
    [InlineData("_", true)]
    [InlineData("!", false)]
    [InlineData("1.0", false)] // no part of a disc ID, though 10 is
    public void FindsByTitleAndDiscId(string typed, bool found) =>
        Assert.Equal(found, FindText.Matches(typed, "SLUS-21005", "Pokémon Colosseum", null));

    [Theory]
    [InlineData("Okami", "Ōkami")]
    [InlineData("baldur's gate", "Baldur’s Gate")]
    [InlineData("final fantasy", "ＦＩＮＡＬ ＦＡＮＴＡＳＹ")]
    [InlineData("Pokémon", "Pokemon")]
    [InlineData("カード", "カードヒーロー")]
    public void ALetterIsFoundHoweverItIsWritten(string typed, string title) => Assert.True(FindText.Matches(typed, null, title));

    [Fact]
    public void WhatHasNoDiscIdIsFoundByItsName()
    {
        Assert.True(FindText.Matches("home", null, "Homebrew"));
        Assert.True(FindText.Matches("my disc", "MYDISC", "My disc"));
        Assert.False(FindText.Matches("slus21005", null, "Homebrew"));
        Assert.False(FindText.Matches("slus21005", string.Empty, string.Empty));
    }
}
