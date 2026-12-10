using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.UnitTests.Domain;

public sealed class DictionaryScopeTests
{
    private static readonly Guid App = Guid.NewGuid();
    private static readonly Guid Process = Guid.NewGuid();

    [Fact]
    public void Global_has_no_identifiers()
    {
        var scope = DictionaryScope.Create(null, null);
        Assert.Equal(DictionaryScopeKind.Global, scope.Kind);
        Assert.Equal("global", scope.ToString());
        Assert.Equal(DictionaryScope.Global, scope);
    }

    [Fact]
    public void Application_scope_has_parent_module_only()
    {
        var scope = DictionaryScope.Create(App, null);
        Assert.Equal(DictionaryScopeKind.Application, scope.Kind);
        Assert.StartsWith("app:", scope.ToString());
    }

    [Fact]
    public void Process_scope_has_both_identifiers()
    {
        var scope = DictionaryScope.Create(App, Process);
        Assert.Equal(DictionaryScopeKind.Process, scope.Kind);
        Assert.StartsWith("process:", scope.ToString());
    }

    [Fact]
    public void Module_without_parent_is_rejected()
    {
        var ex = Assert.Throws<DomainException>(() => DictionaryScope.Create(null, Process));
        Assert.Equal("scope.module_without_parent", ex.Code);
    }

    [Fact]
    public void Empty_guid_is_rejected() =>
        Assert.Throws<DomainException>(() => DictionaryScope.Create(Guid.Empty, null));

    [Theory]
    [InlineData("global", "global", true)]
    [InlineData("global", "process", true)]
    [InlineData("app", "app", true)]
    [InlineData("app", "process", true)]
    [InlineData("app", "global", false)]
    [InlineData("process", "process", true)]
    [InlineData("process", "app", false)]
    public void Parent_scope_cannot_be_narrower_than_child(string parent, string child, bool expected)
    {
        Assert.Equal(expected, Make(parent).CanBeParentOf(Make(child)));
    }

    [Fact]
    public void Application_parent_requires_same_application()
    {
        var other = DictionaryScope.Create(Guid.NewGuid(), null);
        Assert.False(DictionaryScope.Create(App, null).CanBeParentOf(other));
    }

    private static DictionaryScope Make(string kind) => kind switch
    {
        "global" => DictionaryScope.Global,
        "app" => DictionaryScope.Create(App, null),
        _ => DictionaryScope.Create(App, Process),
    };
}
