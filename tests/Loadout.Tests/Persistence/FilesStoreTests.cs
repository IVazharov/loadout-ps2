namespace Loadout.Persistence;

public sealed class FilesStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-files-store-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // What once proved a cut change stays its proof, whatever is noted of the same bytes later.
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void APartOnceProvenStaysSo(bool first, bool later, bool proven)
    {
        var store = new FilesStore(Path.Combine(_root, "files.sqlite"));
        var sha = new string('a', 64);

        store.AddPart("c0ffee", "mc0:/A/B", sha, first);
        store.AddPart("c0ffee", "mc0:/A/B", sha, later);

        Assert.Equal([sha], store.Parts("c0ffee", "mc0:/A/B"));
        Assert.Equal(proven ? [sha] : [], store.Parts("c0ffee", "mc0:/A/B", proven: true));
    }
}
