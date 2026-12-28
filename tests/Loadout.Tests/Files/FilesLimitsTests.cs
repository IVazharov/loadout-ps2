namespace Loadout.Files;

public sealed class FilesLimitsTests
{
    [Fact]
    public void TheLimitsAreTheOwners()
    {
        Assert.Equal(new FilesLimits(1_073_741_824, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(2)), FilesLimits.Default);
    }
}
