using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.Dictionaries;

namespace AppDictionaries.Application.Dictionaries;

internal static class DictionaryAccess
{
    /// <summary>Ładuje słownik i sprawdza, czy bieżący użytkownik ma wymagane prawa.</summary>
    public static async Task<Result<Dictionary>> LoadAuthorizedAsync(
        this IDictionaryRepository repository,
        Guid dictionaryId,
        ICurrentUser user,
        DictionaryRights required,
        CancellationToken cancellationToken)
    {
        var dictionary = await repository.GetAsync(dictionaryId, cancellationToken);
        if (dictionary is null)
        {
            return Error.NotFound("dictionary.not_found", $"Słownik {dictionaryId} nie istnieje.");
        }

        return dictionary.HasRights(user.UserId, user.GroupIds, required)
            ? Result<Dictionary>.Success(dictionary)
            : Result<Dictionary>.Failure(Error.Forbidden());
    }
}
