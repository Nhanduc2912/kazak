using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Kazak.Desktop.Services;

public sealed record StockfishProvisionProgress(
    string Stage,
    double? Percentage = null,
    string? Detail = null);

public sealed record StockfishProvisionResult(
    bool Success,
    string? EnginePath,
    bool WasDownloaded = false,
    string? ErrorMessage = null);

public interface IStockfishProvisioner
{
    string GetUserDataDirectory();

    string? FindExistingBinary(string appRoot);

    Task<StockfishProvisionResult> EnsureProvisionedAsync(
        string appRoot,
        IProgress<StockfishProvisionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Pure C# first-run Stockfish 17 provisioner that downloads, extracts, and UCI-verifies
/// Stockfish into the writable user data directory (%LOCALAPPDATA%\kazak\Engine on Windows,
/// ~/.local/share/kazak/Engine on Linux/macOS) without requiring PowerShell or admin rights.
/// </summary>
public sealed class StockfishProvisionerService : IStockfishProvisioner, IDisposable
{
    public const string StockfishReleaseBaseUrl =
        "https://github.com/official-stockfish/Stockfish/releases/download/sf_17";

    private const int MaxDownloadAttempts = 3;
    private static readonly TimeSpan DefaultUciTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly Func<string, CancellationToken, Task<bool>> _uciVerifier;
    private readonly Func<OSPlatform> _getOsPlatform;
    private readonly Func<Architecture> _getArchitecture;
    private readonly Func<bool> _isAvx2Supported;
    private readonly TimeSpan _retryBaseDelay;

    public StockfishProvisionerService(
        HttpClient? httpClient = null,
        Func<string, string?>? getEnvironmentVariable = null,
        Func<string, CancellationToken, Task<bool>>? uciVerifier = null,
        Func<OSPlatform>? getOsPlatform = null,
        Func<Architecture>? getArchitecture = null,
        Func<bool>? isAvx2Supported = null,
        TimeSpan? retryBaseDelay = null)
    {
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
                new ProductInfoHeaderValue("kazak-desktop", "1.3"));
            _ownsHttpClient = true;
        }

        _getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        _uciVerifier = uciVerifier ?? ((path, ct) => VerifyStockfishUciAsync(path, DefaultUciTimeout, ct));
        _getOsPlatform = getOsPlatform ?? GetCurrentOsPlatform;
        _getArchitecture = getArchitecture ?? (() => RuntimeInformation.OSArchitecture);
        _isAvx2Supported = isAvx2Supported ?? (() => Avx2.IsSupported);
        _retryBaseDelay = retryBaseDelay ?? TimeSpan.FromSeconds(2);
    }

    public static string ResolveUserDataDirectory(Func<string, string?>? getEnvironmentVariable = null)
    {
        var getEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var overrideDir = getEnv("KAZAK_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            return Path.GetFullPath(overrideDir.Trim());
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "kazak");
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(userProfile, ".local", "share", "kazak");
        }

        return Path.Combine(Path.GetTempPath(), "kazak");
    }

    public string GetUserDataDirectory() => ResolveUserDataDirectory(_getEnvironmentVariable);

    public string? FindExistingBinary(string appRoot)
    {
        foreach (var candidate in GetExistingCandidatePaths(appRoot))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public IReadOnlyList<string> GetExistingCandidatePaths(string appRoot)
    {
        var isWindows = _getOsPlatform() == OSPlatform.Windows;
        var exeName = isWindows ? "stockfish.exe" : "stockfish";
        var candidates = new List<string>(4)
        {
            Path.Combine(GetUserDataDirectory(), "Engine", exeName)
        };

        if (!string.IsNullOrWhiteSpace(appRoot))
        {
            candidates.Add(Path.Combine(appRoot, "backend", "Engine", exeName));
            candidates.Add(Path.Combine(appRoot, "Engine", exeName));
            candidates.Add(Path.Combine(appRoot, "brain-backend", "Engine", exeName));
        }

        return candidates;
    }

    public static IReadOnlyList<string> GetCandidateDownloadUrls(
        OSPlatform osPlatform,
        Architecture architecture,
        bool avx2Supported)
    {
        if (osPlatform == OSPlatform.Windows)
        {
            if (architecture == Architecture.X64 && avx2Supported)
            {
                return
                [
                    $"{StockfishReleaseBaseUrl}/stockfish-windows-x86-64-avx2.zip",
                    $"{StockfishReleaseBaseUrl}/stockfish-windows-x86-64.zip"
                ];
            }

            if (architecture is Architecture.X64 or Architecture.Arm64)
            {
                return [$"{StockfishReleaseBaseUrl}/stockfish-windows-x86-64.zip"];
            }

            return [];
        }

        if (osPlatform == OSPlatform.OSX)
        {
            if (architecture == Architecture.Arm64)
            {
                return [$"{StockfishReleaseBaseUrl}/stockfish-macos-m1-apple-silicon.tar"];
            }

            if (architecture == Architecture.X64)
            {
                return avx2Supported
                    ? [
                        $"{StockfishReleaseBaseUrl}/stockfish-macos-x86-64-avx2.tar",
                        $"{StockfishReleaseBaseUrl}/stockfish-macos-x86-64.tar"
                      ]
                    : [$"{StockfishReleaseBaseUrl}/stockfish-macos-x86-64.tar"];
            }

            return [];
        }

        if (osPlatform == OSPlatform.Linux)
        {
            if (architecture == Architecture.X64)
            {
                return avx2Supported
                    ? [
                        $"{StockfishReleaseBaseUrl}/stockfish-ubuntu-x86-64-avx2.tar",
                        $"{StockfishReleaseBaseUrl}/stockfish-ubuntu-x86-64.tar"
                      ]
                    : [$"{StockfishReleaseBaseUrl}/stockfish-ubuntu-x86-64.tar"];
            }

            return [];
        }

        return [];
    }

    public async Task<StockfishProvisionResult> EnsureProvisionedAsync(
        string appRoot,
        IProgress<StockfishProvisionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new StockfishProvisionProgress("checking"));

        foreach (var candidate in GetExistingCandidatePaths(appRoot))
        {
            if (!File.Exists(candidate))
                continue;

            progress?.Report(new StockfishProvisionProgress("verifying", Detail: Path.GetFileName(candidate)));
            if (await _uciVerifier(candidate, cancellationToken).ConfigureAwait(false))
            {
                progress?.Report(new StockfishProvisionProgress("ready", 100, candidate));
                return new StockfishProvisionResult(true, candidate, WasDownloaded: false);
            }
        }

        var os = _getOsPlatform();
        var arch = _getArchitecture();
        var avx2 = arch == Architecture.X64 && _isAvx2Supported();
        var urls = GetCandidateDownloadUrls(os, arch, avx2);

        if (urls.Count == 0)
        {
            var unsupportedMsg = $"Automatic Stockfish 17 download is not available for {os}/{arch}. Please install Stockfish manually.";
            progress?.Report(new StockfishProvisionProgress("failed", Detail: unsupportedMsg));
            return new StockfishProvisionResult(false, null, WasDownloaded: false, ErrorMessage: unsupportedMsg);
        }

        var isWindows = os == OSPlatform.Windows;
        var exeName = isWindows ? "stockfish.exe" : "stockfish";
        var targetDir = Path.Combine(GetUserDataDirectory(), "Engine");
        var targetBinary = Path.Combine(targetDir, exeName);
        string? lastError = null;

        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            if (i > 0)
            {
                progress?.Report(new StockfishProvisionProgress("fallback", Detail: Path.GetFileName(url)));
            }

            try
            {
                await DownloadAndExtractAsync(url, targetBinary, isWindows, progress, cancellationToken)
                    .ConfigureAwait(false);

                progress?.Report(new StockfishProvisionProgress("verifying", 95, Path.GetFileName(targetBinary)));
                if (await _uciVerifier(targetBinary, cancellationToken).ConfigureAwait(false))
                {
                    progress?.Report(new StockfishProvisionProgress("ready", 100, targetBinary));
                    return new StockfishProvisionResult(true, targetBinary, WasDownloaded: true);
                }

                lastError = $"Downloaded Stockfish binary from {Path.GetFileName(url)} failed UCI smoke test.";
                TryDeleteFile(targetBinary);
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(targetBinary);
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                TryDeleteFile(targetBinary);
            }
        }

        var finalError = lastError ?? "Stockfish 17 provisioning failed.";
        progress?.Report(new StockfishProvisionProgress("failed", Detail: finalError));
        return new StockfishProvisionResult(false, null, WasDownloaded: false, ErrorMessage: finalError);
    }

    private async Task DownloadAndExtractAsync(
        string url,
        string destinationBinaryPath,
        bool isWindows,
        IProgress<StockfishProvisionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var guid = Guid.NewGuid().ToString("N");
        var isZip = url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var archiveExt = isZip ? ".zip" : ".tar";
        var tempArchive = Path.Combine(Path.GetTempPath(), $"kazak-sf-{guid}{archiveExt}");
        var tempExtractDir = Path.Combine(Path.GetTempPath(), $"kazak-sf-extract-{guid}");

        try
        {
            await DownloadWithRetryAsync(url, tempArchive, progress, cancellationToken).ConfigureAwait(false);

            progress?.Report(new StockfishProvisionProgress("extracting", 90));
            Directory.CreateDirectory(tempExtractDir);

            if (isZip)
            {
                ZipFile.ExtractToDirectory(tempArchive, tempExtractDir, overwriteFiles: true);
            }
            else
            {
                TarFile.ExtractToDirectory(tempArchive, tempExtractDir, overwriteFiles: true);
            }

            var extractedBinary = FindExtractedStockfishBinary(tempExtractDir, isWindows);
            if (string.IsNullOrEmpty(extractedBinary))
            {
                throw new InvalidOperationException("Stockfish binary was not found inside the downloaded archive.");
            }

            var destDir = Path.GetDirectoryName(destinationBinaryPath);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            File.Copy(extractedBinary, destinationBinaryPath, overwrite: true);

            if (!isWindows && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    destinationBinaryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
        }
        finally
        {
            TryDeleteFile(tempArchive);
            TryDeleteDirectory(tempExtractDir);
        }
    }

    private async Task DownloadWithRetryAsync(
        string url,
        string destinationArchivePath,
        IProgress<StockfishProvisionProgress>? progress,
        CancellationToken cancellationToken)
    {
        Exception? lastException = null;

        for (var attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            try
            {
                TryDeleteFile(destinationArchivePath);
                progress?.Report(new StockfishProvisionProgress("downloading", 0, Path.GetFileName(url)));

                using var response = await _httpClient
                    .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength;
                await using var inputStream = await response.Content
                    .ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using var outputStream = new FileStream(
                    destinationArchivePath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 65536,
                    useAsync: true);

                var buffer = new byte[65536];
                long totalRead = 0;
                int lastReportedBucket = -1;
                int bytesRead;

                while ((bytesRead = await inputStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await outputStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (totalBytes is > 0)
                    {
                        var pct = Math.Clamp(totalRead * 88.0 / totalBytes.Value, 0.0, 88.0);
                        var bucket = (int)Math.Floor(pct);
                        if (bucket != lastReportedBucket)
                        {
                            lastReportedBucket = bucket;
                            progress?.Report(new StockfishProvisionProgress("downloading", pct, Path.GetFileName(url)));
                        }
                    }
                }

                if (totalRead <= 0)
                {
                    throw new InvalidOperationException("Downloaded Stockfish archive was empty.");
                }

                return;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(destinationArchivePath);
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;
                TryDeleteFile(destinationArchivePath);

                if (attempt < MaxDownloadAttempts && _retryBaseDelay > TimeSpan.Zero)
                {
                    var delay = TimeSpan.FromMilliseconds(_retryBaseDelay.TotalMilliseconds * attempt);
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw lastException ?? new InvalidOperationException("Stockfish download failed.");
    }

    internal static string? FindExtractedStockfishBinary(string extractDir, bool isWindows)
    {
        if (!Directory.Exists(extractDir))
            return null;

        if (isWindows)
        {
            return Directory.EnumerateFiles(extractDir, "stockfish*.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
        }

        var excludedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".nnue", ".zip", ".tar", ".gz", ".json", ".sh", ".ps1", ".bat", ".pdf"
        };

        return Directory.EnumerateFiles(extractDir, "stockfish*", SearchOption.AllDirectories)
            .FirstOrDefault(path =>
            {
                var ext = Path.GetExtension(path);
                return string.IsNullOrEmpty(ext) || !excludedExtensions.Contains(ext);
            });
    }

    public static async Task<bool> VerifyStockfishUciAsync(
        string binaryPath,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
            return false;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? DefaultUciTimeout);
        var ct = timeoutCts.Token;

        Process? process = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = binaryPath,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            process = Process.Start(psi);
            if (process == null)
                return false;

            // Read stdout & stderr asynchronously before waiting to prevent pipe buffer deadlocks.
            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);

            await process.StandardInput.WriteLineAsync("uci").ConfigureAwait(false);
            await process.StandardInput.WriteLineAsync("quit").ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            process.StandardInput.Close();

            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            return process.ExitCode == 0 &&
                   stdout.Contains("uciok", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            try
            {
                if (process != null && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best-effort kill on timeout or failure.
            }

            return false;
        }
        finally
        {
            process?.Dispose();
        }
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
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
