using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YBackup;
using YBackup.Services;

namespace YBackup.Views;

public sealed class RestorePage : UserControl
{
    private sealed record UnavailableBackupTask(ScheduledBackup Task, string DestinationSummary);

    private readonly Func<string, string, string?, IReadOnlySet<string>?, CancellationToken, Task<OperationResult>> _restore;
    private readonly Window _window = App.CurrentWindow ?? throw new InvalidOperationException("No se encontró la ventana principal.");
    private readonly TextBox _archive = PageFactory.Input("Selecciona un ZIP o fichero .backup");
    private readonly ComboBox _archiveSource = PageFactory.Combo("Archivo local", "OneDrive", "Google Drive");
    private readonly Button _browseArchiveButton;
    private readonly Button _cloudArchiveButton;
    private readonly TextBox _destination = PageFactory.Input("Selecciona la carpeta de recuperación");
    private readonly ComboBox _databaseEngine = PageFactory.Combo("Restaurar archivos", "SQL Server", "MySQL / MariaDB");
    private readonly TextBox _databaseConnection = PageFactory.Input("Servidor o cadena de conexión");
    private readonly ComboBox _sqlAuthentication = PageFactory.Combo("Autenticación de Windows", "Autenticación de SQL Server");
    private readonly TextBox _sqlUser = PageFactory.Input("Usuario de SQL Server");
    private readonly PasswordBox _sqlPassword = new() { PlaceholderText = "Contraseña de SQL Server" };
    private readonly TextBox _databaseName = PageFactory.Input("Nombre de la base de destino");
    private DatabaseArchiveMetadata? _databaseMetadata;
    private readonly CheckBox _selectedOnly = new() { Content = "Restaurar solo los elementos seleccionados" };
    private readonly PasswordBox _password = new() { PlaceholderText = "Contraseña del ZIP (si se cifró)" };
    private readonly Button _restoreButton;
    private readonly TextBlock _status = PageFactory.ProgressText("Selecciona una copia para ver sus opciones de recuperación.");
    private readonly StackPanel _preview = new() { Spacing = 4 };
    private int _lastArchiveSourceIndex;

    public RestorePage(Func<string, string, string?, IReadOnlySet<string>?, CancellationToken, Task<OperationResult>> restore)
    {
        _restore = restore;
        var form = new StackPanel { Spacing = 15, HorizontalAlignment = HorizontalAlignment.Stretch };
        form.Children.Add(PageFactory.Text("Recupera desde un archivo local o desde OneDrive/Google Drive autorizados. Los archivos existentes se conservan; revisa los conflictos antes de reemplazarlos.", 12, false, "TextSecondaryBrush"));
        var archiveRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        archiveRow.Children.Add(_archive); _browseArchiveButton = PageFactory.Secondary("Seleccionar copia…", BrowseArchive_Click); Grid.SetColumn(_browseArchiveButton, 1); archiveRow.Children.Add(_browseArchiveButton);
        _cloudArchiveButton = PageFactory.Secondary("Buscar copias en nube…", BrowseCloudArchive_Click); _cloudArchiveButton.Visibility = Visibility.Collapsed;
        var destinationRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        destinationRow.Children.Add(_destination); var browseDestination = PageFactory.Secondary("Carpeta…", BrowseDestination_Click); Grid.SetColumn(browseDestination, 1); destinationRow.Children.Add(browseDestination);
        var fields = new StackPanel { Spacing = 14 };
        fields.Children.Add(PageFactory.Section("Origen de la recuperación"));
        fields.Children.Add(PageFactory.Field("ORIGEN DE LA COPIA", _archiveSource));
        fields.Children.Add(PageFactory.Field("ARCHIVO DE COPIA", archiveRow));
        fields.Children.Add(_cloudArchiveButton);
        fields.Children.Add(PageFactory.Field("DESTINO DE RECUPERACIÓN", destinationRow));
        fields.Children.Add(PageFactory.Field("TIPO DE RESTAURACIÓN", _databaseEngine));
        fields.Children.Add(PageFactory.Field("SERVIDOR / CONEXIÓN", _databaseConnection));
        fields.Children.Add(PageFactory.Field("AUTENTICACIÓN SQL SERVER", _sqlAuthentication));
        fields.Children.Add(PageFactory.Field("USUARIO SQL SERVER", _sqlUser));
        fields.Children.Add(PageFactory.Field("CONTRASEÑA SQL SERVER", _sqlPassword));
        fields.Children.Add(PageFactory.Field("BASE DE DATOS DE DESTINO", _databaseName));
        fields.Children.Add(PageFactory.Field("CONTRASEÑA ZIP", _password));
        fields.Children.Add(_status);
        fields.Children.Add(PageFactory.Text("Archivos incluidos en la copia", 12, true));
        fields.Children.Add(_selectedOnly);
        var previewScroll = new ScrollViewer { Content = _preview, MaxHeight = 210, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Enabled, Background = PageFactory.Brush("SurfaceAltBrush"), Padding = new Thickness(10, 10, 26, 10) };
        ScrollWheelSupport.Attach(previewScroll);
        fields.Children.Add(previewScroll);
        _restoreButton = PageFactory.Primary("Restaurar ahora", Restore_Click); fields.Children.Add(_restoreButton);
        _databaseEngine.SelectedIndex = 0;
        _archiveSource.SelectionChanged += (_, _) => UpdateArchiveSource();
        _databaseEngine.SelectionChanged += (_, _) => UpdateRestoreFields();
        _sqlAuthentication.SelectionChanged += (_, _) => UpdateRestoreFields();
        UpdateRestoreFields();
        UpdateArchiveSource();
        form.Children.Add(PageFactory.Card(fields));
        Content = form;
    }
    private async void BrowseArchive_Click(object sender, RoutedEventArgs e)
    {
        _archiveSource.SelectedIndex = 0;
        UpdateArchiveSource();
        var configuredFolder = Preferences.Get("Destination.Local", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YBackup"));
        var tasks = ScheduleService.LoadBackups();
        var taskFolders = tasks.ToDictionary(task => task.Id, task => GetLocalTaskDestinations(task.Request));
        var candidates = new[] { configuredFolder }.Concat(taskFolders.Values.SelectMany(paths => paths))
            .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var searchableFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unavailableFolders = new List<string>();
        string? staleConfiguredFolder = null;
        foreach (var candidate in candidates)
        {
            var isConfiguredFolder = string.Equals(candidate, configuredFolder, StringComparison.OrdinalIgnoreCase);
            try
            {
                var fullPath = Path.GetFullPath(candidate);
                var resolved = LocalDestinationBinding.HasBinding(fullPath) ? LocalDestinationBinding.Resolve(fullPath) : fullPath;
                if (Directory.Exists(resolved)) searchableFolders.Add(resolved);
                else
                {
                    unavailableFolders.Add($"{candidate} (la carpeta no existe)");
                    if (isConfiguredFolder) staleConfiguredFolder = candidate;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                unavailableFolders.Add($"{candidate} ({ex.Message})");
                if (isConfiguredFolder) staleConfiguredFolder = candidate;
            }
        }
        var folders = searchableFolders.ToArray();
        var progress = CreateProgressDialog("Buscando copias locales", "Buscando archivos ZIP y .backup en los destinos locales configurados…");
        var progressOperation = progress.PrepareForLanguage().ShowAsync();
        IReadOnlyList<string> localArchives;
        try
        {
            await Task.Delay(100);
            localArchives = await Task.Run(() =>
            {
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in folders)
                {
                    try
                    {
                        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly).Where(IsBackupArchive))
                            found.Add(path);
                        // Scheduled task archives are grouped one level below their configured destination.
                        foreach (var taskFolder in Directory.EnumerateDirectories(folder, "*", SearchOption.TopDirectoryOnly))
                        {
                            try
                            {
                                foreach (var path in Directory.EnumerateFiles(taskFolder, "*", SearchOption.TopDirectoryOnly).Where(IsBackupArchive))
                                    found.Add(path);
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                            {
                                ActivityLog.Add($"No se pudieron consultar las copias de «{taskFolder}»: {ex.Message}", "Error", "Restauración", taskFolder);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        ActivityLog.Add($"No se pudieron consultar las copias de «{folder}»: {ex.Message}", "Error", "Restauración", folder);
                    }
                }
                return found.OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _status.Text = $"No se pudieron buscar copias locales: {ex.Message}";
            localArchives = Array.Empty<string>();
        }
        finally
        {
            progress.Hide();
            await progressOperation;
        }
        var missingTasks = tasks.Where(task => taskFolders[task.Id].Count > 0)
            .Where(task => !taskFolders[task.Id].Any(destination => HasTaskArchive(task, destination, folders, localArchives)))
            .Select(task => new UnavailableBackupTask(task, string.Join(" · ", taskFolders[task.Id])))
            .ToArray();
        var destinationSummary = folders.Length > 0 ? string.Join(" · ", folders) : configuredFolder;
        var warning = unavailableFolders.Count > 0
            ? $"No se encontraron algunas carpetas configuradas: {string.Join("; ", unavailableFolders)}"
            : null;
        var selectedPath = await ShowLocalArchivesDialogAsync(localArchives, destinationSummary, warning, missingTasks, staleConfiguredFolder, unavailableFolders);
        if (selectedPath is null) return;
        _archive.Text = selectedPath;
        _databaseMetadata = null;
        _databaseName.Text = "";
        _databaseConnection.Text = "";
        _sqlAuthentication.SelectedIndex = 0;
        _sqlUser.Text = "";
        _sqlPassword.Password = "";
        _selectedOnly.IsChecked = false;
        _selectedOnly.IsEnabled = true;
        UpdateRestoreFields();
        if (_archive.Text.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(_password.Password))
        {
            var dialog = new ContentDialog { Title = "ZIP protegido", Content = _password, PrimaryButtonText = "Continuar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
            if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
        }
        await PreviewAsync();
    }

    private async Task<string?> ShowLocalArchivesDialogAsync(IReadOnlyList<string> archives, string folder, string? destinationWarning = null, IReadOnlyList<UnavailableBackupTask>? missingTasks = null, string? staleConfiguredFolder = null, IReadOnlyList<string>? unavailableFolders = null)
    {
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
        foreach (var path in archives)
        {
            var file = new FileInfo(path);
            var item = new ListViewItem { Tag = path, Padding = new Thickness(10, 8, 10, 8) };
            item.Content = new StackPanel { Spacing = 3, Children = { PageFactory.Text(file.Name, 12, true), PageFactory.Text($"{file.LastWriteTime:dd/MM/yyyy HH:mm} · {file.Length / 1024:N0} KB · {file.DirectoryName}", 10, false, "TextSecondaryBrush") } };
            list.Items.Add(item);
        }
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(PageFactory.Text("Selecciona una copia local para restaurarla.", 12, false, "TextSecondaryBrush"));
        var locationSummary = PageFactory.Text($"Ubicaciones consultadas: {folder}", 10, false, "TextSecondaryBrush");
        content.Children.Add(locationSummary);
        var warningText = PageFactory.Text(destinationWarning ?? "", 12, false, "OrangeBrush");
        if (!string.IsNullOrWhiteSpace(destinationWarning)) content.Children.Add(warningText);
        var routeRemovedText = PageFactory.Text("", 11, false, "TextSecondaryBrush");
        var staleRouteCheck = new CheckBox
        {
            Content = PageFactory.Text($"Quitar de Ajustes la ruta inexistente: {staleConfiguredFolder}", 11, false, "RedBrush"),
            IsChecked = false,
            Foreground = PageFactory.Brush("RedBrush"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var removeConfiguredRoute = false;
        ContentDialog dialog = null!;
        var removeRouteButton = PageFactory.Secondary("Eliminar ruta marcada", (_, _) =>
        {
            if (staleRouteCheck.IsChecked == true)
            {
                removeConfiguredRoute = true;
                dialog?.Hide();
            }
        });
        removeRouteButton.IsEnabled = false;
        var staleRoutePanel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 2, 0, 4) };
        staleRoutePanel.Children.Add(staleRouteCheck);
        staleRoutePanel.Children.Add(removeRouteButton);
        if (!string.IsNullOrWhiteSpace(staleConfiguredFolder)) content.Children.Add(staleRoutePanel);
        content.Children.Add(routeRemovedText);
        if (archives.Count == 0)
            content.Children.Add(PageFactory.Text("No hay copias en estas ubicaciones. Puedes buscar un ZIP o .backup en otra carpeta.", 12, false, "TextSecondaryBrush"));
        else
            content.Children.Add(list);
        var archiveBrowseStatus = PageFactory.Text("", 11, false, "RedBrush");
        string? browsedArchive = null;
        dialog = new ContentDialog
        {
            Title = "Copias locales",
            Content = content,
            PrimaryButtonText = "Seleccionar copia",
            IsPrimaryButtonEnabled = false,
            CloseButtonText = "Cancelar",
            DefaultButton = archives.Count == 0 ? ContentDialogButton.Close : ContentDialogButton.Primary,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        staleRouteCheck.Checked += (_, _) => removeRouteButton.IsEnabled = true;
        staleRouteCheck.Unchecked += (_, _) => removeRouteButton.IsEnabled = false;
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is ListViewItem { Tag: string };
        var browseFileButton = PageFactory.Secondary("Examinar otra ubicación…", async (_, _) =>
        {
            archiveBrowseStatus.Text = "";
            try
            {
                var selected = (await PageFactory.PickFilesAsync(_window)).FirstOrDefault();
                if (selected is null) return;
                browsedArchive = selected;
                dialog.Hide();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                archiveBrowseStatus.Text = $"No se pudo seleccionar la copia: {ex.Message}";
            }
        });
        // Keep this fallback visible even when the scanned folders contain copies;
        // the user may be looking for an archive in a different location.
        content.Children.Add(browseFileButton);
        content.Children.Add(archiveBrowseStatus);
        var reviewTasks = false;
        if (missingTasks is { Count: > 0 })
        {
            var issuePanel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 8, 0, 0) };
            issuePanel.Children.Add(PageFactory.Text($"Incidencias: {missingTasks.Count} tarea(s) sin copias encontradas.", 12, true, "RedBrush"));
            var reviewButton = PageFactory.Secondary("Revisar tareas con incidencias…", (_, _) =>
            {
                reviewTasks = true;
                dialog.Hide();
            });
            issuePanel.Children.Add(reviewButton);
            content.Children.Add(issuePanel);
        }
        ContentDialogResult result;
        while (true)
        {
            reviewTasks = false;
            removeConfiguredRoute = false;
            result = await dialog.PrepareForLanguage().ShowAsync();
            if (browsedArchive is not null) return browsedArchive;
            if (removeConfiguredRoute && !string.IsNullOrWhiteSpace(staleConfiguredFolder))
            {
                var confirmRoute = new ContentDialog
                {
                    Title = "Eliminar ruta incorrecta",
                    Content = $"Se quitará de Ajustes la ruta local «{staleConfiguredFolder}». Las tareas y los archivos de copia no se modificarán.",
                    PrimaryButtonText = "Eliminar ruta",
                    CloseButtonText = "Volver",
                    DefaultButton = ContentDialogButton.Close,
                    RequestedTheme = MainWindow.ActiveTheme,
                    XamlRoot = XamlRoot
                };
                if (await confirmRoute.PrepareForLanguage().ShowAsync() == ContentDialogResult.Primary)
                {
                    try
                    {
                        // An empty value means there is no configured local destination;
                        // removing the JSON key would restore the default Documents path.
                        Preferences.Set("Destination.Local", "");
                        staleRoutePanel.Visibility = Visibility.Collapsed;
                        routeRemovedText.Text = "Se quitó la ruta local incorrecta de Ajustes.";
                        var remainingWarnings = (unavailableFolders ?? Array.Empty<string>())
                            .Where(item => !item.StartsWith(staleConfiguredFolder, StringComparison.OrdinalIgnoreCase)).ToArray();
                        warningText.Text = remainingWarnings.Length > 0
                            ? $"No se encontraron algunas carpetas configuradas: {string.Join("; ", remainingWarnings)}"
                            : "";
                        warningText.Visibility = remainingWarnings.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                        locationSummary.Text = $"Ubicaciones consultadas: {folder}";
                        staleRouteCheck.IsChecked = false;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        routeRemovedText.Text = $"No se pudo actualizar la configuración: {ex.Message}";
                        staleRouteCheck.IsChecked = false;
                    }
                }
                continue;
            }
            if (reviewTasks && missingTasks is not null)
            {
                if (await ShowUnavailableTasksDialogAsync(missingTasks)) return null;
                continue;
            }
            break;
        }

        if (result == ContentDialogResult.Primary)
        {
            if (list.SelectedItem is ListViewItem { Tag: string path }) return path;
            _status.Text = "Selecciona una copia local de la lista.";
            return null;
        }
        return null;
    }

    private async Task<bool> ShowUnavailableTasksDialogAsync(IReadOnlyList<UnavailableBackupTask> missingTasks)
    {
        var checks = new List<CheckBox>();
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MinHeight = Math.Min(4, missingTasks.Count) * 44,
            MaxHeight = 240
        };
        foreach (var missing in missingTasks)
        {
            var check = new CheckBox
            {
                Tag = missing.Task.Id,
                Content = PageFactory.Text($"{missing.Task.Name} · {missing.DestinationSummary}", 11, false, "RedBrush"),
                Foreground = PageFactory.Brush("RedBrush"),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            checks.Add(check);
            list.Items.Add(new ListViewItem { Content = check, Padding = new Thickness(4, 2, 4, 2) });
        }
        var dialog = new ContentDialog
        {
            Title = "Tareas sin copias encontradas",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    PageFactory.Text("No se encontró ningún archivo de copia para estas tareas. Puede que se haya borrado o movido la carpeta, o que la unidad esté desconectada. Selecciona solo las tareas que quieras quitar.", 12, false, "RedBrush"),
                    list,
                    PageFactory.Text("Al eliminarlas se quitarán del JSON de YBackup y del Programador de tareas de Windows. Los archivos que queden en otras carpetas no se borrarán.", 11, false, "TextSecondaryBrush")
                }
            },
            PrimaryButtonText = "Eliminar seleccionadas",
            IsPrimaryButtonEnabled = false,
            CloseButtonText = "Volver",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        foreach (var check in checks)
            check.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = checks.Any(item => item.IsChecked == true);
        foreach (var check in checks)
            check.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = checks.Any(item => item.IsChecked == true);
        if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return false;
        var tasksToRemove = checks.Where(check => check.IsChecked == true && check.Tag is Guid).Select(check => (Guid)check.Tag!).ToArray();
        if (tasksToRemove.Length == 0) return false;
        var confirm = new ContentDialog
        {
            Title = "Confirmar eliminación",
            Content = $"Se quitarán {tasksToRemove.Length} tarea(s) del JSON y del Programador de tareas de Windows. No se borrarán archivos de copia.",
            PrimaryButtonText = "Eliminar tareas",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = MainWindow.ActiveTheme,
            XamlRoot = XamlRoot
        };
        if (await confirm.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return false;
        var errors = new List<string>();
        foreach (var id in tasksToRemove)
        {
            try { ScheduleService.RemoveBackup(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                errors.Add(ex.Message);
            }
        }
        _status.Text = errors.Count == 0
            ? $"Se eliminaron {tasksToRemove.Length} tarea(s). Vuelve a abrir la lista para actualizarla."
            : $"No se pudieron eliminar todas las tareas: {string.Join("; ", errors)}";
        return errors.Count == 0;
    }

    private static IReadOnlyList<string> GetLocalTaskDestinations(BackupRequest request)
    {
        var destinations = new List<string>();
        if (request.DestinationProvider == BackupDestinationProvider.Local && !string.IsNullOrWhiteSpace(request.Destination))
            destinations.Add(request.Destination);
        if (request.AdditionalDestinations is not null)
            destinations.AddRange(request.AdditionalDestinations
                .Where(target => target.Provider == BackupDestinationProvider.Local && !string.IsNullOrWhiteSpace(target.Destination))
                .Select(target => target.Destination!));
        return destinations.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsBackupArchive(string path) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".backup", StringComparison.OrdinalIgnoreCase);

    private static bool HasTaskArchive(ScheduledBackup task, string destination, IReadOnlyList<string> folders, IReadOnlyList<string> archives)
    {
        try
        {
            var fullDestination = Path.GetFullPath(destination);
            if (LocalDestinationBinding.HasBinding(fullDestination))
                fullDestination = LocalDestinationBinding.Resolve(fullDestination);
            var actualFolder = folders.FirstOrDefault(folder => string.Equals(Path.GetFullPath(folder), fullDestination, StringComparison.OrdinalIgnoreCase));
            if (actualFolder is null) return false;
            var safeName = string.Concat(task.Request.Name.Split(Path.GetInvalidFileNameChars())).Trim();
            if (safeName.Length == 0) safeName = "Copia";
            var taskFolder = Path.Combine(actualFolder, BackupService.SafeTaskFolderName(task.Name));
            return archives.Any(path =>
                (string.Equals(Path.GetDirectoryName(path), actualFolder, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(Path.GetDirectoryName(path), taskFolder, StringComparison.OrdinalIgnoreCase)) &&
                Path.GetFileName(path).StartsWith(safeName + "-", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }

    private ContentDialog CreateProgressDialog(string title, string message)
    {
        var content = new StackPanel { Spacing = 14, MinWidth = 340, Padding = new Thickness(8, 12, 8, 12) };
        content.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4 });
        content.Children.Add(PageFactory.Text(message, 13, false, "TextSecondaryBrush"));
        return new ContentDialog { Title = title, Content = content, RequestedTheme = MainWindow.ActiveTheme, XamlRoot = XamlRoot };
    }

    private void UpdateArchiveSource()
    {
        if (_lastArchiveSourceIndex != _archiveSource.SelectedIndex)
        {
            _archive.Text = "";
            _databaseMetadata = null;
            _preview.Children.Clear();
            _lastArchiveSourceIndex = _archiveSource.SelectedIndex;
            UpdateRestoreFields();
        }
        var local = _archiveSource.SelectedIndex == 0;
        _archive.IsReadOnly = !local;
        _browseArchiveButton.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        _cloudArchiveButton.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        if (!local) _archive.PlaceholderText = "Selecciona una copia de la nube con el botón siguiente";
        else _archive.PlaceholderText = "Selecciona un ZIP o fichero .backup";
    }

    private async void BrowseCloudArchive_Click(object sender, RoutedEventArgs e)
    {
        var provider = _archiveSource.SelectedIndex == 1 ? CloudProvider.OneDrive : CloudProvider.GoogleDrive;
        try
        {
            _cloudArchiveButton.IsEnabled = false;
            while (true)
            {
                _status.Text = $"Consultando {CloudStorageService.ProviderName(provider)}…";
                using var cancellation = new CancellationTokenSource();
                var searchMessage = PageFactory.Text("Consultando el almacenamiento en la nube…", 13, false, "TextSecondaryBrush");
                var progress = new ContentDialog
                {
                    Title = $"Buscando copias de {CloudStorageService.ProviderName(provider)}",
                    Content = new StackPanel
                    {
                        Spacing = 14,
                        MinWidth = 340,
                        Padding = new Thickness(8, 12, 8, 12),
                        Children = { new ProgressBar { IsIndeterminate = true, Height = 4 }, searchMessage }
                    },
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Close,
                    RequestedTheme = MainWindow.ActiveTheme,
                    XamlRoot = XamlRoot
                };
                var searchFinished = false;
                progress.Closing += (_, args) =>
                {
                    if (searchFinished) return;
                    args.Cancel = true;
                    searchMessage.Text = "Cancelando búsqueda…";
                    cancellation.Cancel();
                };
                progress.CloseButtonClick += (_, args) =>
                {
                    args.Cancel = true;
                    searchMessage.Text = "Cancelando búsqueda…";
                    cancellation.Cancel();
                };
                var progressOperation = progress.PrepareForLanguage().ShowAsync();
                IReadOnlyList<CloudBackupFile> files;
                try
                {
                    await Task.Delay(100, cancellation.Token);
                    files = await CloudStorageService.ListBackupsAsync(provider, cancellation.Token);
                }
                finally
                {
                    searchFinished = true;
                    progress.Hide();
                    await progressOperation;
                }
                if (cancellation.IsCancellationRequested)
                {
                    _status.Text = "Búsqueda de copias cancelada.";
                    return;
                }
                var folder = CloudStorageService.GetSubfolder(provider);
                var cloudPath = string.IsNullOrWhiteSpace(folder) ? "YBackup" : $"YBackup/{folder}";
                if (files.Count == 0) { _status.Text = $"No se encontraron copias ZIP o .backup en {CloudStorageService.ProviderName(provider)} · {cloudPath}."; return; }
                var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
                foreach (var file in files)
                {
                    var item = new ListViewItem { Tag = file, Padding = new Thickness(10, 8, 10, 8) };
                    item.Content = new StackPanel { Spacing = 3, Children = { PageFactory.Text(file.Name, 12, true), PageFactory.Text($"{file.Modified.LocalDateTime:dd/MM/yyyy HH:mm} · {file.Size / 1024:N0} KB", 10, false, "TextSecondaryBrush") } };
                    list.Items.Add(item);
                }
                var dialogContent = new StackPanel { Spacing = 8, Children = { PageFactory.Text($"Carpeta consultada: {cloudPath}", 11, false, "TextSecondaryBrush"), list } };
                var dialog = new ContentDialog { Title = $"Copias de {CloudStorageService.ProviderName(provider)}", Content = dialogContent, PrimaryButtonText = "Descargar copia", SecondaryButtonText = "Actualizar lista", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
                var result = await dialog.PrepareForLanguage().ShowAsync();
                if (result == ContentDialogResult.Secondary) continue;
                if (result != ContentDialogResult.Primary) { _status.Text = "Selecciona una copia para restaurar."; return; }
                if (list.SelectedItem is not ListViewItem { Tag: CloudBackupFile remote }) { _status.Text = "Selecciona una copia de la lista."; return; }
                _status.Text = $"Descargando «{remote.Name}»…";
                _archive.Text = await CloudStorageService.DownloadBackupChainAsync(provider, remote);
                _databaseMetadata = null;
                _password.Password = "";
                _selectedOnly.IsChecked = false;
                UpdateRestoreFields();
                await PreviewAsync();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Búsqueda de copias cancelada.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException)
        {
            _status.Text = ex.Message;
        }
        finally { _cloudArchiveButton.IsEnabled = true; }
    }
    private async void BrowseDestination_Click(object sender, RoutedEventArgs e) { var p = await PageFactory.PickFolderAsync(_window, _destination.Text); if (p is not null) _destination.Text = p; }
    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_archive.Text)) { _status.Text = "Selecciona el archivo de copia."; return; }
        var restoringDatabase = _databaseMetadata is not null;
        if (restoringDatabase && (string.IsNullOrWhiteSpace(_databaseConnection.Text) || string.IsNullOrWhiteSpace(_databaseName.Text))) { _status.Text = "Indica conexión y nombre de la base de destino."; return; }
        if (restoringDatabase && _databaseMetadata?.Engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=') && _sqlAuthentication.SelectedIndex == 1 && (string.IsNullOrWhiteSpace(_sqlUser.Text) || string.IsNullOrEmpty(_sqlPassword.Password))) { _status.Text = "Indica el usuario y la contraseña de SQL Server."; return; }
        if (!restoringDatabase && string.IsNullOrWhiteSpace(_destination.Text)) { _status.Text = "Selecciona la carpeta de recuperación."; return; }
        _restoreButton.IsEnabled = false; _status.Text = "Restaurando…";
        try
        {
            if (_archive.Text.EndsWith(".aes.zip", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(_password.Password))
            {
                var dialog = new ContentDialog { Title = "ZIP protegido", Content = _password, PrimaryButtonText = "Continuar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
                if (await dialog.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
                await PreviewAsync();
                restoringDatabase = _databaseMetadata is not null;
            }
            if (!restoringDatabase && _selectedOnly.IsChecked == true && _preview.Children.OfType<CheckBox>().All(box => box.IsChecked != true)) { _status.Text = "Marca al menos un archivo para restaurar."; return; }
            var selected = _selectedOnly.IsChecked == true ? _preview.Children.OfType<CheckBox>().Where(box => box.IsChecked == true).Select(box => box.Tag?.ToString()).Where(path => path is not null).Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            if (restoringDatabase)
            {
                if (_databaseMetadata is null) { _status.Text = "No se pudo validar la copia. Comprueba la contraseña ZIP y vuelve a seleccionarla."; return; }
                var engine = _databaseMetadata.Engine;
                var connection = engine == DatabaseEngine.SqlServer && !_databaseConnection.Text.Contains('=')
                    ? BuildSqlServerConnection()
                    : engine == DatabaseEngine.MySql ? _databaseConnection.Text.Trim() : new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_databaseConnection.Text) { InitialCatalog = "master" }.ConnectionString;
                if (engine == DatabaseEngine.SqlServer)
                {
                    var confirmation = new ContentDialog
                    {
                        Title = "Reemplazar base de datos SQL Server",
                        Content = "La restauración reemplaza la base de destino y desconecta a sus usuarios. Si el servidor es remoto, el ZIP debe estar en una carpeta compartida accesible para la cuenta del servicio SQL Server.",
                        PrimaryButtonText = "Reemplazar y restaurar",
                        CloseButtonText = "Cancelar",
                        DefaultButton = ContentDialogButton.Close,
                        XamlRoot = XamlRoot
                    };
                    if (await confirmation.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
                }
                else if (engine == DatabaseEngine.MySql)
                {
                    var confirmation = new ContentDialog
                    {
                        Title = "Restaurar base MySQL / MariaDB",
                        Content = "La importación aplicará el volcado a la base indicada. Puede crear tablas y reemplazar datos de tablas existentes; elige una base nueva si quieres conservar intacta la actual.",
                        PrimaryButtonText = "Continuar restauración",
                        CloseButtonText = "Cancelar",
                        DefaultButton = ContentDialogButton.Close,
                        XamlRoot = XamlRoot
                    };
                    if (await confirmation.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
                }
                var result = await RunRestoreWithProgressAsync(ct => Services.BackupService.RestoreDatabaseAsync(_archive.Text, _password.Password, engine, connection, _databaseName.Text.Trim(), ct));
                _status.Text = result.Message;
                return;
            }
            else
            {
                var destination = Path.GetFullPath(_destination.Text.Trim());
                var archiveFiles = await Services.BackupService.ListFilesAsync(_archive.Text, _password.Password);
                var restoreFiles = selected ?? archiveFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var conflicts = restoreFiles.Count(file => File.Exists(Services.BackupService.SafeDestinationPath(destination, file)));
                if (conflicts > 0)
                {
                    var confirmation = new ContentDialog
                    {
                        Title = "Reemplazar archivos existentes",
                        Content = $"Hay {conflicts} archivo(s) que ya existen en el destino. Si continúas, se reemplazarán por los de la copia.",
                        PrimaryButtonText = "Reemplazar y restaurar",
                        CloseButtonText = "Cancelar",
                        DefaultButton = ContentDialogButton.Close,
                        XamlRoot = XamlRoot
                    };
                    if (await confirmation.PrepareForLanguage().ShowAsync() != ContentDialogResult.Primary) return;
                }
                var result = await RunRestoreWithProgressAsync(ct => _restore(_archive.Text, destination, _password.Password, selected, ct));
                _status.Text = result.Message;
            }
        }
        catch (OperationCanceledException) { _status.Text = "Restauración cancelada."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or ICSharpCode.SharpZipLib.SharpZipBaseException or Microsoft.Data.SqlClient.SqlException or MySqlConnector.MySqlException)
        {
            _status.Text = ex.Message;
        }
        finally { _restoreButton.IsEnabled = true; }
    }

    private async Task<OperationResult> RunRestoreWithProgressAsync(Func<CancellationToken, Task<OperationResult>> operation)
    {
        using var cancellation = new CancellationTokenSource();
        var message = PageFactory.Text("Restaurando la copia…", 12, false, "TextSecondaryBrush");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, MinWidth = 390, Padding = new Thickness(8, 12, 8, 12) };
        content.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(message);
        var dialog = new ContentDialog { Title = "Restauración en curso", Content = content, CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot };
        var finished = false;
        dialog.Closing += (_, args) => { if (!finished) args.Cancel = true; };
        dialog.CloseButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (!cancellation.IsCancellationRequested)
            {
                message.Text = "Cancelando la restauración…";
                cancellation.Cancel();
            }
        };
        var shown = dialog.PrepareForLanguage().ShowAsync();
        await Task.Yield();
        try { return await operation(cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new(false, "Restauración cancelada por el usuario.");
        }
        finally
        {
            finished = true;
            dialog.Hide();
            await shown;
        }
    }

    private async Task PreviewAsync()
    {
        _preview.Children.Clear();
        _selectedOnly.IsEnabled = true;
        try
        {
            _databaseMetadata = await Services.BackupService.ReadDatabaseMetadataAsync(_archive.Text, _password.Password);
            if (_databaseMetadata is not null)
            {
                _databaseEngine.SelectedIndex = _databaseMetadata.Engine == DatabaseEngine.SqlServer ? 1 : 2;
                _databaseConnection.PlaceholderText = _databaseMetadata.Engine == DatabaseEngine.SqlServer ? "Servidor SQL o conexión" : "MySQL / MariaDB Server=…;User ID=…;Password=…";
                if (_databaseMetadata.Engine == DatabaseEngine.SqlServer && _databaseConnection.Text.Contains('='))
                {
                    var sqlBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_databaseConnection.Text);
                    _sqlAuthentication.SelectedIndex = sqlBuilder.IntegratedSecurity ? 0 : 1;
                    _sqlUser.Text = sqlBuilder.UserID;
                    _sqlPassword.Password = sqlBuilder.Password;
                }
                _databaseName.Text = _databaseMetadata.DatabaseName;
                _preview.Children.Add(PageFactory.Text($"Respaldo completo de {_databaseMetadata.Engine}: {_databaseMetadata.DatabaseName} ({_databaseMetadata.Extension}). Introduce conexión y nombre de destino.", 11, false, "TextSecondaryBrush"));
                _status.Text = "Copia de base de datos detectada.";
                UpdateRestoreFields();
                return;
            }
            UpdateRestoreFields();
            var files = await Services.BackupService.ListFilesAsync(_archive.Text, _password.Password);
            foreach (var file in files.Take(100)) _preview.Children.Add(new CheckBox { Content = file, Tag = file, IsChecked = true, FontSize = 10, Foreground = PageFactory.Brush("TextSecondaryBrush") });
            if (files.Count > 100)
            {
                _selectedOnly.IsChecked = false;
                _selectedOnly.IsEnabled = false;
                _preview.Children.Add(PageFactory.Text($"… y {files.Count - 100} archivos más. Para evitar una restauración parcial, la selección individual se desactiva en copias de más de 100 archivos.", 10, false, "TextSecondaryBrush"));
            }
            _status.Text = $"{files.Count} archivos listos para restaurar.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ICSharpCode.SharpZipLib.SharpZipBaseException or ArgumentException)
        {
            _databaseMetadata = null;
            UpdateRestoreFields();
            _status.Text = ex.Message;
        }
    }

    private void UpdateRestoreFields()
    {
        var database = _databaseMetadata is not null;
        _destination.Visibility = database ? Visibility.Collapsed : Visibility.Visible;
        _databaseConnection.Visibility = database ? Visibility.Visible : Visibility.Collapsed;
        _databaseName.Visibility = database ? Visibility.Visible : Visibility.Collapsed;
        var sqlServer = database && _databaseMetadata?.Engine == DatabaseEngine.SqlServer;
        _sqlAuthentication.Visibility = sqlServer ? Visibility.Visible : Visibility.Collapsed;
        _sqlUser.Visibility = sqlServer && _sqlAuthentication.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        _sqlPassword.Visibility = sqlServer && _sqlAuthentication.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        _selectedOnly.Visibility = database ? Visibility.Collapsed : Visibility.Visible;
    }

    private string BuildSqlServerConnection()
    {
        var builder = _databaseConnection.Text.Contains('=')
            ? new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_databaseConnection.Text)
            : new Microsoft.Data.SqlClient.SqlConnectionStringBuilder { DataSource = _databaseConnection.Text.Trim() };
        builder.InitialCatalog = "master";
        builder.TrustServerCertificate = true;
        if (_sqlAuthentication.SelectedIndex == 1)
        {
            builder.IntegratedSecurity = false;
            builder.UserID = _sqlUser.Text.Trim();
            builder.Password = _sqlPassword.Password;
        }
        else builder.IntegratedSecurity = true;
        return builder.ConnectionString;
    }
}
