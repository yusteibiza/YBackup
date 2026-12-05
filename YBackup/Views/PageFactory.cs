using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YBackup.Services;

namespace YBackup.Views;

internal static class PageFactory
{
    public static SolidColorBrush Brush(string key) => (SolidColorBrush)Application.Current.Resources[key];
    public static TextBlock Text(string text, double size = 13, bool bold = false, string color = "TextPrimaryBrush") => new() { Text = text, FontSize = size, FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap };
    public static Border Card(UIElement content, Thickness? padding = null) => new() { Background = Brush("SurfaceBrush"), BorderBrush = Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = padding ?? new Thickness(20), Child = content };
    public static StackPanel Section(string title, string? subtitle = null)
    {
        var panel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 18) };
        panel.Children.Add(Text(title, 17, true));
        if (subtitle is not null) panel.Children.Add(Text(subtitle, 12, false, "TextSecondaryBrush"));
        return panel;
    }
    public static TextBox Input(string placeholder, string? value = null) => new() { PlaceholderText = placeholder, Text = value ?? "", Style = (Style)Application.Current.Resources["InputStyle"], MinHeight = 38 };
    public static ComboBox Combo(params string[] values)
    {
        var combo = new ComboBox { Style = (Style)Application.Current.Resources["ComboStyle"], MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var value in values) combo.Items.Add(value);
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        return combo;
    }
    public static Button Primary(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Style = (Style)Application.Current.Resources["PrimaryButtonStyle"], HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += click; return button;
    }
    public static Button Secondary(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Style = (Style)Application.Current.Resources["SecondaryButtonStyle"], HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += click; return button;
    }
    public static TextBlock Label(string text) => Text(text, 11, true, "TextSecondaryBrush");
    public static StackPanel Field(string label, UIElement input)
    {
        var p = new StackPanel { Spacing = 7 };
        p.Children.Add(Label(label)); p.Children.Add(input); return p;
    }
    public static async Task<string?> PickFolderAsync(Window window)
    {
        var picker = new FolderPicker(); picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var folder = await picker.PickSingleFolderAsync(); return folder?.Path;
    }
    public static async Task<string?> PickFilesAsync(Window window)
    {
        var picker = new FileOpenPicker(); picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var file = await picker.PickSingleFileAsync(); return file?.Path;
    }
    public static TextBlock ProgressText(string initial = "Listo para empezar.") => Text(initial, 11, false, "TextSecondaryBrush");
}
