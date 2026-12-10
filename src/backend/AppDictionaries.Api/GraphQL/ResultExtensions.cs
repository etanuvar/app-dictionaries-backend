using HotChocolate;

namespace AppDictionaries.Api.GraphQL;

// Wewnątrz namespace – ma pierwszeństwo przed globalnym usingiem GreenDonut (HotChocolate), który też definiuje Result<T>.
using AppDictionaries.Application.Abstractions;

internal static class ResultExtensions
{
    /// <summary>Zwraca wartość albo rzuca błąd GraphQL z kodem (extensions.code) i typem błędu (extensions.type).</summary>
    public static T GetOrThrow<T>(this Result<T> result)
    {
        if (result.IsSuccess)
        {
            return result.Value;
        }

        var failure = result.Error!;
        throw new GraphQLException(
            ErrorBuilder.New()
                .SetMessage(failure.Message)
                .SetCode(failure.Code)
                .SetExtension("type", failure.Type.ToString())
                .Build());
    }

    public static bool Succeeded(this Result<Unit> result)
    {
        result.GetOrThrow();
        return true;
    }
}
