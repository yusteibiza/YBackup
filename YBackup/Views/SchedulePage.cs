using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup.Services;

namespace YBackup.Views;

public sealed class SchedulePage : UserControl
{
    private readonly TextBox _name = PageFactory.Input("Ej. Documentos del equipo");
    private readonly TextBox _source = PageFactory.Input("Carpeta o archivo de origen");
    private readonly TextBox _destination = PageFactory.Input("Carpeta de destino");
    private readonly TextBox _preScript = PageFactory.Input("Ruta del script previo (.ps1, .cmd o .bat)");
    private readonly TextBox _postScript = PageFactory.Input("Ruta del script posterior (.ps1, .cmd o .bat)");
    private readonly TextBox _retention = PageFactory.Input("10", "10");
    private readonly ComboBox _kind = PageFactory.Combo("Completa", "Diferencial");
    private readonly TextBox _time = PageFactory.Input("22:00", "22:00");
    private readonly ComboBox _frequency = PageFactory.Combo("Todos los días", "Cada semana", "Cada mes");
    private readonly ComboBox _format = PageFactory.Combo("ZIP comprimido", "Sin comprimir");
    private readonly ComboBox _level = PageFactory.Combo("Equilibrado", "Rápido", "Máximo");
    private readonly CheckBox _enabled = new() { Content = "Tarea activa", IsChecked = true };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.None, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };

    public SchedulePage()
    {
        var root = new StackPanel { Spacing = 16, MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(PageFactory.Text("Programa copias recurrentes. YBackup registra cada tarea en el Programador de tareas de Windows para ejecutarla aunque la app esté cerrada.", 12, false, "TextSecondaryBrush"));
        var fields = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 7; i++) fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var nameField = PageFactory.Field("NOMBRE", _name); Grid.SetColumn(nameField, 0); Grid.SetRow(nameField, 0); fields.Children.Add(nameField);
        var frequencyField = PageFactory.Field("FRECUENCIA", _frequency); Grid.SetColumn(frequencyField, 1); Grid.SetRow(frequencyField, 0); fields.Children.Add(frequencyField);
        var timeField = PageFactory.Field("HORA DE INICIO", _time); Grid.SetColumn(timeField, 0); Grid.SetRow(timeField, 1); fields.Children.Add(timeField);
        Grid.SetColumn(_enabled, 1); Grid.SetRow(_enabled, 1); fields.Children.Add(_enabled);
        var sourceField = PageFactory.Field("ORIGEN", _source); Grid.SetColumn(sourceField, 0); Grid.SetColumnSpan(sourceField, 2); Grid.SetRow(sourceField, 2); fields.Children.Add(sourceField);
        var destinationField = PageFactory.Field("DESTINO", _destination); Grid.SetColumn(destinationField, 0); Grid.SetColumnSpan(destinationField, 2); Grid.SetRow(destinationField, 3); fields.Children.Add(destinationField);
        var formatPanel = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        formatPanel.Children.Add(PageFactory.Field("FORMATO", _format)); var levelField = PageFactory.Field("COMPRESIÓN", _level); Grid.SetColumn(levelField, 1); formatPanel.Children.Add(levelField);
        Grid.SetRow(formatPanel, 4); Grid.SetColumnSpan(formatPanel, 2); fields.Children.Add(formatPanel);
        var typePanel = new StackPanel { Spacing = 6 }; typePanel.Children.Add(PageFactory.Label("TIPO DE COPIA"));
        typePanel.Children.Add(_kind);
        var retentionField = PageFactory.Field("COPIAS A CONSERVAR", _retention);
        var options = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        options.Children.Add(typePanel); Grid.SetColumn(retentionField, 1); options.Children.Add(retentionField); Grid.SetRow(options, 5); Grid.SetColumnSpan(options, 2); fields.Children.Add(options);
        var preField = (FrameworkElement)ScriptField("SCRIPT ANTES DE LA COPIA", _preScript); Grid.SetRow(preField, 6); Grid.SetColumnSpan(preField, 2); fields.Children.Add(preField);
        var postField = (FrameworkElement)ScriptField("SCRIPT DESPUÉS DE LA COPIA", _postScript); Grid.SetRow(postField, 7); Grid.SetColumnSpan(postField, 2); fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); fields.Children.Add(postField);
        _kind.SelectionChanged += (_, _) => { if (_kind.SelectedIndex == 1) { _format.SelectedIndex = 0; _format.IsEnabled = false; } else _format.IsEnabled = true; };
        var add = PageFactory.Primary("Guardar y activar tarea", Save_Click); Grid.SetRow(add, 8); fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); fields.Children.Add(add);
        root.Children.Add(PageFactory.Card(fields));
        var schedulePanel = new StackPanel { Spacing = 8 };
        schedulePanel.Children.Add(PageFactory.Section("Programaciones guardadas", "Se almacenan en la configuración local de este equipo."));
        schedulePanel.Children.Add(_list);
        root.Children.Add(PageFactory.Card(schedulePanel));
        Content = root;
        LoadSchedules();
    }

    private void LoadSchedules()
    {
        _list.Items.Clear();
        foreach (var task in ScheduleService.LoadBackups()) _list.Items.Add(BuildRow(task));
    }
    private UIElement BuildRow(ScheduledBackup task)
    {
        var grid = new Grid { Padding = new Thickness(12, 10, 12, 10), ColumnSpacing = 10, Background = PageFactory.Brush("SurfaceAltBrush") };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = PageFactory.Brush("AccentSoftBrush"), Child = new FontIcon { Glyph = "\uE787", Foreground = PageFactory.Brush("AccentBrush"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        grid.Children.Add(icon);
        var details = new StackPanel { Spacing = 3 }; details.Children.Add(PageFactory.Text(task.Name, 12, true)); details.Children.Add(PageFactory.Text($"{task.Frequency} · {task.Time} · {task.Request.SourceLocation ?? task.Request.DatabaseName ?? "Base de datos"} · {task.Enabled switch { true => "Activa", false => "Pausada" }}", 10, false, "TextSecondaryBrush")); Grid.SetColumn(details, 1); grid.Children.Add(details);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var toggle = PageFactory.Secondary(task.Enabled ? "Pausar" : "Activar", (_, _) => { try { ScheduleService.SetBackupEnabled(task.Id, !task.Enabled); LoadSchedules(); } catch (Exception ex) { ShowError(ex.Message); } }); actions.Children.Add(toggle);
        var remove = PageFactory.Secondary("Eliminar", (_, _) => { ScheduleService.RemoveBackup(task.Id); LoadSchedules(); }); actions.Children.Add(remove); Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        return grid;
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_source.Text) || string.IsNullOrWhiteSpace(_destination.Text) || !TimeOnly.TryParse(_time.Text, out _)) { ShowError("Indica nombre, origen, destino y una hora válida (HH:mm)."); return; }
        if (_format.SelectedIndex == 0 && _level.SelectedIndex < 0) { ShowError("Selecciona un nivel de compresión."); return; }
        try
        {
            if (!int.TryParse(_retention.Text, out var retention) || retention < 1) { ShowError("El número de copias a conservar debe ser al menos 1."); return; }
            var kind = _kind.SelectedIndex == 1 ? BackupKind.Differential : BackupKind.Full;
            var request = new BackupRequest(_name.Text.Trim(), new[] { _source.Text.Trim() }, _destination.Text.Trim(), _format.SelectedIndex == 0 ? CompressionKind.Zip : CompressionKind.None, _level.SelectedIndex switch { 1 => CompressionLevel.Fast, 2 => CompressionLevel.Maximum, _ => CompressionLevel.Balanced }, null, SourceLocation: _source.Text.Trim(), Kind: kind, RetentionCount: retention, PreScript: _preScript.Text.Trim(), PostScript: _postScript.Text.Trim());
            var task = new ScheduledBackup(Guid.NewGuid(), _name.Text.Trim(), request, _frequency.SelectedItem?.ToString() ?? "Todos los días", _time.Text.Trim(), _enabled.IsChecked == true);
            ScheduleService.AddBackup(task);
            _name.Text = ""; LoadSchedules();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowError(ex.Message);
        }
    }

    private async void ShowError(string message) => await new ContentDialog { Title = "No se pudo programar", Content = message, CloseButtonText = "Cerrar", XamlRoot = XamlRoot }.ShowAsync();

    private static UIElement ScriptField(string label, TextBox input)
    {
        var panel = new StackPanel { Spacing = 6 }; panel.Children.Add(PageFactory.Label(label));
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        row.Children.Add(input);
        var browse = PageFactory.Secondary("Examinar…", async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker(); picker.FileTypeFilter.Add(".ps1"); picker.FileTypeFilter.Add(".cmd"); picker.FileTypeFilter.Add(".bat");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow!));
            var file = await picker.PickSingleFileAsync(); if (file is not null) input.Text = file.Path;
        });
        Grid.SetColumn(browse, 1); row.Children.Add(browse); panel.Children.Add(row); return panel;
    }
}
