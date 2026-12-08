using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation;
using YBackup.Services;
using Windows.ApplicationModel.DataTransfer;
using System.Text;

namespace YBackup.Views;

internal static class RunDetailsDialog
{
    private sealed class ReverseLineReader : IDisposable
    {
        private readonly FileStream _stream;
        private readonly byte[] _buffer = new byte[65536];
        private long _blockStart;
        private int _nextByte;

        public ReverseLineReader(string path)
        {
            _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, _buffer.Length, FileOptions.RandomAccess);
            _blockStart = _stream.Length;
        }

        public string? ReadLine()
        {
            var reversed = new List<byte>(256);
            while (_nextByte > 0 || _blockStart > 0)
            {
                if (_nextByte == 0)
                {
                    var blockLength = (int)Math.Min(_buffer.Length, _blockStart);
                    _blockStart -= blockLength;
                    _stream.Position = _blockStart;
                    _stream.ReadExactly(_buffer.AsSpan(0, blockLength));
                    _nextByte = blockLength;
                }

                var value = _buffer[--_nextByte];
                if (value == (byte)'\n')
                {
                    if (reversed.Count > 0) return Decode(reversed);
                }
                else if (value != (byte)'\r') reversed.Add(value);
            }
            return reversed.Count == 0 ? null : Decode(reversed);
        }

        private static string Decode(List<byte> reversed)
        {
            reversed.Reverse();
            return Encoding.UTF8.GetString(reversed.ToArray()).TrimStart('\uFEFF');
        }

        public void Dispose() => _stream.Dispose();
    }

    public static Button CreateCopyButton(Guid id)
    {
        var path = ExecutionDetailsLog.Find(id);
        var button = new Button
        {
            Content = new FontIcon { Glyph = "\uE8C8", FontSize = 16 },
            Padding = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = path is not null
        };
        SetCopyButtonLabel(button, "Copiar todo el registro");
        button.Click += async (_, _) =>
        {
            try
            {
                if (path is null || !File.Exists(path)) throw new FileNotFoundException();
                await using var logStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                using var logReader = new StreamReader(logStream);
                var package = new DataPackage();
                package.SetText(await logReader.ReadToEndAsync());
                Clipboard.SetContent(package);
                SetCopyButtonLabel(button, "Registro completo copiado al portapapeles.");
                ((FontIcon)button.Content).Glyph = "\uE73E";
                await Task.Delay(1800);
                SetCopyButtonLabel(button, "Copiar todo el registro");
                ((FontIcon)button.Content).Glyph = "\uE8C8";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetCopyButtonLabel(button, "No se pudo copiar el registro.");
            }
        };
        return button;
    }

    private static void SetCopyButtonLabel(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    public static async Task ShowAsync(XamlRoot root, Guid id, string title)
    {
        var path = ExecutionDetailsLog.Find(id);
        if (path is null)
        {
            await new ContentDialog { Title = title, Content = "No hay un detalle de archivos guardado para esta ejecución.", CloseButtonText = "Cerrar", RequestedTheme = MainWindow.ActiveTheme, XamlRoot = root }.PrepareForLanguage().ShowAsync();
            return;
        }

        using var reader = new ReverseLineReader(path);
        var lines = new StackPanel { Spacing = 2 };
        var list = new ScrollViewer
        {
            Content = lines,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsTabStop = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            ZoomMode = ZoomMode.Disabled
        };
        var viewport = CreateScrollFrame(list, out var syncScrollBars);
        var status = PageFactory.Text("", 11, false, "TextSecondaryBrush");
        var copyButton = CreateCopyButton(id);
        var loaded = 0;
        Button loadMore = null!;
        loadMore = PageFactory.Secondary("Cargar siguientes 250", async (_, _) => await LoadMoreAsync(jumpToNewRows: true));
        async Task LoadMoreAsync(bool jumpToNewRows)
        {
            loadMore.IsEnabled = false;
            // Remember where this new batch begins before appending it. After
            // layout, move the viewport there so the first newly loaded line
            // becomes the top visible line.
            var nextBatchOffset = lines.ActualHeight;
            var page = await Task.Run(() =>
            {
                var result = new List<string>(250);
                while (result.Count < 250 && reader.ReadLine() is { } line) result.Add(line);
                return result;
            });
            foreach (var line in page)
            {
                var detailLine = PageFactory.Text(line, 11, false, "TextSecondaryBrush");
                // Preserve long paths and filenames on one line; the dialog's
                // horizontal scrollbar lets the user inspect the whole entry.
                detailLine.TextWrapping = TextWrapping.NoWrap;
                detailLine.TextTrimming = TextTrimming.None;
                detailLine.HorizontalAlignment = HorizontalAlignment.Left;
                lines.Children.Add(detailLine);
            }
            loaded += page.Count;
            status.Text = $"Mostrando {loaded:N0} entradas. Carga por bloques para mantener ágil la ventana.";
            loadMore.IsEnabled = page.Count == 250;
            loadMore.Visibility = page.Count == 250 ? Visibility.Visible : Visibility.Collapsed;
            if (jumpToNewRows && page.Count > 0)
            {
                list.UpdateLayout();
                var next = Math.Min(nextBatchOffset, list.ScrollableHeight);
                list.ChangeView(0, next, null, true);
                syncScrollBars();
            }
        }
        await LoadMoreAsync(jumpToNewRows: false);
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(loadMore);
        Grid.SetColumn(copyButton, 1);
        actions.Children.Add(copyButton);
        var content = new Grid
        {
            RowSpacing = 8,
            Height = Math.Min(540, Math.Max(120, root.Size.Height - 220)),
            MaxWidth = 500,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children = { status, viewport, actions }
        };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(viewport, 1);
        Grid.SetRow(actions, 2);
        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CloseButtonText = "Cerrar",
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = root
        };
        ScrollWheelSupport.AttachDialog(dialog, list, viewport);
        dialog.Opened += (_, _) => syncScrollBars();
        await dialog.PrepareForLanguage().ShowAsync();
    }

    private static Grid CreateScrollFrame(ScrollViewer viewer, out Action syncScrollBars)
    {
        var vertical = new ScrollBar { Orientation = Orientation.Vertical, IndicatorMode = ScrollingIndicatorMode.MouseIndicator, Width = 16, Margin = new Thickness(4, 0, 0, 0) };
        var horizontal = new ScrollBar { Orientation = Orientation.Horizontal, IndicatorMode = ScrollingIndicatorMode.MouseIndicator, Height = 16, Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(vertical, LocalizationService.Translate("Desplazamiento vertical"));
        AutomationProperties.SetName(horizontal, LocalizationService.Translate("Desplazamiento horizontal"));

        var frame = new Grid();
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.Children.Add(viewer);
        Grid.SetColumn(vertical, 1);
        frame.Children.Add(vertical);
        Grid.SetRow(horizontal, 1);
        frame.Children.Add(horizontal);

        void Sync()
        {
            UpdateScrollBar(vertical, viewer.ScrollableHeight, viewer.ViewportHeight, viewer.VerticalOffset);
            UpdateScrollBar(horizontal, viewer.ScrollableWidth, viewer.ViewportWidth, viewer.HorizontalOffset);
        }

        viewer.ViewChanged += (_, _) => Sync();
        viewer.SizeChanged += (_, _) => Sync();
        vertical.Scroll += (_, args) => viewer.ChangeView(null, args.NewValue, null, true);
        horizontal.Scroll += (_, args) => viewer.ChangeView(args.NewValue, null, null, true);
        syncScrollBars = Sync;
        return frame;
    }

    private static void UpdateScrollBar(ScrollBar bar, double maximum, double viewport, double offset)
    {
        bar.Maximum = maximum;
        bar.ViewportSize = viewport;
        bar.Value = offset;
        bar.SmallChange = 24;
        bar.LargeChange = Math.Max(24, viewport);
        bar.IsEnabled = maximum > 0;
    }

}
