using System.Globalization;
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
    private Uri _baseAddress;

    public Uri BaseAddress => Volatile.Read(ref _baseAddress);

    public KazakApiClient(string baseUrl, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        var normalized = RepoLocator.NormalizeBackendUrl(baseUrl);
        _baseAddress = new Uri(normalized + "/");
        _httpClient = handler != null
            ? new HttpClient(handler, disposeHandler: false)
            : new HttpClient();
        _ownsHttpClient = true;
        _httpClient.Timeout = timeout ?? TimeSpan.FromSeconds(3);
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(ClientHeaderName, DesktopClientHeaderValue);
    }

    public void UpdateBaseUrl(string url)
    {
        var normalized = RepoLocator.NormalizeBackendUrl(url);
        Volatile.Write(ref _baseAddress, new Uri(normalized + "/"));
    }

    private Uri BuildUri(string relativePath) => new(BaseAddress, relativePath);

    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken = default)
    {
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return status != null;
    }

    public async Task<BackendStatusResponse?> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync(BuildUri("api/analyze/status"), cancellationToken).ConfigureAwait(false);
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
            using var response = await _httpClient.GetAsync(BuildUri("api/analyze/latest"), cancellationToken).ConfigureAwait(false);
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
            using var response = await _httpClient.GetAsync(BuildUri("api/settings"), cancellationToken).ConfigureAwait(false);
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
            using var response = await _httpClient.PutAsJsonAsync(BuildUri("api/settings"), settings, JsonOptions, cancellationToken)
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
            using var response = await _httpClient.GetAsync(BuildUri("api/review/current"), cancellationToken).ConfigureAwait(false);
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
            using var response = await _httpClient.GetAsync(BuildUri("api/review/last"), cancellationToken).ConfigureAwait(false);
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
            using var response = await _httpClient.PostAsync(BuildUri("api/review/reset"), content: null, cancellationToken)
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

    public async Task<IReadOnlyList<ArchivedGameSummaryDto>> GetArchivedGamesAsync(
        int limit = 50,
        int offset = 0,
        string? platform = null,
        string? search = null,
        string? opening = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var clampedLimit = Math.Clamp(limit, 1, 200);
            var clampedOffset = Math.Max(0, offset);
            var queryParts = new List<string>(5)
            {
                $"limit={clampedLimit.ToString(CultureInfo.InvariantCulture)}"
            };
            if (clampedOffset > 0)
                queryParts.Add($"offset={clampedOffset.ToString(CultureInfo.InvariantCulture)}");
            if (!string.IsNullOrWhiteSpace(platform))
                queryParts.Add($"platform={Uri.EscapeDataString(platform.Trim())}");
            if (!string.IsNullOrWhiteSpace(search))
                queryParts.Add($"q={Uri.EscapeDataString(search.Trim())}");
            if (!string.IsNullOrWhiteSpace(opening))
                queryParts.Add($"opening={Uri.EscapeDataString(opening.Trim())}");

            var relative = "api/games?" + string.Join("&", queryParts);
            using var response = await _httpClient.GetAsync(BuildUri(relative), cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return [];

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return [];

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize<List<ArchivedGameSummaryDto>>(json, JsonOptions) ?? [];
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("games", out var gamesElem) && gamesElem.ValueKind == JsonValueKind.Array)
                {
                    return gamesElem.Deserialize<List<ArchivedGameSummaryDto>>(JsonOptions) ?? [];
                }
                if (doc.RootElement.TryGetProperty("items", out var itemsElem) && itemsElem.ValueKind == JsonValueKind.Array)
                {
                    return itemsElem.Deserialize<List<ArchivedGameSummaryDto>>(JsonOptions) ?? [];
                }
            }

            return [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }

    public async Task<ArchivedGameDetailDto?> GetArchivedGameDetailAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        try
        {
            var relative = $"api/games/{Uri.EscapeDataString(gameId.Trim())}";
            using var response = await _httpClient.GetAsync(BuildUri(relative), cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<ArchivedGameDetailDto>(JsonOptions, cancellationToken)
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

    public async Task<BatchReviewProgressDto?> StartBatchReviewAsync(
        string gameId,
        int? targetDepth = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        try
        {
            var encodedId = Uri.EscapeDataString(gameId.Trim());
            var relative = targetDepth.HasValue
                ? $"api/games/{encodedId}/analyze?depth={Math.Clamp(targetDepth.Value, KazakSettings.MinDepth, KazakSettings.MaxDepth).ToString(CultureInfo.InvariantCulture)}"
                : $"api/games/{encodedId}/analyze";

            using var response = await _httpClient.PostAsync(BuildUri(relative), content: null, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<BatchReviewProgressDto>(JsonOptions, cancellationToken)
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

    public async Task<bool> CancelBatchReviewAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return false;

        try
        {
            var relative = $"api/games/{Uri.EscapeDataString(gameId.Trim())}/analyze";
            using var response = await _httpClient.DeleteAsync(BuildUri(relative), cancellationToken)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public async Task<ArchivedGameDetailDto?> ImportPgnAsync(
        PgnImportRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Pgn))
            return null;

        try
        {
            using var response = await _httpClient.PostAsJsonAsync(
                BuildUri("api/games/import-pgn"),
                request,
                JsonOptions,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<ArchivedGameDetailDto>(JsonOptions, cancellationToken)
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

    public async Task<string?> ExportPgnAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return null;

        try
        {
            var relative = $"api/games/{Uri.EscapeDataString(gameId.Trim())}/pgn";
            using var response = await _httpClient.GetAsync(BuildUri(relative), cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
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

    public async Task<AnalysisResult?> AnalyzeSandboxPositionAsync(
        string fen,
        int depth = 16,
        int multiPv = 3,
        bool includeThreat = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fen))
            return null;

        try
        {
            var payload = new
            {
                fen = fen.Trim(),
                depth = Math.Clamp(depth, KazakSettings.MinDepth, KazakSettings.MaxDepth),
                multiPv = Math.Clamp(multiPv, KazakSettings.MinMultiPv, KazakSettings.MaxMultiPv),
                includeThreat
            };

            using var response = await _httpClient.PostAsJsonAsync(
                BuildUri("api/games/sandbox-analyze"),
                payload,
                JsonOptions,
                cancellationToken).ConfigureAwait(false);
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

    public async Task<bool> DeleteArchivedGameAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId))
            return false;

        try
        {
            var relative = $"api/games/{Uri.EscapeDataString(gameId.Trim())}";
            using var response = await _httpClient.DeleteAsync(BuildUri(relative), cancellationToken)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public async Task<PlayerInsightsDto?> GetPlayerInsightsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync(BuildUri("api/games/insights"), cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<PlayerInsightsDto>(JsonOptions, cancellationToken)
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
