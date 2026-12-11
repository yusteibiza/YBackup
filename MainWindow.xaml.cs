using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;
using WinRT.Interop;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using Windows.Storage.Pickers;
using YBackup.Services;
using YBackup.Views;

namespace YBackup;

public sealed partial class MainWindow : Window
{
    private const int DwmwaBorderColor = 34;
    private static readonly TimeSpan BackupWarningAge = TimeSpan.FromDays(7);
    internal static ElementTheme ActiveTheme { get; private set; } = ElementTheme.Default;

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref uint value, int valueSize);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetKeyState(int virtualKey);

    private bool _sidebarCollapsed;
    private double _interfaceZoom = 1d;
    private int _zoomChangeVersion;
    private string _selectedNavKey = "Inicio";
    private BackupPage? _backupPage;
    private AppWindow _appWindow = null!;
    private bool _restoringWindowBounds;
    private string? _lastSavedBounds;
    private ScheduledBackup[] _dashboardSchedules = [];
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _windowBoundsSaveTimer;
    private readonly Dictionary<string, (string Title, string Subtitle)> _pages = new()
    {
        ["Inicio"] = ("Resumen", "Aquí tienes el estado de tus copias de seguridad."),
        ["Copias"] = ("Copias de seguridad", "Organiza qué quieres proteger y dónde guardar tus copias."),
        ["Restaurar"] = ("Restaurar archivos", "Recupera una copia anterior de tus archivos o bases de datos."),
        ["Tareas"] = ("Tareas de copia", "Crea y administra tareas independientes, cada una con su propia configuración."),
        ["Actividad"] = ("Registro de actividad", "Consulta los detalles de cada copia, restauración y tarea."),
        ["Destinos"] = ("Destinos de almacenamiento", "Gestiona dónde se guardan tus copias de seguridad."),
        ["Ajustes"] = ("Ajustes", "Personaliza la protección y el comportamiento de YBackup.")
    };

    public MainWindow()
    {
        LocalizationService.SetLanguage(Preferences.Get("Language", "es"));
        InitializeComponent();
        AppRoot.Loaded += (_, _) => ApplyCurrentLanguage();
        ApplyCurrentLanguage();
        foreach (var button in new[] { DashboardLogsButton, DashboardManageButton, DashboardAddDestinationButton })
        {
            button.PointerEntered += DashboardButton_PointerEntered;
            button.PointerExited += DashboardButton_PointerExited;
        }
        PageTitle.Text = GetHomeGreeting();
        var greetingTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        greetingTimer.Interval = TimeSpan.FromMinutes(1);
        greetingTimer.Tick += (_, _) =>
        {
            if (_selectedNavKey != "Inicio") return;
            PageTitle.Text = GetHomeGreeting();
            RefreshOverdueBackupAlert();
        };
        Closed += (_, _) => greetingTimer.Stop();
        greetingTimer.Start();
        foreach (var description in new[]
        {
            DestinationLocalValue, DestinationOneDriveValue, DestinationGoogleDriveValue,
            ScheduleSummaryDetail
        })
            description.FontSize += 2;
        foreach (var detail in new[] { BackupCountDetail, StorageDetail, NextRunDetail, SystemStatusDetail })
            detail.FontSize = 11;
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        RestoreWindowBounds(windowId);
        _windowBoundsSaveTimer = DispatcherQueue.CreateTimer();
        _windowBoundsSaveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _windowBoundsSaveTimer.IsRepeating = false;
        _windowBoundsSaveTimer.Tick += (_, _) => SaveWindowBounds();
        _appWindow.Changed += (_, args) =>
        {
            if (!_restoringWindowBounds && (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange))
            {
                _windowBoundsSaveTimer.Stop();
                _windowBoundsSaveTimer.Start();
            }
        };
        Closed += (_, _) => { _windowBoundsSaveTimer.Stop(); SaveWindowBounds(); };
        _appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragRegion);
        _appWindow.Title = "YBackup — Protección de datos";
        try { _appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "YBackup.ico")); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { }
        AppRoot.RequestedTheme = LoadTheme();
        MainScrollViewer.ZoomMode = ZoomMode.Enabled;
        MainScrollViewer.MinZoomFactor = 0.9f;
        MainScrollViewer.MaxZoomFactor = 1.25f;
        ScrollWheelSupport.Attach(MainScrollViewer);
        MainScrollViewer.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(MainScrollViewer_PointerWheelChanged), true);
        AppRoot.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(AppRoot_KeyDown), true);
        AppRoot.SizeChanged += (_, _) => ApplyChromeZoom();
        Sidebar.SizeChanged += (_, _) => ApplyChromeZoom();
        ContentColumn.SizeChanged += (_, _) => ApplyChromeZoom();
        MainScrollViewer.Loaded += (_, _) => ApplyInterfaceZoom(LoadInterfaceZoom());
        ActiveTheme = AppRoot.ActualTheme;
        PageFactory.ApplyAccent(Services.Preferences.Get("Accent", "Default"));
        NewTaskButton.Resources["ButtonBackgroundPointerOver"] = Brush("PrimaryButtonPointerOverBrush");
        NewTaskButton.Resources["ButtonBackgroundPressed"] = Brush("PrimaryButtonPressedBrush");
        NewTaskButton.Resources["ButtonForegroundPointerOver"] = Brush("PrimaryButtonForegroundBrush");
        NewTaskButton.Resources["ButtonForegroundPressed"] = Brush("PrimaryButtonForegroundBrush");
        ThemeIcon.Glyph = AppRoot.ActualTheme == ElementTheme.Dark ? "\uE708" : "\uE793";
        AppRoot.ActualThemeChanged += (_, _) =>
        {
            ActiveTheme = AppRoot.ActualTheme;
            PageFactory.RefreshThemeBrushes(ActiveTheme);
            ApplyNavigationTheme();
            ApplyTitleBarTheme(ActiveTheme);
        };
        ApplyTitleBarTheme(AppRoot.ActualTheme);
        Activated += (_, _) => ApplyTitleBarTheme(ActiveTheme);
        foreach (var button in new[] { NavHome, NavBackups, NavRestore, NavSchedule, NavActivity, NavDestinations, NavSettings })
        {
            // Scope hover and pressed brushes to navigation buttons. Let the
            // template own pointer states; setting Background in pointer events
            // races its animation and flashes the default light brush in dark mode.
            button.Resources["ButtonBackgroundPointerOver"] = Brush("NavHoverBrush");
            button.Resources["ButtonBackgroundPressed"] = Brush("NavHoverBrush");
        }
        UpdateSidebar();
        RefreshDashboard();
    }

    internal Task ShowCenteredModalAsync(string title, FrameworkElement body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay = new Grid
        {
            Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(112, 0, 0, 0)),
            RequestedTheme = ActiveTheme,
            IsTabStop = true
        };
        var panel = new Border
        {
            Width = 600,
            Margin = new Thickness(20),
            Background = Brush("SurfaceBrush"),
            BorderBrush = Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var layout = new Grid { RowSpacing = 16, RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }, new RowDefinition { Height = GridLength.Auto } } };
        var heading = new TextBlock { Text = Services.LocalizationService.Translate(title), FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("TextPrimaryBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
        layout.Children.Add(heading);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        var footer = new Button
        {
            Content = Services.LocalizationService.Translate("Cerrar"),
            MinWidth = 160,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)Application.Current.Resources["PrimaryButtonStyle"]
        };
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        panel.Child = layout;
        overlay.Children.Add(panel);
        Grid.SetRowSpan(overlay, 2);
        Grid.SetColumnSpan(overlay, 2);
        void Close()
        {
            AppRoot.Children.Remove(overlay);
            completion.TrySetResult();
        }
        footer.Click += (_, _) => Close();
        overlay.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Escape) { args.Handled = true; Close(); }
        };
        AppRoot.Children.Add(overlay);
        overlay.Focus(FocusState.Programmatic);
        return completion.Task;
    }

    private void RestoreWindowBounds(WindowId windowId)
    {
        var fallbackSize = new SizeInt32(1440, 940);
        var display = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest);
        var work = display.WorkArea;
        var size = fallbackSize;
        var position = new PointInt32(work.X + Math.Max(0, (work.Width - fallbackSize.Width) / 2), work.Y + Math.Max(0, (work.Height - fallbackSize.Height) / 2));
        var saved = Services.Preferences.Get("Window.Bounds", "").Split(',');
        if (saved.Length == 4 && int.TryParse(saved[0], out var x) && int.TryParse(saved[1], out var y) && int.TryParse(saved[2], out var width) && int.TryParse(saved[3], out var height))
        {
            width = Math.Clamp(width, 900, Math.Max(900, work.Width));
            height = Math.Clamp(height, 640, Math.Max(640, work.Height));
            var visible = x < work.X + work.Width - 160 && x + width > work.X + 160 && y < work.Y + work.Height - 120 && y + height > work.Y + 120;
            if (visible)
            {
                size = new SizeInt32(width, height);
                var minX = work.X - width + 160;
                var maxX = work.X + work.Width - 160;
                var minY = work.Y - height + 120;
                var maxY = work.Y + work.Height - 120;
                position = new PointInt32(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
            }
        }
        _restoringWindowBounds = true;
        _appWindow.MoveAndResize(new RectInt32(position.X, position.Y, size.Width, size.Height), display);
        if (bool.TryParse(Services.Preferences.Get("Window.Maximized", "false"), out var wasMaximized) && wasMaximized && _appWindow.Presenter is OverlappedPresenter presenter)
            presenter.Maximize();
        _restoringWindowBounds = false;
        _lastSavedBounds = $"{position.X},{position.Y},{size.Width},{size.Height}";
    }

    private void SaveWindowBounds()
    {
        try
        {
            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                var maximized = presenter.State == OverlappedPresenterState.Maximized;
                if (bool.TryParse(Services.Preferences.Get("Window.Maximized", "false"), out var wasMaximized) != maximized || wasMaximized != maximized)
                    Services.Preferences.Set("Window.Maximized", maximized.ToString(CultureInfo.InvariantCulture));
                if (presenter.State != OverlappedPresenterState.Restored) return;
            }
            var position = _appWindow.Position;
            var size = _appWindow.Size;
            if (size.Width < 900 || size.Height < 640) return;
            var value = $"{position.X},{position.Y},{size.Width},{size.Height}";
            if (value == _lastSavedBounds) return;
            Services.Preferences.Set("Window.Bounds", value);
            _lastSavedBounds = value;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException) { }
    }

    internal void ResetWindowBounds()
    {
        _windowBoundsSaveTimer?.Stop();
        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest);
        var work = display.WorkArea;
        var width = Math.Min(1440, work.Width);
        var height = Math.Min(940, work.Height);
        var x = work.X + Math.Max(0, (work.Width - width) / 2);
        var y = work.Y + Math.Max(0, (work.Height - height) / 2);
        if (_appWindow.Presenter is OverlappedPresenter presenter && presenter.State != OverlappedPresenterState.Restored)
            presenter.Restore();
        _restoringWindowBounds = true;
        _appWindow.MoveAndResize(new RectInt32(x, y, width, height), display);
        _restoringWindowBounds = false;
        Services.Preferences.Set("Window.Bounds", $"{x},{y},{width},{height}");
        Services.Preferences.Set("Window.Maximized", "false");
        _lastSavedBounds = $"{x},{y},{width},{height}";
    }

    private void DashboardButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button button && Application.Current.Resources.TryGetValue("NavHoverBrush", out var brush) && brush is Brush hoverBrush)
            button.Background = hoverBrush;
    }

    private void DashboardButton_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button button)
            button.ClearValue(Control.BackgroundProperty);
    }

    private static ElementTheme LoadTheme()
    {
        var saved = Services.Preferences.Get("Theme", "Default");
        return saved switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
    }

    private void ApplyTitleBarTheme(ElementTheme theme)
    {
        var dark = theme == ElementTheme.Dark;
        // Keep the full-width separator below the native caption visibly dark
        // in dark mode; it is drawn by XAML and does not inherit DWM's frame color.
        TitleBarBottomLine.Background = new SolidColorBrush(dark
            ? global::Windows.UI.Color.FromArgb(255, 51, 51, 51)
            : global::Windows.UI.Color.FromArgb(255, 229, 229, 229));
        // Set the DWM frame independently of title-bar customization support;
        // this attribute controls the thin native outline around the window.
        var borderColor = dark ? 0x00333333u : 0x00E5E5E5u;
        try
        {
            var result = DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), DwmwaBorderColor, ref borderColor, sizeof(uint));
            if (result < 0) ActivityLog.Add($"No se pudo aplicar el color del marco DWM: 0x{result:X8}.", "Error", "Ventana");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        // The native title bar sits outside the XAML tree, so keep its colors
        // explicitly aligned with the effective WinUI theme.
        var background = dark ? global::Windows.UI.Color.FromArgb(255, 32, 32, 32) : global::Windows.UI.Color.FromArgb(255, 255, 255, 255);
        var inactiveBackground = dark ? global::Windows.UI.Color.FromArgb(255, 32, 32, 32) : global::Windows.UI.Color.FromArgb(255, 247, 247, 247);
        var foreground = dark ? Colors.White : global::Windows.UI.Color.FromArgb(255, 26, 26, 26);
        var inactiveForeground = dark ? global::Windows.UI.Color.FromArgb(255, 197, 197, 197) : global::Windows.UI.Color.FromArgb(255, 96, 96, 96);
        var hover = dark ? global::Windows.UI.Color.FromArgb(255, 58, 58, 58) : global::Windows.UI.Color.FromArgb(255, 229, 229, 229);
        var pressed = dark ? global::Windows.UI.Color.FromArgb(255, 72, 72, 72) : global::Windows.UI.Color.FromArgb(255, 215, 215, 215);
        var titleBar = _appWindow.TitleBar;
        titleBar.BackgroundColor = background;
        titleBar.ForegroundColor = foreground;
        titleBar.InactiveBackgroundColor = inactiveBackground;
        titleBar.InactiveForegroundColor = inactiveForeground;
        titleBar.ButtonBackgroundColor = background;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveBackgroundColor = inactiveBackground;
        titleBar.ButtonInactiveForegroundColor = inactiveForeground;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonPressedBackgroundColor = pressed;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } || !_pages.TryGetValue(key, out var page)) return;
        var changedPage = _selectedNavKey != key;
        _selectedNavKey = key;
        var showingTasks = key == "Tareas";
        var showDashboard = key == "Inicio";
        NewTaskButton.Visibility = showingTasks || showDashboard ? Visibility.Visible : Visibility.Collapsed;
        NewBackupButton.Visibility = showDashboard ? Visibility.Visible : Visibility.Collapsed;
        HeaderRestoreButton.Visibility = NewBackupButton.Visibility;
        BreadcrumbText.Text = key == "Inicio" ? "Resumen" : page.Title;
        PageTitle.Text = key == "Inicio" ? GetHomeGreeting() : page.Title;
        PageSubtitle.Text = page.Subtitle;
        ApplyNavigationTheme();
        DashboardMetrics.Visibility = showDashboard ? Visibility.Visible : Visibility.Collapsed;
        if (!showDashboard) OverdueBackupAlert.Visibility = Visibility.Collapsed;
        DashboardMiddle.Visibility = showDashboard ? Visibility.Visible : Visibility.Collapsed;
        DashboardBottom.Visibility = showDashboard ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            OverlayHost.Content = showDashboard ? null : CreatePage(key);
        }
        catch (Exception ex)
        {
            ActivityLog.Add($"No se pudo abrir la sección «{page.Title}»: {ex}", "Error", "Interfaz");
            OverlayHost.Content = BuildPageErrorContent(page.Title, ex.Message);
        }
        OverlayHost.Visibility = showDashboard ? Visibility.Collapsed : Visibility.Visible;
        if (showDashboard) RefreshDashboard();
        ApplyCurrentLanguage();
        if (changedPage && MainScrollViewer.VerticalOffset > 0)
            MainScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    private static string GetHomeGreeting()
    {
        var now = DateTime.Now;
        var salutation = now.Hour switch
        {
            >= 6 and < 12 => "Buenos días",
            >= 12 and < 20 => "Buenas tardes",
            _ => "Buenas noches"
        };
        var name = Environment.UserName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return salutation;
        name = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-záéíóúñ])(?=[A-ZÁÉÍÓÚÑ])", " ");
        name = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);
        return $"{salutation}, {name}";
    }

    private UIElement BuildPageErrorContent(string pageTitle, string error)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = $"No se pudo abrir «{pageTitle}».",
            FontSize = 17,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Brush("TextPrimaryBrush")
        });
        content.Children.Add(new TextBlock
        {
            Text = error,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondaryBrush")
        });
        var back = new Button { Content = "Volver al resumen" };
        back.Click += (_, _) => ShowPage("Inicio");
        content.Children.Add(back);
        return new Border
        {
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brush("SurfaceBrush"),
            BorderBrush = Brush("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(20),
            Child = content
        };
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        UpdateSidebar();
    }

    private void UpdateSidebar()
    {
        AppRoot.ColumnDefinitions[0].Width = new GridLength((_sidebarCollapsed ? 68 : 252) * _interfaceZoom);
        var textVisibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceHeading.Visibility = textVisibility;
        SystemHeading.Visibility = textVisibility;
        SidebarBrandText.Visibility = textVisibility;
        foreach (var label in new[] { NavHomeLabel, NavBackupsLabel, NavRestoreLabel, NavScheduleLabel, NavActivityLabel, NavDestinationsLabel, NavSettingsLabel })
            label.Visibility = textVisibility;
        foreach (var button in new[] { NavHome, NavBackups, NavRestore, NavSchedule, NavActivity, NavDestinations, NavSettings })
        {
            if (button.Content is not StackPanel content) continue;
            button.MinWidth = 0;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (_sidebarCollapsed)
            {
                button.Width = 44;
                button.Padding = new Thickness(0, 9, 0, 9);
            }
            else
            {
                button.Width = double.NaN;
                button.ClearValue(Control.PaddingProperty);
            }
            button.HorizontalContentAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            content.HorizontalAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            content.Spacing = _sidebarCollapsed ? 0 : 12;
        }
        SidebarStatus.Visibility = textVisibility;
        ToolTipService.SetToolTip(HeaderSidebarToggleButton, _sidebarCollapsed ? "Expandir menú lateral" : "Contraer menú lateral");
        SidebarBrand.HorizontalAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        SidebarContentBorder.Padding = _sidebarCollapsed ? new Thickness(12, 24, 12, 18) : new Thickness(20, 24, 20, 18);
        ApplyChromeZoom();
    }

    private void RefreshDashboard()
    {
        var entries = Services.ActivityLog.Entries.ToArray();
        var now = DateTime.Now;
        var completed = entries.Where(IsCompletedBackup).ToArray();
        var completedThisMonth = completed.Count(entry => entry.Timestamp.LocalDateTime.Year == now.Year && entry.Timestamp.LocalDateTime.Month == now.Month);
        BackupCountValue.Text = completed.Length.ToString("N0", CultureInfo.GetCultureInfo("es-ES"));
        BackupCountDetail.Text = completed.Length == 0 ? "Sin copias registradas" : $"{completedThisMonth} este mes";
        BackupCountDetail.Foreground = Brush(completed.Length > 0 ? "GreenBrush" : "TextSecondaryBrush");

        var destinations = GetDestinations();
        var destinationStatus = destinations.Select(item => Services.DestinationAvailability.Check(item.Path)).ToArray();
        var statusByPath = destinations
            .Select((item, index) => (Path: item.Path.Trim(), Status: destinationStatus[index]))
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Status, StringComparer.OrdinalIgnoreCase);
        var configuredDestinations = destinations
            .Where(item => !string.IsNullOrWhiteSpace(item.Path))
            .GroupBy(item => item.Path.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var availableDestinations = configuredDestinations.Where(item => statusByPath[item.Path.Trim()].Accessible).ToArray();
        long storedBytes = 0;
        var storedFiles = 0;
        foreach (var destination in availableDestinations)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(destination.Path, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetExtension(file).Equals(".backup", StringComparison.OrdinalIgnoreCase)) continue;
                    storedBytes += new FileInfo(file).Length;
                    storedFiles++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        StorageValue.Text = FormatBytes(storedBytes);
        StorageDetail.Text = $"{storedFiles} copias · {availableDestinations.Length} destinos disponibles";

        DestinationLocalValue.Text = DestinationLabel(destinations[0].Path, destinationStatus[0].Accessible);
        var oneDriveConnected = Services.CloudStorageService.IsConnected(Services.CloudProvider.OneDrive);
        var googleDriveConnected = Services.CloudStorageService.IsConnected(Services.CloudProvider.GoogleDrive);
        DestinationOneDriveValue.Text = CloudDestinationLabel(Services.CloudProvider.OneDrive, oneDriveConnected);
        DestinationGoogleDriveValue.Text = CloudDestinationLabel(Services.CloudProvider.GoogleDrive, googleDriveConnected);
        SetIndicator(DestinationLocalIndicator, destinationStatus[0].Accessible);
        SetIndicator(DestinationOneDriveIndicator, oneDriveConnected);
        SetIndicator(DestinationGoogleDriveIndicator, googleDriveConnected);

        var activeSchedules = Services.ScheduleService.LoadBackups().Where(task => task.Enabled).ToArray();
        _dashboardSchedules = activeSchedules;
        RefreshOverdueBackupAlert();
        var nextTask = activeSchedules
            .Select(task => (Task: task, Run: GetNextRun(task, now)))
            .OrderBy(item => item.Run)
            .FirstOrDefault();
        if (nextTask.Task is null)
        {
            NextRunValue.Text = "Sin programación";
            NextRunDetail.Text = "Añade una tarea programada";
            ScheduleSummaryTitle.Text = "No hay tareas activas";
            ScheduleSummaryDetail.Text = "Configura una programación";
            ScheduleSummaryStatus.Text = "—";
            ScheduleSummaryStatus.Foreground = Brush("TextSecondaryBrush");
        }
        else
        {
            NextRunValue.Text = FormatNextRun(nextTask.Run, now);
            NextRunDetail.Text = nextTask.Task.Name;
            ScheduleSummaryTitle.Text = nextTask.Task.Name;
            var weekdays = nextTask.Task.Frequency == "Cada semana"
                ? $" · {FormatWeekdays(nextTask.Task.WeekdayMask, nextTask.Task.CreatedAt == default ? now.DayOfWeek : nextTask.Task.CreatedAt.LocalDateTime.DayOfWeek)}"
                : string.Empty;
            ScheduleSummaryDetail.Text = $"{nextTask.Task.Frequency}{weekdays} · {nextTask.Task.Time}";
            ScheduleSummaryStatus.Text = "ACTIVA";
            ScheduleSummaryStatus.Foreground = Brush("GreenBrush");
        }

        var lastError = entries.FirstOrDefault(entry => entry.Level.Equals("Error", StringComparison.OrdinalIgnoreCase));
        var lastSuccessfulBackup = completed.FirstOrDefault();
        if (lastError is not null && (lastSuccessfulBackup is null || lastError.Timestamp >= lastSuccessfulBackup.Timestamp))
        {
            SystemStatusValue.Text = "Revisa el registro";
            SystemStatusDetail.Text = $"Último error · {lastError.TimestampText}";
            SystemStatusDetail.Foreground = Brush("OrangeBrush");
            SidebarStatusTitle.Text = "Hay una incidencia";
            SidebarStatusDetail.Text = "Consulta el registro de actividad";
            SetIndicator(SidebarStatusIndicator, false);
        }
        else if (lastSuccessfulBackup is { } lastBackup)
        {
            SystemStatusValue.Text = "Todo en orden";
            SystemStatusDetail.Text = $"Última copia correcta · {lastBackup.TimestampText}";
            SystemStatusDetail.Foreground = Brush("GreenBrush");
            SidebarStatusTitle.Text = "Protección activa";
            SidebarStatusDetail.Text = $"Última copia · {lastBackup.TimestampText}";
            SetIndicator(SidebarStatusIndicator, true);
        }
        else
        {
            SystemStatusValue.Text = "Sin actividad";
            SystemStatusDetail.Text = "Ejecuta tu primera copia de seguridad";
            SystemStatusDetail.Foreground = Brush("TextSecondaryBrush");
            SidebarStatusTitle.Text = "Aún no hay copias";
            SidebarStatusDetail.Text = "Crea una copia para empezar";
            SetIndicator(SidebarStatusIndicator, false);
        }

        RecentActivityItems.Children.Clear();
        if (entries.Length == 0)
        {
            RecentActivityItems.Children.Add(new TextBlock
            {
                Text = "Todavía no hay actividad. Cuando ejecutes una copia, aquí aparecerá su resultado.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = Brush("TextSecondaryBrush"),
                Margin = new Thickness(0, 12, 0, 4)
            });
            ApplyCurrentLanguage();
            return;
        }
        var recentEntries = entries.Take(3).ToArray();
        for (var index = 0; index < recentEntries.Length; index++)
        {
            var entry = recentEntries[index];
            RecentActivityItems.Children.Add(CreateActivityRow(entry));
            if (index < recentEntries.Length - 1)
                RecentActivityItems.Children.Add(new Border { Height = 1, Background = Brush("StrokeBrush") });
        }
        // Dashboard values and recent activity rows are rebuilt from live data;
        // reapply the chosen language after each refresh so those new controls
        // do not fall back to Spanish.
        ApplyCurrentLanguage();
    }

    private void RefreshOverdueBackupAlert()
    {
        if (_dashboardSchedules.Length == 0)
        {
            OverdueBackupAlert.Visibility = Visibility.Collapsed;
            return;
        }

        IReadOnlyDictionary<Guid, DateTimeOffset> lastSuccesses;
        try { lastSuccesses = TaskRunHistory.GetLastSuccessfulCompletions(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // A failed read cannot establish that a backup is overdue.
            OverdueBackupAlert.Visibility = Visibility.Collapsed;
            return;
        }

        var cutoff = DateTimeOffset.UtcNow - BackupWarningAge;
        var overdue = _dashboardSchedules
            .Select(task => (Task: task, LastSuccess: lastSuccesses.GetValueOrDefault(task.Id)))
            .Select(item => (item.Task, item.LastSuccess, Since: item.LastSuccess == default ? item.Task.CreatedAt : item.LastSuccess))
            .Where(item => item.Since != default && item.Since <= cutoff)
            .OrderBy(item => item.Since)
            .ThenBy(item => item.Task.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => string.Format(
                LocalizationService.Translate(item.LastSuccess == default
                    ? "{0} · Sin ninguna copia correcta registrada"
                    : "{0} · Última copia correcta el {1:g}"),
                item.Task.Name, item.LastSuccess.LocalDateTime))
            .ToArray();

        OverdueBackupAlert.IsOpen = overdue.Length > 0;
        OverdueBackupAlert.Visibility = overdue.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (overdue.Length == 0) return;
        OverdueBackupAlert.Title = LocalizationService.Translate("Aviso de copia atrasada");
        OverdueBackupAlert.Message = LocalizationService.Translate("Estas tareas llevan al menos siete días sin una copia correcta.");
        OverdueBackupDetails.Text = string.Join(Environment.NewLine, overdue);
    }

    private UIElement CreateActivityRow(ActivityEntry entry)
    {
        var isError = entry.Level.Equals("Error", StringComparison.OrdinalIgnoreCase);
        var iconBrush = Brush(isError ? "OrangeBrush" : "GreenBrush");
        var row = new Grid { Padding = new Thickness(0, 12, 0, 12), ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            Background = Brush(isError ? "OrangeSoftBrush" : "GreenSoftBrush"),
            Child = new FontIcon
            {
                Glyph = isError ? "\uE783" : "\uE73E",
                FontSize = 14,
                Foreground = iconBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        row.Children.Add(icon);
        var detail = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        detail.Children.Add(new TextBlock { Text = entry.Operation, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("TextPrimaryBrush") });
        detail.Children.Add(new TextBlock
        {
            Text = $"{entry.TimestampText} · {entry.Message}",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            Foreground = Brush("TextSecondaryBrush")
        });
        Grid.SetColumn(detail, 1);
        row.Children.Add(detail);
        var state = new TextBlock
        {
            Text = isError ? "Error" : entry.Level,
            FontSize = 11,
            Foreground = iconBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        };
        Grid.SetColumn(state, 2);
        row.Children.Add(state);
        return row;
    }

    private (string Name, string Path)[] GetDestinations() =>
    [
        ("Disco local", Services.Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"))),
        ("OneDrive", Services.Preferences.Get("Destination.OneDrivePath", "")),
        ("Google Drive", Services.Preferences.Get("Destination.GoogleDrivePath", ""))
    ];

    private static bool IsCompletedBackup(ActivityEntry entry) =>
        !entry.Level.Equals("Error", StringComparison.OrdinalIgnoreCase) &&
        entry.Message.Contains("completad", StringComparison.OrdinalIgnoreCase) &&
        (entry.Operation.Contains("Copia", StringComparison.OrdinalIgnoreCase) || entry.Operation.Contains("Tarea", StringComparison.OrdinalIgnoreCase));

    private static DateTime GetNextRun(ScheduledBackup task, DateTime now)
    {
        var time = TimeOnly.TryParse(task.Time, out var parsed) ? parsed : new TimeOnly(22, 0);
        var anchorDate = task.CreatedAt == default ? now : task.CreatedAt.LocalDateTime;
        var candidate = now.Date.Add(time.ToTimeSpan());
        if (task.Frequency == "Cada semana")
        {
            var daysOfWeek = task.WeekdayMask == 0 ? 1 << (int)anchorDate.DayOfWeek : task.WeekdayMask;
            for (var offset = 0; offset < 7; offset++)
            {
                var next = now.Date.AddDays(offset).Add(time.ToTimeSpan());
                if (next > now && (daysOfWeek & (1 << (int)next.DayOfWeek)) != 0) return next;
            }
            return now.Date.AddDays(7).Add(time.ToTimeSpan());
        }
        else if (task.Frequency == "Cada mes")
        {
            candidate = GetMonthlyRun(now.Year, now.Month, anchorDate.Day, time);
            if (candidate <= now)
            {
                var nextMonth = now.AddMonths(1);
                candidate = GetMonthlyRun(nextMonth.Year, nextMonth.Month, anchorDate.Day, time);
            }
        }
        else if (candidate <= now) candidate = candidate.AddDays(1);
        return candidate;
    }

    private static DateTime GetMonthlyRun(int year, int month, int requestedDay, TimeOnly time)
    {
        var day = Math.Min(requestedDay, DateTime.DaysInMonth(year, month));
        return new DateTime(year, month, day).Add(time.ToTimeSpan());
    }

    private static string FormatNextRun(DateTime run, DateTime now)
    {
        var culture = CultureInfo.CurrentCulture;
        var day = run.Date == now.Date ? "Hoy" : run.Date == now.Date.AddDays(1) ? "Mañana" : run.ToString("ddd d MMM", culture);
        day = LocalizationService.Translate(day);
        return $"{day}, {run:HH:mm}";
    }

    private static string FormatWeekdays(int mask, DayOfWeek fallbackDay)
    {
        if (mask == 0) mask = 1 << (int)fallbackDay;
        var days = new (DayOfWeek Day, string Label)[]
        {
            (DayOfWeek.Monday, "Lun"), (DayOfWeek.Tuesday, "Mar"), (DayOfWeek.Wednesday, "Mié"),
            (DayOfWeek.Thursday, "Jue"), (DayOfWeek.Friday, "Vie"), (DayOfWeek.Saturday, "Sáb"), (DayOfWeek.Sunday, "Dom")
        };
        return string.Join(", ", days.Where(day => (mask & (1 << (int)day.Day)) != 0).Select(day => LocalizationService.Translate(day.Label)));
    }

    private static string DestinationLabel(string path, bool accessible) =>
        string.IsNullOrWhiteSpace(path) ? "Carpeta no configurada" : accessible ? path : "Ruta configurada · no disponible";

    private static string CloudDestinationLabel(Services.CloudProvider provider, bool connected)
    {
        if (!connected) return "Cuenta no conectada";
        var path = Services.CloudStorageService.GetDestinationPath(provider);
        return $"{path} · Cuenta autorizada";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = -1;
        do { value /= 1024; unit++; } while (value >= 1024 && unit < units.Length - 1);
        return $"{value:0.#} {units[unit]}";
    }

    private static Brush Brush(string key) => PageFactory.Brush(key);

    private void ApplyNavigationTheme()
    {
        foreach (var button in FindButtons(AppRoot))
        {
            var selected = Equals(button.Tag, _selectedNavKey);
            var stateBrush = selected ? Brush("AccentSoftBrush") : Brush("NavHoverBrush");
            button.Resources["ButtonBackgroundPointerOver"] = stateBrush;
            button.Resources["ButtonBackgroundPressed"] = stateBrush;
            button.Resources["ButtonBackgroundFocused"] = stateBrush;
            button.Background = selected ? Brush("AccentSoftBrush") : new SolidColorBrush(Colors.Transparent);
            button.Foreground = selected ? Brush("AccentBrush") : Brush("TextSecondaryBrush");
        }
    }

    private static void SetIndicator(Microsoft.UI.Xaml.Shapes.Ellipse indicator, bool ready) =>
        indicator.Fill = Brush(ready ? "GreenBrush" : "TextSecondaryBrush");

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
        "Copias" => _backupPage ??= new BackupPage(RunBackupAsync),
        "Restaurar" => new RestorePage(RestoreAsync),
        "Tareas" => new SchedulePage(),
        "Actividad" => new ActivityPage(),
        "Destinos" => new DestinationsPage(),
        "Ajustes" => new SettingsPage(ThemeChanged, ChangeInterfaceZoom, ResetWindowBounds, ChangeLanguage),
        _ => null
    };

    private void NewBackup_Click(object sender, RoutedEventArgs e) => ShowPage("Copias");
    private void NewTask_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNavKey != "Tareas") ShowPage("Tareas");
        if (OverlayHost.Content is not SchedulePage page) return;
        if (page.IsLoaded)
        {
            page.StartNewTask();
            return;
        }

        page.Loaded += StartWhenLoaded;
        void StartWhenLoaded(object sender, RoutedEventArgs args)
        {
            page.Loaded -= StartWhenLoaded;
            page.StartNewTask();
        }
    }
    private void Restore_Click(object sender, RoutedEventArgs e) => ShowPage("Restaurar");
    private void Logs_Click(object sender, RoutedEventArgs e) => ShowPage("Actividad");
    private void Schedules_Click(object sender, RoutedEventArgs e) => ShowPage("Tareas");
    private void Destinations_Click(object sender, RoutedEventArgs e) => ShowPage("Destinos");
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowPage("Ajustes");
    private async void Help_Click(object sender, RoutedEventArgs e) => await ShowGeneralHelpAsync();

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var application = typeof(MainWindow).Assembly;
        var version = application.GetName().Version;
        var releaseVersion = application.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? version?.ToString(3);
        var build = application.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var configuration = application.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;

        var identity = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
            Children =
            {
                new Image
                {
                    Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/Square150x150Logo.png")),
                    Width = 60,
                    Height = 60
                },
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 3,
                    Children =
                    {
                        PageFactory.Text("YBackup", 24, true),
                        PageFactory.Text("Copias de seguridad para Windows", 12, false, "TextSecondaryBrush")
                    }
                }
            }
        };
        var details = new Grid
        {
            ColumnSpacing = 18,
            RowSpacing = 10,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }
        };
        (string Label, string Value)[] rows =
        [
            ("Versión", releaseVersion ?? "—"),
            ("Compilación", string.IsNullOrEmpty(configuration) ? build ?? "—" : $"{build} · {configuration}"),
            ("Plataforma", $"Windows · WinUI 3 · {RuntimeInformation.ProcessArchitecture}"),
            ("Entorno de ejecución", RuntimeInformation.FrameworkDescription)
        ];
        foreach (var (label, value) in rows)
        {
            var row = details.RowDefinitions.Count;
            details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = PageFactory.Text(label, 12, false, "TextSecondaryBrush");
            Grid.SetRow(caption, row);
            details.Children.Add(caption);
            var field = PageFactory.Text(value, 12);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            details.Children.Add(field);
        }

        var dialog = new ContentDialog
        {
            Title = "Acerca de YBackup",
            Content = new StackPanel { Spacing = 18, Children = { identity, PageFactory.Card(details, new Thickness(14)) } },
            CloseButtonText = "Cerrar",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActiveTheme,
            XamlRoot = AppRoot.XamlRoot
        };
        await dialog.PrepareForLanguage().ShowAsync();
    }

    internal Task ShowMailHelpAsync() => ShowGeneralHelpAsync(HelpContent.MailForLanguage(LocalizationService.Language));

    private async Task ShowGeneralHelpAsync(IReadOnlyList<(string Title, string Body)>? sections = null)
    {
        sections ??= HelpContent.ForLanguage(LocalizationService.Language);
        var content = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var section in sections)
        {
            var panel = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };
            panel.Children.Add(new TextBlock { Text = section.Title, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextPrimaryBrush"), HorizontalAlignment = HorizontalAlignment.Stretch });
            panel.Children.Add(CreateHelpBodyElement(section.Body));
            content.Children.Add(new Border { Background = Brush("SurfaceAltBrush"), BorderBrush = Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Child = panel });
        }

        var printStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextSecondaryBrush"),
            Margin = new Thickness(4, 8, 4, 0),
            Visibility = Visibility.Collapsed
        };
        content.Children.Add(printStatus);
        var helpHeight = Math.Min(560, Math.Max(280, Content.XamlRoot.Size.Height * 0.65));
        var helpScroll = PageFactory.HelpScroll(content, helpHeight);
        var dialog = new ContentDialog
        {
            Title = "Ayuda de YBackup",
            Content = helpScroll,
            RequestedTheme = ActiveTheme,
            PrimaryButtonText = "Guardar como PDF…",
            SecondaryButtonText = "Imprimir…",
            CloseButtonText = "Cerrar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        var printHelpRequested = false;
        var saveHelpRequested = false;
        dialog.Opened += (_, _) => helpScroll.Focus(FocusState.Programmatic);
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            saveHelpRequested = true;
            dialog.Hide();
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            printHelpRequested = true;
            dialog.Hide();
        };
        using (new HelpWheelInput(helpScroll))
            await dialog.PrepareForLanguage().ShowAsync();
        if (saveHelpRequested) await SaveHelpPdfAsync(sections);
        if (printHelpRequested) await PrintHelpAsync(sections);
    }

    private async Task SaveHelpPdfAsync(IReadOnlyList<(string Title, string Body)> sections)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"Ayuda-YBackup-{DateTime.Now:yyyyMMdd}" };
            picker.FileTypeChoices.Add("Documento PDF", new List<string> { ".pdf" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            // Render through WebView2 using the same HTML/CSS as the print
            // preview. Keep the rendering window alive and initialized while
            // WebView2 talks to the Windows print subsystem.
            var browser = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            var renderWindow = new Window { Title = "Generando PDF de la ayuda — YBackup", Content = browser };
            PositionHelpWindow(renderWindow.AppWindow);
            using var renderLifetime = new CancellationTokenSource();
            renderWindow.Closed += (_, _) => renderLifetime.Cancel();
            try
            {
                renderWindow.Activate();
                var core = await LoadHelpBrowserAsync(browser, sections, renderLifetime.Token);
                var printSettings = core.Environment.CreatePrintSettings();
                printSettings.ShouldPrintBackgrounds = true;
                var saved = await core.PrintToPdfAsync(file.Path, printSettings);
                if (!saved) throw new IOException("WebView2 no pudo crear el archivo PDF.");
            }
            catch (OperationCanceledException) when (renderLifetime.IsCancellationRequested) { return; }
            finally
            {
                if (!renderLifetime.IsCancellationRequested) renderWindow.Close();
            }
            try { await ShowDialog("Ayuda guardada", $"Se guardó el PDF en:\n{file.Path}"); }
            catch (Exception dialogError) { ActivityLog.Add($"PDF guardado en {file.Path}, pero no se pudo mostrar la confirmación: {dialogError.Message}", "Información", "Ayuda"); }
        }
        catch (Exception ex)
        {
            // Report the error without allowing a secondary dialog failure to
            // escape to the UI dispatcher and terminate the application.
            ActivityLog.Add($"No se pudo guardar el PDF de ayuda: {ex}", "Error", "Ayuda");
            try { await ShowDialog("No se pudo guardar la ayuda", ex.Message); }
            catch { ActivityLog.Add($"No se pudo guardar el PDF de ayuda: {ex}", "Error", "Ayuda"); }
        }
    }

    private async Task PrintHelpAsync(IReadOnlyList<(string Title, string Body)> sections)
    {
        Window? openPreview = null;
        using var previewLifetime = new CancellationTokenSource();
        try
        {
            var browser = new WebView2 { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            var title = new TextBlock { Text = LocalizationService.Translate("Vista previa de la ayuda"), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("TextPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center };
            var printButton = new Button { Content = LocalizationService.Translate("Elegir impresora…"), IsEnabled = false, MinWidth = 165, Height = 40, Margin = new Thickness(0, 0, 8, 0) };
            var directPrintButton = new Button { Content = LocalizationService.Translate("Imprimir directamente"), IsEnabled = false, MinWidth = 190, Height = 40, Margin = new Thickness(0, 0, 8, 0) };
            var closeButton = new Button { Content = LocalizationService.Translate("Cerrar"), MinWidth = 100, Height = 40 };
            var toolbar = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } }, Padding = new Thickness(20, 12, 20, 12), ColumnSpacing = 8, Background = Brush("SurfaceBrush") };
            toolbar.Children.Add(title);
            Grid.SetColumn(printButton, 1); toolbar.Children.Add(printButton);
            Grid.SetColumn(directPrintButton, 2); toolbar.Children.Add(directPrintButton);
            Grid.SetColumn(closeButton, 3); toolbar.Children.Add(closeButton);
            var layout = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } }, Background = Brush("CanvasBrush") };
            layout.Children.Add(toolbar);
            Grid.SetRow(browser, 1); layout.Children.Add(browser);
            var previewWindow = new Window { Title = LocalizationService.Translate("Vista previa de la ayuda") + " — YBackup", Content = layout };
            openPreview = previewWindow;
            var previewAppWindow = previewWindow.AppWindow;
            PositionHelpWindow(previewAppWindow);
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var dark = ActiveTheme == ElementTheme.Dark;
                var titleBar = previewAppWindow.TitleBar;
                var titleBackground = dark
                    ? global::Windows.UI.Color.FromArgb(255, 32, 32, 32)
                    : global::Windows.UI.Color.FromArgb(255, 255, 255, 255);
                var titleForeground = dark
                    ? Colors.White
                    : global::Windows.UI.Color.FromArgb(255, 26, 26, 26);
                titleBar.BackgroundColor = titleBackground;
                titleBar.InactiveBackgroundColor = titleBackground;
                titleBar.ForegroundColor = titleForeground;
                titleBar.InactiveForegroundColor = dark
                    ? global::Windows.UI.Color.FromArgb(255, 197, 197, 197)
                    : global::Windows.UI.Color.FromArgb(255, 96, 96, 96);
                titleBar.ButtonBackgroundColor = titleBackground;
                titleBar.ButtonInactiveBackgroundColor = titleBackground;
                titleBar.ButtonForegroundColor = titleForeground;
                titleBar.ButtonInactiveForegroundColor = titleBar.InactiveForegroundColor;
            }
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            previewWindow.Closed += (_, _) =>
            {
                openPreview = null;
                previewLifetime.Cancel();
                closed.TrySetResult();
            };
            closeButton.Click += (_, _) => previewWindow.Close();
            previewWindow.Activate();
            var core = await LoadHelpBrowserAsync(browser, sections, previewLifetime.Token);
            printButton.Click += (_, _) =>
            {
                printButton.IsEnabled = false;
                try
                {
                    previewWindow.Activate();
                    core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
                    ActivityLog.Add("Se abrió el selector de impresoras para la ayuda.", "Información", "Ayuda");
                }
                catch (Exception ex)
                {
                    ActivityLog.Add($"No se pudo abrir el selector de impresoras: {ex}", "Error", "Ayuda");
                    _ = ShowDialog("No se pudo abrir la lista de impresoras", ex.Message);
                }
                finally
                {
                    // ShowPrintUI returns after its native print dialog closes,
                    // whether the user printed or cancelled it.
                    printButton.IsEnabled = true;
                }
            };
            directPrintButton.Click += async (_, _) =>
            {
                printButton.IsEnabled = false;
                directPrintButton.IsEnabled = false;
                try
                {
                    var status = await core.PrintAsync(null);
                    if (status == CoreWebView2PrintStatus.Succeeded)
                    {
                        ActivityLog.Add("La ayuda se envió a la impresora predeterminada.", "Información", "Ayuda");
                    }
                    else
                    {
                        var message = status == CoreWebView2PrintStatus.PrinterUnavailable
                            ? "Windows no tiene una impresora predeterminada disponible. Configúrala en Ajustes > Bluetooth y dispositivos > Impresoras y escáneres."
                            : $"La impresión no se completó. Estado: {status}.";
                        ActivityLog.Add(message, "Error", "Ayuda");
                        await ShowDialog("No se pudo imprimir la ayuda", message);
                    }
                }
                catch (Exception ex)
                {
                    ActivityLog.Add($"No se pudo imprimir la ayuda: {ex}", "Error", "Ayuda");
                    await ShowDialog("No se pudo imprimir la ayuda", ex.Message);
                }
                finally
                {
                    printButton.IsEnabled = true;
                    directPrintButton.IsEnabled = true;
                }
            };
            printButton.IsEnabled = true;
            directPrintButton.IsEnabled = true;
            await closed.Task;
        }
        catch (OperationCanceledException) when (previewLifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            openPreview?.Close();
            ActivityLog.Add($"No se pudo imprimir la ayuda: {ex}", "Error", "Ayuda");
            await ShowDialog("No se pudo imprimir la ayuda", ex.Message);
        }
    }

    private void PositionHelpWindow(AppWindow window)
    {
        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest);
        var area = display.WorkArea;
        var width = Math.Min(1120, area.Width);
        var height = Math.Min(860, area.Height);
        window.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height), display);
    }

    private static async Task<CoreWebView2> LoadHelpBrowserAsync(WebView2 browser,
        IReadOnlyList<(string Title, string Body)> sections, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromSeconds(30);
        // The default profile can be next to YBackup.exe, where an installation
        // in Program Files cannot write for a standard user.
        var profile = Path.Combine(AppDataPaths.RootDirectory, "HelpWebView2");
        Directory.CreateDirectory(profile);
        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, profile, null)
            .AsTask().WaitAsync(timeout, cancellationToken);
        await browser.EnsureCoreWebView2Async(environment).AsTask().WaitAsync(timeout, cancellationToken);
        var core = browser.CoreWebView2 ?? throw new InvalidOperationException("No se pudo iniciar WebView2 para mostrar la ayuda.");

        var navigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void NavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (args.IsSuccess) navigation.TrySetResult();
            else navigation.TrySetException(new InvalidOperationException($"No se pudo cargar la ayuda en WebView2 ({args.WebErrorStatus})."));
        }

        core.NavigationCompleted += NavigationCompleted;
        try
        {
            core.NavigateToString(BuildHelpHtml(sections));
            await navigation.Task.WaitAsync(timeout, cancellationToken);
            return core;
        }
        finally
        {
            core.NavigationCompleted -= NavigationCompleted;
        }
    }

    private static string BuildHelpHtml(IReadOnlyList<(string Title, string Body)> sections)
    {
        var html = new StringBuilder("<!doctype html><html lang='es'><head><meta charset='utf-8'><style>");
        html.Append("*{box-sizing:border-box}body{font-family:'Segoe UI',Arial,sans-serif;color:#263444;margin:0;padding:38px;background:#f3f6fa}header{border-bottom:4px solid #0078d4;padding:0 0 18px;margin-bottom:24px}h1{font-size:30px;margin:0 0 6px}header p{margin:0;color:#586575;font-size:12px;letter-spacing:1.2px}section{background:#fff;border:1px solid #dce4ec;border-radius:10px;padding:17px 20px;margin:0 0 14px;break-inside:avoid}h2{font-size:17px;color:#075b9c;margin:0 0 10px;padding-bottom:8px;border-bottom:1px solid #e8edf2}ul,ol{margin:0;padding-left:22px}li{font-size:11.5pt;line-height:1.5;padding-left:3px;margin:0 0 5px}li::marker{color:#0078d4}footer{margin-top:24px;padding-top:10px;border-top:1px solid #dce4ec;color:#687586;font-size:9pt}@page{size:auto;margin:16mm} @media print{body{padding:0;background:#fff}section{box-shadow:none;border-color:#d6dde5}h2{color:#075b9c}}");
        html.Append("</style></head><body><header><h1>YBackup</h1><p>GUÍA DE USO · PROTECCIÓN DE DATOS</p></header>");
        foreach (var section in sections)
        {
            var steps = GetNumberedHelpSteps(section.Body);
            html.Append("<section><h2>").Append(System.Net.WebUtility.HtmlEncode(section.Title)).Append("</h2>");
            if (steps.Count > 0)
            {
                html.Append("<ol>");
                foreach (var step in steps)
                {
                    html.Append("<li>");
                    AppendHelpHtmlWithLinks(html, step);
                    html.Append("</li>");
                }
                html.Append("</ol>");
            }
            else
            {
                html.Append("<ul>");
                foreach (var point in System.Text.RegularExpressions.Regex.Split(section.Body, @"(?<=\.)\s+").Select(item => item.Trim()).Where(item => item.Length > 0))
                {
                    html.Append("<li>");
                    AppendHelpHtmlWithLinks(html, point);
                    html.Append("</li>");
                }
                html.Append("</ul>");
            }
            html.Append("</section>");
        }
        html.Append("<footer>YBackup · Guía de ayuda</footer></body></html>");
        return html.ToString();
    }

    private static IReadOnlyList<string> GetNumberedHelpSteps(string text)
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(text, @"(?<!\S)\d+\)\s+");
        if (matches.Count < 2 || !text.AsSpan(0, matches[0].Index).Trim().IsEmpty) return Array.Empty<string>();
        var steps = new List<string>(matches.Count);
        for (var index = 0; index < matches.Count; index++)
        {
            var start = matches[index].Index + matches[index].Length;
            var end = index + 1 < matches.Count ? matches[index + 1].Index : text.Length;
            var step = text[start..end].Trim();
            if (step.Length > 0) steps.Add(step);
        }
        return steps;
    }

    private static FrameworkElement CreateHelpBodyElement(string text)
    {
        var steps = GetNumberedHelpSteps(text);
        if (steps.Count == 0) return PageFactory.HelpParagraph(text, 12);
        var list = new StackPanel { Spacing = 5 };
        for (var index = 0; index < steps.Count; index++)
        {
            var row = new Grid { ColumnSpacing = 7, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
            row.Children.Add(new TextBlock { Text = $"{index + 1}.", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Top });
            var step = PageFactory.HelpParagraph(steps[index], 12);
            Grid.SetColumn(step, 1);
            row.Children.Add(step);
            list.Children.Add(row);
        }
        return list;
    }

    private static void AppendHelpHtmlWithLinks(StringBuilder html, string text)
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(text, @"https://[^\s)]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (matches.Count == 0) { html.Append(System.Net.WebUtility.HtmlEncode(text)); return; }
        var position = 0;
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            if (match.Index > position) html.Append(System.Net.WebUtility.HtmlEncode(text[position..match.Index]));
            var url = match.Value.TrimEnd('.', ',', ';');
            var encoded = System.Net.WebUtility.HtmlEncode(url);
            html.Append("<a href=\"").Append(encoded).Append("\" style=\"color:#60cdff;text-decoration:underline;font-weight:600\">").Append(encoded).Append("</a>");
            position = match.Index + url.Length;
        }
        if (position < text.Length) html.Append(System.Net.WebUtility.HtmlEncode(text[position..]));
    }

    private void ShowPage(string key)
    {
        foreach (var button in FindButtons(AppRoot))
            if (Equals(button.Tag, key)) { Nav_Click(button, new RoutedEventArgs()); return; }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var current = AppRoot.ActualTheme;
        var next = current == ElementTheme.Light ? ElementTheme.Dark : ElementTheme.Light;
        Services.Preferences.Set("Theme", next.ToString());
        ApplyTheme(next);
    }

    private void ThemeChanged(ElementTheme theme)
    {
        Services.Preferences.Set("Theme", theme.ToString());
        ApplyTheme(theme);
    }

    private void ChangeLanguage(string language)
    {
        LocalizationService.SetLanguage(language);
        ApplyCurrentLanguage();
        if (_selectedNavKey == "Inicio") RefreshOverdueBackupAlert();
    }

    private void ApplyCurrentLanguage()
    {
        LocalizationService.ApplyTo(AppRoot);
        DashboardScheduleHeading.Text = LocalizationService.Translate("Programación activa");
        if (_appWindow is not null)
            _appWindow.Title = LocalizationService.Translate("YBackup — Protección de datos");
    }

    private static double LoadInterfaceZoom()
    {
        return double.TryParse(Services.Preferences.Get("Interface.Zoom", "100"), NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom)
            ? Math.Clamp(Math.Round(zoom / 5) * 5, 90, 125)
            : 100;
    }

    private void AppRoot_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.R || (GetKeyState(0x11) & 0x8000) == 0 || (GetKeyState(0x12) & 0x8000) == 0) return;
        if (args.KeyStatus.WasKeyDown) { args.Handled = true; return; }
        args.Handled = true;
        ApplyInterfaceZoom(100);
    }

    private void ChangeInterfaceZoom(double percentage)
    {
        ApplyInterfaceZoom(percentage);
    }

    private void ApplyInterfaceZoom(double percentage)
    {
        var oldZoom = Math.Max(0.01, _interfaceZoom);
        var nextZoom = Math.Clamp(percentage, 90, 125) / 100d;
        var targetZoom = nextZoom;
        var changeVersion = ++_zoomChangeVersion;
        var centerX = (MainScrollViewer.HorizontalOffset + MainScrollViewer.ViewportWidth / 2) / oldZoom;
        var centerY = (MainScrollViewer.VerticalOffset + MainScrollViewer.ViewportHeight / 2) / oldZoom;
        _interfaceZoom = nextZoom;
        AppRoot.RowDefinitions[0].Height = new GridLength(40 * _interfaceZoom);
        ContentColumn.RowDefinitions[0].Height = new GridLength(62 * _interfaceZoom);
        AppRoot.ColumnDefinitions[0].Width = new GridLength((_sidebarCollapsed ? 68 : 252) * _interfaceZoom);
        ApplyChromeZoom();
        AppRoot.UpdateLayout();
        MainScrollViewer.UpdateLayout();
        var horizontal = Math.Max(0, centerX * targetZoom - MainScrollViewer.ViewportWidth / 2);
        var vertical = Math.Max(0, centerY * targetZoom - MainScrollViewer.ViewportHeight / 2);
        MainScrollViewer.ChangeView(horizontal, vertical, (float)targetZoom, true);
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
        {
            if (changeVersion != _zoomChangeVersion) return;
            AppRoot.UpdateLayout();
            MainScrollViewer.UpdateLayout();
            var finalHorizontal = Math.Max(0, centerX * targetZoom - MainScrollViewer.ViewportWidth / 2);
            var finalVertical = Math.Max(0, centerY * targetZoom - MainScrollViewer.ViewportHeight / 2);
            MainScrollViewer.ChangeView(finalHorizontal, finalVertical, (float)targetZoom, true);
        });
        Services.Preferences.Set("Interface.Zoom", (_interfaceZoom * 100).ToString("0", CultureInfo.InvariantCulture));
    }

    private void MainScrollViewer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(MainScrollViewer).Properties;
        if ((GetKeyState(0x11) & 0x8000) == 0 || wheel.MouseWheelDelta == 0 || wheel.IsHorizontalMouseWheel) return;
        var current = _interfaceZoom * 100;
        var next = Math.Clamp(current + (wheel.MouseWheelDelta > 0 ? 5 : -5), 90, 125);
        if (next != current) ApplyInterfaceZoom(next);
        e.Handled = true;
    }

    private void ApplyChromeZoom()
    {
        if (_interfaceZoom <= 0) return;
        ScaleToSlot(TitleBarDragRegion, AppRoot.ActualWidth, 40 * _interfaceZoom);
        ScaleToSlot(SidebarContentBorder, Sidebar.ActualWidth - Sidebar.BorderThickness.Left - Sidebar.BorderThickness.Right, Sidebar.ActualHeight);
        ScaleToSlot(ContentHeaderBar, ContentColumn.ActualWidth, 62 * _interfaceZoom);
    }

    private void ScaleToSlot(FrameworkElement element, double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        element.RenderTransformOrigin = new Windows.Foundation.Point(0, 0);
        element.RenderTransform = new ScaleTransform { ScaleX = _interfaceZoom, ScaleY = _interfaceZoom };
        element.Width = width / _interfaceZoom;
        element.Height = height / _interfaceZoom;
    }

    private void ApplyTheme(ElementTheme theme)
    {
        AppRoot.RequestedTheme = theme;
        ActiveTheme = theme == ElementTheme.Default ? AppRoot.ActualTheme : theme;
        PageFactory.RefreshThemeBrushes(ActiveTheme);
        ApplyNavigationTheme();
        ThemeIcon.Glyph = ActiveTheme == ElementTheme.Dark ? "\uE708" : "\uE793";
        ApplyTitleBarTheme(ActiveTheme);
    }

    private async Task RunBackupAsync(BackupRequest request, Action<string> pageProgress)
    {
        using var cancellation = new CancellationTokenSource();
        using var runDetails = new Services.ExecutionDetailsLog();
        Services.ActivityLog.Add($"Se inició la copia «{request.Name}».", "Información", "Copia", detailsId: runDetails.Id);
        runDetails.Append($"Inicio de la copia: {request.Name}");
        var startedAt = DateTimeOffset.Now;
        var lastProgressUpdate = DateTime.UtcNow;
        var progressText = new TextBlock
        {
            Text = "Preparando la copia…",
            FontSize = 12,
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
            Foreground = Brush("TextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var elapsedText = PageFactory.Text("Tiempo transcurrido: 00:00:00", 12, true, "AccentBrush");
        var currentItemText = PageFactory.Text("Archivo actual: —", 11, false, "TextSecondaryBrush");
        var progressDetails = new StackPanel { Spacing = 8 };
        progressDetails.Children.Add(progressText);
        progressDetails.Children.Add(elapsedText);
        progressDetails.Children.Add(currentItemText);
        var progressContent = new Grid
        {
            ColumnSpacing = 14,
            MaxWidth = 540,
            Padding = new Thickness(0, 8, 0, 8),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }
        };
        progressContent.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(progressDetails, 1);
        progressContent.Children.Add(progressDetails);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var elapsed = DateTimeOffset.Now - startedAt;
            elapsedText.Text = $"Tiempo transcurrido: {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        };
        var progressDialog = new ContentDialog
        {
            Title = "Copia en curso",
            Content = progressContent,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        var operationFinished = false;
        progressDialog.Closing += (_, args) => { if (!operationFinished) args.Cancel = true; };
        progressDialog.CloseButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (!cancellation.IsCancellationRequested)
            {
                progressText.Text = "Cancelando la copia…";
                cancellation.Cancel();
            }
        };
        var dialogShown = progressDialog.PrepareForLanguage().ShowAsync();
        timer.Start();
        await Task.Yield();
        OperationResult result;
        try
        {
            result = await Services.BackupExecutionService.CreateAsync(request, line =>
            {
                runDetails.Append(line);
                var now = DateTime.UtcNow;
                if ((now - lastProgressUpdate).TotalMilliseconds < 500) return;
                lastProgressUpdate = now;
                DispatcherQueue.TryEnqueue(() =>
                {
                    progressText.Text = line;
                    if (BackupProgressDisplay.CurrentItem(line) is { } item) currentItemText.Text = item;
                    pageProgress(line);
                });
            }, cancellation.Token);
            if (cancellation.IsCancellationRequested) result = new(false, "La copia se canceló. Se eliminaron los archivos temporales incompletos.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            result = new(false, "La copia se canceló. Se eliminaron los archivos temporales incompletos.");
        }
        catch (Exception ex)
        {
            result = new(false, $"No se pudo completar la copia.\n{ex.Message}");
        }
        timer.Stop();
        runDetails.Append($"Resultado: {(result.Success ? "Correcta" : cancellation.IsCancellationRequested ? "Cancelada" : "Fallida")}. {result.Message}");
        runDetails.Dispose();
        Services.ActivityLog.Add($"Copia «{request.Name}»: {(result.Success ? "correcta" : cancellation.IsCancellationRequested ? "cancelada" : "fallida")}. {result.Message}", result.Success ? "Información" : cancellation.IsCancellationRequested ? "Información" : "Error", "Copia", result.OutputPath, runDetails.Id);
        operationFinished = true;
        progressDialog.Hide();
        await dialogShown;
        if (cancellation.IsCancellationRequested)
        {
            pageProgress("Copia cancelada.");
            await ShowDialog("Copia cancelada", result.Message);
            return;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherQueue.TryEnqueue(async () =>
        {
            await ShowDialog(!result.Success ? "No se pudo completar" : result.FileIssues.Count > 0 ? "Copia con avisos" : "Copia completada", result.Message);
            completion.SetResult();
        });
        await completion.Task;
    }

    private Task<OperationResult> RestoreAsync(string archivePath, string destination, string? password, IReadOnlySet<string>? selected, CancellationToken cancellationToken) =>
        Services.BackupService.RestoreAsync(archivePath, destination, password, selected, cancellationToken);

    private async Task ShowDialog(string title, string message)
    {
        var dialog = new ContentDialog { Title = title, Content = message, CloseButtonText = "Entendido", XamlRoot = Content.XamlRoot };
        await dialog.PrepareForLanguage().ShowAsync();
    }
}
