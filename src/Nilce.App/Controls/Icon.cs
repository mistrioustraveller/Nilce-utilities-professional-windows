using System.Windows;

namespace Nilce.App.Controls;

/// <summary>Attached glyph (Segoe MDL2 Assets code point) shown before a button's text: <c>c:Icon.Glyph="&amp;#xE721;"</c>.</summary>
public static class Icon
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(Icon), new FrameworkPropertyMetadata(""));
    public static string GetGlyph(DependencyObject d) => (string)d.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject d, string v) => d.SetValue(GlyphProperty, v);
}
