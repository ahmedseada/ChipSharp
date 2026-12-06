using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using ChipSharp.Abstractions;

namespace ChipSharp.Setup;

/// <summary>Where <see cref="ToolInstaller"/> reads a download from: the web (<see cref="HttpsDownloadSource"/>), or a test's files.</summary>
public interface IDownloadSource
{
    /// <summary>Opens the download at <paramref name="url"/>: its bytes, and its length when known.</summary>
    Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken);
}

/// <summary>
/// Downloads over https, and only https: an http://, file:// or any other URL is refused before anything is read (a
/// redirect to http is not followed either, as .NET's HttpClient follows none from https to http).
/// </summary>
public sealed class HttpsDownloadSource : IDownloadSource, IDisposable
{
    private readonly HttpClient _client;

    public HttpsDownloadSource()
    {
        // no time limit on the whole download (LLVM's is near a gigabyte); a stalled one fails in ToolInstaller
        _client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var version = typeof(HttpsDownloadSource).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "0";
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ChipSharp-setup", version));
    }

    public async Task<(Stream Content, long? Length)> OpenAsync(Uri url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        Check(url);

        HttpResponseMessage response;
        try
        {
            response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new ChipSharpException($"{url} could not be downloaded: {e.Message}", e);
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = $"{(int)response.StatusCode} {response.ReasonPhrase}";
            response.Dispose();
            throw new ChipSharpException($"{url} could not be downloaded: the server answered {status}.");
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return (stream, response.Content.Headers.ContentLength);
    }

    /// <summary>Refuses a URL that is not https.</summary>
    public static void Check(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps)
        {
            throw new ChipSharpException($"'{url}' is not an https URL: chipsharp setup downloads over https only.");
        }
    }

    public void Dispose() => _client.Dispose();
}
