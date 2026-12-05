using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;
using YBackup.Views;

namespace YBackup;

public sealed partial class MainWindow : Window
{
    private bool _sidebarCollapsed;
    private readonly Dictionary<string, (string Title, string Subtitle)> _pages = new()
    {
        ["Inicio"] = ("Buenos días, Antonio", "Aquí tienes el estado de tus copias de seguridad."),
        ["Copias"] = ("Copias de seguridad", "Organiza qué quieres proteger y dónde guardar tus copias."),
        ["Restaurar"] = ("Restaurar archivos", "Recupera una copia anterior de tus archivos o bases de datos."),
        ["Programación"] = ("Programación", "Automatiza tus copias para que siempre estén al día."),
        ["Actividad"] = ("Registro de actividad", "Consulta los detalles de cada copia, restauración y tarea."),
        ["Destinos"] = ("Destinos de almacenamiento", "Gestiona dónde se guardan tus copias de seguridad."),
        ["Ajustes"] = ("Ajustes", "Personaliza la protección y el comportamiento de YBackup.")
    };

    public MainWindow()
    {
        InitializeComponent();
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new SizeInt32(1440, 940));
        appWindow.TitleBar.ExtendsContentIntoTitleBar = false;
        appWindow.Title = "YBackup — Protección de datos";
        AppRoot.RequestedTheme = LoadTheme();
        ThemeIcon.Glyph = LoadTheme() == ElementTheme.Dark ? "\uE708" : "\uE793";
        UpdateSidebar();
    }

    private static ElementTheme LoadTheme()
    {
        var saved = Services.Preferences.Get("Theme", "Default");
        return saved switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } || !_pages.TryGetValue(key, out var page)) return;
        BreadcrumbText.Text = key == "Inicio" ? "Resumen" : page.Title;
        PageTitle.Text = page.Title;
        PageSubtitle.Text = page.Subtitle;
        foreach (var button in FindButtons(AppRoot))
        {
            var selected = Equals(button.Tag, key);
            button.Background = selected ? (Brush)Application.Current.Resources["AccentSoftBrush"] : new SolidColorBrush(Colors.Transparent);
            button.Foreground = selected ? (Brush)Application.Current.Resources["AccentBrush"] : (Brush)Application.Current.Resources["TextSecondaryBrush"];
        }
        OverlayHost.Content = key == "Inicio" ? null : CreatePage(key);
        OverlayHost.Visibility = key == "Inicio" ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        UpdateSidebar();
    }

    private void UpdateSidebar()
    {
        SidebarColumn.Width = new GridLength(_sidebarCollapsed ? 68 : 252);
        var textVisibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceHeading.Visibility = textVisibility;
        SystemHeading.Visibility = textVisibility;
        SidebarBrandText.Visibility = textVisibility;
        foreach (var button in new[] { NavHome, NavBackups, NavRestore, NavSchedule, NavActivity, NavDestinations, NavSettings })
        {
            if (button.Content is not StackPanel content) continue;
            foreach (var item in content.Children)
                if (item is TextBlock label) label.Visibility = textVisibility;
            button.HorizontalContentAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            content.HorizontalAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        }
        SidebarStatus.Visibility = textVisibility;
        CollapseSidebarButton.Visibility = textVisibility;
        CollapseSidebarButton.Content = _sidebarCollapsed ? "" : "";
        ToolTipService.SetToolTip(CollapseSidebarButton, _sidebarCollapsed ? "Expandir menú lateral" : "Contraer menú lateral");
        SidebarBrand.Margin = _sidebarCollapsed ? new Thickness(0) : new Thickness(0, 0, 42, 0);
        SidebarBrand.HorizontalAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        if (Sidebar.Child is Grid sidebarGrid) sidebarGrid.Padding = _sidebarCollapsed ? new Thickness(12, 24, 12, 18) : new Thickness(22, 24, 18, 18);
    }

    private static IEnumerable<Button> FindButtons(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Button button && button.Tag is string) yield return button;
            foreach (var nested in FindButtons(child)) yield return nested;
        }
    }

    private UIElement? CreatePage(string key) => key switch
    {
        "Copias" => new BackupPage(RunBackupAsync),
        "Restaurar" => new RestorePage(RestoreAsync),
        "Programación" => new SchedulePage(),
        "Actividad" => new ActivityPage(),
        "Destinos" => new DestinationsPage(),
        "Ajustes" => new SettingsPage(ThemeChanged),
        _ => null
    };

    private void NewBackup_Click(object sender, RoutedEventArgs e) => ShowPage("Copias");
    private void Restore_Click(object sender, RoutedEventArgs e) => ShowPage("Restaurar");
    private void Logs_Click(object sender, RoutedEventArgs e) => ShowPage("Actividad");
    private void Schedules_Click(object sender, RoutedEventArgs e) => ShowPage("Programación");
    private void Destinations_Click(object sender, RoutedEventArgs e) => ShowPage("Destinos");
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowPage("Ajustes");
    private async void Help_Click(object sender, RoutedEventArgs e) => await ShowDialog("YBackup", "Configura un origen y un destino para comenzar. Tus copias ZIP pueden protegerse con AES-256.");

    private void ShowPage(string key)
    {
        foreach (var button in FindButtons(AppRoot))
            if (Equals(button.Tag, key)) { Nav_Click(button, new RoutedEventArgs()); return; }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var current = AppRoot.ActualTheme;
        var next = current == ElementTheme.Light ? ElementTheme.Dark : ElementTheme.Light;
        AppRoot.RequestedTheme = next;
        Services.Preferences.Set("Theme", next.ToString());
        ThemeIcon.Glyph = next == ElementTheme.Dark ? "\uE708" : "\uE793";
    }

    private void ThemeChanged(ElementTheme theme)
    {
        AppRoot.RequestedTheme = theme;
        Services.Preferences.Set("Theme", theme.ToString());
        ThemeIcon.Glyph = theme == ElementTheme.Dark ? "\uE708" : "\uE793";
    }

    private async Task RunBackupAsync(BackupRequest request)
    {
        var result = await Services.BackupService.CreateAsync(request, line => DispatcherQueue.TryEnqueue(() => Services.ActivityLog.Add(line)));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherQueue.TryEnqueue(async () =>
        {
            await ShowDialog(result.Success ? "Copia completada" : "No se pudo completar", result.Message);
            completion.SetResult();
        });
        await completion.Task;
    }

    private async Task RestoreAsync(string archivePath, string destination, string? password, IReadOnlySet<string>? selected)
    {
        var result = await Services.BackupService.RestoreAsync(archivePath, destination, password, selected);
        await ShowDialog(result.Success ? "Restauración completada" : "No se pudo restaurar", result.Message);
    }

    private async Task ShowDialog(string title, string message)
    {
        var dialog = new ContentDialog { Title = title, Content = message, CloseButtonText = "Entendido", XamlRoot = Content.XamlRoot };
        await dialog.ShowAsync();
    }
}
