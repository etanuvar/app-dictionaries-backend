using System.Text.Json;
using AppDictionaries.IntegrationTests.Infrastructure;

namespace AppDictionaries.IntegrationTests;

/// <summary>Wspólne kroki scenariuszy (przez GraphQL – tak jak robi to UI).</summary>
internal static class DictionaryScenario
{
    public sealed record Created(Guid Id, string? PlainTextToken);

    public static async Task<Guid> CreateAsync(
        HttpClient client, string code, Guid? parentDictionaryId = null, string sourceType = "MANUAL", Guid? parentModuleId = null, Guid? moduleId = null) =>
        (await CreateWithTokenAsync(client, code, parentDictionaryId, sourceType, parentModuleId, moduleId)).Id;

    public static async Task<Created> CreateWithTokenAsync(
        HttpClient client, string code, Guid? parentDictionaryId = null, string sourceType = "MANUAL", Guid? parentModuleId = null, Guid? moduleId = null)
    {
        var response = await client.GraphQL(
            "mutation($input: CreateDictionaryInput!) { createDictionary(input: $input) { id generatedApiToken { plainTextToken } } }",
            new { input = new { code, name = $"Słownik {code}", description = (string?)null, parentModuleId, moduleId, parentDictionaryId, sourceType } });
        var result = response.Data("createDictionary");
        var token = result.GetProperty("generatedApiToken");
        return new Created(
            result.GetProperty("id").GetGuid(),
            token.ValueKind == JsonValueKind.Null ? null : token.GetProperty("plainTextToken").GetString());
    }

    public static async Task<Guid> UpsertEntryAsync(HttpClient client, Guid dictionaryId, string code, Guid? entryKey = null, Guid? parentEntryKey = null, string? label = null)
    {
        var response = await client.GraphQL(
            "mutation($input: UpsertEntryInput!) { upsertEntry(input: $input) }",
            new
            {
                input = new
                {
                    dictionaryId, entryKey, code, label = label ?? $"Etykieta {code}", description = (string?)null, sortOrder = 0, isActive = true,
                    validFrom = (string?)null, validTo = (string?)null, parentEntryKey, attributesJson = (string?)null,
                },
            });
        return response.Data("upsertEntry").GetGuid();
    }

    public static async Task<string> PublishAsync(HttpClient client, Guid dictionaryId, string? bump = null)
    {
        var response = await client.GraphQL(
            "mutation($input: PublishDraftInput!) { publishDraft(input: $input) }",
            new { input = new { dictionaryId, bump, changeNote = "test" } });
        return response.Data("publishDraft").GetString()!;
    }

    public static Task<JsonElement> GrantTokenAccessAsync(HttpClient client, Guid dictionaryId, Guid parentModuleId, params string[] rights) =>
        client.GraphQL(
            "mutation($input: GrantTokenAccessInput!) { grantTokenAccess(input: $input) }",
            new { input = new { dictionaryId, parentModuleId, rights } });

    public static async Task<string> RegenerateTokenAsync(HttpClient client, Guid parentModuleId) =>
        (await client.GraphQL(
            "mutation($m: UUID!) { regenerateApiToken(parentModuleId: $m) { plainTextToken } }",
            new { m = parentModuleId })).Data("regenerateApiToken").GetProperty("plainTextToken").GetString()!;

    public static Task<JsonElement> DetailsAsync(HttpClient client, Guid id) =>
        client.GraphQL(
            """
            query($id: UUID!) {
              dictionary(id: $id) {
                summary { code publishedVersion hasDraft ownerUserId }
                isOwner
                myRights
                published { version entries { entryKey code label } }
                draft { entries { code } }
                versions { version status }
                permissions { principalId rights }
                tokenGrants { apiTokenId parentModuleId prefix isActive rights }
                children { code }
                requiredBump
              }
            }
            """,
            new { id });
}
