using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

public sealed class KazakApiClient : IKazakApiClient
{
    public const string ClientHeaderName = "X-Kazak-Client";
    public const string DesktopClientHeaderValue = "desktop";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public Uri BaseAddress => _httpClient.BaseAddress!;

    public KazakApiClient(string baseUrl, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        var normalized = RepoLocator.NormalizeBackendUrl(baseUrl);
        _httpClient = handler != null
            ? new HttpClient(handler, disposeHandler: false)
            : new HttpClient();
        _ownsHttpClient = true;
        _httpClient.BaseAddress = new Uri(normalized + "/");
        _httpClient.Timeout = timeout ?? TimeSpan.FromSeconds(3);
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(ClientHeaderName, DesktopClientHeaderValue);
    }

    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken = default)
    {
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return status != null;
    }

    public async Task<BackendStatusResponse?> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/analyze/status", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<BackendStatusResponse>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<AnalysisResult?> GetLatestAnalysisAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/analyze/latest", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<AnalysisResult>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<KazakSettings?> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/settings", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<KazakSettings>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<KazakSettings?> PutSettingsAsync(KazakSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.PutAsJsonAsync("api/settings", settings, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<KazakSettings>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<GameReviewSummary?> GetCurrentReviewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/review/current", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<GameReviewSummary>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<GameReviewSummary?> GetLastReviewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/review/last", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<GameReviewSummary>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<GameReviewSummary?> ResetReviewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.PostAsync("api/review/reset", content: null, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<GameReviewSummary>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
