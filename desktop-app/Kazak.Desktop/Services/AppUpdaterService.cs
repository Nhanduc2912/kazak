using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kazak.Desktop.Services;

public sealed record UpdateCheckResult(
    bool Success,
    bool IsUpdateAvailable,
    string CurrentVersion,
    string? LatestVersion = null,
    string? AssetName = null,
    string? DownloadUrl = null,
    string? ReleaseNotesUrl = null,
    string? ErrorMessage = null,
    string? Sha256SumsUrl = null);

public sealed record UpdateDownloadResult(
    bool Success,
    string? InstallerPath = null,
    string? ErrorMessage = null);

public interface IAppUpdaterService
{
    string CurrentVersion { get; }
    bool IsWindowsPlatform { get; }

    Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default);

    Task<UpdateDownloadResult> DownloadInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    bool LaunchInstallerInPlace(string installerPath);

    bool OpenReleasesPage(string? url = null);
}

/// <summary>
/// 1-click in-place GitHub Releases auto-updater for kazak Desktop.
/// Checks releases/latest, downloads kazak-Setup-v*-win-x64.exe into %TEMP%,
/// verifies the PE binary header, and launches Inno Setup with /SILENT /CLOSEAPPLICATIONS
/// so %LOCALAPPDATA%\kazak\ settings and Stockfish 17 are preserved without uninstalling.
/// </summary>
public sealed class AppUpdaterService : IAppUpdaterService, IDisposable
{
    public const string DefaultLatestReleaseApiUrl =
        "https://api.github.com/repos/Nhanduc2912/kazak/releases/latest";

    public const string DefaultReleasesPageUrl =
        "https://github.com/Nhanduc2912/kazak/releases/latest";

    public const string FallbackCurrentVersion = "2.0.0";
    public const string SilentInstallerArguments = "/SILENT /CLOSEAPPLICATIONS";

    private static readonly string[] TrustedDownloadHostSuffixes =
    [
        "github.com",
        "githubusercontent.com"
    ];

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _latestReleaseApiUrl;
    private readonly string _tempDirectory;
    private readonly Func<OSPlatform> _getOsPlatform;
    private readonly Func<string, string, bool> _launchProcess;
    private readonly Func<string, bool> _openUrl;

    public AppUpdaterService(
        HttpClient? httpClient = null,
        string? currentVersion = null,
        string? latestReleaseApiUrl = null,
        string? tempDirectory = null,
        Func<OSPlatform>? getOsPlatform = null,
        Func<string, string, bool>? launchProcess = null,
        Func<string, bool>? openUrl = null)
    {
        CurrentVersion = NormalizeVersionString(currentVersion ?? ResolveAssemblyVersion());
        _latestReleaseApiUrl = string.IsNullOrWhiteSpace(latestReleaseApiUrl)
            ? DefaultLatestReleaseApiUrl
            : latestReleaseApiUrl.Trim();
        _tempDirectory = string.IsNullOrWhiteSpace(tempDirectory)
            ? Path.GetTempPath()
            : tempDirectory;
        _getOsPlatform = getOsPlatform ?? GetCurrentOsPlatform;
        _launchProcess = launchProcess ?? StartInstallerProcess;
        _openUrl = openUrl ?? OpenBrowserUrl;

        if (httpClient != null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(3)
            };
            _httpClient.DefaultRequestHeaders.UserAgent.Add(
                new ProductInfoHeaderValue("kazak-desktop", CurrentVersion));
            _httpClient.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            _ownsHttpClient = true;
        }
    }

    public string CurrentVersion { get; }

    public bool IsWindowsPlatform => _getOsPlatform() == OSPlatform.Windows;

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseApiUrl);
            if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("kazak-desktop", CurrentVersion));
            }
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    Success: true,
                    IsUpdateAvailable: false,
                    CurrentVersion: CurrentVersion,
                    LatestVersion: CurrentVersion,
                    ReleaseNotesUrl: DefaultReleasesPageUrl);
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UpdateCheckResult(
                    Success: false,
                    IsUpdateAvailable: false,
                    CurrentVersion: CurrentVersion,
                    ReleaseNotesUrl: DefaultReleasesPageUrl,
                    ErrorMessage: "GitHub API rate limit reached. Please try again later.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    Success: false,
                    IsUpdateAvailable: false,
                    CurrentVersion: CurrentVersion,
                    ReleaseNotesUrl: DefaultReleasesPageUrl,
                    ErrorMessage: $"GitHub API returned HTTP {(int)response.StatusCode}.");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new UpdateCheckResult(
                    Success: false,
                    IsUpdateAvailable: false,
                    CurrentVersion: CurrentVersion,
                    ReleaseNotesUrl: DefaultReleasesPageUrl,
                    ErrorMessage: "Latest release response did not include a tag_name.");
            }

            if (!TryParseSemVer(tagName, out var latestCore, out var latestPre) || latestCore == null)
            {
                return new UpdateCheckResult(
                    Success: false,
                    IsUpdateAvailable: false,
                    CurrentVersion: CurrentVersion,
                    ReleaseNotesUrl: DefaultReleasesPageUrl,
                    ErrorMessage: $"Latest release tag '{tagName}' is not a valid semantic version.");
            }

            var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) && htmlEl.ValueKind == JsonValueKind.String
                ? htmlEl.GetString()
                : DefaultReleasesPageUrl;
            if (!IsTrustedHttpsUrl(htmlUrl))
            {
                htmlUrl = DefaultReleasesPageUrl;
            }

            var latestNorm = FormatSemVer(latestCore, latestPre);
            var isNewer = IsNewerVersion(CurrentVersion, latestNorm);

            string? assetName = null;
            string? downloadUrl = null;
            string? sha256SumsUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                (assetName, downloadUrl, sha256SumsUrl) = SelectReleaseAssets(assetsEl);
            }

            return new UpdateCheckResult(
                Success: true,
                IsUpdateAvailable: isNewer,
                CurrentVersion: CurrentVersion,
                LatestVersion: latestNorm,
                AssetName: assetName,
                DownloadUrl: downloadUrl,
                ReleaseNotesUrl: htmlUrl,
                Sha256SumsUrl: sha256SumsUrl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                Success: false,
                IsUpdateAvailable: false,
                CurrentVersion: CurrentVersion,
                ReleaseNotesUrl: DefaultReleasesPageUrl,
                ErrorMessage: ex.Message);
        }
    }

    public async Task<UpdateDownloadResult> DownloadInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (update == null || string.IsNullOrWhiteSpace(update.DownloadUrl))
        {
            return new UpdateDownloadResult(false, ErrorMessage: "Installer download URL is missing.");
        }

        if (!IsTrustedHttpsUrl(update.DownloadUrl))
        {
            return new UpdateDownloadResult(false, ErrorMessage: "Untrusted installer download URL.");
        }

        var safeFileName = SanitizeInstallerFileName(update.AssetName, update.LatestVersion);
        Directory.CreateDirectory(_tempDirectory);
        var finalPath = Path.Combine(_tempDirectory, safeFileName);
        var partPath = Path.Combine(_tempDirectory, $"{safeFileName}.{Guid.NewGuid():N}.part");

        try
        {
            progress?.Report(0);

            using var response = await _httpClient
                .GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var finalRequestUri = response.RequestMessage?.RequestUri?.ToString();
            if (!string.IsNullOrWhiteSpace(finalRequestUri) && !IsTrustedHttpsUrl(finalRequestUri))
            {
                return new UpdateDownloadResult(false, ErrorMessage: "Installer download redirected to an untrusted URL.");
            }

            var totalBytes = response.Content.Headers.ContentLength;
            await using var inputStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            long totalRead = 0;
            var headerBytes = new byte[2];
            var headerCount = 0;
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await using (var outputStream = new FileStream(
                partPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 65536,
                useAsync: true))
            {
                var buffer = new byte[65536];
                var lastReportedBucket = -1;
                int bytesRead;

                while ((bytesRead = await inputStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (headerCount < 2)
                    {
                        var toCopy = Math.Min(2 - headerCount, bytesRead);
                        Array.Copy(buffer, 0, headerBytes, headerCount, toCopy);
                        headerCount += toCopy;
                    }

                    sha256.AppendData(buffer, 0, bytesRead);
                    await outputStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (totalBytes is > 0)
                    {
                        var pct = Math.Clamp(totalRead * 100.0 / totalBytes.Value, 0.0, 100.0);
                        var bucket = (int)Math.Floor(pct);
                        if (bucket != lastReportedBucket)
                        {
                            lastReportedBucket = bucket;
                            progress?.Report(pct);
                        }
                    }
                }
            }

            if (totalRead < 2)
            {
                TryDeleteFile(partPath);
                return new UpdateDownloadResult(false, ErrorMessage: "Downloaded installer file was empty.");
            }

            if (totalBytes is > 0 && totalRead != totalBytes.Value)
            {
                TryDeleteFile(partPath);
                return new UpdateDownloadResult(false, ErrorMessage: "Downloaded installer file was truncated.");
            }

            // Verify Windows PE executable header ("MZ") so an HTML error page is never executed.
            if (headerBytes[0] != (byte)'M' || headerBytes[1] != (byte)'Z')
            {
                TryDeleteFile(partPath);
                return new UpdateDownloadResult(false, ErrorMessage: "Downloaded file is not a valid Windows executable.");
            }

            // Verify SHA-256 checksum against release SHA256SUMS.txt when published.
            if (!string.IsNullOrWhiteSpace(update.Sha256SumsUrl) && IsTrustedHttpsUrl(update.Sha256SumsUrl))
            {
                var computedHash = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();
                var checksumError = await VerifySha256AgainstManifestAsync(
                    update.Sha256SumsUrl,
                    safeFileName,
                    computedHash,
                    cancellationToken).ConfigureAwait(false);
                if (checksumError != null)
                {
                    TryDeleteFile(partPath);
                    return new UpdateDownloadResult(false, ErrorMessage: checksumError);
                }
            }

            File.Move(partPath, finalPath, overwrite: true);
            progress?.Report(100);
            return new UpdateDownloadResult(true, InstallerPath: finalPath);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(partPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFile(partPath);
            return new UpdateDownloadResult(false, ErrorMessage: ex.Message);
        }
    }

    public bool LaunchInstallerInPlace(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
            return false;

        try
        {
            return _launchProcess(installerPath, SilentInstallerArguments);
        }
        catch
        {
            return false;
        }
    }

    public bool OpenReleasesPage(string? url = null)
    {
        var target = IsTrustedHttpsUrl(url) ? url! : DefaultReleasesPageUrl;
        try
        {
            return _openUrl(target);
        }
        catch
        {
            return false;
        }
    }

    internal static (string? AssetName, string? DownloadUrl, string? Sha256SumsUrl) SelectReleaseAssets(JsonElement assetsArray)
    {
        string? preferredName = null;
        string? preferredUrl = null;
        string? fallbackName = null;
        string? fallbackUrl = null;
        string? sha256SumsUrl = null;

        foreach (var asset in assetsArray.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                ? nEl.GetString()
                : null;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) && uEl.ValueKind == JsonValueKind.String
                ? uEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(name) || !IsTrustedHttpsUrl(url))
                continue;

            var trimmedName = name.Trim();
            if (sha256SumsUrl == null &&
                string.Equals(trimmedName, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                sha256SumsUrl = url;
                continue;
            }

            if (!trimmedName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                continue;

            if (preferredName == null &&
                trimmedName.StartsWith("kazak-Setup-v", StringComparison.OrdinalIgnoreCase) &&
                trimmedName.EndsWith("-win-x64.exe", StringComparison.OrdinalIgnoreCase))
            {
                preferredName = trimmedName;
                preferredUrl = url;
            }
            else if (fallbackName == null &&
                trimmedName.StartsWith("kazak-Setup-", StringComparison.OrdinalIgnoreCase) &&
                trimmedName.EndsWith("-win-x64.exe", StringComparison.OrdinalIgnoreCase))
            {
                fallbackName = trimmedName;
                fallbackUrl = url;
            }
        }

        return preferredName != null
            ? (preferredName, preferredUrl, sha256SumsUrl)
            : (fallbackName, fallbackUrl, sha256SumsUrl);
    }

    internal static (string? AssetName, string? DownloadUrl) SelectWindowsInstallerAsset(JsonElement assetsArray)
    {
        var (name, url, _) = SelectReleaseAssets(assetsArray);
        return (name, url);
    }

    internal static string? ParseExpectedSha256(string manifestContent, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(manifestContent) || string.IsNullOrWhiteSpace(targetFileName))
            return null;

        var leafTarget = Path.GetFileName(targetFileName.Trim());
        var lines = manifestContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length < 66 || line.StartsWith('#'))
                continue;

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            var hash = parts[0].Trim();
            if (hash.Length != 64 || !IsHexString(hash))
                continue;

            var entryFile = parts[^1].Trim().TrimStart('*');
            var entryLeaf = Path.GetFileName(entryFile);
            if (string.Equals(entryLeaf, leafTarget, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    private async Task<string?> VerifySha256AgainstManifestAsync(
        string sha256SumsUrl,
        string expectedFileName,
        string actualSha256Lower,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(sha256SumsUrl, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return $"Failed to download SHA256SUMS.txt (HTTP {(int)response.StatusCode}).";
        }

        var finalUri = response.RequestMessage?.RequestUri?.ToString();
        if (!string.IsNullOrWhiteSpace(finalUri) && !IsTrustedHttpsUrl(finalUri))
        {
            return "SHA256SUMS.txt download redirected to an untrusted URL.";
        }

        var manifest = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var expectedHash = ParseExpectedSha256(manifest, expectedFileName);
        if (string.IsNullOrWhiteSpace(expectedHash))
        {
            return $"SHA256SUMS.txt did not contain a checksum entry for {expectedFileName}.";
        }

        if (!CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(expectedHash),
                System.Text.Encoding.ASCII.GetBytes(actualSha256Lower)))
        {
            return "Downloaded installer failed SHA-256 integrity verification.";
        }

        return null;
    }

    private static bool IsHexString(string value)
    {
        foreach (var ch in value)
        {
            var isHex = (ch >= '0' && ch <= '9') ||
                        (ch >= 'a' && ch <= 'f') ||
                        (ch >= 'A' && ch <= 'F');
            if (!isHex)
                return false;
        }
        return true;
    }

    internal static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        if (!TryParseSemVer(currentVersion, out var current, out var currentPre) || current == null)
            return false;
        if (!TryParseSemVer(candidateVersion, out var candidate, out var candidatePre) || candidate == null)
            return false;

        var coreCmp = candidate.CompareTo(current);
        if (coreCmp != 0)
            return coreCmp > 0;

        // SemVer 2.0.0: a stable release (no prerelease) has higher precedence than a prerelease of the same version.
        var currentIsPre = !string.IsNullOrEmpty(currentPre);
        var candidateIsPre = !string.IsNullOrEmpty(candidatePre);
        if (currentIsPre && !candidateIsPre)
            return true;
        if (!currentIsPre && candidateIsPre)
            return false;
        if (currentIsPre && candidateIsPre)
            return ComparePreRelease(candidatePre!, currentPre!) > 0;

        return false;
    }

    internal static Version? ParseSemVer(string? raw)
    {
        return TryParseSemVer(raw, out var version, out _) ? version : null;
    }

    internal static bool TryParseSemVer(string? raw, out Version? coreVersion, out string? preRelease)
    {
        coreVersion = null;
        preRelease = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s[1..];

        var plusIdx = s.IndexOf('+');
        if (plusIdx >= 0)
            s = s[..plusIdx];

        var dashIdx = s.IndexOf('-');
        if (dashIdx >= 0)
        {
            preRelease = s[(dashIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(preRelease))
                return false;
            s = s[..dashIdx];
        }

        var parts = s.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
            return false;

        if (!int.TryParse(parts[0], out var major) || major < 0)
            return false;
        if (!int.TryParse(parts[1], out var minor) || minor < 0)
            return false;

        var patch = 0;
        if (parts.Length >= 3 && (!int.TryParse(parts[2], out patch) || patch < 0))
            return false;

        if (parts.Length == 4 && (!int.TryParse(parts[3], out var rev) || rev < 0))
            return false;

        coreVersion = new Version(major, minor, patch);
        return true;
    }

    private static string FormatSemVer(Version core, string? preRelease)
    {
        var baseStr = $"{core.Major}.{core.Minor}.{Math.Max(0, core.Build)}";
        return string.IsNullOrWhiteSpace(preRelease) ? baseStr : $"{baseStr}-{preRelease}";
    }

    private static int ComparePreRelease(string left, string right)
    {
        var leftParts = left.Split('.');
        var rightParts = right.Split('.');
        var len = Math.Max(leftParts.Length, rightParts.Length);
        for (var i = 0; i < len; i++)
        {
            if (i >= leftParts.Length)
                return -1;
            if (i >= rightParts.Length)
                return 1;

            var lNumOk = int.TryParse(leftParts[i], out var lNum);
            var rNumOk = int.TryParse(rightParts[i], out var rNum);
            if (lNumOk && rNumOk)
            {
                var cmp = lNum.CompareTo(rNum);
                if (cmp != 0) return cmp;
            }
            else if (lNumOk != rNumOk)
            {
                // Numeric identifiers always have lower precedence than non-numeric identifiers.
                return lNumOk ? -1 : 1;
            }
            else
            {
                var cmp = string.CompareOrdinal(leftParts[i], rightParts[i]);
                if (cmp != 0) return cmp;
            }
        }
        return 0;
    }

    internal static string NormalizeVersionString(string? raw)
    {
        if (TryParseSemVer(raw, out var core, out var pre) && core != null)
        {
            return FormatSemVer(core, pre);
        }

        return FallbackCurrentVersion;
    }

    internal static bool IsTrustedHttpsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        var host = uri.Host;
        foreach (var suffix in TrustedDownloadHostSuffixes)
        {
            if (string.Equals(host, suffix, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string SanitizeInstallerFileName(string? assetName, string? version)
    {
        var leaf = string.IsNullOrWhiteSpace(assetName) ? string.Empty : Path.GetFileName(assetName.Trim());
        if (!string.IsNullOrWhiteSpace(leaf) &&
            leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            leaf.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        {
            return leaf;
        }

        var ver = NormalizeVersionString(version);
        return $"kazak-Setup-v{ver}-win-x64.exe";
    }

    private static string ResolveAssemblyVersion()
    {
        var asm = typeof(AppUpdaterService).Assembly;
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
            return NormalizeVersionString(infoVer);

        var ver = asm.GetName().Version;
        if (ver != null && (ver.Major > 0 || ver.Minor > 0 || ver.Build > 0))
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";

        return FallbackCurrentVersion;
    }

    private static bool StartInstallerProcess(string installerPath, string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = arguments,
            UseShellExecute = true
        };
        return Process.Start(psi) != null;
    }

    private static bool OpenBrowserUrl(string url)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }) != null;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false }) != null;
        }

        return Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false }) != null;
    }

    private static OSPlatform GetCurrentOsPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OSPlatform.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OSPlatform.OSX;
        return OSPlatform.Linux;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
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
