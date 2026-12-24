using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Kazak.Desktop.Models;

namespace Kazak.Desktop.Services;

/// <summary>
/// Runtime-switchable localization service supporting Vietnamese (default) and English.
/// </summary>
public sealed class LocalizationService : ObservableObject
{
    private static readonly IReadOnlyDictionary<string, string> ViStrings = new ReadOnlyDictionary<string, string>(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AppTitle"] = "kazak — Trợ lý Cờ vua",
            ["AppSubtitle"] = "Phân tích Stockfish thời gian thực",
            ["MiniWindowTitle"] = "kazak — Gợi ý nhanh",
            ["MiniWindowButton"] = "Cửa sổ nhỏ",
            ["MiniWindowTooltip"] = "Mở hoặc đóng cửa sổ gợi ý luôn nổi trên cùng",
            ["ThemeLight"] = "Sáng",
            ["ThemeDark"] = "Tối",
            ["ThemeTooltip"] = "Chuyển giao diện Sáng / Tối",
            ["LanguageTooltip"] = "Chuyển ngôn ngữ Tiếng Việt / English",

            ["SectionStatus"] = "Trạng thái kết nối",
            ["StatusBackend"] = "Backend",
            ["StatusStockfish"] = "Stockfish",
            ["StatusExtension"] = "Extension",
            ["StateOnline"] = "Đang chạy",
            ["StateAttached"] = "Đã kết nối sẵn",
            ["StateStarting"] = "Đang khởi động...",
            ["StateStopping"] = "Đang dừng...",
            ["StateOffline"] = "Ngoại tuyến",
            ["StateReady"] = "Sẵn sàng",
            ["StateConnected"] = "Đã kết nối",
            ["StateDisconnected"] = "Chưa kết nối",
            ["BtnStartBackend"] = "Khởi động Backend",
            ["BtnStopBackend"] = "Dừng Backend",
            ["AttachedNotice"] = "Đang gắn vào backend chạy ngoài (chỉ dừng được tiến trình do app tạo)",

            ["SectionEval"] = "Đánh giá & Top 3 nước đi",
            ["NoAnalysisYet"] = "Đang chờ bàn cờ từ Chrome Extension...",
            ["CompactHintLabel"] = "Nước đi tốt nhất",
            ["BrilliantBadge"] = "!! THIÊN TÀI",
            ["BrilliantCandidateLabel"] = "Nước đi thiên tài",
            ["DepthPrefix"] = "độ sâu",
            ["ClassBest"] = "Tốt nhất",
            ["ClassBrilliant"] = "Thiên tài",
            ["ClassGood"] = "Tốt",
            ["ClassInaccuracy"] = "Thiếu chính xác",
            ["ClassMistake"] = "Sai lầm",
            ["ClassBlunder"] = "Nước đi tệ",
            ["ClassUnknown"] = "Đang chờ",

            ["SectionSettings"] = "Chế độ hiển thị & Phân tích",
            ["ToggleShowArrows"] = "Hiện mũi tên nước đi",
            ["ToggleShowArrowsDesc"] = "Vẽ mũi tên gợi ý trên bàn cờ trong Chrome Extension",
            ["ToggleBestMoveOnly"] = "Chỉ hiện nước đi tốt nhất",
            ["ToggleBestMoveOnlyDesc"] = "Chỉ vẽ mũi tên PV #1 thay vì nhiều nhánh MultiPV",
            ["ToggleCompactHint"] = "Chế độ gợi ý gọn",
            ["ToggleCompactHintDesc"] = "Hiện chữ (vd: e2 → e4) thay mũi tên; hỗ trợ hộp góc trang & cửa sổ nổi",
            ["ToggleBrilliantMode"] = "Tìm nước đi thiên tài (Brilliant)",
            ["ToggleBrilliantModeDesc"] = "Phân tích sâu hơn (MultiPV 5) & tô tím nước thí quân mạnh",
            ["ToggleDebugLog"] = "Nhật ký gỡ lỗi (Debug Log)",
            ["ToggleDebugLogDesc"] = "Hiện bảng log stdout/stderr trực tiếp từ backend",

            ["SectionDebugLog"] = "Nhật ký Backend",
            ["BtnClearLog"] = "Xóa log",
            ["LogEmpty"] = "Chưa có dữ liệu log từ backend.",
            ["SettingsSyncOffline"] = "Backend chưa chạy — thay đổi sẽ đồng bộ khi kết nối.",
            ["SettingsSyncError"] = "Không thể lưu cài đặt lên backend.",
            ["MiniWaiting"] = "Đang chờ nước đi...",
            ["MiniPinned"] = "Luôn nổi",
            ["MiniCloseTooltip"] = "Đóng cửa sổ nhỏ",

            ["SectionEngineSettings"] = "Cấu hình Stockfish",
            ["EnginePresetLabel"] = "Chế độ tìm kiếm (Preset)",
            ["EnginePresetFast"] = "Nhanh",
            ["EnginePresetBalanced"] = "Cân bằng",
            ["EnginePresetDeep"] = "Sâu",
            ["EnginePresetCustom"] = "Tùy chỉnh",
            ["EngineThreadsLabel"] = "Luồng CPU (Threads)",
            ["EngineThreadsUnit"] = "luồng",
            ["EngineThreadsRecommendedPrefix"] = "Tối đa khuyến nghị:",
            ["EngineHashLabel"] = "Bộ nhớ Hash (MB)",
            ["EngineHashHint"] = "16 – 2048 MB (bảng băm Stockfish)",
            ["EngineDepthLabel"] = "Độ sâu tối đa (Depth)",
            ["EngineMoveTimeLabel"] = "Thời gian suy nghĩ (ms)",
            ["EngineApplyNote"] = "Tự động áp dụng qua UCI mà không cần khởi động lại",
            ["BtnResetEngineDefaults"] = "Mặc định",

            ["OpeningLabel"] = "Khai cuộc",
            ["OpeningInBook"] = "Trong sách",
            ["OpeningOutOfBook"] = "Ngoài sách",

            ["BtnReview"] = "Tổng kết",
            ["ReviewTooltip"] = "Mở hoặc đóng bảng tổng kết ván đấu thụ động",
            ["SectionGameReview"] = "Tổng kết ván đấu",
            ["ReviewTabCurrent"] = "Ván hiện tại",
            ["ReviewTabLast"] = "Ván trước",
            ["BtnResetReview"] = "Xóa",
            ["ReviewEmpty"] = "Chưa có nước đi nào được ghi nhận trong ván này.",
            ["ReviewAccuracyLabel"] = "Độ chính xác",
            ["ReviewAcplLabel"] = "ACPL",
            ["ReviewMovesLabel"] = "Số nước",
            ["ReviewKeyMomentsLabel"] = "Khoảnh khắc đáng chú ý",

            ["ProvisionChecking"] = "Đang kiểm tra Stockfish 17...",
            ["ProvisionDownloading"] = "Đang tải Stockfish 17...",
            ["ProvisionExtracting"] = "Đang giải nén Stockfish 17...",
            ["ProvisionVerifying"] = "Đang kiểm tra UCI (uciok)...",
            ["ProvisionFallback"] = "Đang thử bản tương thích (non-AVX2)...",
            ["ProvisionFailed"] = "Không thể tự động tải Stockfish 17.",
            ["BtnRetryProvision"] = "Thử lại",

            ["ExtensionOnboardingHint"] = "Chưa kết nối Extension? Mở thư mục rồi nạp tại chrome://extensions/ (Developer mode → Load unpacked).",
            ["BtnOpenExtensionFolder"] = "Mở thư mục Extension",
            ["BtnCopyExtensionsUrl"] = "Copy chrome://extensions/",
            ["ExtensionUrlCopiedNotice"] = "Đã sao chép chrome://extensions/ — dán vào thanh địa chỉ Chrome.",
            ["ExtensionFolderMissingNotice"] = "Không tìm thấy thư mục chrome-extension."
        });

    private static readonly IReadOnlyDictionary<string, string> EnStrings = new ReadOnlyDictionary<string, string>(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AppTitle"] = "kazak — Chess Assistant",
            ["AppSubtitle"] = "Real-time Stockfish Analysis",
            ["MiniWindowTitle"] = "kazak — Compact Hint",
            ["MiniWindowButton"] = "Mini Window",
            ["MiniWindowTooltip"] = "Toggle always-on-top compact hint window",
            ["ThemeLight"] = "Light",
            ["ThemeDark"] = "Dark",
            ["ThemeTooltip"] = "Switch Light / Dark theme",
            ["LanguageTooltip"] = "Switch Vietnamese / English",

            ["SectionStatus"] = "Connection Status",
            ["StatusBackend"] = "Backend",
            ["StatusStockfish"] = "Stockfish",
            ["StatusExtension"] = "Extension",
            ["StateOnline"] = "Running",
            ["StateAttached"] = "Attached",
            ["StateStarting"] = "Starting...",
            ["StateStopping"] = "Stopping...",
            ["StateOffline"] = "Offline",
            ["StateReady"] = "Ready",
            ["StateConnected"] = "Connected",
            ["StateDisconnected"] = "Disconnected",
            ["BtnStartBackend"] = "Start Backend",
            ["BtnStopBackend"] = "Stop Backend",
            ["AttachedNotice"] = "Attached to external backend (Stop only affects app-owned process)",

            ["SectionEval"] = "Evaluation & Top 3 PV Lines",
            ["NoAnalysisYet"] = "Waiting for a board position from Chrome Extension...",
            ["CompactHintLabel"] = "Best Move",
            ["BrilliantBadge"] = "!! BRILLIANT",
            ["BrilliantCandidateLabel"] = "Brilliant Candidate",
            ["DepthPrefix"] = "depth",
            ["ClassBest"] = "Best",
            ["ClassBrilliant"] = "Brilliant",
            ["ClassGood"] = "Good",
            ["ClassInaccuracy"] = "Inaccuracy",
            ["ClassMistake"] = "Mistake",
            ["ClassBlunder"] = "Blunder",
            ["ClassUnknown"] = "Waiting",

            ["SectionSettings"] = "Display & Analysis Modes",
            ["ToggleShowArrows"] = "Show Move Arrows",
            ["ToggleShowArrowsDesc"] = "Draw suggested move arrows on the board in Chrome Extension",
            ["ToggleBestMoveOnly"] = "Best Move Only",
            ["ToggleBestMoveOnlyDesc"] = "Draw only PV #1 arrow instead of all MultiPV arrows",
            ["ToggleCompactHint"] = "Compact Hint Mode",
            ["ToggleCompactHintDesc"] = "Show text (e.g. e2 → e4) instead of arrows; corner box & floating mini window",
            ["ToggleBrilliantMode"] = "Brilliant Search Mode",
            ["ToggleBrilliantModeDesc"] = "Deeper search (MultiPV 5) & purple highlight for sound sacrifices",
            ["ToggleDebugLog"] = "Debug Log Panel",
            ["ToggleDebugLogDesc"] = "Show live captured stdout/stderr output from the backend",

            ["SectionDebugLog"] = "Backend Debug Log",
            ["BtnClearLog"] = "Clear",
            ["LogEmpty"] = "No backend log output captured yet.",
            ["SettingsSyncOffline"] = "Backend offline — changes will sync once connected.",
            ["SettingsSyncError"] = "Could not save settings to backend.",
            ["MiniWaiting"] = "Waiting for move...",
            ["MiniPinned"] = "Always on top",
            ["MiniCloseTooltip"] = "Close mini window",

            ["SectionEngineSettings"] = "Stockfish Engine",
            ["EnginePresetLabel"] = "Search Preset",
            ["EnginePresetFast"] = "Fast",
            ["EnginePresetBalanced"] = "Balanced",
            ["EnginePresetDeep"] = "Deep",
            ["EnginePresetCustom"] = "Custom",
            ["EngineThreadsLabel"] = "CPU Threads",
            ["EngineThreadsUnit"] = "threads",
            ["EngineThreadsRecommendedPrefix"] = "Recommended max:",
            ["EngineHashLabel"] = "Hash Memory (MB)",
            ["EngineHashHint"] = "16 – 2048 MB (Stockfish transposition table)",
            ["EngineDepthLabel"] = "Max Depth",
            ["EngineMoveTimeLabel"] = "Move Time (ms)",
            ["EngineApplyNote"] = "Applies live via UCI without restarting backend",
            ["BtnResetEngineDefaults"] = "Reset",

            ["OpeningLabel"] = "Opening",
            ["OpeningInBook"] = "In book",
            ["OpeningOutOfBook"] = "Out of book",

            ["BtnReview"] = "Review",
            ["ReviewTooltip"] = "Toggle passive post-game review summary",
            ["SectionGameReview"] = "Game Review Summary",
            ["ReviewTabCurrent"] = "Current Game",
            ["ReviewTabLast"] = "Last Game",
            ["BtnResetReview"] = "Reset",
            ["ReviewEmpty"] = "No moves recorded in this game yet.",
            ["ReviewAccuracyLabel"] = "Accuracy",
            ["ReviewAcplLabel"] = "ACPL",
            ["ReviewMovesLabel"] = "Moves",
            ["ReviewKeyMomentsLabel"] = "Key Moments",

            ["ProvisionChecking"] = "Checking Stockfish 17...",
            ["ProvisionDownloading"] = "Downloading Stockfish 17...",
            ["ProvisionExtracting"] = "Extracting Stockfish 17...",
            ["ProvisionVerifying"] = "Verifying UCI engine (uciok)...",
            ["ProvisionFallback"] = "Trying compatible build (non-AVX2)...",
            ["ProvisionFailed"] = "Could not download Stockfish 17 automatically.",
            ["BtnRetryProvision"] = "Retry",

            ["ExtensionOnboardingHint"] = "Extension not connected? Open the folder and load it at chrome://extensions/ (Developer mode → Load unpacked).",
            ["BtnOpenExtensionFolder"] = "Open Extension Folder",
            ["BtnCopyExtensionsUrl"] = "Copy chrome://extensions/",
            ["ExtensionUrlCopiedNotice"] = "Copied chrome://extensions/ — paste it into Chrome's address bar.",
            ["ExtensionFolderMissingNotice"] = "Could not find the chrome-extension folder."
        });

    private string _language = "vi";

    public static IReadOnlyDictionary<string, string> Vietnamese => ViStrings;
    public static IReadOnlyDictionary<string, string> English => EnStrings;

    public string Language
    {
        get => _language;
        set
        {
            var normalized = KazakSettings.NormalizeLanguage(value);
            if (_language == normalized)
                return;

            _language = normalized;
            OnPropertyChanged();
            OnPropertyChanged("Item");
            OnPropertyChanged("Item[]");
        }
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        var table = _language == "en" ? EnStrings : ViStrings;
        if (table.TryGetValue(key, out var value))
            return value;

        if (ViStrings.TryGetValue(key, out var fallback))
            return fallback;

        return key;
    }

    public string FormatClassification(string? classification) =>
        classification?.Trim().ToLowerInvariant() switch
        {
            "best" => this["ClassBest"],
            "brilliant" => this["ClassBrilliant"],
            "good" => this["ClassGood"],
            "inaccuracy" => this["ClassInaccuracy"],
            "mistake" => this["ClassMistake"],
            "blunder" => this["ClassBlunder"],
            _ => this["ClassUnknown"]
        };
}
