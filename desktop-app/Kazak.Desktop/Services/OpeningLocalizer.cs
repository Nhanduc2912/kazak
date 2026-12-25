using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

/// <summary>
/// Bilingual (VI/EN) ECO opening name localizer covering 190+ common chess openings
/// and major variations across ECO A00-E99 with longest-prefix variation matching
/// and graceful English fallback for rare sub-variations.
/// </summary>
public static class OpeningLocalizer
{
    private static readonly ReadOnlyDictionary<string, string> NormalizedMappings = BuildMappings();

    /// <summary>
    /// All distinct localized opening mappings (normalized English key -> Vietnamese display name).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Mappings => NormalizedMappings;

    /// <summary>
    /// Formats an <see cref="OpeningInfo"/> instance for the requested language (<c>"vi"</c> or <c>"en"</c>).
    /// </summary>
    public static string FormatOpening(OpeningInfo? opening, string language = KazakSettings.DefaultLanguage)
    {
        if (opening == null)
            return string.Empty;

        return FormatOpening(opening.Eco, opening.Name, language);
    }

    /// <summary>
    /// Formats an ECO code and English opening name into localized display text.
    /// In Vietnamese (<c>"vi"</c>), returns e.g. <c>"C50 · Khai cuộc Ý (Italian Game)"</c>
    /// or falls back cleanly to <c>"C50 · Rare Opening"</c> when unmapped.
    /// In English (<c>"en"</c>), returns <c>"C50 · Italian Game"</c>.
    /// </summary>
    public static string FormatOpening(string? eco, string? englishName, string language = KazakSettings.DefaultLanguage)
    {
        var cleanEco = eco?.Trim() ?? string.Empty;
        var cleanName = englishName?.Trim() ?? string.Empty;

        if (cleanEco.Length == 0 && cleanName.Length == 0)
            return string.Empty;

        if (cleanName.Length == 0)
            return cleanEco;

        var isEnglish = !string.IsNullOrWhiteSpace(language) &&
                        language.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);

        if (isEnglish)
        {
            return cleanEco.Length > 0 ? $"{cleanEco} · {cleanName}" : cleanName;
        }

        var localized = GetVietnameseName(cleanName);
        var displayName = !string.IsNullOrWhiteSpace(localized) &&
                          !string.Equals(localized, cleanName, StringComparison.OrdinalIgnoreCase)
            ? $"{localized} ({cleanName})"
            : cleanName;

        return cleanEco.Length > 0 ? $"{cleanEco} · {displayName}" : displayName;
    }

    /// <summary>
    /// Resolves the natural Vietnamese name for an English opening name using exact lookup
    /// followed by progressive variation/family prefix matching (e.g.
    /// <c>"Sicilian Defense: Najdorf, Poisoned Pawn"</c> -> <c>"Phòng thủ Sicilia: Biến Najdorf"</c>).
    /// Returns <c>null</c> when no known opening family matches.
    /// </summary>
    public static string? GetVietnameseName(string? englishName)
    {
        if (string.IsNullOrWhiteSpace(englishName))
            return null;

        var normalized = NormalizeKey(englishName);
        if (normalized.Length == 0)
            return null;

        // 1. Exact match
        if (NormalizedMappings.TryGetValue(normalized, out var exact))
            return exact;

        // 2. Strip comma-separated sub-variations from right to left (e.g. "Sicilian Defense: Najdorf, Main Line")
        var candidate = normalized;
        while (true)
        {
            var commaIdx = candidate.LastIndexOf(',');
            if (commaIdx <= 0)
                break;

            candidate = candidate[..commaIdx].Trim();
            if (NormalizedMappings.TryGetValue(candidate, out var commaMatch))
                return commaMatch;
        }

        // 3. Match colon-separated main variation or base family (e.g. "Italian Game: ...")
        var colonIdx = normalized.IndexOf(':');
        if (colonIdx > 0)
        {
            var family = normalized[..colonIdx].Trim();
            var rest = normalized[(colonIdx + 1)..].Trim();

            // Check "<Family>: <FirstToken>" (e.g. "Sicilian Defense: Najdorf Variation" -> "Sicilian Defense: Najdorf")
            var firstComma = rest.IndexOf(',');
            if (firstComma > 0)
            {
                var familyAndSub = $"{family}: {rest[..firstComma].Trim()}";
                if (NormalizedMappings.TryGetValue(familyAndSub, out var subMatch))
                    return subMatch;
            }

            if (NormalizedMappings.TryGetValue(family, out var familyMatch))
                return familyMatch;
        }

        // 4. Longest word-boundary prefix match for compound opening names without punctuation
        string? bestPrefixMatch = null;
        var bestPrefixLen = 0;
        foreach (var kvp in NormalizedMappings)
        {
            var key = kvp.Key;
            if (key.Length <= bestPrefixLen || key.Length >= normalized.Length)
                continue;

            if (normalized.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                var nextChar = normalized[key.Length];
                if (nextChar is ' ' or ':' or ',' or '-' or '(')
                {
                    bestPrefixLen = key.Length;
                    bestPrefixMatch = kvp.Value;
                }
            }
        }

        return bestPrefixMatch;
    }

    internal static string NormalizeKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var normalizedForm = raw.Trim()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u2013', '-')
            .Replace('\u2014', '-')
            .Normalize(NormalizationForm.FormD);

        var sb = new StringBuilder(normalizedForm.Length);
        var prevSpace = false;
        foreach (var ch in normalizedForm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    private static ReadOnlyDictionary<string, string> BuildMappings()
    {
        var entries = new (string English, string Vietnamese)[]
        {
            // =====================================================================
            // ECO A00-A39: Flank Openings, Reti, Bird, English
            // =====================================================================
            ("Anderssen's Opening", "Khai cuộc Anderssen"),
            ("Ware Opening", "Khai cuộc Ware"),
            ("Sodium Attack", "Tấn công Natri"),
            ("Saragossa Opening", "Khai cuộc Saragossa"),
            ("Mieses Opening", "Khai cuộc Mieses"),
            ("Van't Kruijs Opening", "Khai cuộc Van't Kruijs"),
            ("Barnes Opening", "Khai cuộc Barnes"),
            ("Benko's Opening", "Khai cuộc Benko"),
            ("Grob Opening", "Khai cuộc Grob"),
            ("Clemenz Opening", "Khai cuộc Clemenz"),
            ("Amar Opening", "Khai cuộc Amar"),
            ("Kadas Opening", "Khai cuộc Kadas"),
            ("Van Geet Opening", "Khai cuộc Van Geet"),
            ("Polish Opening", "Khai cuộc Ba Lan"),
            ("Sokolsky Opening", "Khai cuộc Sokolsky"),
            ("Uncommon Opening", "Khai cuộc Ít gặp"),
            ("Nimzo-Larsen Attack", "Tấn công Nimzo-Larsen"),
            ("Bird's Opening", "Khai cuộc Bird"),
            ("Bird's Opening: From's Gambit", "Khai cuộc Bird: Gambit From"),
            ("Bird's Opening: Dutch Variation", "Khai cuộc Bird: Biến Hà Lan"),
            ("Reti Opening", "Khai cuộc Reti"),
            ("Reti Opening: King's Indian Attack", "Khai cuộc Reti: Tấn công Ấn Độ Vua"),
            ("Reti Opening: Reti Gambit", "Khai cuộc Reti: Gambit Reti"),
            ("King's Indian Attack", "Tấn công Ấn Độ Vua"),
            ("English Opening", "Khai cuộc Anh"),
            ("English Opening: Reversed Sicilian", "Khai cuộc Anh: Sicilia đảo ngược"),
            ("English Opening: Four Knights System", "Khai cuộc Anh: Hệ thống Bốn Mã"),
            ("English Opening: Symmetrical Variation", "Khai cuộc Anh: Biến Đối xứng"),
            ("English Opening: Anglo-Indian Defense", "Khai cuộc Anh: Phòng thủ Anh-Ấn"),
            ("English Opening: Botvinnik System", "Khai cuộc Anh: Hệ thống Botvinnik"),
            ("English Opening: Bremen System", "Khai cuộc Anh: Hệ thống Bremen"),
            ("English Opening: Hedgehog System", "Khai cuộc Anh: Hệ thống Nhím"),
            ("English Opening: King's English Variation", "Khai cuộc Anh: Biến Vua Anh"),
            ("English Defense", "Phòng thủ Anh"),

            // =====================================================================
            // ECO A40-A99: Queen's Pawn, Benoni, Benko, Dutch, London, Torre
            // =====================================================================
            ("Queen's Pawn Game", "Khai cuộc Tốt Hậu"),
            ("London System", "Hệ thống London"),
            ("Jobava London", "Hệ thống Jobava London"),
            ("Jobava London System", "Hệ thống Jobava London"),
            ("Colle System", "Hệ thống Colle"),
            ("Torre Attack", "Tấn công Torre"),
            ("Trompowsky Attack", "Tấn công Trompowsky"),
            ("Richter-Veresov Attack", "Tấn công Richter-Veresov"),
            ("Horwitz Defense", "Phòng thủ Horwitz"),
            ("Englund Gambit", "Gambit Englund"),
            ("Englund Gambit Complex", "Hệ thống Gambit Englund"),
            ("Indian Defense", "Phòng thủ Ấn Độ"),
            ("Old Indian Defense", "Phòng thủ Ấn Độ Cổ"),
            ("East Indian Defense", "Phòng thủ Đông Ấn"),
            ("Mexican Defense", "Phòng thủ Mexico"),
            ("Budapest Defense", "Phòng thủ Budapest"),
            ("Budapest Defense: Adler Variation", "Phòng thủ Budapest: Biến Adler"),
            ("Budapest Defense: Fajarowicz Variation", "Phòng thủ Budapest: Biến Fajarowicz"),
            ("Benoni Defense", "Phòng thủ Benoni"),
            ("Old Benoni", "Phòng thủ Benoni Cổ"),
            ("Old Benoni Defense", "Phòng thủ Benoni Cổ"),
            ("Modern Benoni", "Phòng thủ Benoni Hiện đại"),
            ("Benoni Defense: Modern Benoni", "Phòng thủ Benoni: Benoni Hiện đại"),
            ("Benoni Defense: Classical Variation", "Phòng thủ Benoni: Biến Cổ điển"),
            ("Benoni Defense: Four Pawns Attack", "Phòng thủ Benoni: Tấn công Bốn Tốt"),
            ("Benoni Defense: Taimanov Variation", "Phòng thủ Benoni: Biến Taimanov"),
            ("Benko Gambit", "Gambit Benko"),
            ("Benko Gambit Accepted", "Gambit Benko Chấp nhận"),
            ("Blumenfeld Countergambit", "Phản Gambit Blumenfeld"),
            ("Dutch Defense", "Phòng thủ Hà Lan"),
            ("Dutch Defense: Leningrad Variation", "Phòng thủ Hà Lan: Biến Leningrad"),
            ("Dutch Defense: Stonewall Variation", "Phòng thủ Hà Lan: Biến Tường Đá"),
            ("Dutch Defense: Classical Variation", "Phòng thủ Hà Lan: Biến Cổ điển"),
            ("Dutch Defense: Staunton Gambit", "Phòng thủ Hà Lan: Gambit Staunton"),

            // =====================================================================
            // ECO B00-B19: Semi-Open (Scandinavian, Alekhine, Pirc, Modern, Caro-Kann)
            // =====================================================================
            ("King's Pawn Game", "Khai cuộc Tốt Vua"),
            ("King's Knight Opening", "Khai cuộc Mã Vua"),
            ("Bongcloud Attack", "Tấn công Bongcloud"),
            ("Barnes Defense", "Phòng thủ Barnes"),
            ("Borg Defense", "Phòng thủ Borg"),
            ("St. George Defense", "Phòng thủ St. George"),
            ("Owen's Defense", "Phòng thủ Owen"),
            ("Nimzowitsch Defense", "Phòng thủ Nimzowitsch"),
            ("Scandinavian Defense", "Phòng thủ Scandinavia"),
            ("Scandinavian Defense: Mieses-Kotroc Variation", "Phòng thủ Scandinavia: Biến Mieses-Kotroc"),
            ("Scandinavian Defense: Modern Variation", "Phòng thủ Scandinavia: Biến Hiện đại"),
            ("Scandinavian Defense: Main Line", "Phòng thủ Scandinavia: Biến Chính"),
            ("Portuguese Opening", "Khai cuộc Bồ Đào Nha"),
            ("Alekhine's Defense", "Phòng thủ Alekhine"),
            ("Alekhine's Defense: Modern Variation", "Phòng thủ Alekhine: Biến Hiện đại"),
            ("Alekhine's Defense: Four Pawns Attack", "Phòng thủ Alekhine: Tấn công Bốn Tốt"),
            ("Alekhine's Defense: Exchange Variation", "Phòng thủ Alekhine: Biến Đổi quân"),
            ("Modern Defense", "Phòng thủ Hiện đại"),
            ("Modern Defense: Standard Line", "Phòng thủ Hiện đại: Biến Tiêu chuẩn"),
            ("Pirc Defense", "Phòng thủ Pirc"),
            ("Pirc Defense: Austrian Attack", "Phòng thủ Pirc: Tấn công Áo"),
            ("Pirc Defense: Classical Variation", "Phòng thủ Pirc: Biến Cổ điển"),
            ("Pirc Defense: Byrne Variation", "Phòng thủ Pirc: Biến Byrne"),
            ("Caro-Kann Defense", "Phòng thủ Caro-Kann"),
            ("Caro-Kann Defense: Classical Variation", "Phòng thủ Caro-Kann: Biến Cổ điển"),
            ("Caro-Kann Defense: Advance Variation", "Phòng thủ Caro-Kann: Biến Tiến tốt"),
            ("Caro-Kann Defense: Exchange Variation", "Phòng thủ Caro-Kann: Biến Đổi quân"),
            ("Caro-Kann Defense: Panov Attack", "Phòng thủ Caro-Kann: Tấn công Panov"),
            ("Caro-Kann Defense: Fantasy Variation", "Phòng thủ Caro-Kann: Biến Fantasy"),
            ("Caro-Kann Defense: Two Knights Attack", "Phòng thủ Caro-Kann: Tấn công Hai Mã"),
            ("Caro-Kann Defense: Tartakower Variation", "Phòng thủ Caro-Kann: Biến Tartakower"),
            ("Caro-Kann Defense: Main Line", "Phòng thủ Caro-Kann: Biến Chính"),

            // =====================================================================
            // ECO B20-B99: Sicilian Defense
            // =====================================================================
            ("Sicilian Defense", "Phòng thủ Sicilia"),
            ("Sicilian Defense: Open", "Phòng thủ Sicilia: Biến Mở"),
            ("Sicilian Defense: Closed", "Phòng thủ Sicilia: Biến Kín"),
            ("Sicilian Defense: Alapin Variation", "Phòng thủ Sicilia: Biến Alapin"),
            ("Sicilian Defense: Alapin", "Phòng thủ Sicilia: Biến Alapin"),
            ("Sicilian Defense: Smith-Morra Gambit", "Phòng thủ Sicilia: Gambit Smith-Morra"),
            ("Sicilian Defense: Grand Prix Attack", "Phòng thủ Sicilia: Tấn công Grand Prix"),
            ("Sicilian Defense: Rossolimo Variation", "Phòng thủ Sicilia: Biến Rossolimo"),
            ("Sicilian Defense: Moscow Variation", "Phòng thủ Sicilia: Biến Moscow"),
            ("Sicilian Defense: Accelerated Dragon", "Phòng thủ Sicilia: Biến Rồng Tăng tốc"),
            ("Sicilian Defense: Dragon Variation", "Phòng thủ Sicilia: Biến Rồng"),
            ("Sicilian Defense: Dragon", "Phòng thủ Sicilia: Biến Rồng"),
            ("Sicilian Defense: Yugoslav Attack", "Phòng thủ Sicilia: Tấn công Nam Tư"),
            ("Sicilian Defense: Najdorf Variation", "Phòng thủ Sicilia: Biến Najdorf"),
            ("Sicilian Defense: Najdorf", "Phòng thủ Sicilia: Biến Najdorf"),
            ("Sicilian Defense: Scheveningen Variation", "Phòng thủ Sicilia: Biến Scheveningen"),
            ("Sicilian Defense: Scheveningen", "Phòng thủ Sicilia: Biến Scheveningen"),
            ("Sicilian Defense: Sveshnikov Variation", "Phòng thủ Sicilia: Biến Sveshnikov"),
            ("Sicilian Defense: Sveshnikov", "Phòng thủ Sicilia: Biến Sveshnikov"),
            ("Sicilian Defense: Classical Variation", "Phòng thủ Sicilia: Biến Cổ điển"),
            ("Sicilian Defense: Richter-Rauzer Variation", "Phòng thủ Sicilia: Biến Richter-Rauzer"),
            ("Sicilian Defense: Kan Variation", "Phòng thủ Sicilia: Biến Kan"),
            ("Sicilian Defense: Taimanov Variation", "Phòng thủ Sicilia: Biến Taimanov"),
            ("Sicilian Defense: Kalashnikov Variation", "Phòng thủ Sicilia: Biến Kalashnikov"),
            ("Sicilian Defense: Paulsen Variation", "Phòng thủ Sicilia: Biến Paulsen"),
            ("Sicilian Defense: Four Knights Variation", "Phòng thủ Sicilia: Biến Bốn Mã"),
            ("Sicilian Defense: Hyperaccelerated Dragon", "Phòng thủ Sicilia: Biến Rồng Siêu tốc"),
            ("Sicilian Defense: Boleslavsky Variation", "Phòng thủ Sicilia: Biến Boleslavsky"),
            ("Sicilian Defense: O'Kelly Variation", "Phòng thủ Sicilia: Biến O'Kelly"),

            // =====================================================================
            // ECO C00-C19: French Defense
            // =====================================================================
            ("French Defense", "Phòng thủ Pháp"),
            ("French Defense: Advance Variation", "Phòng thủ Pháp: Biến Tiến tốt"),
            ("French Defense: Advance", "Phòng thủ Pháp: Biến Tiến tốt"),
            ("French Defense: Exchange Variation", "Phòng thủ Pháp: Biến Đổi quân"),
            ("French Defense: Exchange", "Phòng thủ Pháp: Biến Đổi quân"),
            ("French Defense: Tarrasch Variation", "Phòng thủ Pháp: Biến Tarrasch"),
            ("French Defense: Tarrasch", "Phòng thủ Pháp: Biến Tarrasch"),
            ("French Defense: Winawer Variation", "Phòng thủ Pháp: Biến Winawer"),
            ("French Defense: Winawer", "Phòng thủ Pháp: Biến Winawer"),
            ("French Defense: Classical Variation", "Phòng thủ Pháp: Biến Cổ điển"),
            ("French Defense: Classical", "Phòng thủ Pháp: Biến Cổ điển"),
            ("French Defense: Rubinstein Variation", "Phòng thủ Pháp: Biến Rubinstein"),
            ("French Defense: Rubinstein", "Phòng thủ Pháp: Biến Rubinstein"),
            ("French Defense: Steinitz Variation", "Phòng thủ Pháp: Biến Steinitz"),
            ("French Defense: Burn Variation", "Phòng thủ Pháp: Biến Burn"),
            ("French Defense: McCutcheon Variation", "Phòng thủ Pháp: Biến McCutcheon"),
            ("French Defense: Two Knights Variation", "Phòng thủ Pháp: Biến Hai Mã"),
            ("French Defense: Chigorin Variation", "Phòng thủ Pháp: Biến Chigorin"),

            // =====================================================================
            // ECO C20-C59: Open Games (Center, Danish, Bishop's, Vienna, King's Gambit,
            // Petrov, Philidor, Scotch, Ponziani, Four Knights, Italian)
            // =====================================================================
            ("Alapin's Opening", "Khai cuộc Alapin"),
            ("Center Game", "Khai cuộc Trung tâm"),
            ("Danish Gambit", "Gambit Đan Mạch"),
            ("Danish Gambit Accepted", "Gambit Đan Mạch Chấp nhận"),
            ("Bishop's Opening", "Khai cuộc Tượng"),
            ("Vienna Game", "Khai cuộc Vienna"),
            ("Vienna Game: Vienna Gambit", "Khai cuộc Vienna: Gambit Vienna"),
            ("Vienna Game: Falkbeer Variation", "Khai cuộc Vienna: Biến Falkbeer"),
            ("Vienna Game: Frankenstein-Dracula Variation", "Khai cuộc Vienna: Biến Frankenstein-Dracula"),
            ("King's Gambit", "Gambit Vua"),
            ("King's Gambit Accepted", "Gambit Vua Chấp nhận"),
            ("King's Gambit Accepted: King's Knight Gambit", "Gambit Vua Chấp nhận: Gambit Mã Vua"),
            ("King's Gambit Accepted: Bishop's Gambit", "Gambit Vua Chấp nhận: Gambit Tượng"),
            ("King's Gambit Declined", "Gambit Vua Từ chối"),
            ("King's Gambit Declined: Falkbeer Countergambit", "Gambit Vua Từ chối: Phản Gambit Falkbeer"),
            ("King's Gambit Declined: Classical Variation", "Gambit Vua Từ chối: Biến Cổ điển"),
            ("Damiano Defense", "Phòng thủ Damiano"),
            ("Elephant Gambit", "Gambit Con Voi"),
            ("Latvian Gambit", "Gambit Latvia"),
            ("Gunderam Defense", "Phòng thủ Gunderam"),
            ("Irish Gambit", "Gambit Ireland"),
            ("Philidor Defense", "Phòng thủ Philidor"),
            ("Philidor Defense: Hanham Variation", "Phòng thủ Philidor: Biến Hanham"),
            ("Philidor Defense: Lion Variation", "Phòng thủ Philidor: Biến Sư tử"),
            ("Philidor Defense: Exchange Variation", "Phòng thủ Philidor: Biến Đổi quân"),
            ("Petrov's Defense", "Phòng thủ Petrov"),
            ("Petrov's Defense: Classical Attack", "Phòng thủ Petrov: Tấn công Cổ điển"),
            ("Petrov's Defense: Modern Attack", "Phòng thủ Petrov: Tấn công Hiện đại"),
            ("Petrov's Defense: Stafford Gambit", "Phòng thủ Petrov: Gambit Stafford"),
            ("Petrov's Defense: Cochrane Gambit", "Phòng thủ Petrov: Gambit Cochrane"),
            ("Ponziani Opening", "Khai cuộc Ponziani"),
            ("Scotch Game", "Khai cuộc Scotland"),
            ("Scotch Game: Classical Variation", "Khai cuộc Scotland: Biến Cổ điển"),
            ("Scotch Game: Schmidt Variation", "Khai cuộc Scotland: Biến Schmidt"),
            ("Scotch Game: Mieses Variation", "Khai cuộc Scotland: Biến Mieses"),
            ("Scotch Game: Goering Gambit", "Khai cuộc Scotland: Gambit Goering"),
            ("Scotch Gambit", "Gambit Scotland"),
            ("Three Knights Opening", "Khai cuộc Ba Mã"),
            ("Four Knights Game", "Khai cuộc Bốn Mã"),
            ("Four Knights Game: Scotch Variation", "Khai cuộc Bốn Mã: Biến Scotland"),
            ("Four Knights Game: Spanish Variation", "Khai cuộc Bốn Mã: Biến Tây Ban Nha"),
            ("Four Knights Game: Italian Variation", "Khai cuộc Bốn Mã: Biến Ý"),
            ("Four Knights Game: Halloween Gambit", "Khai cuộc Bốn Mã: Gambit Halloween"),
            ("Italian Game", "Khai cuộc Ý"),
            ("Italian Game: Giuoco Piano", "Khai cuộc Ý: Giuoco Piano"),
            ("Italian Game: Giuoco Pianissimo", "Khai cuộc Ý: Giuoco Pianissimo"),
            ("Italian Game: Classical Variation", "Khai cuộc Ý: Biến Cổ điển"),
            ("Italian Game: Evans Gambit", "Khai cuộc Ý: Gambit Evans"),
            ("Italian Game: Evans Gambit Accepted", "Khai cuộc Ý: Gambit Evans Chấp nhận"),
            ("Italian Game: Evans Gambit Declined", "Khai cuộc Ý: Gambit Evans Từ chối"),
            ("Italian Game: Two Knights Defense", "Khai cuộc Ý: Phòng thủ Hai Mã"),
            ("Italian Game: Two Knights", "Khai cuộc Ý: Phòng thủ Hai Mã"),
            ("Italian Game: Fried Liver Attack", "Khai cuộc Ý: Tấn công Gan Cháy"),
            ("Italian Game: Hungarian Defense", "Khai cuộc Ý: Phòng thủ Hungary"),
            ("Italian Game: Blackburne Shilling Gambit", "Khai cuộc Ý: Gambit Blackburne Shilling"),

            // =====================================================================
            // ECO C60-C99: Ruy Lopez (Spanish Opening)
            // =====================================================================
            ("Ruy Lopez", "Khai cuộc Tây Ban Nha"),
            ("Spanish Opening", "Khai cuộc Tây Ban Nha"),
            ("Ruy Lopez: Berlin Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Berlin"),
            ("Ruy Lopez: Berlin", "Khai cuộc Tây Ban Nha: Phòng thủ Berlin"),
            ("Ruy Lopez: Berlin Endgame", "Khai cuộc Tây Ban Nha: Tàn cuộc Berlin"),
            ("Ruy Lopez: Morphy Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Morphy"),
            ("Ruy Lopez: Morphy", "Khai cuộc Tây Ban Nha: Phòng thủ Morphy"),
            ("Ruy Lopez: Exchange Variation", "Khai cuộc Tây Ban Nha: Biến Đổi quân"),
            ("Ruy Lopez: Exchange", "Khai cuộc Tây Ban Nha: Biến Đổi quân"),
            ("Ruy Lopez: Closed", "Khai cuộc Tây Ban Nha: Biến Kín"),
            ("Ruy Lopez: Open", "Khai cuộc Tây Ban Nha: Biến Mở"),
            ("Ruy Lopez: Marshall Attack", "Khai cuộc Tây Ban Nha: Tấn công Marshall"),
            ("Ruy Lopez: Schliemann Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Schliemann"),
            ("Ruy Lopez: Steinitz Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Steinitz"),
            ("Ruy Lopez: Modern Steinitz Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Steinitz Hiện đại"),
            ("Ruy Lopez: Classical Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Cổ điển"),
            ("Ruy Lopez: Cozio Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Cozio"),
            ("Ruy Lopez: Bird's Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Bird"),
            ("Ruy Lopez: Breyer Variation", "Khai cuộc Tây Ban Nha: Biến Breyer"),
            ("Ruy Lopez: Chigorin Variation", "Khai cuộc Tây Ban Nha: Biến Chigorin"),
            ("Ruy Lopez: Zaitsev System", "Khai cuộc Tây Ban Nha: Hệ thống Zaitsev"),
            ("Ruy Lopez: Arkhangelsk Defense", "Khai cuộc Tây Ban Nha: Phòng thủ Arkhangelsk"),

            // =====================================================================
            // ECO D00-D99: Queen's Gambit, Slav, Semi-Slav, Tarrasch, Grunfeld
            // =====================================================================
            ("Queen's Gambit", "Gambit Hậu"),
            ("Queen's Gambit Accepted", "Gambit Hậu Chấp nhận"),
            ("Queen's Gambit Declined", "Gambit Hậu Từ chối"),
            ("Queen's Gambit Declined: Orthodox Defense", "Gambit Hậu Từ chối: Phòng thủ Chính thống"),
            ("Queen's Gambit Declined: Exchange Variation", "Gambit Hậu Từ chối: Biến Đổi quân"),
            ("Queen's Gambit Declined: Ragozin Defense", "Gambit Hậu Từ chối: Phòng thủ Ragozin"),
            ("Queen's Gambit Declined: Vienna Variation", "Gambit Hậu Từ chối: Biến Vienna"),
            ("Queen's Gambit Declined: Cambridge Springs Defense", "Gambit Hậu Từ chối: Phòng thủ Cambridge Springs"),
            ("Queen's Gambit Declined: Tartakower Defense", "Gambit Hậu Từ chối: Phòng thủ Tartakower"),
            ("Queen's Gambit Declined: Lasker Defense", "Gambit Hậu Từ chối: Phòng thủ Lasker"),
            ("Queen's Gambit Declined: Albin Countergambit", "Gambit Hậu Từ chối: Phản Gambit Albin"),
            ("Queen's Gambit Declined: Chigorin Defense", "Gambit Hậu Từ chối: Phòng thủ Chigorin"),
            ("Queen's Gambit Declined: Semi-Tarrasch Defense", "Gambit Hậu Từ chối: Phòng thủ Bán-Tarrasch"),
            ("Tarrasch Defense", "Phòng thủ Tarrasch"),
            ("Slav Defense", "Phòng thủ Slav"),
            ("Slav Defense: Main Line", "Phòng thủ Slav: Biến Chính"),
            ("Slav Defense: Exchange Variation", "Phòng thủ Slav: Biến Đổi quân"),
            ("Slav Defense: Modern Line", "Phòng thủ Slav: Biến Hiện đại"),
            ("Slav Defense: Chebanenko Variation", "Phòng thủ Slav: Biến Chebanenko"),
            ("Slav Indian", "Phòng thủ Slav Ấn Độ"),
            ("Semi-Slav Defense", "Phòng thủ Bán-Slav"),
            ("Semi-Slav Defense: Meran Variation", "Phòng thủ Bán-Slav: Biến Meran"),
            ("Semi-Slav Defense: Botvinnik Variation", "Phòng thủ Bán-Slav: Biến Botvinnik"),
            ("Semi-Slav Defense: Moscow Variation", "Phòng thủ Bán-Slav: Biến Moscow"),
            ("Semi-Slav Defense: Anti-Moscow Gambit", "Phòng thủ Bán-Slav: Gambit Phản-Moscow"),
            ("Grunfeld Defense", "Phòng thủ Grunfeld"),
            ("Grunfeld Defense: Exchange Variation", "Phòng thủ Grunfeld: Biến Đổi quân"),
            ("Grunfeld Defense: Russian System", "Phòng thủ Grunfeld: Hệ thống Nga"),
            ("Grunfeld Defense: Fianchetto Variation", "Phòng thủ Grunfeld: Biến Fianchetto"),
            ("Neo-Grunfeld Defense", "Phòng thủ Tân-Grunfeld"),

            // =====================================================================
            // ECO E00-E99: Catalan, Bogo-Indian, Queen's Indian, Nimzo-Indian, King's Indian
            // =====================================================================
            ("Catalan Opening", "Khai cuộc Catalan"),
            ("Catalan Opening: Open Defense", "Khai cuộc Catalan: Phòng thủ Mở"),
            ("Catalan Opening: Closed", "Khai cuộc Catalan: Biến Kín"),
            ("Bogo-Indian Defense", "Phòng thủ Bogo-Ấn Độ"),
            ("Queen's Indian Defense", "Phòng thủ Ấn Độ Hậu"),
            ("Queen's Indian Accelerated", "Phòng thủ Ấn Độ Hậu Tăng tốc"),
            ("Queen's Indian Defense: Fianchetto Variation", "Phòng thủ Ấn Độ Hậu: Biến Fianchetto"),
            ("Queen's Indian Defense: Petrosian Variation", "Phòng thủ Ấn Độ Hậu: Biến Petrosian"),
            ("Nimzo-Indian Defense", "Phòng thủ Nimzo-Ấn Độ"),
            ("Nimzo-Indian Defense: Rubinstein System", "Phòng thủ Nimzo-Ấn Độ: Hệ thống Rubinstein"),
            ("Nimzo-Indian Defense: Classical Variation", "Phòng thủ Nimzo-Ấn Độ: Biến Cổ điển"),
            ("Nimzo-Indian Defense: Samisch Variation", "Phòng thủ Nimzo-Ấn Độ: Biến Samisch"),
            ("Nimzo-Indian Defense: Huebner Variation", "Phòng thủ Nimzo-Ấn Độ: Biến Huebner"),
            ("Nimzo-Indian Defense: Kasparov Variation", "Phòng thủ Nimzo-Ấn Độ: Biến Kasparov"),
            ("Nimzo-Indian Defense: Leningrad Variation", "Phòng thủ Nimzo-Ấn Độ: Biến Leningrad"),
            ("King's Indian Defense", "Phòng thủ Ấn Độ Vua"),
            ("King's Indian Defense: Classical Variation", "Phòng thủ Ấn Độ Vua: Biến Cổ điển"),
            ("King's Indian Defense: Samisch Variation", "Phòng thủ Ấn Độ Vua: Biến Samisch"),
            ("King's Indian Defense: Four Pawns Attack", "Phòng thủ Ấn Độ Vua: Tấn công Bốn Tốt"),
            ("King's Indian Defense: Fianchetto Variation", "Phòng thủ Ấn Độ Vua: Biến Fianchetto"),
            ("King's Indian Defense: Averbakh Variation", "Phòng thủ Ấn Độ Vua: Biến Averbakh"),
            ("King's Indian Defense: Mar del Plata", "Phòng thủ Ấn Độ Vua: Biến Mar del Plata"),
            ("King's Indian Defense: Orthodox Variation", "Phòng thủ Ấn Độ Vua: Biến Chính thống"),
        };

        var dict = new Dictionary<string, string>(entries.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var (english, vietnamese) in entries)
        {
            var key = NormalizeKey(english);
            dict[key] = vietnamese;
        }

        return new ReadOnlyDictionary<string, string>(dict);
    }
}
