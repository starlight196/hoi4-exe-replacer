namespace Hoi4ExeReplacer.Core;

/// <summary>
/// 替换文件来源的扩展接口。
/// <para>
/// 本项目自身不包含任何游戏可执行文件。接入具体替换源时，实现本接口并在应用启动处
/// 赋值给 <see cref="ReplacementSourceProvider.Current"/> 即可。
/// </para>
/// </summary>
public interface IReplacementSource
{
    /// <summary>替换源的唯一标识（英文短名）。</summary>
    string Id { get; }

    /// <summary>展示名称。</summary>
    string DisplayName { get; }

    /// <summary>一句话描述。</summary>
    string Description { get; }

    /// <summary>替换源是否已经完成配置并可用。</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// 解析出当前可用的替换包；不可用时返回 <c>null</c>。
    /// 实现可以在此处下载、校验或定位替换文件。
    /// </summary>
    Task<ReplacementPackage?> ResolveAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 默认的占位替换源：尚未接入任何替换文件来源。
/// </summary>
public sealed class NotConfiguredReplacementSource : IReplacementSource
{
    public string Id => "not-configured";

    public string DisplayName => "未配置";

    public string Description => "替换源尚未接入。";

    public bool IsConfigured => false;

    public Task<ReplacementPackage?> ResolveAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<ReplacementPackage?>(null);
}

/// <summary>
/// 全局替换源入口。后续接入替换源时只需在应用启动时设置 <see cref="Current"/>。
/// </summary>
public static class ReplacementSourceProvider
{
    private static IReplacementSource _current = new NotConfiguredReplacementSource();

    public static IReplacementSource Current
    {
        get => _current;
        set => _current = value ?? throw new ArgumentNullException(nameof(value));
    }
}
