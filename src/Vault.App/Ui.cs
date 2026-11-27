using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Vault.App;

/// <summary>Colours and small builders shared by the views.</summary>
public static class Ui
{
    public static readonly IBrush WindowBg = Hex("#11152A");
    public static readonly IBrush PanelBg = Hex("#1A2042");
    public static readonly IBrush PanelEdge = Hex("#2A3366");
    public static readonly IBrush Cell = Hex("#232B55");
    public static readonly IBrush CellEmpty = Hex("#1D2448");
    public static readonly IBrush CellHover = Hex("#30407F");
    public static readonly IBrush Selected = Hex("#5BC0EB");
    public static readonly IBrush Accent = Hex("#F25F5C");
    public static readonly IBrush VaultAccent = Hex("#7B6CF6");
    public static readonly IBrush Amber = Hex("#F2A93B");
    public static readonly IBrush Red = Hex("#E5484D");
    public static readonly IBrush Green = Hex("#3DD68C");
    public static readonly IBrush Text = Hex("#E8ECF8");
    public static readonly IBrush Dim = Hex("#8A93B8");
    public static readonly IBrush Male = Hex("#5AA9F2");
    public static readonly IBrush Female = Hex("#F27BA8");

    public static IBrush Hex(string s) => new SolidColorBrush(Color.Parse(s));

    public static TextBlock T(string text, double size = 13, FontWeight weight = FontWeight.Normal, IBrush? color = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = color ?? Text,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static Border Card(Control child, IBrush? background = null, double pad = 16) => new()
    {
        Background = background ?? PanelBg,
        BorderBrush = PanelEdge,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(pad),
        Child = child,
    };

    public static Border Pill(string text, IBrush background, IBrush? foreground = null, double size = 12) => new()
    {
        Background = background,
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(10, 5),
        Child = T(text, size, FontWeight.SemiBold, foreground),
    };
}
