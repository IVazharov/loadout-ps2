using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplConfigTextTests
{
    private static OplConfigText Parse(string text) => OplConfigText.Parse(Latin1(text)) ?? throw new InvalidOperationException("The text didn't parse.");

    private static string With(string text, params (string Key, string Value)[] changes) =>
        System.Text.Encoding.Latin1.GetString(Parse(text).With([.. changes.Select(change => KeyValuePair.Create(change.Key, change.Value))]));

    [Fact]
    public void OnlyTheChangedLineChanges()
    {
        var before = SetupFixture("conf_opl-1.2.cfg");

        var after = OplConfigText.Parse(before)!.With([KeyValuePair.Create("app_mode", "2")]);

        var was = System.Text.Encoding.Latin1.GetString(before).Split("\r\n");
        var now = System.Text.Encoding.Latin1.GetString(after).Split("\r\n");
        Assert.Equal(was.Length, now.Length);
        var changed = Enumerable.Range(0, was.Length).Where(line => was[line] != now[line]).ToList();
        var index = Assert.Single(changed);
        Assert.Equal(("app_mode=1", "app_mode=2"), (was[index], now[index]));
        Assert.Equal(before.Length, after.Length);
        Assert.DoesNotContain('\n', System.Text.Encoding.Latin1.GetString(after).Replace("\r\n", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void AMissingKeyIsAddedAtTheEndInTheFilesLineEnding()
    {
        Assert.Equal("usb_mode=1\nhdd_mode=2\napp_mode=1\n", With("usb_mode=1\nhdd_mode=2\n", ("app_mode", "1")));
        Assert.Equal("usb_mode=1\r\nhdd_mode=2\r\napp_mode=1\r\n", With("usb_mode=1\r\nhdd_mode=2\r\n", ("app_mode", "1")));

        // A file without a final newline gets one before the new line: else the new line would join the last.
        Assert.Equal("usb_mode=1\r\nhdd_mode=2\r\napp_mode=1\r\n", With("usb_mode=1\r\nhdd_mode=2", ("app_mode", "1")));
        Assert.Equal("usb_mode=1\nhdd_mode=2\napp_mode=1\n", With("usb_mode=1\nhdd_mode=2", ("app_mode", "1")));

        // A last line that ends in a CR alone gets its LF, which OPL reads the same (util.c drops the CR either way).
        Assert.Equal("hdd_mode=2\r\napp_mode=1\r\n", With("hdd_mode=2\r", ("app_mode", "1")));

        // An empty file, or one without any line end, gets OPL's own CRLF; two new keys keep their order.
        Assert.Equal("app_mode=1\r\nhdd_mode=0\r\n", With(string.Empty, ("app_mode", "1"), ("hdd_mode", "0")));
    }

    [Fact]
    public void AKeyWithSpacesIsAnotherKey()
    {
        var text = Parse("app_mode = 2\r\n");

        Assert.Null(text.Get("app_mode"));
        Assert.Equal(" 2", text.Get("app_mode "));
        Assert.Equal("app_mode = 2\r\napp_mode=1\r\n", With("app_mode = 2\r\n", ("app_mode", "1")));
    }

    [Fact]
    public void SpacesBeforeAKeyAreSkippedAsOplSkipsThem()
    {
        // config.c splitAssignment skips spaces and tabs before the key.
        var text = Parse(" \thdd_mode=2\r\n");

        Assert.Equal("2", text.Get("hdd_mode"));
        Assert.Equal("hdd_mode=0\r\n", With(" \thdd_mode=2\r\n", ("hdd_mode", "0")));
    }

    [Fact]
    public void AKeyTwiceChangesTheOneOplKeeps()
    {
        const string File = "hdd_mode=1\r\nusb_mode=0\r\nhdd_mode=2\r\napp_mode=1\r\n";

        Assert.Equal("2", Parse(File).Get("hdd_mode"));
        Assert.Equal("hdd_mode=1\r\nusb_mode=0\r\nhdd_mode=0\r\napp_mode=1\r\n", With(File, ("hdd_mode", "0")));
    }

    [Fact]
    public void AValueMayHoldAnEqualsSign()
    {
        Assert.Equal("a=b", Parse("smb_pass=a=b\r\n").Get("smb_pass"));
        Assert.Equal("smb_pass=c=d\r\n", With("smb_pass=a=b\r\n", ("smb_pass", "c=d")));
        Assert.Equal(string.Empty, Parse("smb_pass=\r\n").Get("smb_pass"));
    }

    [Fact]
    public void MixedLineEndingsAndALoneCrStayByteForByte()
    {
        const string File = "usb_mode=1\r\nhdd_mode=2\nlang=a\rb=1\r\nscrolling=1\napp_mode=0";

        Assert.Equal("usb_mode=1\r\nhdd_mode=0\nlang=a\rb=1\r\nscrolling=1\napp_mode=0", With(File, ("hdd_mode", "0")));
        Assert.Equal("usb_mode=1\r\nhdd_mode=2\nlang=a\rb=1\r\nscrolling=1\napp_mode=2", With(File, ("app_mode", "2")));

        // OPL ends a line only at an LF (util.c readFileBuffer), so a CR alone stays in the value it is in.
        var text = Parse(File);
        Assert.Equal("a\rb=1", text.Get("lang"));
        Assert.Null(text.Get("b"));
        Assert.Equal("1", text.Get("usb_mode"));
        Assert.Equal("0", text.Get("app_mode"));

        // The file's line ending is its first line's: a new key gets CRLF here.
        Assert.EndsWith("app_mode=0\r\neth_mode=1\r\n", With(File, ("eth_mode", "1")), StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownKeysAndCommentsStay()
    {
        const string File = "# my settings\r\nmy_own_key=yes\r\n\r\n  \t\r\nhdd_mode=2\r\n#hdd_mode=1\r\n";

        Assert.Equal("# my settings\r\nmy_own_key=yes\r\n\r\n  \t\r\nhdd_mode=0\r\n#hdd_mode=1\r\n", With(File, ("hdd_mode", "0")));

        // A line whose first byte is # is a comment to OPL (util.c readFileBuffer), so its key isn't read.
        var text = Parse(File);
        Assert.Equal("2", text.Get("hdd_mode"));
        Assert.Null(text.Get("#hdd_mode"));
        Assert.Equal("yes", text.Get("my_own_key"));
    }

    [Fact]
    public void AUtf8MarkIsSkippedAsOplSkipsIt()
    {
        byte[] file = [0xEF, 0xBB, 0xBF, .. Latin1("hdd_mode=2\r\n")];
        byte[] changed = [0xEF, 0xBB, 0xBF, .. Latin1("hdd_mode=0\r\n")];

        var text = OplConfigText.Parse(file)!;

        Assert.Equal("2", text.Get("hdd_mode"));
        Assert.Equal(changed, text.With([KeyValuePair.Create("hdd_mode", "0")]));
    }

    [Fact]
    public void ANewFileIsCrlfWithNoSpaces()
    {
        var file = OplConfigText.New([KeyValuePair.Create("usb_mode", "2"), KeyValuePair.Create("app_mode", "1"), KeyValuePair.Create("smb_share", "")]);

        Assert.Equal(Latin1("usb_mode=2\r\napp_mode=1\r\nsmb_share=\r\n"), file);
        Assert.Equal("2", OplConfigText.Parse(file)!.Get("usb_mode"));
    }

    [Fact]
    public void AFileThatIsntKeyValueTextCantBeRead()
    {
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\r\nusb_mode=\01\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\r\nthis line has no equals sign\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\r\n=2\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\r\n  =2\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\r\nusb:\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\x07\r\n")));
        Assert.Null(OplConfigText.Parse(Latin1("hdd_mode=2\x7F\r\n")));
        Assert.Null(OplConfigText.Parse(Lines(65 * 1024)));

        // 64 KB is still read, tabs and bytes above 0x7F too.
        Assert.NotNull(OplConfigText.Parse(Lines(64 * 1024)));
        Assert.Equal("\u00e9t\u00e9\tB", OplConfigText.Parse(Latin1("smb_share=\u00e9t\u00e9\tB\r\n"))!.Get("smb_share"));
    }

    [Fact]
    public void NoChangesGiveTheSameBytes()
    {
        var file = SetupFixture("conf_opl-1.2.cfg");
        var text = OplConfigText.Parse(file)!;

        Assert.Equal(file, text.With([]));
        Assert.Equal(file, text.With([KeyValuePair.Create("hdd_mode", "2")]));
        Assert.Equal(Latin1("hdd_mode=2"), OplConfigText.Parse(Latin1("hdd_mode=2"))!.With([]));
    }

    [Fact]
    public void AValueWithALineBreakIsRefusedWithoutShowingIt()
    {
        var text = Parse("smb_pass=old\r\n");

        var error = Assert.Throws<ArgumentException>(() => text.With([KeyValuePair.Create("smb_pass", "secret1\r\nhdd_mode=0")]));
        Assert.DoesNotContain("secret1", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => text.With([KeyValuePair.Create("hdd mode", "0")]));
        Assert.Throws<ArgumentException>(() => text.With([KeyValuePair.Create("hdd=mode", "0")]));
        Assert.Throws<ArgumentException>(() => OplConfigText.New([KeyValuePair.Create(string.Empty, "0")]));
        Assert.Throws<ArgumentException>(() => OplConfigText.New([KeyValuePair.Create("#hdd_mode", "0")]));
        Assert.Throws<ArgumentException>(() => OplConfigText.New([KeyValuePair.Create("smb_user", "\u0100")]));
    }

    // Lines of key=value text, CRLF, of exactly this many bytes.
    private static byte[] Lines(int bytes)
    {
        var text = new System.Text.StringBuilder();
        for (var line = 0; text.Length + 21 <= bytes; line++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"key{line:D6}=value\r\n");
        }

        text.Append('x', bytes - text.Length - 3).Append("=\r\n");
        return Latin1(text.ToString());
    }
}
