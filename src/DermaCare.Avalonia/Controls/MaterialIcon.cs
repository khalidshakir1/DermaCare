using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Material.Icons;

namespace DermaCare.Avalonia.Controls;

public class MaterialIcon : Path
{
    public static readonly StyledProperty<MaterialIconKind> KindProperty =
        AvaloniaProperty.Register<MaterialIcon, MaterialIconKind>(nameof(Kind));

    static MaterialIcon()
    {
        KindProperty.Changed.AddClassHandler<MaterialIcon>((icon, _) => icon.UpdateGeometry());
    }

    public MaterialIcon()
    {
        Stretch = Stretch.Uniform;
        Width = 18;
        Height = 18;
        Fill = Brushes.Gray;
        AttachedToVisualTree += (_, _) => SyncFillFromParent();
    }

    public MaterialIconKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void UpdateGeometry()
    {
        var pathData = MaterialIconDataProvider.GetData(Kind);
        Data = string.IsNullOrEmpty(pathData) ? null : Geometry.Parse(pathData);
    }

    private void SyncFillFromParent()
    {
        if (!IsSet(FillProperty))
        {
            var fg = GetValue(TextElement.ForegroundProperty);
            if (fg is not null)
                Fill = fg;
        }
    }
}
