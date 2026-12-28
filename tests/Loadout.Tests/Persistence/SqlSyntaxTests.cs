using System.Text.RegularExpressions;

namespace Loadout.Persistence;

/// <summary>
/// Loadout uses Windows' own SQLite, which older builds of Windows 10 have older versions of: the README promises 3.12.2. A
/// statement with newer syntax fails there each time it is prepared, and the tests, which run on this PC's newer one, can't
/// see it. So every SQL text of the source is read for it.
/// </summary>
public sealed partial class SqlSyntaxTests
{
    // Each with the version of SQLite that brought it.
    private static readonly (string What, string Pattern)[] Newer =
    [
        ("row values, 3.15", @"\(\s*\w+\s*,\s*\w+[^()]*\)\s*(=|<>|<|>|\bIN\b)\s*\("),
        ("TRUE and FALSE, 3.23", @"\b(DEFAULT|SET \w+ =|WHERE \w+ =|IS|IS NOT)\s+(TRUE|FALSE)\b"),
        ("ON CONFLICT … DO, 3.24", @"\bON\s+CONFLICT\s*(\([^)]*\))?\s*(WHERE[^;]*)?\s*DO\b"),
        ("excluded., 3.24", @"\bexcluded\s*\."),
        ("window functions, 3.25", @"\bOVER\s*(\(|\w+\s*(,|FROM\b|\)))"),
        ("RENAME COLUMN, 3.25", @"\bRENAME\s+COLUMN\b"),
        ("VACUUM INTO, 3.27", @"\bVACUUM\b[^;]*\bINTO\b"),
        ("NULLS FIRST and LAST, 3.30", @"\bNULLS\s+(FIRST|LAST)\b"),
        ("FILTER, 3.30", @"\bFILTER\s*\(\s*WHERE\b"),
        ("generated columns, 3.31", @"\bGENERATED\s+ALWAYS\b|\)\s*(STORED|VIRTUAL)\b"),
        ("iif, 3.32", @"\bIIF\s*\("),
        ("pragma functions, 3.16", @"\bpragma_\w+\b"),
        ("UPDATE … FROM, 3.33", @"\bUPDATE\s+\w+\s+SET\b[^;()]*(?<![$@:])\bFROM\b"),
        ("RETURNING, 3.35", @"\bRETURNING\b"),
        ("DROP COLUMN, 3.35", @"\bALTER\s+TABLE\b[^;]*\bDROP\b"),
        ("MATERIALIZED, 3.35", @"\bMATERIALIZED\b"),
        ("STRICT tables, 3.37", @"\)\s*(WITHOUT\s+ROWID\s*,\s*)?STRICT\b"),
        ("JSON, not in every build before 3.38", @"\bjson_\w+\s*\(|->>?\s*'"),
        ("unixepoch, 3.38", @"\bunixepoch\s*\("),
        ("IS DISTINCT FROM, 3.39", @"\bIS\s+(NOT\s+)?DISTINCT\s+FROM\b"),
        ("RIGHT and FULL JOIN, 3.39", @"\b(RIGHT|FULL)\s+(OUTER\s+)?JOIN\b"),
        ("concat and string_agg, 3.44", @"\b(concat|concat_ws|string_agg)\s*\("),
    ];

    // The tests' own statements too, as they run on Windows 10 before a release. This file holds the examples of what's too new.
    private static readonly string[] Folders = ["src", "tests"];

    [Fact]
    public void NoSqlIsNewerThanTheOldestSqliteLoadoutRunsOn()
    {
        var read = Folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(RepoRoot(), folder), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal)
                    && Path.GetFileName(file) != "SqlSyntaxTests.cs")
                .SelectMany(file => SqlOf(File.ReadAllText(file)).Select(sql => (Folder: folder, File: Path.GetFileName(file), Sql: sql))))
            .ToList();

        // The stores' statements are found at all, those in raw strings too.
        var stores = read.Count(text => text.Folder == "src");
        Assert.True(stores > 80, "Only " + stores + " SQL texts were found.");
        Assert.Contains(read, text => text.File == "SaveBackupStore.cs" && text.Sql.Contains("CREATE TABLE IF NOT EXISTS incomplete_saves", StringComparison.Ordinal));
        Assert.Contains(read, text => text.File == "SettingsTests.cs" && text.Sql.Contains("CREATE TABLE app_settings", StringComparison.Ordinal));
        Assert.Empty(read.SelectMany(text => TooNew(text.Sql).Select(what => text.File + ": " + what + ": " + text.Sql.Trim())));
    }

    [Theory]
    [InlineData("INSERT INTO a (b) VALUES ($b)\nON CONFLICT (b) DO UPDATE SET c = max(c, excluded.c);", "ON CONFLICT … DO, 3.24")]
    [InlineData("INSERT INTO a (b) VALUES ($b) ON CONFLICT DO NOTHING;", "ON CONFLICT … DO, 3.24")]
    [InlineData("SELECT row_number() OVER (ORDER BY b) FROM a;", "window functions, 3.25")]
    [InlineData("SELECT sum(b) OVER w FROM a WINDOW w AS (ORDER BY b);", "window functions, 3.25")]
    [InlineData("DELETE FROM a WHERE b = $b RETURNING c;", "RETURNING, 3.35")]
    [InlineData("ALTER TABLE a DROP COLUMN b;", "DROP COLUMN, 3.35")]
    [InlineData("ALTER TABLE a RENAME COLUMN b TO c;", "RENAME COLUMN, 3.25")]
    [InlineData("UPDATE a SET b = c.b FROM c WHERE a.id = c.id;", "UPDATE … FROM, 3.33")]
    [InlineData("SELECT b FROM a ORDER BY b DESC NULLS LAST;", "NULLS FIRST and LAST, 3.30")]
    [InlineData("SELECT iif(b, 1, 0) FROM a;", "iif, 3.32")]
    [InlineData("CREATE TABLE a (b INTEGER) STRICT;", "STRICT tables, 3.37")]
    [InlineData("SELECT 1 FROM a WHERE (b, c) = ($b, $c);", "row values, 3.15")]
    public void NewerSyntaxIsFoundInACommandsText(string sql, string what)
    {
        Assert.Contains(what, TooNew(Assert.Single(SqlOf("command.CommandText = \"\"\"\n" + sql + "\n\"\"\";"))));
        Assert.Contains(what, TooNew(Assert.Single(SqlOf("Execute(\"" + sql.Replace("\n", " ", StringComparison.Ordinal) + "\");"))));
    }

    // A text in pieces, in small letters, with a bracket before FROM, and a pragma as a table.
    [Theory]
    [InlineData("Execute(\"INSERT INTO a (b) VALUES ($b) ON CONFLICT (b) \" +\n    \"DO UPDATE SET c = 1;\");", "ON CONFLICT … DO, 3.24")]
    [InlineData("Execute(\"insert into a (b) values ($b) on conflict (b) do nothing;\");", "ON CONFLICT … DO, 3.24")]
    [InlineData("Execute(\"UPDATE a SET b = max(c.b, 1) FROM c;\");", "UPDATE … FROM, 3.33")]
    [InlineData("Execute(\"SELECT name FROM pragma_table_info('a');\");", "pragma functions, 3.16")]
    [InlineData("Execute($\"delete from {table} returning b;\");", "RETURNING, 3.35")]
    public void NewerSyntaxIsFoundHoweverTheTextIsWritten(string source, string what) => Assert.Contains(what, TooNew(Assert.Single(SqlOf(source))));

    [Theory]
    [InlineData("UPDATE a SET b = (SELECT MAX(b) + 1 FROM a WHERE c = $c) WHERE d = $d;")]
    [InlineData("INSERT OR REPLACE INTO a (b, c) VALUES ($b, $c);")]
    [InlineData("SELECT b, max(c, $c) FROM a WHERE b IN (SELECT b FROM d) ORDER BY c DESC, rowid DESC;")]
    [InlineData("CREATE TABLE IF NOT EXISTS a (b TEXT NOT NULL, c INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (b, c));")]
    public void OlderSyntaxPasses(string sql) => Assert.Empty(TooNew(Assert.Single(SqlOf("Execute(\"" + sql + "\");"))));

    // Looked at as it is and without what stands in brackets, so a function's own don't hide what follows them.
    private static IEnumerable<string> TooNew(string sql)
    {
        var bare = sql;
        for (var before = string.Empty; before != bare;)
        {
            before = bare;
            bare = Regex.Replace(bare, @"\([^()]*\)", " ");
        }

        return Newer.Where(each => Regex.IsMatch(sql, each.Pattern, RegexOptions.IgnoreCase) || Regex.IsMatch(bare, each.Pattern, RegexOptions.IgnoreCase)).Select(each => each.What);
    }

    // The string literals of a source file that hold SQL, those joined with + as one: known by a statement's word in capitals, as
    // the stores write them, or by a statement's start in any.
    private static List<string> SqlOf(string source)
    {
        var texts = new List<string>();
        var end = -1;
        foreach (var match in Literal().Matches(source).Where(match => match.Groups["text"].Success))
        {
            var text = match.Groups["text"].Value;
            if (end >= 0 && Regex.IsMatch(source[end..match.Index], @"^\s*\+\s*[$@]*$"))
            {
                texts[^1] += text;
            }
            else
            {
                texts.Add(text);
            }

            end = match.Index + match.Length;
        }

        return texts.FindAll(text => Statement().IsMatch(text) || AnyCase().IsMatch(text));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Loadout.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository's root (Loadout.slnx) was not found above " + AppContext.BaseDirectory);
    }

    // A comment, a character, a raw string or a string, in that order, so a quote in one of them starts no other.
    [GeneratedRegex("//[^\\r\\n]*|/\\*[\\s\\S]*?\\*/|'(?:\\\\.|[^'\\\\\\r\\n])+'|\"{3}(?<text>[\\s\\S]*?)\"{3}|\"(?<text>(?:\\\\.|[^\"\\\\\\r\\n])*)\"")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\b(SELECT|INSERT|UPDATE|DELETE|CREATE|ALTER|DROP|VACUUM|ON CONFLICT|RETURNING)\b")]
    private static partial Regex Statement();

    [GeneratedRegex(@"\b(select\b[^;]*\bfrom\s+\w+|insert\s+(or\s+\w+\s+)?into\s+\S+\s*\(|update\s+\w+\s+set\s+\w+\s*=|delete\s+from\s+\S+|create\s+(table|index|trigger|view)|alter\s+table)", RegexOptions.IgnoreCase)]
    private static partial Regex AnyCase();
}
