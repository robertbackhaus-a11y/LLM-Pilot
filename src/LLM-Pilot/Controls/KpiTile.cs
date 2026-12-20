using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace LLM_Pilot.Controls;

/// <summary>
/// UX01: one prominent key-figure tile (GPU, VRAM, temperature, power, CPU, RAM). The visual tree is
/// built in code, but every brush is referenced through DynamicResource so the tile follows the
/// active theme without a duplicated template per theme.
/// </summary>
public sealed class KpiTile : UserControl
{
    private readonly TextBlock _valueText;

    public KpiTile()
    {
        var value = new TextBlock
        {
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        value.SetResourceReference(TextBlock.ForegroundProperty, "ForegroundBrush");
        // RelativeSource.Self would resolve to the TextBlock itself (no such property), so bind to this tile.
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(Value)) { Source = this });
        _valueText = value;

        var label = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(Label)) { Source = this });

        var detail = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        detail.SetBinding(TextBlock.TextProperty, new Binding(nameof(Detail)) { Source = this });

        var stack = new StackPanel();
        stack.Children.Add(label);
        stack.Children.Add(value);
        stack.Children.Add(detail);

        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            // UX02: 3 on every side, so the gap between two tiles is 6 - the single spacing scale.
            Margin = new Thickness(3),
            Child = stack,
        };
        border.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Content = border;
        MinHeight = 62;
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Detail { get => (string)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(KpiTile), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(KpiTile), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(
        nameof(Detail), typeof(string), typeof(KpiTile), new PropertyMetadata(string.Empty));

    /// <summary>Paints the value in the accent colour to mark the primary KPI tiles.</summary>
    public bool Emphasize
    {
        get => (bool)GetValue(EmphasizeProperty);
        set => SetValue(EmphasizeProperty, value);
    }

    public static readonly DependencyProperty EmphasizeProperty = DependencyProperty.Register(
        nameof(Emphasize), typeof(bool), typeof(KpiTile), new PropertyMetadata(false, OnEmphasizeChanged));

    private static void OnEmphasizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not KpiTile t) return;
        var key = (bool)e.NewValue ? "AccentBrush" : "ForegroundBrush";
        t._valueText.SetResourceReference(TextBlock.ForegroundProperty, key);
    }
}
