namespace AppDictionaries.Application.Abstractions;

/// <summary>Prosty walidator komendy. Zwraca listę błędów (pusta = poprawna).</summary>
public interface IValidator<in T>
{
    IEnumerable<Error> Validate(T instance);
}
