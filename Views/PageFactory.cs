using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YBackup.Services;

namespace YBackup.Views;

internal static class PageFactory
{
    private static readonly Dictionary<string, SolidColorBrush> ThemeBrushes = new(StringComparer.Ordinal);

    public static void ApplyAccent(string accent)
    {
        var colors = accent switch
        {
            "Blue" => (Light: (R: 0x00, G: 0x78, B: 0xD4), LightSoft: (R: 0xE2, G: 0xF1, B: 0xFC), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0x61, G: 0xA8, B: 0xFF), DarkSoft: (R: 0x25, G: 0x33, B: 0x45), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Purple" => (Light: (R: 0x68, G: 0x4D, B: 0xD7), LightSoft: (R: 0xEE, G: 0xE9, B: 0xFB), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xB6, G: 0xA5, B: 0xFF), DarkSoft: (R: 0x33, G: 0x2A, B: 0x4A), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Green" => (Light: (R: 0x16, G: 0x79, B: 0x4B), LightSoft: (R: 0xE4, G: 0xF4, B: 0xEB), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0x6C, G: 0xCB, B: 0x8A), DarkSoft: (R: 0x26, G: 0x39, B: 0x2B), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Orange" => (Light: (R: 0xA4, G: 0x4A, B: 0x00), LightSoft: (R: 0xFF, G: 0xF0, B: 0xE0), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xFF, G: 0xB4, B: 0x69), DarkSoft: (R: 0x3B, G: 0x31, B: 0x22), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Pink" => (Light: (R: 0xB4, G: 0x23, B: 0x5A), LightSoft: (R: 0xFA, G: 0xE8, B: 0xEF), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xFF, G: 0x8F, B: 0xB6), DarkSoft: (R: 0x3A, G: 0x26, B: 0x30), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Red" => (Light: (R: 0xC4, G: 0x2B, B: 0x1C), LightSoft: (R: 0xF9, G: 0xE6, B: 0xE5), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xFF, G: 0x6B, B: 0x6B), DarkSoft: (R: 0x42, G: 0x29, B: 0x29), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "White" => (Light: (R: 0xC8, G: 0xC8, B: 0xC8), LightSoft: (R: 0xF4, G: 0xF4, B: 0xF4), LightText: (R: 0x20, G: 0x20, B: 0x20), Dark: (R: 0xF0, G: 0xF0, B: 0xF0), DarkSoft: (R: 0x46, G: 0x46, B: 0x46), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            "Silver" => (Light: (R: 0x8A, G: 0x8A, B: 0x8A), LightSoft: (R: 0xEB, G: 0xEB, B: 0xEB), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xD6, G: 0xD6, B: 0xD6), DarkSoft: (R: 0x3B, G: 0x3B, B: 0x3B), DarkText: (R: 0x20, G: 0x20, B: 0x20)),
            "Gray" => (Light: (R: 0x6B, G: 0x6B, B: 0x6B), LightSoft: (R: 0xE7, G: 0xE7, B: 0xE7), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0xA0, G: 0xA0, B: 0xA0), DarkSoft: (R: 0x36, G: 0x36, B: 0x36), DarkText: (R: 0x20, G: 0x20, B: 0x20)),
            "DarkGray" => (Light: (R: 0x3F, G: 0x3F, B: 0x3F), LightSoft: (R: 0xE2, G: 0xE2, B: 0xE2), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0x77, G: 0x77, B: 0x77), DarkSoft: (R: 0x30, G: 0x30, B: 0x30), DarkText: (R: 255, G: 255, B: 255)),
            "Cyan" => (Light: (R: 0x00, G: 0x82, B: 0x8A), LightSoft: (R: 0xE0, G: 0xF4, B: 0xF5), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0x47, G: 0xD3, B: 0xDD), DarkSoft: (R: 0x22, G: 0x3A, B: 0x3C), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A)),
            _ => (Light: (R: 0x00, G: 0x5F, B: 0xB8), LightSoft: (R: 0xDC, G: 0xEB, B: 0xFA), LightText: (R: 255, G: 255, B: 255), Dark: (R: 0x60, G: 0xCD, B: 0xFF), DarkSoft: (R: 0x24, G: 0x34, B: 0x3B), DarkText: (R: 0x1A, G: 0x1A, B: 0x1A))
        };

        var dictionaries = Application.Current.Resources.ThemeDictionaries;
        if (dictionaries["Default"] is ResourceDictionary light)
            SetAccentResources(light, ToColor(colors.Light), ToColor(colors.LightSoft), ToColor(colors.LightText));
        if (dictionaries["Dark"] is ResourceDictionary dark)
            SetAccentResources(dark, ToColor(colors.Dark), ToColor(colors.DarkSoft), ToColor(colors.DarkText));
        RefreshThemeBrushes(MainWindow.ActiveTheme);
    }

    private static Windows.UI.Color ToColor((int R, int G, int B) rgb) => Windows.UI.Color.FromArgb(255, (byte)rgb.R, (byte)rgb.G, (byte)rgb.B);

    private static void SetAccentResources(ResourceDictionary dictionary, Windows.UI.Color accent, Windows.UI.Color soft, Windows.UI.Color foreground)
    {
        dictionary["AccentColor"] = accent;
        dictionary["AccentSoftColor"] = soft;
        dictionary["PrimaryButtonForegroundColor"] = foreground;
        if (dictionary["AccentBrush"] is SolidColorBrush accentBrush) accentBrush.Color = accent;
        if (dictionary["AccentSoftBrush"] is SolidColorBrush softBrush) softBrush.Color = soft;
        if (dictionary["PrimaryButtonForegroundBrush"] is SolidColorBrush foregroundBrush) foregroundBrush.Color = foreground;
        // Move the interaction colors away from the text color so the button
        // stays legible even with the lightest or darkest accent choices.
        var target = foreground.R >= 128 ? 0 : 255;
        if (dictionary["PrimaryButtonPointerOverBrush"] is SolidColorBrush hoverBrush)
            hoverBrush.Color = Blend(accent, target, 0.20);
        if (dictionary["PrimaryButtonPressedBrush"] is SolidColorBrush pressedBrush)
            pressedBrush.Color = Blend(accent, target, 0.28);
    }

    private static Windows.UI.Color Blend(Windows.UI.Color source, int target, double amount) =>
        ToColor(((int)Math.Round(source.R + (target - source.R) * amount),
                 (int)Math.Round(source.G + (target - source.G) * amount),
                 (int)Math.Round(source.B + (target - source.B) * amount)));

    public static SolidColorBrush Brush(string key)
    {
        if (ThemeBrushes.TryGetValue(key, out var cached)) return cached;
        var source = GetThemeBrush(key, MainWindow.ActiveTheme);
        var brush = new SolidColorBrush(source.Color);
        ThemeBrushes[key] = brush;
        return brush;
    }

    public static void RefreshThemeBrushes(ElementTheme theme)
    {
        foreach (var (key, target) in ThemeBrushes)
        {
            try
            {
                if (GetThemeBrush(key, theme) is { } source) target.Color = source.Color;
            }
            catch (KeyNotFoundException) { }
        }
    }

    private static SolidColorBrush GetThemeBrush(string key, ElementTheme theme)
    {
        var dictionaryName = theme == ElementTheme.Dark ? "Dark" : "Default";
        if (Application.Current.Resources.ThemeDictionaries[dictionaryName] is ResourceDictionary themeDictionary &&
            themeDictionary.ContainsKey(key) && themeDictionary[key] is SolidColorBrush themeBrush)
            return themeBrush;
        return (SolidColorBrush)Application.Current.Resources[key];
    }
    public static TextBlock Text(string text, double size = 13, bool bold = false, string color = "TextPrimaryBrush")
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = !bold && color == "TextSecondaryBrush" && size is >= 10 and <= 12 ? size + 2 : size,
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            Foreground = Brush(color),
            TextWrapping = TextWrapping.Wrap
        };
        LocalizationService.Track(block);
        return block;
    }
    public static Border Card(UIElement content, Thickness? padding = null)
    {
        // Let the card reach the page edge while keeping its controls within a
        // comfortable working width on wide windows.
        var body = new Grid { MaxWidth = 1600, HorizontalAlignment = HorizontalAlignment.Stretch, Children = { content } };
        return new Border { Background = Brush("SurfaceBrush"), BorderBrush = Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = padding ?? new Thickness(20), Child = body };
    }
    public static StackPanel Section(string title, string? subtitle = null)
    {
        var panel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 18) };
        panel.Children.Add(Text(title, 17, true));
        if (subtitle is not null) panel.Children.Add(Text(subtitle, 12, false, "TextSecondaryBrush"));
        return panel;
    }
    public static TextBox Input(string placeholder, string? value = null) => new() { PlaceholderText = LocalizationService.Translate(placeholder), Text = value ?? "", Style = (Style)Application.Current.Resources["InputStyle"] };
    public static ComboBox Combo(params string[] values)
    {
        var combo = new ComboBox { Style = (Style)Application.Current.Resources["ComboStyle"], HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var value in values) combo.Items.Add(LocalizationService.Translate(value));
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        return combo;
    }
    public static Button Primary(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = LocalizationService.Translate(text), Style = (Style)Application.Current.Resources["PrimaryButtonStyle"], HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += click; return button;
    }
    public static Button Secondary(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = LocalizationService.Translate(text), Style = (Style)Application.Current.Resources["SecondaryButtonStyle"], HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += click; return button;
    }
    public static TextBlock Label(string text) => Text(text, 11, true, "TextSecondaryBrush");
    public static StackPanel Field(string label, UIElement input)
    {
        var p = new StackPanel { Spacing = 7 };
        p.Children.Add(Label(label)); p.Children.Add(input); return p;
    }
    internal static ScrollView HelpScroll(FrameworkElement content, double height) => new()
    {
        Content = content,
        Height = height,
        Padding = new Thickness(0, 0, 16, 0),
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        VerticalScrollBarVisibility = ScrollingScrollBarVisibility.Auto,
        VerticalScrollMode = ScrollingScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollingScrollBarVisibility.Hidden,
        HorizontalScrollMode = ScrollingScrollMode.Disabled,
        ZoomMode = ScrollingZoomMode.Disabled,
        IsTabStop = true
    };

    internal static TextBlock HelpParagraph(string text, double fontSize)
    {
        var paragraph = new TextBlock
        {
            FontSize = fontSize,
            Foreground = Brush("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var matches = System.Text.RegularExpressions.Regex.Matches(text, @"https://[^\s)]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (matches.Count == 0)
        {
            paragraph.Text = text;
            return paragraph;
        }

        var position = 0;
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            var url = match.Value.TrimEnd('.', ',', ';');
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
            if (match.Index > position)
                paragraph.Inlines.Add(new Run { Text = text[position..match.Index] });
            var link = new Hyperlink { Foreground = Brush("AccentBrush"), UnderlineStyle = UnderlineStyle.Single };
            link.Inlines.Add(new Run { Text = url });
            link.Click += async (_, _) => await ExternalLinkService.OpenAsync(uri);
            paragraph.Inlines.Add(link);
            position = match.Index + url.Length;
        }
        if (position < text.Length)
            paragraph.Inlines.Add(new Run { Text = text[position..] });
        return paragraph;
    }

    public static Task<string?> PickFolderAsync(Window window, string? initialPath = null)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialogClass();
        IShellItem? startFolder = null;
        try
        {
            dialog.SetOptions(FileOpenDialogOptions.PickFolders | FileOpenDialogOptions.ForceFileSystem);
            var startPath = ResolveFolderStartPath(initialPath);
            if (startPath is not null)
            {
                var iid = typeof(IShellItem).GUID;
                try
                {
                    SHCreateItemFromParsingName(startPath, IntPtr.Zero, ref iid, out startFolder);
                    dialog.SetFolder(startFolder);
                }
                catch (COMException)
                {
                    if (startFolder is not null) { Marshal.ReleaseComObject(startFolder); startFolder = null; }
                }
            }
            var result = dialog.Show(WindowNative.GetWindowHandle(window));
            if (result == unchecked((int)0x800704C7)) return Task.FromResult<string?>(null);
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var selected);
            try
            {
                selected.GetDisplayName(0x80058000, out var pathPointer);
                try { return Task.FromResult<string?>(Marshal.PtrToStringUni(pathPointer)); }
                finally { Marshal.FreeCoTaskMem(pathPointer); }
            }
            finally { Marshal.ReleaseComObject(selected); }
        }
        finally
        {
            if (startFolder is not null) Marshal.ReleaseComObject(startFolder);
            Marshal.ReleaseComObject(dialog);
        }
    }

    private static string? ResolveFolderStartPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var full = Path.GetFullPath(path.Trim());
            if (File.Exists(full)) full = Path.GetDirectoryName(full)!;
            while (!string.IsNullOrWhiteSpace(full) && !Directory.Exists(full))
            {
                var parent = Path.GetDirectoryName(full);
                if (string.Equals(parent, full, StringComparison.OrdinalIgnoreCase)) break;
                full = parent ?? "";
            }
            return Directory.Exists(full) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), ClassInterface(ClassInterfaceType.None)]
    private class FileOpenDialogClass { }

    [Flags]
    private enum FileOpenDialogOptions : uint { PickFolders = 0x00000020, ForceFileSystem = 0x00000040 }

    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog : IFileDialog
    {
        void GetResults(out IntPtr results);
        void GetSelectedItems(out IntPtr items);
    }

    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(FileOpenDialogOptions options);
        void GetOptions(out FileOpenDialogOptions options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName(out IntPtr name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
        void AddPlace(IShellItem item, uint alignment);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close(int hresult);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid interfaceId, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint nameType, out IntPtr name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem item, uint hint, out int order);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr bindContext, ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    public static Task<string?> PickFileAsync(Window window, string? initialPath = null)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialogClass();
        IShellItem? startFolder = null;
        try
        {
            dialog.SetOptions(FileOpenDialogOptions.ForceFileSystem);
            var startPath = ResolveFolderStartPath(initialPath);
            if (startPath is not null)
            {
                var iid = typeof(IShellItem).GUID;
                try
                {
                    SHCreateItemFromParsingName(startPath, IntPtr.Zero, ref iid, out startFolder);
                    dialog.SetFolder(startFolder);
                }
                catch (COMException)
                {
                    if (startFolder is not null) { Marshal.ReleaseComObject(startFolder); startFolder = null; }
                }
            }
            var result = dialog.Show(WindowNative.GetWindowHandle(window));
            if (result == unchecked((int)0x800704C7)) return Task.FromResult<string?>(null);
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var selected);
            try
            {
                selected.GetDisplayName(0x80058000, out var pathPointer);
                try { return Task.FromResult<string?>(Marshal.PtrToStringUni(pathPointer)); }
                finally { Marshal.FreeCoTaskMem(pathPointer); }
            }
            finally { Marshal.ReleaseComObject(selected); }
        }
        finally
        {
            if (startFolder is not null) Marshal.ReleaseComObject(startFolder);
            Marshal.ReleaseComObject(dialog);
        }
    }

    public static async Task<IReadOnlyList<string>> PickFilesAsync(Window window)
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
            var files = await picker.PickMultipleFilesAsync();
            return files.Select(file => file.Path).ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ActivityLog.Add($"Falló el selector de archivos de Windows: {ex}", "Error", "Selector de archivos");
            throw new InvalidOperationException($"Windows no pudo abrir el selector de archivos. Comprueba que el cuadro no esté abierto detrás de YBackup e inténtalo de nuevo. Detalle: {ex.Message}", ex);
        }
    }
    public static TextBlock ProgressText(string initial = "Listo para empezar.") => Text(initial, 11, false, "TextSecondaryBrush");
}
