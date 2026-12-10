namespace AppDictionaries.Domain.Common;

public enum DomainErrorKind
{
    Validation,
    Conflict,
    Forbidden,
}

/// <summary>Naruszenie reguły domenowej. Dekorator komend zamienia je na <c>Result</c> z błędem.</summary>
public sealed class DomainException(string code, string message, DomainErrorKind kind = DomainErrorKind.Validation)
    : Exception(message)
{
    public string Code { get; } = code;
    public DomainErrorKind Kind { get; } = kind;
}
