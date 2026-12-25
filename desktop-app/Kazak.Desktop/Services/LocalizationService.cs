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
            ["MiniWindowButton"] = "Cửa sổ nổi",
            ["MiniWindowTooltip"] = "Mở hoặc đóng cửa sổ gợi ý luôn nổi trên cùng",
            ["ThemeLight"] = "Sáng",
            ["ThemeDark"] = "Tối",
            ["ThemeTooltip"] = "Chuyển giao diện Sáng / Tối",
            ["LanguageTooltip"] = "Chuyển ngôn ngữ Tiếng Việt / English",

            ["HeaderStatusReady"] = "Sẵn sàng",
            ["HeaderStatusStarting"] = "Đang khởi động...",
            ["HeaderStatusWaitingExtension"] = "Chờ Extension",
            ["HeaderStatusOffline"] = "Chưa kết nối",
            ["HeaderStatusError"] = "Cần kiểm tra",
            ["HeaderStatusTooltip"] = "Bấm để mở hoặc đóng mục Nâng cao",
            ["StatusServiceLabel"] = "Dịch vụ phân tích",
            ["BtnStartService"] = "Khởi động phân tích",
            ["ConnectionIssueTitle"] = "Cần hoàn tất kết nối",
            ["ConnectionIssueStartingDesc"] = "Đang khởi động dịch vụ phân tích cục bộ, vui lòng chờ giây lát...",
            ["ConnectionIssueOfflineDesc"] = "Dịch vụ phân tích đang tạm dừng. Khởi động lại để tiếp tục phân tích ván cờ.",
            ["ConnectionIssueEngineDesc"] = "Stockfish chưa sẵn sàng. Hãy khởi động lại dịch vụ hoặc kiểm tra mục Nâng cao.",
            ["ConnectionIssueExtensionDesc"] = "Chưa nhận tín hiệu từ Chrome Extension. Mở Chess.com hoặc Lichess để bắt đầu.",

            ["SectionAdvanced"] = "Nâng cao",
            ["AdvancedSubtitle"] = "Cấu hình động cơ, kết nối & nhật ký gỡ lỗi",
            ["AdvancedTelemetryLabel"] = "Thông số kỹ thuật",
            ["AdvancedServerLabel"] = "Máy chủ cục bộ",
            ["AdvancedDepthLabel"] = "Độ sâu hiện tại",
            ["AdvancedLinesLabel"] = "Số nhánh",
            ["AdvancedMultiPvLabel"] = "Số nhánh phân tích (MultiPV)",
            ["AdvancedMultiPvHint"] = "Số nhánh song song Stockfish đánh giá (1 – 5)",
            ["AdvancedBackendSection"] = "Điều khiển Backend",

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

            ["SectionSettings"] = "Hiển thị & Gợi ý",
            ["ToggleShowArrows"] = "Hiện mũi tên nước đi",
            ["ToggleShowArrowsDesc"] = "Vẽ mũi tên gợi ý trên bàn cờ trong Chrome Extension",
            ["ToggleBestMoveOnly"] = "Chỉ hiện nước đi tốt nhất",
            ["ToggleBestMoveOnlyDesc"] = "Chỉ vẽ mũi tên cho nước mạnh nhất thay vì nhiều gợi ý",
            ["ToggleCompactHint"] = "Chế độ gợi ý gọn",
            ["ToggleCompactHintDesc"] = "Hiện chữ (vd: e2 → e4) thay mũi tên; hỗ trợ hộp góc trang & cửa sổ nổi",
            ["ToggleBrilliantMode"] = "Tìm nước đi thiên tài (Brilliant)",
            ["ToggleBrilliantModeDesc"] = "Phân tích sâu hơn & tô tím nước thí quân sắc bén",
            ["ToggleDebugLog"] = "Nhật ký gỡ lỗi (Debug Log)",
            ["ToggleDebugLogDesc"] = "Hiện bảng log stdout/stderr trực tiếp từ backend",

            ["SectionDebugLog"] = "Nhật ký Backend",
            ["BtnClearLog"] = "Xóa log",
            ["LogEmpty"] = "Chưa có dữ liệu log từ backend.",
            ["SettingsSyncOffline"] = "Dịch vụ phân tích chưa chạy — thay đổi sẽ đồng bộ khi kết nối.",
            ["SettingsSyncError"] = "Không thể lưu cài đặt tới dịch vụ phân tích.",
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
            ["ProvisionVerifying"] = "Đang xác minh Stockfish 17...",
            ["ProvisionFallback"] = "Đang thử bản tương thích (non-AVX2)...",
            ["ProvisionFailed"] = "Không thể tự động tải Stockfish 17.",
            ["BtnRetryProvision"] = "Thử lại",

            ["ExtensionOnboardingHint"] = "Chưa kết nối Extension? Mở thư mục rồi nạp tại chrome://extensions/ (Developer mode → Load unpacked).",
            ["BtnOpenExtensionFolder"] = "Mở thư mục Extension",
            ["BtnCopyExtensionsUrl"] = "Copy chrome://extensions/",
            ["ExtensionUrlCopiedNotice"] = "Đã sao chép chrome://extensions/ — dán vào thanh địa chỉ Chrome.",
            ["ExtensionFolderMissingNotice"] = "Không tìm thấy thư mục chrome-extension.",

            ["BtnResetToUpdate"] = "Reset để cập nhật",
            ["BtnResetToUpdateChecking"] = "Đang kiểm tra...",
            ["BtnResetToUpdateDownloading"] = "Đang tải...",
            ["BtnResetToUpdateInstalling"] = "Đang cập nhật...",
            ["ResetToUpdateTooltip"] = "Kiểm tra & cập nhật kazak mới nhất trực tiếp (giữ nguyên cài đặt và Stockfish 17)",
            ["UpdateStatusChecking"] = "Đang kiểm tra bản mới...",
            ["UpdateStatusUpToDate"] = "Đang dùng bản mới nhất",
            ["UpdateStatusAvailable"] = "Có bản mới",
            ["UpdateStatusDownloading"] = "Đang tải bản cài đặt...",
            ["UpdateStatusLaunching"] = "Đang cập nhật & khởi động lại...",
            ["UpdateStatusOpenedRelease"] = "Đã mở trang tải bản mới",
            ["UpdateStatusError"] = "Không thể kiểm tra cập nhật",
            ["UpdateStatusNoInstaller"] = "Không tìm thấy bộ cài Windows",
            ["TopLinesHeader"] = "Top 3 nhánh đề xuất",
            ["HeroEvalBalanced"] = "Cân bằng",
            ["HeroEvalWhiteEdge"] = "Trắng ưu thế",
            ["HeroEvalBlackEdge"] = "Đen ưu thế",
            ["FenCopiedFeedback"] = "Đã chép",

            // v2.0.0 3-Tab App Shell & Workspace Slots
            ["TabLive"] = "Trực tiếp",
            ["TabReviewBoard"] = "Bàn cờ & Xem lại",
            ["TabSavedGames"] = "Lịch sử ván đấu",
            ["TabLiveTooltip"] = "Phân tích trực tiếp khi chơi cờ (Ctrl+1)",
            ["TabReviewBoardTooltip"] = "Bàn cờ ảo, xem lại từng nước và thử biến (Ctrl+2)",
            ["TabSavedGamesTooltip"] = "Kho ván đấu đã lưu và nhập/xuất PGN (Ctrl+3)",
            ["ReviewBoardPlaceholderTitle"] = "Bàn cờ ảo & Xem lại chuyên sâu",
            ["ReviewBoardPlaceholderDesc"] = "Chọn một ván đấu từ Lịch sử hoặc hoàn tất ván hiện tại để xem lại từng nước, thử lại sai lầm và phân tích nhánh giả định.",
            ["ReviewBoardPlaceholderAction"] = "Mở Lịch sử ván đấu",
            ["SavedGamesPlaceholderTitle"] = "Kho ván đấu cục bộ",
            ["SavedGamesPlaceholderDesc"] = "Các ván cờ trên Chess.com và Lichess sẽ tự động lưu tại máy để bạn xem lại độ chính xác, nhập hoặc xuất PGN bất cứ lúc nào.",
            ["SavedGamesPlaceholderAction"] = "Quay lại Trực tiếp",

            // v2.0.0 Live Controls: Bullet Mode, Threat Arrow, Skill Profiles, Chrome Launcher
            ["LiveRealtimeTooltip"] = "Đang đồng bộ tức thời",
            ["LivePollingTooltip"] = "Đang đồng bộ định kỳ",
            ["ToggleBulletMode"] = "Cờ chớp 1'",
            ["ToggleBulletModeDesc"] = "Phản hồi siêu nhanh cho ván 1 phút; tạm hoãn tìm thiên tài và mũi tên đe dọa",
            ["BulletModeActiveBadge"] = "Siêu nhanh",
            ["BtnLaunchKazakBrowser"] = "Mở Chrome kèm kazak sẵn",
            ["BtnLaunchKazakBrowserLaunching"] = "Đang mở trình duyệt...",
            ["LaunchKazakBrowserTooltip"] = "Mở hồ sơ trình duyệt riêng đã nạp sẵn tiện ích kazak mà không ảnh hưởng hồ sơ cá nhân",
            ["BrowserLaunchSuccessNotice"] = "Đã mở trình duyệt kèm tiện ích kazak sẵn.",
            ["BrowserLaunchFailedNotice"] = "Không thể mở trình duyệt tự động.",
            ["ExtensionOutdatedBadge"] = "Extension cũ",
            ["ExtensionOutdatedNotice"] = "Tiện ích trình duyệt đang cũ hơn ứng dụng. Hãy tải lại tiện ích hoặc dùng nút Mở Chrome kèm kazak sẵn.",

            ["SectionSkillProfile"] = "Trình độ gợi ý",
            ["SkillProfileSubtitle"] = "Chọn mức sức mạnh nước đi phù hợp trình độ mục tiêu",
            ["SkillProfileBeginner"] = "Người mới",
            ["SkillProfileBeginnerElo"] = "~1350",
            ["SkillProfileClub"] = "CLB",
            ["SkillProfileClubElo"] = "~1800",
            ["SkillProfileMaster"] = "Kiện tướng",
            ["SkillProfileMasterElo"] = "~2200",
            ["SkillProfileGm"] = "Đại kiện tướng",
            ["SkillProfileGmElo"] = "~2600",
            ["SkillProfileMax"] = "Tối đa",
            ["SkillProfileMaxElo"] = "Mạnh nhất",
            ["SkillProfileCustom"] = "Tùy chỉnh",

            ["ToggleShowThreatArrow"] = "Mũi tên đe dọa của đối thủ",
            ["ToggleShowThreatArrowDesc"] = "Cảnh báo nước đi nguy hiểm nhất đối thủ đang nhắm tới",
            ["ThreatMoveBadgeLabel"] = "Đe dọa",

            // Non-destructive parent-child suspension hints
            ["PolicySuspendedBulletMode"] = "Tạm hoãn khi bật Cờ chớp 1'",
            ["PolicySuspendedArrowsOff"] = "Tạm hoãn vì đã tắt Mũi tên nước đi",
            ["PolicySuspendedRetryMistake"] = "Tạm ẩn trong chế độ Thử lại sai lầm",
            ["PolicySuspendedSkillProfile"] = "Đang dùng mức sức mạnh chọn sẵn — chọn Tùy chỉnh để chỉnh chi tiết",
            ["PolicySuspendedBulletAndArrowsOff"] = "Tạm hoãn vì bật Cờ chớp 1' và tắt Mũi tên nước đi",

            // Advanced Engine Tuning, Arrow Theme/Opacity & Backend Port
            ["EngineSkillAdvancedLabel"] = "Tinh chỉnh sức mạnh (UCI_Elo & Skill Level)",
            ["EngineLimitStrengthToggle"] = "Giới hạn sức mạnh (UCI_LimitStrength)",
            ["EngineUciEloLabel"] = "Mức Elo mục tiêu (UCI_Elo)",
            ["EngineSkillLevelLabel"] = "Cấp độ kỹ năng (Skill Level)",
            ["EngineArrowAppearanceLabel"] = "Giao diện mũi tên trên bàn cờ",
            ["EngineArrowThemeLabel"] = "Bảng màu mũi tên",
            ["ArrowThemeClassic"] = "Cổ điển",
            ["ArrowThemeHighContrast"] = "Tương phản cao",
            ["ArrowThemeColorblind"] = "Mù màu",
            ["EngineArrowOpacityLabel"] = "Độ đậm mũi tên",
            ["AdvancedBackendPortLabel"] = "Cổng kết nối Backend (Port)",
            ["AdvancedBackendPortHint"] = "1024 – 65535 (mặc định 5000). Áp dụng sẽ kết nối lại API và SignalR.",
            ["BtnApplyBackendPort"] = "Kết nối lại",
            ["BackendPortAppliedNotice"] = "Đã chuyển kết nối sang cổng mới.",
            ["BackendPortInvalidNotice"] = "Cổng hợp lệ phải từ 1024 đến 65535."
        });

    private static readonly IReadOnlyDictionary<string, string> EnStrings = new ReadOnlyDictionary<string, string>(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AppTitle"] = "kazak — Chess Assistant",
            ["AppSubtitle"] = "Real-time Stockfish Analysis",
            ["MiniWindowTitle"] = "kazak — Compact Hint",
            ["MiniWindowButton"] = "Mini Hint",
            ["MiniWindowTooltip"] = "Toggle always-on-top compact hint window",
            ["ThemeLight"] = "Light",
            ["ThemeDark"] = "Dark",
            ["ThemeTooltip"] = "Switch Light / Dark theme",
            ["LanguageTooltip"] = "Switch Vietnamese / English",

            ["HeaderStatusReady"] = "Ready",
            ["HeaderStatusStarting"] = "Starting...",
            ["HeaderStatusWaitingExtension"] = "No Extension",
            ["HeaderStatusOffline"] = "Offline",
            ["HeaderStatusError"] = "Needs attention",
            ["HeaderStatusTooltip"] = "Click to expand or collapse Advanced details",
            ["StatusServiceLabel"] = "Analysis Service",
            ["BtnStartService"] = "Start Analysis",
            ["ConnectionIssueTitle"] = "Connection Needs Attention",
            ["ConnectionIssueStartingDesc"] = "Starting the local analysis service, please wait a moment...",
            ["ConnectionIssueOfflineDesc"] = "The local analysis service is stopped. Start it to resume evaluation.",
            ["ConnectionIssueEngineDesc"] = "Stockfish is not ready yet. Restart the service or inspect Advanced settings.",
            ["ConnectionIssueExtensionDesc"] = "No active Chrome Extension tab detected. Open Chess.com or Lichess to connect.",

            ["SectionAdvanced"] = "Advanced",
            ["AdvancedSubtitle"] = "Engine tuning, diagnostics & debug logs",
            ["AdvancedTelemetryLabel"] = "Technical Diagnostics",
            ["AdvancedServerLabel"] = "Local endpoint",
            ["AdvancedDepthLabel"] = "Current depth",
            ["AdvancedLinesLabel"] = "Lines",
            ["AdvancedMultiPvLabel"] = "Analysis lines (MultiPV)",
            ["AdvancedMultiPvHint"] = "Parallel lines Stockfish evaluates (1 – 5)",
            ["AdvancedBackendSection"] = "Backend Controls",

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

            ["SectionEval"] = "Evaluation & Top 3 Moves",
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

            ["SectionSettings"] = "Display & Hints",
            ["ToggleShowArrows"] = "Show Move Arrows",
            ["ToggleShowArrowsDesc"] = "Draw suggested move arrows on the board in Chrome Extension",
            ["ToggleBestMoveOnly"] = "Best Move Only",
            ["ToggleBestMoveOnlyDesc"] = "Draw only the top move arrow instead of multiple suggestions",
            ["ToggleCompactHint"] = "Compact Hint Mode",
            ["ToggleCompactHintDesc"] = "Show text (e.g. e2 → e4) instead of arrows; corner box & floating mini window",
            ["ToggleBrilliantMode"] = "Brilliant Search Mode",
            ["ToggleBrilliantModeDesc"] = "Deeper tactical search & purple highlight for sharp sacrifices",
            ["ToggleDebugLog"] = "Debug Log Panel",
            ["ToggleDebugLogDesc"] = "Show live captured stdout/stderr output from the backend",

            ["SectionDebugLog"] = "Backend Debug Log",
            ["BtnClearLog"] = "Clear",
            ["LogEmpty"] = "No backend log output captured yet.",
            ["SettingsSyncOffline"] = "Analysis service offline — changes will sync once connected.",
            ["SettingsSyncError"] = "Could not save settings to the analysis service.",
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
            ["ProvisionVerifying"] = "Verifying Stockfish 17...",
            ["ProvisionFallback"] = "Trying compatible build (non-AVX2)...",
            ["ProvisionFailed"] = "Could not download Stockfish 17 automatically.",
            ["BtnRetryProvision"] = "Retry",

            ["ExtensionOnboardingHint"] = "Extension not connected? Open the folder and load it at chrome://extensions/ (Developer mode → Load unpacked).",
            ["BtnOpenExtensionFolder"] = "Open Extension Folder",
            ["BtnCopyExtensionsUrl"] = "Copy chrome://extensions/",
            ["ExtensionUrlCopiedNotice"] = "Copied chrome://extensions/ — paste it into Chrome's address bar.",
            ["ExtensionFolderMissingNotice"] = "Could not find the chrome-extension folder.",

            ["BtnResetToUpdate"] = "Reset to update",
            ["BtnResetToUpdateChecking"] = "Checking...",
            ["BtnResetToUpdateDownloading"] = "Downloading...",
            ["BtnResetToUpdateInstalling"] = "Updating...",
            ["ResetToUpdateTooltip"] = "Check & install the latest kazak release in-place (preserves settings and Stockfish 17)",
            ["UpdateStatusChecking"] = "Checking for updates...",
            ["UpdateStatusUpToDate"] = "Up to date",
            ["UpdateStatusAvailable"] = "Update ready",
            ["UpdateStatusDownloading"] = "Downloading installer...",
            ["UpdateStatusLaunching"] = "Updating & restarting...",
            ["UpdateStatusOpenedRelease"] = "Opened release download page",
            ["UpdateStatusError"] = "Update check failed",
            ["UpdateStatusNoInstaller"] = "Windows installer not found",
            ["TopLinesHeader"] = "Top 3 Candidate Lines",
            ["HeroEvalBalanced"] = "Equal",
            ["HeroEvalWhiteEdge"] = "White edge",
            ["HeroEvalBlackEdge"] = "Black edge",
            ["FenCopiedFeedback"] = "Copied",

            // v2.0.0 3-Tab App Shell & Workspace Slots
            ["TabLive"] = "Live",
            ["TabReviewBoard"] = "Board & Review",
            ["TabSavedGames"] = "Saved Games",
            ["TabLiveTooltip"] = "Real-time analysis while playing (Ctrl+1)",
            ["TabReviewBoardTooltip"] = "Virtual board, move-by-move review & sandbox (Ctrl+2)",
            ["TabSavedGamesTooltip"] = "Saved games archive & PGN import/export (Ctrl+3)",
            ["ReviewBoardPlaceholderTitle"] = "Virtual Board & Deep Review",
            ["ReviewBoardPlaceholderDesc"] = "Pick a game from Saved Games or finish your current game to step through moves, retry mistakes, and explore what-if lines.",
            ["ReviewBoardPlaceholderAction"] = "Open Saved Games",
            ["SavedGamesPlaceholderTitle"] = "Local Game Archive",
            ["SavedGamesPlaceholderDesc"] = "Your Chess.com and Lichess games are archived locally so you can review accuracy and import or export PGN anytime.",
            ["SavedGamesPlaceholderAction"] = "Back to Live",

            // v2.0.0 Live Controls: Bullet Mode, Threat Arrow, Skill Profiles, Chrome Launcher
            ["LiveRealtimeTooltip"] = "Instant real-time sync active",
            ["LivePollingTooltip"] = "Periodic sync active",
            ["ToggleBulletMode"] = "1-Min Bullet",
            ["ToggleBulletModeDesc"] = "Ultra-fast response for 1-minute games; pauses brilliant search & threat arrow",
            ["BulletModeActiveBadge"] = "Turbo",
            ["BtnLaunchKazakBrowser"] = "Launch Chrome with kazak",
            ["BtnLaunchKazakBrowserLaunching"] = "Launching browser...",
            ["LaunchKazakBrowserTooltip"] = "Open an isolated browser profile with the kazak extension preloaded without touching your personal profile",
            ["BrowserLaunchSuccessNotice"] = "Launched browser with kazak extension preloaded.",
            ["BrowserLaunchFailedNotice"] = "Could not launch browser automatically.",
            ["ExtensionOutdatedBadge"] = "Outdated Extension",
            ["ExtensionOutdatedNotice"] = "Your browser extension version is older than the app. Reload it or use Launch Chrome with kazak.",

            ["SectionSkillProfile"] = "Playing Strength",
            ["SkillProfileSubtitle"] = "Tune suggestion strength to match your target level",
            ["SkillProfileBeginner"] = "Beginner",
            ["SkillProfileBeginnerElo"] = "~1350",
            ["SkillProfileClub"] = "Club",
            ["SkillProfileClubElo"] = "~1800",
            ["SkillProfileMaster"] = "Master",
            ["SkillProfileMasterElo"] = "~2200",
            ["SkillProfileGm"] = "Grandmaster",
            ["SkillProfileGmElo"] = "~2600",
            ["SkillProfileMax"] = "Maximum",
            ["SkillProfileMaxElo"] = "Full",
            ["SkillProfileCustom"] = "Custom",

            ["ToggleShowThreatArrow"] = "Opponent Threat Arrow",
            ["ToggleShowThreatArrowDesc"] = "Highlight the opponent's most dangerous immediate threat",
            ["ThreatMoveBadgeLabel"] = "Threat",

            // Non-destructive parent-child suspension hints
            ["PolicySuspendedBulletMode"] = "Paused while 1-Min Bullet is active",
            ["PolicySuspendedArrowsOff"] = "Paused while Move Arrows are off",
            ["PolicySuspendedRetryMistake"] = "Hidden during Retry Mistake mode",
            ["PolicySuspendedSkillProfile"] = "Controlled by strength tier — select Custom to fine-tune",
            ["PolicySuspendedBulletAndArrowsOff"] = "Paused by 1-Min Bullet & Move Arrows off",

            // Advanced Engine Tuning, Arrow Theme/Opacity & Backend Port
            ["EngineSkillAdvancedLabel"] = "Strength Tuning (UCI_Elo & Skill Level)",
            ["EngineLimitStrengthToggle"] = "Limit Strength (UCI_LimitStrength)",
            ["EngineUciEloLabel"] = "Target Elo (UCI_Elo)",
            ["EngineSkillLevelLabel"] = "Skill Level (0 – 20)",
            ["EngineArrowAppearanceLabel"] = "Board Arrow Appearance",
            ["EngineArrowThemeLabel"] = "Arrow Palette",
            ["ArrowThemeClassic"] = "Classic",
            ["ArrowThemeHighContrast"] = "High Contrast",
            ["ArrowThemeColorblind"] = "Colorblind-Safe",
            ["EngineArrowOpacityLabel"] = "Arrow Opacity",
            ["AdvancedBackendPortLabel"] = "Backend Port",
            ["AdvancedBackendPortHint"] = "1024 – 65535 (default 5000). Applying reconnects API and SignalR.",
            ["BtnApplyBackendPort"] = "Reconnect",
            ["BackendPortAppliedNotice"] = "Switched connection to the new port.",
            ["BackendPortInvalidNotice"] = "Port must be between 1024 and 65535."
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
