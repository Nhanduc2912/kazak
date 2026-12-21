using System.Text.Json;
using System.Text.Json.Serialization;
using BrainBackend.Models;
using Microsoft.Extensions.Logging;

namespace BrainBackend.Services;

/// <summary>
/// Thread-safe singleton managing persisted KazakSettings JSON.
/// Defaults to %LOCALAPPDATA%\kazak\settings.json on Windows or $XDG_CONFIG_HOME/kazak/settings.json
/// (~/.config/kazak/settings.json) on Linux/macOS, overridable via KAZAK_SETTINGS_PATH.
/// </summary>
public class SettingsService
{
    public const string SettingsPathEnvVar = "KAZAK_SETTINGS_PATH";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _lock = new();
    private readonly ILogger<SettingsService> _logger;
    private readonly string _settingsPath;
    private KazakSettings _current;

    public string SettingsPath => _settingsPath;

    public SettingsService(ILogger<SettingsService> logger, string? explicitPath = null)
    {
        _logger = logger;
        _settingsPath = !string.IsNullOrWhiteSpace(explicitPath)
            ? explicitPath.Trim()
            : ResolveDefaultSettingsPath();

        _current = LoadFromDisk();
    }

    public static string ResolveDefaultSettingsPath(
        string? envOverride = null,
        bool? isWindowsOverride = null,
        string? localAppDataOverride = null,
        string? xdgConfigHomeOverride = null,
        string? userHomeOverride = null)
    {
        var overridePath = envOverride ?? Environment.GetEnvironmentVariable(SettingsPathEnvVar);
        if (!string.IsNullOrWhiteSpace(overridePath))
            return overridePath.Trim();

        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        if (isWindows)
        {
            var localAppData = localAppDataOverride
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = AppContext.BaseDirectory;
            return Path.Combine(localAppData, "kazak", "settings.json");
        }

        var xdg = xdgConfigHomeOverride ?? Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdg))
            return Path.Combine(xdg.Trim(), "kazak", "settings.json");

        var home = userHomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = AppContext.BaseDirectory;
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

    private void SaveToDisk(KazakSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = $"{_settingsPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);

            _logger.LogDebug("[SettingsService] Persisted settings to {Path}", _settingsPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[SettingsService] Failed to persist settings to {Path}", _settingsPath);
        }
    }
}
