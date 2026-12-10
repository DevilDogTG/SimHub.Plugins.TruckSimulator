using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// Reads channel files and downloads packages from the family's packages repo, for the installs this plugin's page runs
/// (Navigation Dash, docs/adr/ADR-0010; dashboards, ADR-0013).
/// </summary>
/// <param name="http">The HTTP client; it must follow redirects (GitHub's downloads redirect to its file storage).</param>
/// <param name="installed">This plugin's version, for the user agent.</param>
internal sealed class PackageClient(HttpClient http, SemanticVersion installed)
{
    private readonly ProductInfoHeaderValue _userAgent = new("DevDogs.TruckSimulator", installed.ToString());

    /// <summary>
    /// Says what went wrong in a check or an install, for the user.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <returns>The text.</returns>
    public static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        TaskCanceledException => "GitHub did not answer in time",
        HttpRequestException => "could not reach GitHub (" + (ex.InnerException?.Message ?? ex.Message) + ")",
        IOException or UnauthorizedAccessException => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };

    /// <summary>
    /// Gets a product's channel file.
    /// </summary>
    /// <param name="productId">The package id.</param>
    /// <param name="name">The product's name, for the user.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The file's text.</returns>
    /// <exception cref="UpdateException">No channel yet, or GitHub refused.</exception>
    public async Task<string> GetChannelAsync(string productId, string name, CancellationToken cancellationToken)
    {
        using var request = Request(PackageChannel.Url(productId), "application/json");
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new UpdateException($"no release of {name} is published yet");
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
        {
            throw new UpdateException("GitHub refused the request (too many checks from this network); try again later");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads a package, refusing more than <see cref="NavigationDashInstall.MaxDownloadSize"/> bytes.
    /// </summary>
    /// <param name="url">The package.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="UpdateException">The download failed or is too large.</exception>
    public async Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken)
    {
        using var request = Request(url, "application/octet-stream");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"the download failed: {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (content.Length + read > NavigationDashInstall.MaxDownloadSize)
            {
                throw new UpdateException("the download is larger than expected");
            }

            content.Write(buffer, 0, read);
        }

        return content.ToArray();
    }

    private HttpRequestMessage Request(Uri url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }
}
