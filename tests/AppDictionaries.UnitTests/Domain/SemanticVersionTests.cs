using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.UnitTests.Domain;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("1.2.3", VersionBump.Major, "2.0.0")]
    [InlineData("1.2.3", VersionBump.Minor, "1.3.0")]
    [InlineData("1.2.3", VersionBump.Patch, "1.2.4")]
    [InlineData("1.2.3", VersionBump.None, "1.2.3")]
    public void Bump_follows_semver(string start, VersionBump bump, string expected) =>
        Assert.Equal(expected, SemanticVersion.Parse(start).Bump(bump).ToString());

    [Theory]
    [InlineData("1.2")]
    [InlineData("a.b.c")]
    [InlineData("-1.0.0")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_versions_are_rejected(string? value)
    {
        Assert.False(SemanticVersion.TryParse(value, out _));
        if (value is not null)
        {
            Assert.Throws<DomainException>(() => SemanticVersion.Parse(value));
        }
    }

    [Fact]
    public void Versions_are_ordered()
    {
        var versions = new[] { "1.10.0", "1.2.0", "2.0.0", "1.2.1" }.Select(SemanticVersion.Parse).Order().Select(v => v.ToString());
        Assert.Equal(new[] { "1.2.0", "1.2.1", "1.10.0", "2.0.0" }, versions);
        Assert.Equal(1, SemanticVersion.Initial.CompareTo(null));
    }
}
