using System.Net;
using System.Text;

namespace AppDictionaries.IntegrationTests.Infrastructure;

/// <summary>Zastępuje sieć: zwraca odpowiedź z podanej funkcji i zapamiętuje wysłane żądania.</summary>
internal sealed class StubHttpMessageHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public static StubHttpMessageHandler Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    public static StubHttpMessageHandler Unavailable() => new(() => throw new HttpRequestException("Brak połączenia."));

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(respond());
    }
}
