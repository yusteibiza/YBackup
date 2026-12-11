using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YBackup.Services;

public enum CloudProvider { OneDrive, GoogleDrive }
public sealed record CloudBackupFile(string Id, string Name, long Size, DateTimeOffset Modified);

public static class CloudStorageService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private const string InvalidGoogleClientMessage = "Google rechazó las credenciales OAuth. Introduce el Client ID y el secreto del mismo cliente de escritorio en Google Cloud.";
    private static readonly string TokenDirectory = Path.Combine(AppDataPaths.RootDirectory, "Cloud");
    private static JsonSerializerOptions JsonOptions => new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    internal sealed record OAuthTokens(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("scope")] string? Scope = null);
    private sealed record StoredCloudToken(string ProtectedRefreshToken, string? GoogleFolderId = null);
    private sealed record GoogleFile(string Id, string Name);
    private sealed record GoogleFileList(List<GoogleFile> Files);
    private sealed record GraphUploadSession(string UploadUrl, List<string>? NextExpectedRanges);

    public static bool IsConnected(CloudProvider provider) => LoadStored(provider) is not null;
    public static string StageDirectory(CloudProvider provider) => Path.Combine(TokenDirectory, "Staging", provider == CloudProvider.OneDrive ? "OneDrive" : "GoogleDrive");

    public static async Task ConnectAsync(CloudProvider provider, string clientId, string googleClientSecret = "", CancellationToken ct = default)
    {
        var scope = provider == CloudProvider.OneDrive ? "offline_access Files.ReadWrite User.Read" : "https://www.googleapis.com/auth/drive.file";
        var tokens = await AuthorizeAsync(provider, clientId, googleClientSecret, scope, ct);
        var old = string.Equals(Preferences.Get(ClientIdKey(provider), ""), clientId.Trim(), StringComparison.Ordinal)
            ? LoadStored(provider) : null;
        if (string.IsNullOrWhiteSpace(tokens.RefreshToken) && old is null) throw new InvalidOperationException("El proveedor no entregó un token de actualización. Revoca el acceso de YBackup en tu cuenta y vuelve a autorizarla.");
        SaveStored(provider, tokens.RefreshToken ?? TaskSecretProtector.UnprotectValue(old!.ProtectedRefreshToken), old?.GoogleFolderId);
    }

    internal static async Task<OAuthTokens> AuthorizeAsync(CloudProvider provider, string clientId, string googleClientSecret, string scope, CancellationToken ct, bool chooseAccount = false)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new InvalidOperationException("Indica el identificador de cliente OAuth de la aplicación.");
        if (provider == CloudProvider.GoogleDrive && string.IsNullOrWhiteSpace(googleClientSecret)) throw new InvalidOperationException("Indica el secreto del cliente OAuth de Google descargado para una aplicación de escritorio.");
        var (verifier, challenge) = CreatePkce();
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var host = provider == CloudProvider.GoogleDrive ? "127.0.0.1" : "localhost";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirectUri = $"http://{host}:{((IPEndPoint)listener.LocalEndpoint).Port}";
        var authorizeUrl = BuildAuthorizeUri(provider, clientId.Trim(), redirectUri, challenge, state, scope, chooseAccount);
        var browserStarted = await Windows.System.Launcher.LaunchUriAsync(new Uri(authorizeUrl));
        if (!browserStarted) throw new InvalidOperationException("Windows no pudo abrir el navegador para autorizar la cuenta. Comprueba que haya un navegador predeterminado configurado e inténtalo de nuevo.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        try
        {
            using var callback = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = callback.GetStream();
            var requestText = await ReadHttpRequestAsync(stream, timeout.Token);
            var target = requestText.Split('\n', 2)[0].TrimEnd('\r').Split(' ');
            var query = target.Length >= 2 ? ParseQuery(new Uri(new Uri(redirectUri), target[1]).Query) : new Dictionary<string, string>();
            var validState = query.TryGetValue("state", out var returnedState) &&
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returnedState), Encoding.UTF8.GetBytes(state));
            var hasCode = query.TryGetValue("code", out var code);
            var responseText = validState && hasCode && !query.ContainsKey("error")
                ? "Ya puedes cerrar esta pestaña y volver a YBackup."
                : "No se pudo autorizar YBackup. Puedes cerrar esta pestaña.";
            var responseBytes = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>YBackup</title><p>{WebUtility.HtmlEncode(responseText)}</p>");
            var headers = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {responseBytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, timeout.Token);
            await stream.WriteAsync(responseBytes, timeout.Token);
            if (!validState) throw new InvalidOperationException("La respuesta OAuth no coincide con la solicitud iniciada.");
            if (query.TryGetValue("error", out var error)) throw new InvalidOperationException($"El proveedor rechazó la autorización: {error}");
            if (!hasCode) throw new InvalidOperationException("El proveedor no devolvió un código de autorización.");
            return await ExchangeCodeAsync(provider, clientId.Trim(), googleClientSecret, redirectUri, code!, verifier, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException("No se recibió la respuesta OAuth en cuatro minutos. Comprueba el consentimiento y el URI de retorno registrado.");
        }
    }

    public static void Disconnect(CloudProvider provider)
    {
        var path = GetTokenPath(provider);
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
        if (provider == CloudProvider.GoogleDrive)
            Preferences.Remove(ClientIdKey(provider), "Cloud.GoogleDrive.ClientSecret");
        else
            Preferences.Remove(ClientIdKey(provider));
    }

    public static async Task<string> UploadAsync(CloudProvider provider, string filePath, CancellationToken ct = default, string? taskFolderName = null)
    {
        if (!File.Exists(filePath)) throw new FileNotFoundException("No se encontró el archivo de copia para subir.", filePath);
        var clientId = Preferences.Get(ClientIdKey(provider), "");
        var clientSecret = provider == CloudProvider.GoogleDrive ? TaskSecretProtector.UnprotectValue(Preferences.Get("Cloud.GoogleDrive.ClientSecret", "")) : "";
        var stored = LoadStored(provider) ?? throw new InvalidOperationException($"Conecta primero tu cuenta de {ProviderName(provider)} en Destinos.");
        var refresh = TaskSecretProtector.UnprotectValue(stored.ProtectedRefreshToken);
        var token = await RefreshAsync(provider, clientId, clientSecret, refresh, ct);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken)) SaveStored(provider, token.RefreshToken, stored.GoogleFolderId);
        if (provider == CloudProvider.OneDrive) return await UploadOneDriveAsync(token.AccessToken, filePath, ct, taskFolderName);
        return await UploadGoogleDriveAsync(token.AccessToken, filePath, ct, taskFolderName);
    }

    public static async Task<IReadOnlyList<CloudBackupFile>> ListBackupsAsync(CloudProvider provider, CancellationToken ct = default)
    {
        var clientId = Preferences.Get(ClientIdKey(provider), "");
        var secret = provider == CloudProvider.GoogleDrive ? TaskSecretProtector.UnprotectValue(Preferences.Get("Cloud.GoogleDrive.ClientSecret", "")) : "";
        var stored = LoadStored(provider) ?? throw new InvalidOperationException($"Conecta primero tu cuenta de {ProviderName(provider)} en Destinos.");
        var refresh = TaskSecretProtector.UnprotectValue(stored.ProtectedRefreshToken);
        var token = await RefreshAsync(provider, clientId, secret, refresh, ct);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken)) SaveStored(provider, token.RefreshToken, stored.GoogleFolderId);
        return provider == CloudProvider.OneDrive
            ? await ListOneDriveBackupsAsync(token.AccessToken, ct)
            : await ListGoogleDriveBackupsAsync(token.AccessToken, ct);
    }

    public static async Task<string> DownloadBackupAsync(CloudProvider provider, CloudBackupFile remote, CancellationToken ct = default)
    {
        var clientId = Preferences.Get(ClientIdKey(provider), "");
        var secret = provider == CloudProvider.GoogleDrive ? TaskSecretProtector.UnprotectValue(Preferences.Get("Cloud.GoogleDrive.ClientSecret", "")) : "";
        var stored = LoadStored(provider) ?? throw new InvalidOperationException($"Conecta primero tu cuenta de {ProviderName(provider)} en Destinos.");
        var refresh = TaskSecretProtector.UnprotectValue(stored.ProtectedRefreshToken);
        var token = await RefreshAsync(provider, clientId, secret, refresh, ct);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken)) SaveStored(provider, token.RefreshToken, stored.GoogleFolderId);
        using var request = new HttpRequestMessage(HttpMethod.Get, provider == CloudProvider.OneDrive
            ? $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(remote.Id)}/content"
            : $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(remote.Id)}?alt=media");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new InvalidOperationException($"«{remote.Name}» ya no existe en {ProviderName(provider)}. Actualiza la lista de copias.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo descargar «{remote.Name}» desde {ProviderName(provider)} ({(int)response.StatusCode}): {await response.Content.ReadAsStringAsync(ct)}");
        var cache = Path.Combine(TokenDirectory, "RestoreCache");
        Directory.CreateDirectory(cache);
        var fileName = string.Concat(remote.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "copia-remota.zip";
        var target = Path.Combine(cache, $"{Guid.NewGuid():N}-{fileName}");
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true);
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await input.CopyToAsync(output, 131072, ct);
        return target;
    }

    public static async Task<string> DownloadBackupChainAsync(CloudProvider provider, CloudBackupFile selected, CancellationToken ct = default)
    {
        var selectedDownload = await DownloadBackupAsync(provider, selected, ct);
        var selectedKind = DifferentialBackupService.GetKind(selectedDownload);
        if (selectedKind is null) return selectedDownload;

        var marker = new[] { "-full-", "-diff-", "-inc-" }
            .Select(value => selected.Name.LastIndexOf(value, StringComparison.OrdinalIgnoreCase))
            .Where(index => index >= 0).DefaultIfEmpty(-1).Max();
        if (marker < 0) return selectedDownload;
        var prefix = selected.Name[..marker] + "-";
        var cacheRoot = Path.Combine(TokenDirectory, "RestoreCache", $"chain-{Guid.NewGuid():N}");
        Directory.CreateDirectory(cacheRoot);
        try
        {
        var selectedPath = Path.Combine(cacheRoot, Path.GetFileName(selected.Name));
        File.Move(selectedDownload, selectedPath);
        var downloaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { selected.Id };
        var candidates = (await ListBackupsAsync(provider, ct))
            .Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(file => file.Modified)
            .ToArray();
        var current = selectedPath;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (DifferentialBackupService.GetKind(current) is { } kind && kind != "full")
        {
            var parentId = DifferentialBackupService.GetParentId(current);
            if (string.IsNullOrWhiteSpace(parentId) || !visited.Add(parentId))
                throw new InvalidDataException("La copia remota contiene una cadena incompleta o circular.");
            string? parentPath = null;
            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (!downloaded.Add(candidate.Id)) continue;
                var temporary = await DownloadBackupAsync(provider, candidate, ct);
                var target = Path.Combine(cacheRoot, Path.GetFileName(candidate.Name));
                File.Move(temporary, target, overwrite: true);
                var backupId = DifferentialBackupService.GetBackupId(target);
                if (string.Equals(backupId, parentId, StringComparison.OrdinalIgnoreCase))
                {
                    parentPath = target;
                    break;
                }
                File.Delete(target);
            }
            if (parentPath is null)
                throw new FileNotFoundException("Falta una copia anterior en la nube para restaurar esta cadena. Conserva la copia completa y todas las incrementales necesarias.");
            current = parentPath;
        }
        return selectedPath;
        }
        catch
        {
            try { if (Directory.Exists(cacheRoot)) Directory.Delete(cacheRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { if (File.Exists(selectedDownload)) File.Delete(selectedDownload); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    public static async Task SyncRetentionAsync(CloudProvider provider, string backupName, string localDirectory, CancellationToken ct = default, string? taskFolderName = null)
    {
        var prefix = string.Concat(backupName.Split(Path.GetInvalidFileNameChars())).Trim() + "-";
        var retained = Directory.Exists(localDirectory)
            ? Directory.EnumerateFiles(localDirectory, prefix + "*", SearchOption.TopDirectoryOnly).Where(IsBackupPath).Select(path => Path.GetFileName(path)!).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clientId = Preferences.Get(ClientIdKey(provider), "");
        var secret = provider == CloudProvider.GoogleDrive ? TaskSecretProtector.UnprotectValue(Preferences.Get("Cloud.GoogleDrive.ClientSecret", "")) : "";
        var stored = LoadStored(provider) ?? throw new InvalidOperationException($"Conecta primero tu cuenta de {ProviderName(provider)} en Destinos.");
        var token = await RefreshAsync(provider, clientId, secret, TaskSecretProtector.UnprotectValue(stored.ProtectedRefreshToken), ct);
        var files = provider == CloudProvider.OneDrive
            ? await ListOneDriveBackupsAsync(token.AccessToken, ct, taskFolderName)
            : await ListGoogleDriveBackupsAsync(token.AccessToken, ct, taskFolderName);
        foreach (var old in files.Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !retained.Contains(file.Name)))
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, provider == CloudProvider.OneDrive
                ? $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(old.Id)}"
                : $"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(old.Id)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo sincronizar la retención de {ProviderName(provider)} al eliminar «{old.Name}» ({(int)response.StatusCode}).");
            ActivityLog.Add($"Retención: eliminada la copia remota «{old.Name}».", "Información", "Retención en nube", ProviderName(provider));
        }
    }

    private static bool IsBackupPath(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".backup", StringComparison.OrdinalIgnoreCase);

    public static string Status(CloudProvider provider) => IsConnected(provider) ? "Cuenta autorizada para esta cuenta de Windows." : "Cuenta no conectada.";
    public static string ProviderName(CloudProvider provider) => provider == CloudProvider.OneDrive ? "OneDrive" : "Google Drive";
    public static string ClientIdKey(CloudProvider provider) => provider == CloudProvider.OneDrive ? "Cloud.OneDrive.ClientId" : "Cloud.GoogleDrive.ClientId";
    public static string SubfolderKey(CloudProvider provider) => provider == CloudProvider.OneDrive ? "Cloud.OneDrive.Subfolder" : "Cloud.GoogleDrive.Subfolder";
    public static string GetSubfolder(CloudProvider provider) => Preferences.Get(SubfolderKey(provider), "");
    public static string GetDestinationPath(CloudProvider provider, string? taskFolderName = null)
    {
        var configured = NormalizeSubfolder(GetSubfolder(provider));
        var root = configured.Length == 0 ? "YBackup" : configured;
        if (string.IsNullOrWhiteSpace(taskFolderName)) return root;
        return NormalizeSubfolder($"{root}/{BackupService.SafeTaskFolderName(taskFolderName)}");
    }

    public static string NormalizeSubfolder(string value)
    {
        var path = value.Trim().Replace('\\', '/');
        if (path.Length == 0) return "";
        var segments = path.Split('/');
        if (path.StartsWith('/') || segments.Any(segment => segment.Length == 0 || segment is "." or ".." || segment.Any(char.IsControl) || segment.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0))
            throw new InvalidOperationException("Indica una ruta relativa válida, por ejemplo Backups/Mis copias. No se admiten rutas absolutas ni segmentos . o ..");
        return string.Join('/', segments);
    }

    public static void SaveSubfolder(CloudProvider provider, string value) => Preferences.Set(SubfolderKey(provider), NormalizeSubfolder(value));

    private static async Task<string> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        while (buffer.Length < 16 * 1024)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
            var text = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) return text;
        }
        throw new InvalidDataException("La respuesta recibida por el puerto local no es válida.");
    }

    private static string BuildAuthorizeUri(CloudProvider provider, string clientId, string redirectUri, string challenge, string state, string scope, bool chooseAccount)
    {
        var endpoint = provider == CloudProvider.OneDrive
            ? "https://login.microsoftonline.com/common/oauth2/v2.0/authorize"
            : "https://accounts.google.com/o/oauth2/v2/auth";
        var values = new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["redirect_uri"] = redirectUri, ["response_type"] = "code", ["scope"] = scope,
            ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
        };
        if (provider == CloudProvider.GoogleDrive)
        {
            values["access_type"] = "offline";
            values["prompt"] = chooseAccount ? "consent select_account" : "consent";
        }
        else if (chooseAccount)
        {
            values["prompt"] = "select_account";
        }
        return endpoint + "?" + string.Join("&", values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
    }

    private static async Task<OAuthTokens> ExchangeCodeAsync(CloudProvider provider, string clientId, string secret, string redirectUri, string code, string verifier, CancellationToken ct)
    {
        var endpoint = provider == CloudProvider.OneDrive ? "https://login.microsoftonline.com/common/oauth2/v2.0/token" : "https://oauth2.googleapis.com/token";
        var values = new Dictionary<string, string> { ["client_id"] = clientId, ["code"] = code, ["redirect_uri"] = redirectUri, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier };
        if (provider == CloudProvider.GoogleDrive) values["client_secret"] = secret;
        using var response = await Http.PostAsync(endpoint, new FormUrlEncodedContent(values), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode && IsInvalidGoogleClient(provider, body))
            throw new InvalidOperationException(InvalidGoogleClientMessage);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudieron intercambiar los tokens OAuth ({(int)response.StatusCode}): {body}");
        return JsonSerializer.Deserialize<OAuthTokens>(body, JsonOptions) ?? throw new InvalidDataException("Respuesta OAuth vacía.");
    }

    internal static async Task<OAuthTokens> RefreshAsync(CloudProvider provider, string clientId, string secret, string refreshToken, CancellationToken ct, string? mailScope = null)
    {
        var endpoint = provider == CloudProvider.OneDrive ? "https://login.microsoftonline.com/common/oauth2/v2.0/token" : "https://oauth2.googleapis.com/token";
        var values = new Dictionary<string, string> { ["client_id"] = clientId, ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token" };
        if (mailScope is not null && provider == CloudProvider.OneDrive) values["scope"] = mailScope;
        if (provider == CloudProvider.GoogleDrive) values["client_secret"] = secret;
        using var response = await Http.PostAsync(endpoint, new FormUrlEncodedContent(values), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode && IsInvalidGoogleClient(provider, body))
            throw new InvalidOperationException(InvalidGoogleClientMessage);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo renovar el acceso OAuth ({(int)response.StatusCode}). Vuelve a conectar la cuenta desde {(mailScope is null ? "Destinos" : "Ajustes → Cuenta de correo")}.");
        return JsonSerializer.Deserialize<OAuthTokens>(body, JsonOptions) ?? throw new InvalidDataException("Respuesta OAuth vacía.");
    }

    private static bool IsInvalidGoogleClient(CloudProvider provider, string body)
    {
        if (provider != CloudProvider.GoogleDrive) return false;
        try
        {
            using var error = JsonDocument.Parse(body);
            return error.RootElement.ValueKind == JsonValueKind.Object &&
                error.RootElement.TryGetProperty("error", out var code) &&
                code.ValueKind == JsonValueKind.String && code.GetString() == "invalid_client";
        }
        catch (JsonException) { return false; }
    }

    private static async Task<string> UploadOneDriveAsync(string accessToken, string filePath, CancellationToken ct, string? taskFolderName)
    {
        var fileName = Uri.EscapeDataString(Path.GetFileName(filePath));
        var folderId = await GetOrCreateOneDriveFolderAsync(accessToken, ct, taskFolderName);
        using var create = new HttpRequestMessage(HttpMethod.Post, $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(folderId)}:/{fileName}:/createUploadSession");
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        create.Content = new StringContent("{\"item\":{\"@microsoft.graph.conflictBehavior\":\"rename\"}}", Encoding.UTF8, "application/json");
        using var createResponse = await Http.SendAsync(create, ct);
        var sessionBody = await createResponse.Content.ReadAsStringAsync(ct);
        if (!createResponse.IsSuccessStatusCode) throw new InvalidOperationException($"OneDrive no pudo preparar la carga ({(int)createResponse.StatusCode}): {sessionBody}");
        var session = JsonSerializer.Deserialize<GraphUploadSession>(sessionBody, JsonOptions) ?? throw new InvalidDataException("OneDrive devolvió una sesión de carga vacía.");
        const int chunkSize = 10 * 1024 * 1024;
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, chunkSize, useAsync: true);
        var buffer = new byte[chunkSize];
        var start = 0L;
        string? result = null;
        while (start < stream.Length)
        {
            ct.ThrowIfCancellationRequested();
            var count = (int)Math.Min(buffer.Length, stream.Length - start);
            var read = await stream.ReadAsync(buffer.AsMemory(0, count), ct);
            using var content = new ByteArrayContent(buffer, 0, read);
            content.Headers.ContentLength = read;
            content.Headers.ContentRange = new ContentRangeHeaderValue(start, start + read - 1, stream.Length);
            using var response = await Http.PutAsync(session.UploadUrl, content, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Accepted) throw new InvalidOperationException($"Falló la carga a OneDrive ({(int)response.StatusCode}): {body}");
            start += read;
            if (response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Accepted) result = body;
        }
        return result ?? "Carga enviada a OneDrive.";
    }

    private static async Task<string> GetOrCreateOneDriveFolderAsync(string accessToken, CancellationToken ct, string? taskFolderName)
    {
        using var find = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me/drive/root?$select=id");
        find.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var findResponse = await Http.SendAsync(find, ct);
        if (findResponse.IsSuccessStatusCode)
        {
            using var document = JsonDocument.Parse(await findResponse.Content.ReadAsStringAsync(ct));
            return await ResolveOneDriveSubfolderAsync(accessToken, document.RootElement.GetProperty("id").GetString()!, GetDestinationPath(CloudProvider.OneDrive, taskFolderName), true, ct)
                ?? throw new InvalidOperationException("No se pudo resolver la carpeta de destino de OneDrive.");
        }
        throw new InvalidOperationException($"No se pudo consultar la raíz de OneDrive ({(int)findResponse.StatusCode}): {await findResponse.Content.ReadAsStringAsync(ct)}");
    }

    private static async Task<IReadOnlyList<CloudBackupFile>> ListOneDriveBackupsAsync(string accessToken, CancellationToken ct, string? taskFolderName = null)
    {
        var folderId = await GetExistingOneDriveFolderAsync(accessToken, ct, taskFolderName);
        if (folderId is null) return [];
        var files = new List<CloudBackupFile>();
        var pendingFolders = new Queue<string>();
        pendingFolders.Enqueue(folderId);
        while (pendingFolders.Count > 0)
        {
            string? next = $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(pendingFolders.Dequeue())}/children?$select=id,name,size,lastModifiedDateTime,file,folder&$top=200";
            while (next is not null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, next);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
                using var response = await Http.SendAsync(request, ct);
                var json = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudieron consultar las copias de OneDrive ({(int)response.StatusCode}): {json}");
                using var document = JsonDocument.Parse(json);
                foreach (var item in document.RootElement.GetProperty("value").EnumerateArray())
                {
                    if (item.TryGetProperty("folder", out _) && taskFolderName is null)
                    {
                        pendingFolders.Enqueue(item.GetProperty("id").GetString()!);
                        continue;
                    }
                    if (!item.TryGetProperty("file", out _) || !item.TryGetProperty("name", out var nameElement)) continue;
                    var name = nameElement.GetString() ?? "";
                    if (!IsBackupName(name)) continue;
                    files.Add(new(item.GetProperty("id").GetString()!, name, item.TryGetProperty("size", out var size) ? size.GetInt64() : 0,
                        item.TryGetProperty("lastModifiedDateTime", out var modified) && modified.TryGetDateTimeOffset(out var date) ? date : DateTimeOffset.MinValue));
                }
                next = document.RootElement.TryGetProperty("@odata.nextLink", out var link) ? link.GetString() : null;
            }
        }
        return files.OrderByDescending(file => file.Modified).ToArray();
    }

    private static async Task<string?> GetExistingOneDriveFolderAsync(string accessToken, CancellationToken ct, string? taskFolderName = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me/drive/root?$select=id");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await Http.SendAsync(request, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo consultar la raíz de OneDrive ({(int)response.StatusCode}): {json}");
        using var document = JsonDocument.Parse(json);
        return await ResolveOneDriveSubfolderAsync(accessToken, document.RootElement.GetProperty("id").GetString()!, GetDestinationPath(CloudProvider.OneDrive, taskFolderName), false, ct);
    }

    private static async Task<string?> ResolveOneDriveSubfolderAsync(string accessToken, string parentId, string relativePath, bool create, CancellationToken ct)
    {
        foreach (var segment in NormalizeSubfolder(relativePath).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(parentId)}/children?$select=id,name,folder&$top=200");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            using var response = await Http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo consultar la subcarpeta «{segment}» de OneDrive ({(int)response.StatusCode}): {json}");
            using var document = JsonDocument.Parse(json);
            var child = document.RootElement.GetProperty("value").EnumerateArray().FirstOrDefault(item => item.TryGetProperty("folder", out _) && item.TryGetProperty("name", out var name) && string.Equals(name.GetString(), segment, StringComparison.OrdinalIgnoreCase));
            if (child.ValueKind != JsonValueKind.Undefined) { parentId = child.GetProperty("id").GetString()!; continue; }
            if (!create) return null;
            using var createRequest = new HttpRequestMessage(HttpMethod.Post, $"https://graph.microsoft.com/v1.0/me/drive/items/{Uri.EscapeDataString(parentId)}/children");
            createRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            createRequest.Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, object> { ["name"] = segment, ["folder"] = new { }, ["@microsoft.graph.conflictBehavior"] = "fail" }), Encoding.UTF8, "application/json");
            using var createResponse = await Http.SendAsync(createRequest, ct);
            var createdJson = await createResponse.Content.ReadAsStringAsync(ct);
            if (!createResponse.IsSuccessStatusCode) throw new InvalidOperationException($"No se pudo crear la subcarpeta «{segment}» en OneDrive ({(int)createResponse.StatusCode}): {createdJson}");
            using var created = JsonDocument.Parse(createdJson);
            parentId = created.RootElement.GetProperty("id").GetString()!;
        }
        return parentId;
    }

    private static async Task<IReadOnlyList<CloudBackupFile>> ListGoogleDriveBackupsAsync(string accessToken, CancellationToken ct, string? taskFolderName = null)
    {
        var folderId = await ResolveGoogleSubfolderAsync(accessToken, "root", GetDestinationPath(CloudProvider.GoogleDrive, taskFolderName), false, ct);
        if (folderId is null) return [];
        var files = new List<CloudBackupFile>();
        var pendingFolders = new Queue<string>();
        pendingFolders.Enqueue(folderId);
        while (pendingFolders.Count > 0)
        {
            var currentFolderId = pendingFolders.Dequeue();
            string? pageToken = null;
            do
            {
                var query = Uri.EscapeDataString($"'{currentFolderId}' in parents and trashed=false");
                var url = $"https://www.googleapis.com/drive/v3/files?q={query}&pageSize=1000&orderBy=modifiedTime%20desc&fields=nextPageToken,files(id,name,size,modifiedTime,mimeType)" + (pageToken is null ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}");
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
                using var response = await Http.SendAsync(request, ct);
                var json = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException(GoogleApiFailure("consultar las copias", response.StatusCode, json));
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.TryGetProperty("files", out var items))
                    foreach (var item in items.EnumerateArray())
                    {
                        var name = item.GetProperty("name").GetString() ?? "";
                        if (item.TryGetProperty("mimeType", out var mimeType) && mimeType.GetString() == "application/vnd.google-apps.folder")
                        {
                            if (taskFolderName is null) pendingFolders.Enqueue(item.GetProperty("id").GetString()!);
                            continue;
                        }
                        if (!IsBackupName(name)) continue;
                        files.Add(new(item.GetProperty("id").GetString()!, name,
                            item.TryGetProperty("size", out var size) && long.TryParse(size.GetString(), out var parsedSize) ? parsedSize : 0,
                            item.TryGetProperty("modifiedTime", out var modified) && modified.TryGetDateTimeOffset(out var date) ? date : DateTimeOffset.MinValue));
                    }
                pageToken = document.RootElement.TryGetProperty("nextPageToken", out var page) ? page.GetString() : null;
            } while (pageToken is not null);
        }
        return files.OrderByDescending(file => file.Modified).ToArray();
    }

    private static bool IsBackupName(string name) => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".backup", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> UploadGoogleDriveAsync(string accessToken, string filePath, CancellationToken ct, string? taskFolderName)
    {
        var folderId = await ResolveGoogleSubfolderAsync(accessToken, "root", GetDestinationPath(CloudProvider.GoogleDrive, taskFolderName), true, ct);
        var name = JsonSerializer.Serialize(new { name = Path.GetFileName(filePath), parents = new[] { folderId } });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&fields=id,name");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = new StringContent(name, Encoding.UTF8, "application/json");
        var contentType = Path.GetExtension(filePath).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? "application/zip" : "application/octet-stream";
        request.Content.Headers.Add("X-Upload-Content-Type", contentType);
        request.Content.Headers.Add("X-Upload-Content-Length", new FileInfo(filePath).Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var sessionResponse = await Http.SendAsync(request, ct);
        if (!sessionResponse.IsSuccessStatusCode) throw new InvalidOperationException(GoogleApiFailure("preparar la subida", sessionResponse.StatusCode, await sessionResponse.Content.ReadAsStringAsync(ct)));
        var uploadUri = sessionResponse.Headers.Location ?? throw new InvalidDataException("Google Drive no devolvió la URL de carga.");
        await using var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        using var upload = new StreamContent(file);
        upload.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        upload.Headers.ContentLength = file.Length;
        using var uploadResponse = await Http.PutAsync(uploadUri, upload, ct);
        var result = await uploadResponse.Content.ReadAsStringAsync(ct);
        if (!uploadResponse.IsSuccessStatusCode) throw new InvalidOperationException(GoogleApiFailure("subir la copia", uploadResponse.StatusCode, result));
        return result;
    }

    private static async Task<string?> ResolveGoogleSubfolderAsync(string accessToken, string parentId, string relativePath, bool create, CancellationToken ct)
    {
        foreach (var segment in NormalizeSubfolder(relativePath).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var escapedName = segment.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
            var query = Uri.EscapeDataString($"'{parentId}' in parents and name='{escapedName}' and mimeType='application/vnd.google-apps.folder' and trashed=false");
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files?q={query}&fields=files(id,name)&spaces=drive&pageSize=100");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await Http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(GoogleApiFailure($"consultar la subcarpeta «{segment}»", response.StatusCode, json));
            var folders = JsonSerializer.Deserialize<GoogleFileList>(json, JsonOptions);
            if (folders?.Files.FirstOrDefault() is { } folder) { parentId = folder.Id; continue; }
            if (!create) return null;
            using var createRequest = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/drive/v3/files?fields=id,name");
            createRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            createRequest.Content = new StringContent(JsonSerializer.Serialize(new { name = segment, mimeType = "application/vnd.google-apps.folder", parents = new[] { parentId } }), Encoding.UTF8, "application/json");
            using var createResponse = await Http.SendAsync(createRequest, ct);
            var createdJson = await createResponse.Content.ReadAsStringAsync(ct);
            if (!createResponse.IsSuccessStatusCode) throw new InvalidOperationException(GoogleApiFailure($"crear la subcarpeta «{segment}»", createResponse.StatusCode, createdJson));
            parentId = JsonSerializer.Deserialize<GoogleFile>(createdJson, JsonOptions)?.Id ?? throw new InvalidDataException("Google Drive no devolvió el identificador de la subcarpeta.");
        }
        return parentId;
    }

    private static string GoogleApiFailure(string action, HttpStatusCode status, string body)
    {
        if (body.Contains("SERVICE_DISABLED", StringComparison.OrdinalIgnoreCase)
            || body.Contains("accessNotConfigured", StringComparison.OrdinalIgnoreCase)
            || body.Contains("Google Drive API has not been used", StringComparison.OrdinalIgnoreCase))
            return $"No se pudo {action}: la Google Drive API está deshabilitada en el proyecto OAuth. En Google Cloud Console, selecciona el proyecto al que pertenece el Client ID, habilita Google Drive API y espera unos minutos antes de volver a intentarlo. https://console.cloud.google.com/apis/library/drive.googleapis.com";

        var message = body;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("message", out var detail)
                && detail.ValueKind == JsonValueKind.String)
                message = detail.GetString() ?? body;
        }
        catch (JsonException) { }
        return $"No se pudo {action} en Google Drive (HTTP {(int)status}): {message}";
    }

    private static StoredCloudToken? LoadStored(CloudProvider provider)
    {
        try { return File.Exists(GetTokenPath(provider)) ? JsonSerializer.Deserialize<StoredCloudToken>(File.ReadAllText(GetTokenPath(provider)), JsonOptions) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void SaveStored(CloudProvider provider, string refreshToken, string? folderId)
    {
        Directory.CreateDirectory(TokenDirectory);
        var path = GetTokenPath(provider);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new StoredCloudToken(TaskSecretProtector.ProtectValue(refreshToken), folderId), JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private static string GetTokenPath(CloudProvider provider) => Path.Combine(TokenDirectory, provider == CloudProvider.OneDrive ? "onedrive.json" : "googledrive.json");
    private static (string Verifier, string Challenge) CreatePkce()
    {
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (verifier, challenge);
    }
    private static Dictionary<string, string> ParseQuery(string query) => query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('=', 2)).Where(pair => pair.Length == 2).ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')), StringComparer.OrdinalIgnoreCase);
}
