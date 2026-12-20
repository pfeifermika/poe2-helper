using System.Net;
using System.Net.Http;

namespace Poe2Helper;

internal static class Http
{
    public static HttpClient Create(string userAgent = "Poe2Helper/1.0")
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }
}
