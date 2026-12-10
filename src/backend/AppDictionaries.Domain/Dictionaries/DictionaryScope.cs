using AppDictionaries.Domain.Common;

namespace AppDictionaries.Domain.Dictionaries;

public enum DictionaryScopeKind
{
    Global = 0,
    Application = 1,
    Process = 2,
}

/// <summary>
/// Zakres słownika: globalny (brak identyfikatorów), aplikacji (ParentModuleId) lub procesu (ParentModuleId + ModuleId).
/// </summary>
public readonly record struct DictionaryScope
{
    private DictionaryScope(Guid? parentModuleId, Guid? moduleId)
    {
        ParentModuleId = parentModuleId;
        ModuleId = moduleId;
    }

    public Guid? ParentModuleId { get; }
    public Guid? ModuleId { get; }

    public DictionaryScopeKind Kind => (ParentModuleId, ModuleId) switch
    {
        (null, null) => DictionaryScopeKind.Global,
        (not null, null) => DictionaryScopeKind.Application,
        _ => DictionaryScopeKind.Process,
    };

    public static DictionaryScope Global => new(null, null);

    public static DictionaryScope Create(Guid? parentModuleId, Guid? moduleId)
    {
        if (parentModuleId == Guid.Empty || moduleId == Guid.Empty)
        {
            throw new DomainException("scope.empty_guid", "Identyfikator modułu nie może być pustym GUID-em.");
        }

        if (moduleId is not null && parentModuleId is null)
        {
            throw new DomainException("scope.module_without_parent", "Słownik procesu wymaga ParentModuleId (aplikacji).");
        }

        return new DictionaryScope(parentModuleId, moduleId);
    }

    /// <summary>Czy ten zakres może być rodzicem słownika o zakresie <paramref name="child"/> (rodzic nie może być węższy).</summary>
    public bool CanBeParentOf(DictionaryScope child) => Kind switch
    {
        DictionaryScopeKind.Global => true,
        DictionaryScopeKind.Application => child.ParentModuleId == ParentModuleId,
        _ => child.Kind == DictionaryScopeKind.Process && child.ParentModuleId == ParentModuleId && child.ModuleId == ModuleId,
    };

    public override string ToString() => Kind switch
    {
        DictionaryScopeKind.Global => "global",
        DictionaryScopeKind.Application => $"app:{ParentModuleId}",
        _ => $"process:{ParentModuleId}/{ModuleId}",
    };
}
