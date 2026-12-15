using System.Windows;
using System.Windows.Controls;

namespace Hoi4ExeReplacer.Controls;

/// <summary>
/// 状态徽章的语义类型，对应不同的配色。
/// </summary>
public enum PillKind
{
    Neutral,
    Accent,
    Success,
    Warning,
    Danger,
    Info,
}

/// <summary>
/// 圆角胶囊状态徽章（带状态圆点）。模板定义在 Themes/Controls.xaml 中。
/// </summary>
public sealed class StatusPill : Control
{
    static StatusPill()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(StatusPill), new FrameworkPropertyMetadata(typeof(StatusPill)));
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(StatusPill),
        new PropertyMetadata(string.Empty));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(PillKind),
        typeof(StatusPill),
        new PropertyMetadata(PillKind.Neutral));

    public PillKind Kind
    {
        get => (PillKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }
}
