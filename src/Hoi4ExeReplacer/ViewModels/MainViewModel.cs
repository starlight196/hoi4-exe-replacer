using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Hoi4ExeReplacer.Controls;
using Hoi4ExeReplacer.Core;
using Hoi4ExeReplacer.Infrastructure;
using Hoi4ExeReplacer.Services;

namespace Hoi4ExeReplacer.ViewModels;

/// <summary>
/// 侧边栏导航页面。
/// </summary>
public enum AppPage
{
    Status,
    Files,
    Logs,
    About,
}

/// <summary>
/// 主界面视图模型：负责游戏目录定位、文件信息展示、替换/还原流程编排、页面导航、主题切换与日志。
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    public const string AppVersion = "0.1.0";
    public const string RepoUrl = "https://github.com/starlight196/hoi4-exe-replacer";

    private const int MaxLogEntries = 300;

    private readonly GameInspector _inspector = new();
    private readonly ExeReplacer _replacer = new();
    private readonly SettingsStore _settings;
    private readonly IFolderPicker _folderPicker;
    private readonly IConfirmService _confirmService;
    private readonly IReplacementSource _source;

    private string? _gameDirectory;
    private GameSnapshot? _snapshot;
    private bool _isBusy;
    private bool _isDetecting;
    private bool _isProgressVisible;
    private double _progressValue;
    private string _stageText = string.Empty;
    private ReplacementPackage? _package;
    private bool _isSourceResolving;
    private ReplaceStage? _lastStage;
    private AppPage _activePage = AppPage.Status;

    public MainViewModel(
        IReplacementSource source,
        SettingsStore settings,
        IFolderPicker folderPicker,
        IConfirmService confirmService)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));
        _confirmService = confirmService ?? throw new ArgumentNullException(nameof(confirmService));

        DetectCommand = new AsyncRelayCommand(DetectAsync, () => !IsBusy);
        BrowseCommand = new AsyncRelayCommand(BrowseAsync, () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenGameFolder, () => HasGame);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy && HasGame);
        ReplaceCommand = new AsyncRelayCommand(ReplaceAsync, () => CanReplace);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync, () => CanRestore);
        ClearLogsCommand = new RelayCommand(ClearLogs, () => Logs.Count > 0);
        CopyHashCommand = new RelayCommand(CopyHash, () => !string.IsNullOrEmpty(_snapshot?.ExeSha256));
        OpenRepoCommand = new RelayCommand(OpenRepository);
        NavigateCommand = new RelayCommand<string>(Navigate);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        SetThemeCommand = new RelayCommand<string>(SetThemeByKey);
        RefreshSourceCommand = new AsyncRelayCommand(RefreshSourceAsync, () => !IsBusy && _source.IsConfigured && !_isSourceResolving);
        OpenReleaseCommand = new RelayCommand(OpenReleasePage, () => HasReleaseUrl);
    }

    /// <summary>新增日志时触发（供视图滚动到底部）。</summary>
    public event EventHandler? LogAdded;

    // ================= 命令 =================

    public AsyncRelayCommand DetectCommand { get; }
    public AsyncRelayCommand BrowseCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand ReplaceCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public RelayCommand ClearLogsCommand { get; }
    public RelayCommand CopyHashCommand { get; }
    public RelayCommand OpenRepoCommand { get; }
    public RelayCommand<string> NavigateCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand<string> SetThemeCommand { get; }
    public AsyncRelayCommand RefreshSourceCommand { get; }
    public RelayCommand OpenReleaseCommand { get; }

    // ================= 页面导航 =================

    public AppPage ActivePage
    {
        get => _activePage;
        private set
        {
            if (SetProperty(ref _activePage, value))
            {
                OnPropertyChanged(nameof(IsStatusPage));
                OnPropertyChanged(nameof(IsFilesPage));
                OnPropertyChanged(nameof(IsLogsPage));
                OnPropertyChanged(nameof(IsAboutPage));
            }
        }
    }

    public bool IsStatusPage => _activePage == AppPage.Status;
    public bool IsFilesPage => _activePage == AppPage.Files;
    public bool IsLogsPage => _activePage == AppPage.Logs;
    public bool IsAboutPage => _activePage == AppPage.About;

    // ================= 主题 =================

    public bool IsDarkTheme => ThemeManager.CurrentTheme == AppTheme.Dark;

    public bool IsLightTheme => !IsDarkTheme;

    public string ThemeToggleTooltip => IsDarkTheme ? "切换为浅色主题" : "切换为深色主题";

    /// <summary>主题切换按钮显示的目标主题名称。</summary>
    public string ThemeToggleText => IsDarkTheme ? "浅色" : "深色";

    // ================= 日志 =================

    public ObservableCollection<LogEntry> Logs { get; } = new();

    /// <summary>仪表盘「最近日志」卡片显示的最新几条日志（按时间正序）。</summary>
    public ObservableCollection<LogEntry> RecentLogs { get; } = new();

    public bool HasLogs => Logs.Count > 0;

    // ================= 游戏目录 =================

    public string? GameDirectory
    {
        get => _gameDirectory;
        private set
        {
            if (SetProperty(ref _gameDirectory, value))
            {
                RaiseAllPropertiesChanged();
                RaiseCommandStates();
            }
        }
    }

    public bool HasGame => !string.IsNullOrEmpty(_gameDirectory);

    public string GameDirectoryText => HasGame ? _gameDirectory! : "尚未选择游戏目录";

    public string LocatePillText
    {
        get
        {
            if (_isDetecting)
            {
                return "检测中…";
            }

            return HasGame ? "已定位" : "未定位";
        }
    }

    public PillKind LocatePillKind
    {
        get
        {
            if (_isDetecting)
            {
                return PillKind.Info;
            }

            return HasGame ? PillKind.Success : PillKind.Neutral;
        }
    }

    // ================= 替换源 =================

    public string SourcePillText => _source.IsConfigured ? "已配置" : "待接入";

    public PillKind SourcePillKind => _source.IsConfigured ? PillKind.Success : PillKind.Warning;

    public string SourceStatusTitle => _source.IsConfigured ? _source.DisplayName : "替换源尚未配置";

    public string SourceStatusDetail
    {
        get
        {
            if (!_source.IsConfigured)
            {
                return "替换文件来源接入后将在此显示名称、版本与 SHA-256 校验信息。\n当前版本仅保留扩展接口，暂不执行任何替换。";
            }

            if (_package is null)
            {
                return _isSourceResolving ? "正在解析替换源…" : _source.Description;
            }

            return _source.Description;
        }
    }

    public bool HasSourcePackage => _package is not null;

    public string SourceVersionText => string.IsNullOrWhiteSpace(_package?.Version) ? "—" : _package!.Version!;

    public string SourceSizeText => _package is { Size: > 0 } p ? FormatSize(p.Size) : "—";

    public string SourceSha256Full => _package?.Sha256 ?? string.Empty;

    public string SourceSha256Short
    {
        get
        {
            string? hash = _package?.Sha256;
            if (string.IsNullOrEmpty(hash))
            {
                return "—";
            }

            return hash.Length <= 20 ? hash : $"{hash[..12]}…{hash[^6..]}";
        }
    }

    public string SourceReleaseUrl => _package?.ReleaseUrl ?? string.Empty;

    public bool HasReleaseUrl => !string.IsNullOrEmpty(_package?.ReleaseUrl);

    public string SourceNotes => _package?.Notes ?? string.Empty;

    // ================= 替换流程步骤 =================

    public bool StepLocateDone => HasGame && HasExe;

    public bool StepSourceDone => _source.IsConfigured && _package is not null;

    public bool StepReplaceDone => _snapshot?.State == GameState.Replaced;

    public string StepLocateText => !HasGame
        ? "等待定位游戏目录"
        : (HasExe ? "已定位 hoi4.exe" : "目录中缺少 hoi4.exe");

    public string StepSourceText
    {
        get
        {
            if (!_source.IsConfigured)
            {
                return "替换源尚未配置";
            }

            if (_package is not null)
            {
                return _package.DisplayName;
            }

            return _isSourceResolving ? "正在获取最新 Release…" : "等待解析替换源";
        }
    }

    public string StepReplaceText => _snapshot?.State switch
    {
        GameState.Replaced => "已替换，可随时还原",
        GameState.Original => CanReplace ? "环境就绪，可以开始替换" : "等待前两步就绪",
        GameState.Missing => "等待找到 hoi4.exe",
        _ => "等待前两步就绪",
    };

    // ================= 文件信息 =================

    public bool IsGameRunning => _snapshot?.IsGameRunning == true;

    public bool HasExe => _snapshot is { ExeExists: true };

    public string GameStateText => _snapshot?.State switch
    {
        GameState.Replaced => "已替换",
        GameState.Original => "原版",
        GameState.Missing => "缺少 hoi4.exe",
        _ => "未检测",
    };

    public PillKind GameStateKind => _snapshot?.State switch
    {
        GameState.Replaced => PillKind.Accent,
        GameState.Original => PillKind.Success,
        GameState.Missing => PillKind.Danger,
        _ => PillKind.Neutral,
    };

    public string CurrentFileSummary => _snapshot?.State switch
    {
        GameState.Replaced => "已替换版本（可还原）",
        GameState.Original => "原版 hoi4.exe",
        GameState.Missing => "未找到 hoi4.exe",
        _ => "—",
    };

    public string BackupSummary => _snapshot?.BackupExists == true
        ? $"hoi4.exe.bak · {FormatSize(_snapshot.BackupSize)}"
        : "未创建";

    public string ExeSizeText => _snapshot is { ExeExists: true }
        ? $"{FormatSize(_snapshot.ExeSize)}（{_snapshot.ExeSize:N0} 字节）"
        : "—";

    public string ExeVersionText
    {
        get
        {
            if (_snapshot is not { ExeExists: true })
            {
                return "—";
            }

            return string.IsNullOrWhiteSpace(_snapshot.ExeVersion) ? "无版本信息" : _snapshot.ExeVersion;
        }
    }

    public string ExeModifiedText => _snapshot?.ExeLastWriteTime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—";

    public string ExeSha256Full => _snapshot?.ExeSha256 ?? string.Empty;

    public string ExeSha256Short
    {
        get
        {
            string? hash = _snapshot?.ExeSha256;
            if (string.IsNullOrEmpty(hash))
            {
                return "—";
            }

            return hash.Length <= 20 ? hash : $"{hash[..16]}…{hash[^4..]}";
        }
    }

    public string BackupDetailText => _snapshot?.BackupExists == true
        ? $"hoi4.exe.bak · {FormatSize(_snapshot.BackupSize)}"
        : "未创建";

    public bool HasBackup => _snapshot?.BackupExists == true;

    // ================= 仪表盘 / 文件页展示文案 =================

    public string ExeVersionChip
    {
        get
        {
            if (_snapshot is { ExeExists: true } && !string.IsNullOrWhiteSpace(_snapshot.ExeVersion))
            {
                return $"v{_snapshot.ExeVersion}";
            }

            return "hoi4.exe";
        }
    }

    public string HeroSubtitle
    {
        get
        {
            if (!HasGame)
            {
                return "尚未定位游戏目录，点击右侧「自动检测」或手动选择目录。";
            }

            if (_snapshot is null)
            {
                return "正在读取游戏文件信息…";
            }

            if (!_snapshot.ExeExists)
            {
                return "已选择目录，但其中没有找到 hoi4.exe。";
            }

            string version = string.IsNullOrWhiteSpace(_snapshot.ExeVersion) ? "未知" : _snapshot.ExeVersion;
            string modified = _snapshot.ExeLastWriteTime?.ToString("yyyy-MM-dd HH:mm") ?? "—";
            return $"hoi4.exe · {FormatSize(_snapshot.ExeSize)} · 版本 {version} · 修改于 {modified}";
        }
    }

    public string CurrentFileMeta => _snapshot switch
    {
        { ExeExists: true } s => $"hoi4.exe · {FormatSize(s.ExeSize)}",
        { ExeExists: false } => "目录中缺少 hoi4.exe",
        _ => "等待定位游戏目录",
    };

    public string BackupValueText => _snapshot?.BackupExists == true ? FormatSize(_snapshot.BackupSize) : "未创建";

    public string BackupCardSub => _snapshot?.BackupExists == true ? "hoi4.exe.bak · 原始版本" : "首次替换时自动创建";

    public string BackupPillText => HasBackup ? "已创建" : "未创建";

    public PillKind BackupPillKind => HasBackup ? PillKind.Success : PillKind.Neutral;

    public string BackupEmptyText => !HasGame
        ? "尚未定位游戏目录。定位后此处会显示原始备份的详细信息。"
        : "尚未创建备份。首次执行替换时，工具会自动将原始 hoi4.exe 备份为 hoi4.exe.bak，且后续替换不会覆盖它。";

    public string BackupSizeText => _snapshot?.BackupExists == true
        ? $"{FormatSize(_snapshot.BackupSize)}（{_snapshot.BackupSize:N0} 字节）"
        : "—";

    public string BackupModifiedText => _snapshot is { BackupExists: true, BackupLastWriteTime: DateTime time }
        ? time.ToString("yyyy-MM-dd HH:mm:ss")
        : "—";

    public string BackupSha256Full => _snapshot?.BackupExists == true
        ? _snapshot.BackupSha256 ?? "—"
        : "—";

    public string SourceValueText
    {
        get
        {
            if (!_source.IsConfigured)
            {
                return "待接入";
            }

            if (_package is not null)
            {
                return _package.DisplayName;
            }

            return _isSourceResolving ? "解析中…" : "不可用";
        }
    }

    public string SourceCardSub
    {
        get
        {
            if (!_source.IsConfigured)
            {
                return "扩展接口已预留";
            }

            if (_package is null)
            {
                return _isSourceResolving ? "正在解析替换源…" : "未返回可用文件";
            }

            string version = string.IsNullOrWhiteSpace(_package.Version) ? "未知版本" : _package.Version;
            string size = _package.Size > 0 ? FormatSize(_package.Size) : "大小未知";
            return $"版本 {version} · {size}";
        }
    }

    // ================= 执行状态 =================

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseAllPropertiesChanged();
                RaiseCommandStates();
            }
        }
    }

    public bool IsProgressVisible
    {
        get => _isProgressVisible;
        private set => SetProperty(ref _isProgressVisible, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set
        {
            if (SetProperty(ref _progressValue, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    public string ProgressText => $"{_progressValue:0}%";

    public string StageText
    {
        get => _stageText;
        private set => SetProperty(ref _stageText, value);
    }

    public bool CanReplace => !_isBusy
        && HasGame
        && _snapshot is { ExeExists: true, IsGameRunning: false }
        && _source.IsConfigured
        && _package is not null;

    public bool CanRestore => !_isBusy
        && HasGame
        && _snapshot is { BackupExists: true, IsGameRunning: false };

    public string ReplaceHint
    {
        get
        {
            if (_isBusy)
            {
                return "正在执行操作，请稍候…";
            }

            if (!HasGame)
            {
                return "请先定位游戏目录。";
            }

            if (_snapshot is null)
            {
                return "正在读取游戏目录信息…";
            }

            if (!_snapshot.ExeExists)
            {
                return "所选目录中缺少 hoi4.exe，无法执行替换。";
            }

            if (_snapshot.IsGameRunning)
            {
                return "检测到 hoi4.exe 正在运行，请先完全退出游戏。";
            }

            if (!_source.IsConfigured)
            {
                return "替换源尚未接入，接入后即可执行替换。";
            }

            if (_package is null)
            {
                return _isSourceResolving ? "正在解析替换源…" : "替换源暂未返回可用的替换文件。";
            }

            return $"环境就绪：将把 hoi4.exe 替换为「{_package.DisplayName}」。";
        }
    }

    // ================= 初始化与目录定位 =================

    /// <summary>
    /// 窗口显示后调用：输出欢迎日志、载入上次目录或自动检测。
    /// </summary>
    public async Task InitializeAsync()
    {
        AddLog(LogLevel.Info, $"HOI4 Exe Replacer v{AppVersion} 已启动。");

        if (_source.IsConfigured)
        {
            AddLog(LogLevel.Info, $"已加载替换源：{_source.DisplayName}（{_source.Description}）");
            await ResolveSourceAsync();
        }
        else
        {
            AddLog(LogLevel.Warn, "替换源尚未配置：可以定位并检测游戏目录，但暂时无法执行替换。");
        }

        string? saved = _settings.LoadLastGameDirectory();
        if (!string.IsNullOrWhiteSpace(saved))
        {
            GameDirectoryValidation validation = GameDirectoryValidator.Validate(saved);
            if (validation.IsValid && validation.GameDirectory is not null)
            {
                await LoadDirectoryAsync(validation.GameDirectory, "已载入上次使用的游戏目录。");
                return;
            }

            AddLog(LogLevel.Warn, "上次使用的游戏目录已失效，重新自动检测。");
        }

        await DetectAsync();
    }

    private async Task RefreshSourceAsync()
    {
        if (IsBusy || !_source.IsConfigured)
        {
            return;
        }

        AddLog(LogLevel.Info, "正在检查最新 Release…");
        await ResolveSourceAsync();
    }

    private async Task ResolveSourceAsync()
    {
        _isSourceResolving = true;
        RaiseAllPropertiesChanged();
        try
        {
            ReplacementPackage? package = await _source.ResolveAsync();
            _package = package;
            if (package is null)
            {
                AddLog(LogLevel.Warn, "替换源未返回可用的替换文件。");
            }
            else
            {
                string version = string.IsNullOrWhiteSpace(package.Version) ? "未知" : package.Version;
                string size = package.Size > 0 ? FormatSize(package.Size) : "大小未知";
                AddLog(LogLevel.Success, $"替换源已就绪：{package.DisplayName} · 版本 {version} · {size}");
            }
        }
        catch (Exception ex)
        {
            _package = null;
            AddLog(LogLevel.Error, $"替换源解析失败：{ex.Message}");
        }
        finally
        {
            _isSourceResolving = false;
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        }
    }

    private async Task DetectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _isDetecting = true;
        RaiseAllPropertiesChanged();
        RaiseCommandStates();
        AddLog(LogLevel.Info, "正在检测 Steam 游戏库…");
        try
        {
            IReadOnlyList<string> found = await Task.Run(GameLocator.DetectInstallations);
            if (found.Count == 0)
            {
                AddLog(LogLevel.Warn, "未自动找到游戏目录，请点击「选择目录…」手动指定。");
                return;
            }

            if (found.Count > 1)
            {
                AddLog(LogLevel.Info, $"发现 {found.Count} 个游戏目录，已选择第一个：{found[0]}");
            }
            else
            {
                AddLog(LogLevel.Success, $"已定位游戏目录：{found[0]}");
            }

            _isDetecting = false;
            await LoadDirectoryCoreAsync(found[0], null);
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"自动检测失败：{ex.Message}");
        }
        finally
        {
            _isDetecting = false;
            IsBusy = false;
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        }
    }

    private async Task BrowseAsync()
    {
        if (IsBusy)
        {
            return;
        }

        string? selected = _folderPicker.PickFolder(HasGame ? _gameDirectory : null, "选择《Hearts of Iron IV》游戏目录");
        if (selected is null)
        {
            return;
        }

        GameDirectoryValidation validation = GameDirectoryValidator.Validate(selected);
        if (!validation.IsValid || validation.GameDirectory is null)
        {
            AddLog(LogLevel.Error, validation.ErrorMessage ?? "所选目录无效。");
            return;
        }

        AddLog(LogLevel.Info, $"已选择目录：{validation.GameDirectory}");
        IsBusy = true;
        try
        {
            await LoadDirectoryCoreAsync(validation.GameDirectory, null);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAsync()
    {
        if (IsBusy || _gameDirectory is null)
        {
            return;
        }

        IsBusy = true;
        AddLog(LogLevel.Info, "正在刷新文件状态…");
        try
        {
            await LoadDirectoryCoreAsync(_gameDirectory, null, saveSettings: false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDirectoryAsync(string directory, string? logMessage)
    {
        IsBusy = true;
        try
        {
            await LoadDirectoryCoreAsync(directory, logMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDirectoryCoreAsync(string directory, string? logMessage, bool saveSettings = true)
    {
        if (logMessage is not null)
        {
            AddLog(LogLevel.Info, logMessage);
        }

        GameDirectory = directory;
        SetSnapshot(null);
        AddLog(LogLevel.Info, $"正在读取 {GameConstants.ExeName} 信息…");
        try
        {
            string target = directory;
            GameSnapshot snapshot = await Task.Run(() => _inspector.InspectAsync(target));
            SetSnapshot(snapshot);
            if (saveSettings)
            {
                _settings.SaveLastGameDirectory(directory);
            }

            LogSnapshot(snapshot);
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"读取游戏目录失败：{ex.Message}");
        }
    }

    private void LogSnapshot(GameSnapshot snapshot)
    {
        if (!snapshot.ExeExists)
        {
            AddLog(LogLevel.Warn, $"目录中没有找到 {GameConstants.ExeName}，请确认选择的是游戏根目录。");
        }
        else
        {
            string version = string.IsNullOrWhiteSpace(snapshot.ExeVersion) ? "未知" : snapshot.ExeVersion;
            AddLog(LogLevel.Success, $"文件信息：{FormatSize(snapshot.ExeSize)} · 版本 {version} · SHA-256 {Shorten(snapshot.ExeSha256, 12)}");
        }

        if (snapshot.BackupExists)
        {
            AddLog(
                LogLevel.Info,
                snapshot.State == GameState.Replaced
                    ? $"检测到已替换状态：当前 hoi4.exe 与原始备份（{FormatSize(snapshot.BackupSize)}）不一致，可随时还原。"
                    : $"存在原始备份 hoi4.exe.bak（{FormatSize(snapshot.BackupSize)}），当前文件与备份一致。");
        }

        if (snapshot.IsGameRunning)
        {
            AddLog(LogLevel.Warn, "检测到 hoi4.exe 正在运行，替换或还原前请先完全退出游戏。");
        }
    }

    private void SetSnapshot(GameSnapshot? snapshot)
    {
        _snapshot = snapshot;
        RaiseAllPropertiesChanged();
        RaiseCommandStates();
    }

    // ================= 替换与还原 =================

    private async Task ReplaceAsync()
    {
        if (!CanReplace || _gameDirectory is null || _package is null)
        {
            return;
        }

        string target = _gameDirectory;
        ReplacementPackage package = _package;
        string name = string.IsNullOrWhiteSpace(package.Version)
            || package.DisplayName.Contains(package.Version, StringComparison.OrdinalIgnoreCase)
            ? package.DisplayName
            : $"{package.DisplayName}（{package.Version}）";

        bool confirmed = _confirmService.Confirm(new ConfirmRequest(
            "确认替换 hoi4.exe？",
            $"将备份原始 hoi4.exe 为 hoi4.exe.bak，并替换为：\n{name}\n\n请确保游戏已完全退出；替换后可随时在本工具中还原原版。",
            "确认替换"));
        if (!confirmed)
        {
            AddLog(LogLevel.Info, "已取消替换。");
            return;
        }

        AddLog(LogLevel.Info, "开始执行替换…");
        bool success = await RunOperationAsync(
            "替换",
            progress => _replacer.ReplaceAsync(target, package, progress),
            result =>
            {
                AddLog(LogLevel.Success, $"替换完成，用时 {result.Elapsed.TotalSeconds:0.0} 秒：hoi4.exe 已更新（{FormatSize(result.Size)}，SHA-256 {Shorten(result.Sha256, 12)}）。");
                if (result.BackupCreated)
                {
                    AddLog(LogLevel.Info, "原始文件已备份为 hoi4.exe.bak。");
                }
            });

        if (!success)
        {
            AddLog(LogLevel.Warn, "替换未完成，游戏目录未被修改或已保持原状。");
        }
    }

    private async Task RestoreAsync()
    {
        if (!CanRestore || _gameDirectory is null)
        {
            return;
        }

        string target = _gameDirectory;
        bool confirmed = _confirmService.Confirm(new ConfirmRequest(
            "确认还原原版 hoi4.exe？",
            "将使用原始备份 hoi4.exe.bak 覆盖当前的 hoi4.exe，\n并在还原成功后删除备份文件。\n\n还原前请确保游戏已完全退出。",
            "还原原版"));
        if (!confirmed)
        {
            AddLog(LogLevel.Info, "已取消还原。");
            return;
        }

        AddLog(LogLevel.Info, "开始还原原始文件…");
        bool success = await RunOperationAsync(
            "还原",
            progress => _replacer.RestoreAsync(target, progress),
            result =>
            {
                AddLog(LogLevel.Success, $"还原完成，用时 {result.Elapsed.TotalSeconds:0.0} 秒：hoi4.exe 已恢复为原始版本（{FormatSize(result.Size)}）。");
                if (result.BackupRemoved)
                {
                    AddLog(LogLevel.Info, "已删除备份文件 hoi4.exe.bak。");
                }
                else
                {
                    AddLog(LogLevel.Warn, "备份文件未能删除，请手动检查游戏目录。");
                }
            });

        if (!success)
        {
            AddLog(LogLevel.Warn, "还原未完成，备份文件仍然保留，可稍后重试。");
        }
    }

    private async Task<bool> RunOperationAsync<TResult>(
        string actionName,
        Func<IProgress<ReplaceProgress>, Task<TResult>> operation,
        Action<TResult> onSuccess)
    {
        IsBusy = true;
        IsProgressVisible = true;
        ProgressValue = 0;
        StageText = "准备中…";
        _lastStage = null;

        var progress = new Progress<ReplaceProgress>(report =>
        {
            ProgressValue = report.Percent;
            StageText = report.Message;
            if (_lastStage != report.Stage)
            {
                _lastStage = report.Stage;
                AddLog(
                    report.Stage == ReplaceStage.Completed ? LogLevel.Success : LogLevel.Info,
                    report.Message);
            }
        });

        bool success = false;
        try
        {
            TResult result = await operation(progress);
            onSuccess(result);
            success = true;
        }
        catch (ReplacerException ex)
        {
            StageText = "操作未完成";
            AddLog(LogLevel.Error, ex.Message);
        }
        catch (Exception ex)
        {
            StageText = "操作未完成";
            AddLog(LogLevel.Error, $"{actionName}失败：{ex.Message}");
        }
        finally
        {
            if (_gameDirectory is not null)
            {
                try
                {
                    string target = _gameDirectory;
                    GameSnapshot snapshot = await Task.Run(() => _inspector.InspectAsync(target));
                    SetSnapshot(snapshot);
                    LogSnapshot(snapshot);
                }
                catch (Exception ex)
                {
                    AddLog(LogLevel.Warn, $"刷新文件状态失败：{ex.Message}");
                }
            }

            if (success)
            {
                // 让完成状态在界面上短暂停留
                await Task.Delay(650);
            }

            IsProgressVisible = false;
            IsBusy = false;
        }

        return success;
    }

    // ================= 其他操作 =================

    private void OpenGameFolder()
    {
        if (_gameDirectory is null)
        {
            return;
        }

        try
        {
            if (!Directory.Exists(_gameDirectory))
            {
                AddLog(LogLevel.Error, "游戏目录不存在，无法打开。");
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_gameDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"打开文件夹失败：{ex.Message}");
        }
    }

    private void CopyHash()
    {
        string? hash = _snapshot?.ExeSha256;
        if (string.IsNullOrEmpty(hash))
        {
            return;
        }

        try
        {
            Clipboard.SetText(hash);
            AddLog(LogLevel.Info, "已复制 SHA-256 到剪贴板。");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Warn, $"复制失败：{ex.Message}");
        }
    }

    private void OpenRepository()
    {
        OpenUrl(RepoUrl, "无法打开浏览器");
    }

    private void OpenReleasePage()
    {
        string? url = _package?.ReleaseUrl;
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        OpenUrl(url, "无法打开 Release 页面");
    }

    private void OpenUrl(string url, string failureLogPrefix)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Warn, $"{failureLogPrefix}：{ex.Message}");
        }
    }

    // ================= 页面导航与主题 =================

    private void Navigate(string? key)
    {
        ActivePage = key switch
        {
            "Files" => AppPage.Files,
            "Logs" => AppPage.Logs,
            "About" => AppPage.About,
            _ => AppPage.Status,
        };
    }

    private void ToggleTheme() => SetTheme(IsDarkTheme ? AppTheme.Light : AppTheme.Dark);

    private void SetThemeByKey(string? key)
    {
        if (string.Equals(key, nameof(AppTheme.Dark), StringComparison.OrdinalIgnoreCase))
        {
            SetTheme(AppTheme.Dark);
        }
        else if (string.Equals(key, nameof(AppTheme.Light), StringComparison.OrdinalIgnoreCase))
        {
            SetTheme(AppTheme.Light);
        }
    }

    private void SetTheme(AppTheme theme)
    {
        if (ThemeManager.CurrentTheme == theme)
        {
            return;
        }

        ThemeManager.Apply(theme);
        _settings.SaveTheme(theme);
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(ThemeToggleTooltip));
        OnPropertyChanged(nameof(ThemeToggleText));
        AddLog(LogLevel.Info, theme == AppTheme.Dark ? "已切换为深色主题。" : "已切换为浅色主题。");
    }

    private void ClearLogs()
    {
        Logs.Clear();
        RecentLogs.Clear();
        OnPropertyChanged(nameof(HasLogs));
        ClearLogsCommand.RaiseCanExecuteChanged();
    }

    private void AddLog(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        Logs.Add(entry);
        while (Logs.Count > MaxLogEntries)
        {
            Logs.RemoveAt(0);
        }

        RecentLogs.Add(entry);
        while (RecentLogs.Count > 4)
        {
            RecentLogs.RemoveAt(0);
        }

        OnPropertyChanged(nameof(HasLogs));
        ClearLogsCommand.RaiseCanExecuteChanged();
        LogAdded?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseCommandStates()
    {
        DetectCommand.RaiseCanExecuteChanged();
        BrowseCommand.RaiseCanExecuteChanged();
        OpenFolderCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        ReplaceCommand.RaiseCanExecuteChanged();
        RestoreCommand.RaiseCanExecuteChanged();
        ClearLogsCommand.RaiseCanExecuteChanged();
        CopyHashCommand.RaiseCanExecuteChanged();
        RefreshSourceCommand.RaiseCanExecuteChanged();
        OpenReleaseCommand.RaiseCanExecuteChanged();
    }

    // ================= 格式化辅助 =================

    public static string FormatSize(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024)
        {
            return $"{kb:0.0} KB";
        }

        double mb = kb / 1024.0;
        if (mb < 1024)
        {
            return $"{mb:0.00} MB";
        }

        return $"{mb / 1024.0:0.00} GB";
    }

    private static string Shorten(string? hash, int length)
    {
        if (string.IsNullOrEmpty(hash))
        {
            return "—";
        }

        return hash.Length <= length ? hash : hash[..length] + "…";
    }
}
