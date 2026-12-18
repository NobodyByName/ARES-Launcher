using Ares.Launcher.Core.Updates;

namespace Ares.Launcher.Core.Tests;

public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("2026121601", true)]
    [InlineData("2000010101", true)]
    [InlineData("dev", false)]
    [InlineData("2026121600", false)]
    [InlineData("2026133101", false)]
    [InlineData("202612160", false)]
    [InlineData("1999123101", false)]
    [InlineData(null, false)]
    public void Parses_only_release_versions(string? text, bool valid) =>
        Assert.Equal(valid, ReleaseVersion.TryParse(text, out _));

    [Fact]
    public void Later_releases_compare_greater()
    {
        Assert.True(ReleaseVersion.TryParse("2026121602", out ReleaseVersion later));
        Assert.True(ReleaseVersion.TryParse("2026121601", out ReleaseVersion earlier));
        Assert.True(later > earlier);
        Assert.Equal("2026121602", later.ToString());
    }
}
