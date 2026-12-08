using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YBackup.Services;

namespace YBackup.Views;

public sealed class ActivityPage : UserControl
{
    private readonly StackPanel _list = new() { Spacing = 0 };
    private readonly CheckBox _fromEnabled = new() { Content = "Desde", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _toEnabled = new() { Content = "Hasta", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _errorsOnly = new() { Content = "Solo errores", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DatePicker _fromDate = new() { IsEnabled = false, YearVisible = true, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly DatePicker _toDate = new() { IsEnabled = false, YearVisible = true, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TimePicker _fromTime = new() { IsEnabled = false, ClockIdentifier = "24HourClock", MinuteIncrement = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TimePicker _toTime = new() { IsEnabled = false, ClockIdentifier = "24HourClock", MinuteIncrement = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _rangeSummary = PageFactory.Text("Mostrando todos los eventos.", 11, false, "TextSecondaryBrush");
    private bool _updatingFilters;
    private bool _oldestFirst;

    public ActivityPage()
    {
        var root = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Stretch };
        var header = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        header.Children.Add(PageFactory.Text("El registro conserva los eventos y errores de las copias y restauraciones.", 12, false, "TextSecondaryBrush"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var clear = PageFactory.Secondary("Borrar todos", Clear_Click);
        clear.Foreground = PageFactory.Brush("RedBrush");
        actions.Children.Add(clear);
        actions.Children.Add(PageFactory.Secondary("Exportar / enviar por correo…", Export_Click));
        Grid.SetColumn(actions, 1); header.Children.Add(actions); root.Children.Add(header);
        var dateFilters = new Grid { ColumnSpacing = 16 };
        FrameworkElement[] fromFields = [_fromEnabled, _fromDate, _fromTime];
        FrameworkElement[] toFields = [_toEnabled, _toDate, _toTime];
        foreach (var field in fromFields.Concat(toFields)) dateFilters.Children.Add(field);
        foreach (var field in new FrameworkElement[] { _fromDate, _fromTime, _toDate, _toTime })
            field.Margin = new Thickness(0, 6, 0, 0);
        var shortPeriods = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Left };
        shortPeriods.Children.Add(PageFactory.Secondary("Hoy", (_, _) => ApplyPeriod(0, 0)));
        shortPeriods.Children.Add(PageFactory.Secondary("Ayer", (_, _) => ApplyPeriod(-1, -1)));
        shortPeriods.Children.Add(PageFactory.Secondary("Últimos 7 días", (_, _) => ApplyPeriod(-6, 0)));
        var quickActions = new Grid { ColumnSpacing = 10, RowSpacing = 6 };
        quickActions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        quickActions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        quickActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        quickActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        quickActions.Children.Add(shortPeriods);
        _errorsOnly.VerticalAlignment = VerticalAlignment.Center;
        quickActions.Children.Add(_errorsOnly);
        quickActions.VerticalAlignment = VerticalAlignment.Top;
        _fromDate.VerticalAlignment = VerticalAlignment.Top;
        _toDate.VerticalAlignment = VerticalAlignment.Top;
        quickActions.Margin = new Thickness(0, 6, 0, 0);
        var quickTitle = PageFactory.Text("Periodos rápidos", 12, true);
        quickTitle.VerticalAlignment = VerticalAlignment.Center;
        dateFilters.Children.Add(quickTitle);
        dateFilters.Children.Add(quickActions);
        var secondFilterColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 320 };
        var quickFilterColumn = new ColumnDefinition { Width = GridLength.Auto };
        dateFilters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 320 });
        dateFilters.ColumnDefinitions.Add(secondFilterColumn);
        dateFilters.ColumnDefinitions.Add(quickFilterColumn);
        for (int row = 0; row < 8; row++)
            dateFilters.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        static void PlaceFields(FrameworkElement[] fields, int startRow, int column)
        {
            for (int index = 0; index < fields.Length; index++)
            {
                Grid.SetRow(fields[index], startRow + index);
                Grid.SetColumn(fields[index], column);
            }
        }

        PlaceFields(fromFields, 0, 0);
        void ArrangeFilters(double width)
        {
            const double datesWidthWithSpacing = 672;
            const double optionsSpacing = 10;
            var periodsWidth = shortPeriods.ActualWidth > 0 ? shortPeriods.ActualWidth : 250;
            var errorsWidth = _errorsOnly.ActualWidth > 0 ? _errorsOnly.ActualWidth : 136;
            var inlineOptionsWidth = periodsWidth + optionsSpacing + errorsWidth;
            bool stacked = width < 600;
            bool showQuickFiltersBesideDates = width >= datesWidthWithSpacing + periodsWidth;
            var quickWidth = showQuickFiltersBesideDates ? width - datesWidthWithSpacing : width;
            bool errorsInline = quickWidth >= inlineOptionsWidth;

            secondFilterColumn.Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            quickFilterColumn.Width = showQuickFiltersBesideDates ? GridLength.Auto : new GridLength(0);
            dateFilters.ColumnSpacing = stacked ? 0 : 16;
            PlaceFields(toFields, stacked ? 3 : 0, stacked ? 0 : 1);
            _toEnabled.Margin = new Thickness(0, stacked ? 10 : 0, 0, 0);
            int quickRow = showQuickFiltersBesideDates ? 0 : stacked ? 6 : 3;
            int quickColumn = showQuickFiltersBesideDates ? 2 : 0;
            Grid.SetRow(quickTitle, quickRow);
            Grid.SetRow(quickActions, quickRow + 1);
            Grid.SetColumn(quickTitle, quickColumn);
            Grid.SetColumn(quickActions, quickColumn);
            Grid.SetColumnSpan(quickTitle, showQuickFiltersBesideDates ? 1 : 3);
            Grid.SetColumnSpan(quickActions, showQuickFiltersBesideDates ? 1 : 3);
            quickTitle.Margin = new Thickness(0, showQuickFiltersBesideDates ? 0 : 10, 0, 0);
            quickActions.RowSpacing = errorsInline ? 0 : 6;
            quickActions.ColumnSpacing = errorsInline ? optionsSpacing : 0;
            Grid.SetRow(_errorsOnly, errorsInline ? 0 : 1);
            Grid.SetColumn(_errorsOnly, errorsInline ? 1 : 0);
        }
        ArrangeFilters(0);
        dateFilters.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width != args.PreviousSize.Width) ArrangeFilters(args.NewSize.Width);
        };
        shortPeriods.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width != args.PreviousSize.Width) ArrangeFilters(dateFilters.ActualWidth);
        };
        _errorsOnly.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width != args.PreviousSize.Width) ArrangeFilters(dateFilters.ActualWidth);
        };
        var clearFilter = PageFactory.Secondary("Quitar filtro", (_, _) =>
        {
            _fromEnabled.IsChecked = false;
            _toEnabled.IsChecked = false;
            _errorsOnly.IsChecked = false;
        });
        clearFilter.HorizontalAlignment = HorizontalAlignment.Right;
        var filterHeader = new Grid { ColumnSpacing = 12 };
        filterHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var filterTitle = PageFactory.Text("Filtrar actividad por fecha y hora", 13, true);
        filterTitle.VerticalAlignment = VerticalAlignment.Center;
        filterHeader.Children.Add(filterTitle);
        Grid.SetColumn(clearFilter, 1);
        filterHeader.Children.Add(clearFilter);
        var filterPanel = new StackPanel { Spacing = 8 };
        filterPanel.Children.Add(filterHeader);
        filterPanel.Children.Add(dateFilters);
        filterPanel.Children.Add(_rangeSummary);
        root.Children.Add(PageFactory.Card(filterPanel, new Thickness(14)));
        var eventsHeader = new Grid { ColumnSpacing = 12 };
        eventsHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        eventsHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var eventsTitle = PageFactory.Section("Eventos recientes");
        eventsTitle.VerticalAlignment = VerticalAlignment.Center;
        eventsHeader.Children.Add(eventsTitle);
        var sortOrder = PageFactory.Secondary("Más recientes primero", (sender, _) =>
        {
            _oldestFirst = !_oldestFirst;
            ((Button)sender).Content = _oldestFirst ? "Más antiguos primero" : "Más recientes primero";
            Refresh();
        });
        Grid.SetColumn(sortOrder, 1);
        eventsHeader.Children.Add(sortOrder);
        var panel = new StackPanel { Spacing = 8, Children = { eventsHeader, _list } };
        root.Children.Add(PageFactory.Card(panel));
        _fromEnabled.Checked += DateFilter_Changed;
        _fromEnabled.Unchecked += DateFilter_Changed;
        _toEnabled.Checked += DateFilter_Changed;
        _toEnabled.Unchecked += DateFilter_Changed;
        _errorsOnly.Checked += (_, _) => Refresh();
        _errorsOnly.Unchecked += (_, _) => Refresh();
        _fromDate.DateChanged += (_, _) => Refresh();
        _toDate.DateChanged += (_, _) => Refresh();
        _fromTime.TimeChanged += (_, _) => Refresh();
        _toTime.TimeChanged += (_, _) => Refresh();
        Content = root; Refresh();
    }
    private void Refresh()
    {
        if (_updatingFilters) return;
        ActivityLog.ReloadRecent();
        _list.Children.Clear();
        var from = _fromEnabled.IsChecked == true && _fromDate.SelectedDate is { } startDate
            ? startDate.Date + (_fromTime.SelectedTime ?? TimeSpan.Zero) : (DateTime?)null;
        var to = _toEnabled.IsChecked == true && _toDate.SelectedDate is { } endDate
            ? endDate.Date + (_toTime.SelectedTime ?? new TimeSpan(23, 59, 0)) : (DateTime?)null;
        var endExclusive = to?.AddMinutes(1);
        var errorsOnly = _errorsOnly.IsChecked == true;
        var entries = ActivityLog.Entries.Where(entry =>
        {
            var timestamp = entry.Timestamp.LocalDateTime;
            return (!errorsOnly || string.Equals(entry.Level, "Error", StringComparison.OrdinalIgnoreCase))
                && (from is null || timestamp >= from.Value)
                && (endExclusive is null || timestamp < endExclusive.Value);
        });
        var orderedEntries = (_oldestFirst
            ? entries.OrderBy(entry => entry.Timestamp)
            : entries.OrderByDescending(entry => entry.Timestamp)).ToArray();
        var hasDateRange = from is not null || to is not null;
        _rangeSummary.Text = errorsOnly
            ? string.Format(LocalizationService.Translate("Errores encontrados: {0}."), orderedEntries.Length)
            : hasDateRange
                ? $"{orderedEntries.Length} evento(s) entre {(from?.ToString("dd/MM/yyyy HH:mm") ?? "el inicio del registro")} y {(to?.ToString("dd/MM/yyyy HH:mm") ?? "sin límite")}."
                : $"Mostrando todos los eventos ({orderedEntries.Length}).";
        foreach (var entry in orderedEntries)
        {
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 9, 4, 9), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
            grid.Children.Add(PageFactory.Text(entry.TimestampText, 10, false, "TextSecondaryBrush"));
            var details = new StackPanel { Spacing = 3 }; details.Children.Add(PageFactory.Text($"{entry.Operation} · {entry.Level}", 11, true, entry.Level == "Error" ? "RedBrush" : "TextPrimaryBrush")); details.Children.Add(PageFactory.Text(entry.Message, 11, false, "TextSecondaryBrush")); Grid.SetColumn(details, 1); grid.Children.Add(details);
            if (entry.DetailsId is Guid detailsId)
            {
                var rowActions = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
                var more = PageFactory.Secondary("Más información", async (_, _) => await RunDetailsDialog.ShowAsync(XamlRoot, detailsId, $"Detalles de {entry.Operation.ToLowerInvariant()}"));
                more.HorizontalAlignment = HorizontalAlignment.Right;
                rowActions.Children.Add(more);
                Grid.SetColumn(rowActions, 2); grid.Children.Add(rowActions);
            }
            _list.Children.Add(grid);
        }
        if (_list.Children.Count == 0)
        {
            var message = errorsOnly ? "No hay errores con los filtros seleccionados."
                : ActivityLog.Entries.Count > 0 ? "No hay eventos en el intervalo seleccionado."
                : "Todavía no hay eventos registrados. Tus futuras copias aparecerán aquí.";
            _list.Children.Add(PageFactory.Text(message, 12, false, "TextSecondaryBrush"));
        }
    }

    private void ApplyPeriod(int startDayOffset, int endDayOffset)
    {
        var today = DateTime.Today;
        _updatingFilters = true;
        try
        {
            _fromDate.SelectedDate = today.AddDays(startDayOffset);
            _toDate.SelectedDate = today.AddDays(endDayOffset);
            _fromTime.SelectedTime = TimeSpan.Zero;
            _toTime.SelectedTime = new TimeSpan(23, 59, 0);
            _fromEnabled.IsChecked = true;
            _toEnabled.IsChecked = true;
        }
        finally
        {
            _updatingFilters = false;
        }
        Refresh();
    }

    private void DateFilter_Changed(object sender, RoutedEventArgs e)
    {
        _fromDate.IsEnabled = _fromEnabled.IsChecked == true;
        _fromTime.IsEnabled = _fromEnabled.IsChecked == true;
        _toDate.IsEnabled = _toEnabled.IsChecked == true;
        _toTime.IsEnabled = _toEnabled.IsChecked == true;
        if (_fromDate.IsEnabled)
        {
            _fromDate.SelectedDate ??= DateTimeOffset.Now.Date;
            _fromTime.SelectedTime ??= TimeSpan.Zero;
        }
        if (_toDate.IsEnabled)
        {
            _toDate.SelectedDate ??= DateTimeOffset.Now.Date;
            _toTime.SelectedTime ??= new TimeSpan(23, 59, 0);
        }
        Refresh();
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var requiresConfirmation = !bool.TryParse(Preferences.Get("Behavior.ConfirmDeletion", "true"), out var enabled) || enabled;
        if (requiresConfirmation)
        {
            var confirmation = new ContentDialog
            {
                Title = "Borrar todos los registros",
                Content = "Se eliminará el historial de actividad de este equipo. Esta acción no se puede deshacer.",
                PrimaryButtonText = "Borrar todo",
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            if (await confirmation.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
        }
        try
        {
            ActivityLog.Clear();
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await new ContentDialog { Title = "No se pudo borrar el registro", Content = ex.Message, CloseButtonText = "Cerrar", XamlRoot = XamlRoot }.PrepareForLanguage().ShowAsync();
        }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var window = App.CurrentWindow!;
        var picker = new FileSavePicker { SuggestedFileName = $"YBackup-log-{DateTime.Now:yyyyMMdd-HHmmss}" };
        picker.FileTypeChoices.Add("Registro de texto", new List<string> { ".txt" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        await ActivityLog.ExportAsync(file.Path);
        var content = new StackPanel { Spacing = 10, Width = 430 };
        content.Children.Add(PageFactory.Text($"Registro exportado: {System.IO.Path.GetFileName(file.Path)}. Configura el servidor SMTP para enviarlo como adjunto. La contraseña solo se usa para este envío.", 12, false, "TextSecondaryBrush"));
        var server = PageFactory.Input("smtp.ejemplo.com");
        var port = PageFactory.Input("587", "587");
        var fromAddress = PageFactory.Input("cuenta@ejemplo.com");
        var recipient = PageFactory.Input("destinatario@ejemplo.com");
        var username = PageFactory.Input("Usuario SMTP (opcional)");
        var password = new PasswordBox { PlaceholderText = "Contraseña SMTP (opcional)" };
        var ssl = new CheckBox { Content = "Usar STARTTLS (puerto recomendado: 587)", IsChecked = true };
        content.Children.Add(PageFactory.Field("SERVIDOR SMTP", server));
        var serverPort = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(100) } } };
        serverPort.Children.Add(PageFactory.Field("REMITENTE", fromAddress));
        var portField = PageFactory.Field("PUERTO", port); Grid.SetColumn(portField, 1); serverPort.Children.Add(portField); content.Children.Add(serverPort);
        content.Children.Add(PageFactory.Field("DESTINATARIO", recipient));
        content.Children.Add(PageFactory.Field("USUARIO SMTP", username));
        content.Children.Add(PageFactory.Field("CONTRASEÑA SMTP", password));
        content.Children.Add(ssl);
        var status = PageFactory.Text("El registro se adjuntará automáticamente.", 11, false, "TextSecondaryBrush"); content.Children.Add(status);
        Button send = null!;
        send = PageFactory.Primary("Enviar registro", async (_, _) =>
        {
            if (!int.TryParse(port.Text, out var portNumber) || portNumber is < 1 or > 65535)
            {
                status.Text = "Indica un puerto SMTP entre 1 y 65535.";
                return;
            }
            send.IsEnabled = false;
            status.Text = "Enviando…";
            try
            {
                await ActivityLog.SendByEmailAsync(recipient.Text, server.Text, portNumber, fromAddress.Text, username.Text, password.Password, ssl.IsChecked == true, file.Path);
                status.Text = "Registro enviado correctamente.";
                send.Content = "Enviado";
            }
            catch (Exception ex)
            {
                status.Text = $"No se pudo enviar el correo: {ex.Message}";
                send.IsEnabled = true;
            }
        }); content.Children.Add(send);
        var dialog = new ContentDialog { Title = "Enviar registro por correo", Content = content, CloseButtonText = "Cerrar", XamlRoot = XamlRoot };
        await dialog.PrepareForLanguage().ShowAsync();
    }
}
