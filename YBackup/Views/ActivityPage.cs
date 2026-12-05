using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using YBackup.Services;

namespace YBackup.Views;

public sealed class ActivityPage : UserControl
{
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.None, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };
    public ActivityPage()
    {
        var root = new StackPanel { Spacing = 14, MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        header.Children.Add(PageFactory.Text("El registro conserva los eventos y errores de las copias y restauraciones.", 12, false, "TextSecondaryBrush"));
        var export = PageFactory.Secondary("Exportar / enviar por correo…", Export_Click); Grid.SetColumn(export, 1); header.Children.Add(export); root.Children.Add(header);
        var panel = new StackPanel { Spacing = 8 }; panel.Children.Add(PageFactory.Section("Eventos recientes")); panel.Children.Add(_list); root.Children.Add(PageFactory.Card(panel));
        Content = root; Refresh();
    }
    private void Refresh()
    {
        _list.Items.Clear();
        foreach (var entry in ActivityLog.Entries)
        {
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 9, 4, 9), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
            grid.Children.Add(PageFactory.Text(entry.TimestampText, 10, false, "TextSecondaryBrush"));
            var details = new StackPanel { Spacing = 3 }; details.Children.Add(PageFactory.Text($"{entry.Operation} · {entry.Level}", 11, true, entry.Level == "Error" ? "RedBrush" : "TextPrimaryBrush")); details.Children.Add(PageFactory.Text(entry.Message, 11, false, "TextSecondaryBrush")); Grid.SetColumn(details, 1); grid.Children.Add(details);
            _list.Items.Add(grid);
        }
        if (_list.Items.Count == 0) _list.Items.Add(PageFactory.Text("Todavía no hay eventos registrados. Tus futuras copias aparecerán aquí.", 12, false, "TextSecondaryBrush"));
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
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(PageFactory.Text($"El registro se guardó en:\n{file.Path}\n\nPuedes abrir un mensaje nuevo con el archivo preparado para adjuntarlo.", 12));
        var email = PageFactory.Input("destinatario@ejemplo.com"); content.Children.Add(email);
        var send = PageFactory.Secondary("Abrir correo", async (_, _) => { await ActivityLog.SendByEmailAsync(email.Text, file.Path); }); content.Children.Add(send);
        var dialog = new ContentDialog { Title = "Registro exportado", Content = content, CloseButtonText = "Cerrar", XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }
}
