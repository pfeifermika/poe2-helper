using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Poe2Helper.Kurse;

internal sealed record Market(
    [property: JsonPropertyName("league")] string League,
    [property: JsonPropertyName("market_pair")] string[] Pair,
    [property: JsonPropertyName("volume_traded")] Dictionary<string, double> Volume);

internal sealed class RateLimitedException(TimeSpan wait) : HttpRequestException
{
    public TimeSpan Wait { get; } = wait;
}

internal static class GggApi
{
    private const string BaseUrl = "https://web.poecdn.com/api/currency-exchange/poe2/";
    private static readonly HttpClient Client = Http.Create("Poe2Helper/1.0 (contact: https://github.com/pfeifermika)");

    private sealed record Response([property: JsonPropertyName("markets")] Market[] Markets);

    // null = für diese Stunde gibt es (noch) keine Daten
    public static async Task<List<Market>?> GetMarketsAsync(DateTimeOffset hour, string league, CancellationToken token)
    {
        using var response = await Client.GetAsync(BaseUrl + hour.ToUnixTimeSeconds(), token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new RateLimitedException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(10));
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadFromJsonAsync<Response>(token);
        return content is { Markets.Length: > 0 } ? content.Markets.Where(m => m.League == league).ToList() : null;
    }
}
