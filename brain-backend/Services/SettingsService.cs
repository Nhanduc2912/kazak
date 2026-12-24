using System.Text.Json;
using System.Text.Json.Serialization;
using BrainBackend.Models;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe singleton managing persisted KazakSettings JSON.
/// Defaults to %LOCALAPPDATA%\kazak\settings.json on Windows or $XDG_CONFIG_HOME/kazak/settings.json
/// (~/.config/kazak/settings.json) on Linux/macOS, overridable via KAZAK_SETTINGS_PATH or KAZAK_DATA_DIR.
/// Falls back to the writable user data directory if the target directory is not writable.
/// </summary>
public class SettingsService
{
    public const string SettingsPathEnvVar = "KAZAK_SETTINGS_PATH";
    public const string DataDirEnvVar = "KAZAK_DATA_DIR";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _lock = new();
    private readonly ILogger<SettingsService> _logger;
    private readonly string _fallbackUserDataDir;
    private readonly Func<string, bool>? _canWriteDirectoryOverride;
    private string _settingsPath;
    private KazakSettings _current;

    public string SettingsPath
    {
        get
        {
            lock (_lock)
            {
                return _settingsPath;
            }
        }
    }

    public SettingsService(ILogger<SettingsService> logger, string? explicitPath = null)
        : this(logger, explicitPath, fallbackUserDataDir: null, canWriteDirectoryOverride: null)
    {
    }

    internal SettingsService(
        ILogger<SettingsService> logger,
        string? explicitPath,
        string? fallbackUserDataDir,
        Func<string, bool>? canWriteDirectoryOverride = null)
    {
        _logger = logger;
        _fallbackUserDataDir = !string.IsNullOrWhiteSpace(fallbackUserDataDir)
            ? fallbackUserDataDir.Trim()
            : ResolveUserDataDir();
        _canWriteDirectoryOverride = canWriteDirectoryOverride;

        var candidatePath = !string.IsNullOrWhiteSpace(explicitPath)
            ? explicitPath.Trim()
            : ResolveDefaultSettingsPath();

        // If the resolved directory is not writable (e.g. packaged read-only app dir),
        // fall back cleanly to <UserDataDir>/settings.json.
        if (string.IsNullOrWhiteSpace(explicitPath) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SettingsPathEnvVar)) &&
            !IsDirectoryWritable(Path.GetDirectoryName(candidatePath)))
        {
            var fallbackPath = Path.Combine(_fallbackUserDataDir, "settings.json");
            _logger.LogWarning(
                "[SettingsService] Settings directory for {Candidate} is not writable; falling back to {Fallback}",
                candidatePath, fallbackPath);
            candidatePath = fallbackPath;
        }

        _settingsPath = candidatePath;
        _current = LoadFromDisk();
    }

    /// <summary>
    /// Resolves the writable per-user kazak data directory:
    /// KAZAK_DATA_DIR env override -> %LOCALAPPDATA%\kazak (Windows) or $XDG_DATA_HOME/kazak (~/.local/share/kazak on Linux/macOS).
    /// </summary>
    public static string ResolveUserDataDir(
        string? dataDirEnvOverride = null,
        bool? isWindowsOverride = null,
        string? localAppDataOverride = null,
        string? xdgDataHomeOverride = null,
        string? userHomeOverride = null)
    {
        var envDataDir = dataDirEnvOverride ?? Environment.GetEnvironmentVariable(DataDirEnvVar);
        if (!string.IsNullOrWhiteSpace(envDataDir))
            return envDataDir.Trim();

        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        if (isWindows)
        {
            var localAppData = localAppDataOverride
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
                return Path.Combine(localAppData.Trim(), "kazak");

            return Path.Combine(Path.GetTempPath(), "kazak");
        }

        var xdgData = xdgDataHomeOverride ?? Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgData))
            return Path.Combine(xdgData.Trim(), "kazak");

        if (!string.IsNullOrWhiteSpace(localAppDataOverride))
            return Path.Combine(localAppDataOverride.Trim(), "kazak");

        if (!string.IsNullOrWhiteSpace(userHomeOverride))
            return Path.Combine(userHomeOverride.Trim(), ".local", "share", "kazak");

        var posixLocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(posixLocalAppData))
            return Path.Combine(posixLocalAppData.Trim(), "kazak");

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
            return Path.Combine(home.Trim(), ".local", "share", "kazak");

        return Path.Combine(Path.GetTempPath(), "kazak");
    }

    public static string ResolveDefaultSettingsPath(
        string? envOverride = null,
        bool? isWindowsOverride = null,
        string? localAppDataOverride = null,
        string? xdgConfigHomeOverride = null,
        string? userHomeOverride = null,
        string? dataDirEnvOverride = null)
    {
        var overridePath = envOverride ?? Environment.GetEnvironmentVariable(SettingsPathEnvVar);
        if (!string.IsNullOrWhiteSpace(overridePath))
            return overridePath.Trim();

        var hasExplicitOsFolderOverrides =
            localAppDataOverride != null || xdgConfigHomeOverride != null || userHomeOverride != null;
        var dataDir = dataDirEnvOverride
            ?? (hasExplicitOsFolderOverrides ? null : Environment.GetEnvironmentVariable(DataDirEnvVar));
        if (!string.IsNullOrWhiteSpace(dataDir))
            return Path.Combine(dataDir.Trim(), "settings.json");

        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        if (isWindows)
        {
            var localAppData = localAppDataOverride
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = Path.GetTempPath();
            return Path.Combine(localAppData, "kazak", "settings.json");
        }

        var xdg = xdgConfigHomeOverride ?? Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdg))
            return Path.Combine(xdg.Trim(), "kazak", "settings.json");

        var home = userHomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Path.GetTempPath();
        return Path.Combine(home, ".config", "kazak", "settings.json");
    }

    public KazakSettings Get()
    {
        lock (_lock)
        {
            return _current.Clone();
        }
    }

    public KazakSettings Update(KazakSettings incoming)
    {
        var normalized = KazakSettings.Normalize(incoming);

        lock (_lock)
        {
            _current = normalized.Clone();
            SaveToDisk(normalized);
            return _current.Clone();
        }
    }

    private KazakSettings LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                _logger.LogDebug("[SettingsService] No settings file at {Path}; using defaults", _settingsPath);
                return new KazakSettings();
            }

            var json = File.ReadAllText(_settingsPath);
            if (string.IsNullOrWhiteSpace(json))
                return new KazakSettings();

            var parsed = JsonSerializer.Deserialize<KazakSettings>(json, JsonOptions);
            var normalized = KazakSettings.Normalize(parsed);
            _logger.LogInformation("[SettingsService] Loaded settings from {Path}", _settingsPath);
            return normalized;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[SettingsService] Failed to load settings from {Path}; falling back to defaults", _settingsPath);
            return new KazakSettings();
        }
    }

    private bool IsDirectoryWritable(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        if (_canWriteDirectoryOverride != null)
            return _canWriteDirectoryOverride(dir);

        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".kazak-write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SaveToDisk(KazakSettings settings)
    {
        if (TryWriteSettingsFile(_settingsPath, settings))
            return;

        var fallbackPath = Path.Combine(_fallbackUserDataDir, "settings.json");
        if (!string.Equals(_settingsPath, fallbackPath, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "[SettingsService] Falling back to writable user data settings path {Fallback}",
                fallbackPath);
            if (TryWriteSettingsFile(fallbackPath, settings))
            {
                _settingsPath = fallbackPath;
            }
        }
    }

    private bool TryWriteSettingsFile(string path, KazakSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (_canWriteDirectoryOverride != null && !string.IsNullOrEmpty(dir) && !_canWriteDirectoryOverride(dir))
                throw new UnauthorizedAccessException($"Directory '{dir}' is not writable.");

            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);

            _logger.LogDebug("[SettingsService] Persisted settings to {Path}", path);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[SettingsService] Failed to persist settings to {Path}", path);
            return false;
        }
    }
}
