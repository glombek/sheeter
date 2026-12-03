using Sheeter.App;
using Sheeter.App.ViewModels;
using Sheeter.Core.Actions;
using Xunit;

namespace Sheeter.App.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3+abc123", "1.2.3")]
    [InlineData("1.2.3-beta.1+abc123", "1.2.3-beta.1")]
    [InlineData(null, AppVersion.DevVersion)]
    [InlineData("", AppVersion.DevVersion)]
    public void Format_DropsBuildMetadataAndDefaultsToTheDevVersion(string? informational, string expected)
    {
        Assert.Equal(expected, AppVersion.Format(informational));
    }

    [Fact]
    public void Current_IsTheBuildVersionWithoutMetadata()
    {
        // 0.0.0-dev for an untagged build, the tag's version (e.g. 1.2.3) for a release build.
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", AppVersion.Current);
        Assert.Equal(AppVersion.Current == AppVersion.DevVersion, AppVersion.IsDevBuild);
    }

    [Fact]
    public void TheWindowTitle_ShowsTheVersion()
    {
        var main = new MainViewModel(new ActionRegistry());

        Assert.Equal($"Sheeter {AppVersion.Current}", main.WindowTitle);
    }
}
