namespace BrainBackend.Services;

public static class CorsOriginValidator
{
    public static bool IsAllowedOrigin(string? origin, IReadOnlyCollection<string>? extraOrigins = null)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return false;

        var trimmedOrigin = origin.Trim();

        if (extraOrigins != null)
        {
            foreach (var allowed in extraOrigins)
            {
                if (!string.IsNullOrWhiteSpace(allowed) &&
                    string.Equals(allowed.Trim(), trimmedOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (!Uri.TryCreate(trimmedOrigin, UriKind.Absolute, out var uri))
            return false;

        if (uri.Scheme.Equals("chrome-extension", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrEmpty(uri.Host);

        if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
            uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("127.0.0.1", StringComparison.Ordinal);
        }

        return false;
    }
}
