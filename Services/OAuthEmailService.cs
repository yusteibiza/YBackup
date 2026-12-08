using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YBackup.Services;

internal sealed record OAuthEmailAccount(CloudProvider Provider, string Address, string ClientId,
    string ProtectedClientSecret, string ProtectedRefreshToken, Guid ConnectionId);
internal sealed record OAuthMailRegistration(string ClientId, string ProtectedClientSecret);

internal static class OAuthEmailService
{
    private const string GmailSendScope = "https://www.googleapis.com/auth/gmail.send";
    private const string GmailMissingPermission = "Google no concedió el permiso de envío de Gmail. Pulsa Conectar con Google y acepta el permiso para enviar correo.";
    private static readonly string AccountPath = Path.Combine(AppDataPaths.RootDirectory, "email-oauth.json");
    private static readonly string MutexName = @"Global\YBackup.Email." +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AccountPath.ToUpperInvariant())));
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    internal static string ProviderName(CloudProvider provider) => provider == CloudProvider.GoogleDrive ? "Google" : "Microsoft";

    internal static OAuthMailRegistration? LoadRegistration(CloudProvider provider)
    {
        var stored = Preferences.Get(RegistrationKey(provider), "");
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try { return JsonSerializer.Deserialize<OAuthMailRegistration>(stored); }
        catch (JsonException) { return null; }
    }

    internal static OAuthMailRegistration? GetDestinationRegistration(CloudProvider provider)
    {
        if (!CloudStorageService.IsConnected(provider)) return null;

        var clientId = Preferences.Get(CloudStorageService.ClientIdKey(provider), "").Trim();
        var google = provider == CloudProvider.GoogleDrive;
        var secret = google ? Preferences.Get("Cloud.GoogleDrive.ClientSecret", "") : "";
        return clientId.Length != 0 && (!google || !string.IsNullOrWhiteSpace(secret))
            ? new OAuthMailRegistration(clientId, secret)
            : null;
    }

    internal static OAuthMailRegistration SaveRegistration(CloudProvider provider, string clientId, string clientSecret)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Indica el identificador de cliente OAuth de la aplicación.");
        if (provider == CloudProvider.GoogleDrive && string.IsNullOrWhiteSpace(clientSecret))
            throw new InvalidOperationException("Indica el secreto del cliente OAuth de Google descargado para una aplicación de escritorio.");

        var registration = new OAuthMailRegistration(clientId.Trim(), TaskSecretProtector.ProtectValue(clientSecret.Trim()));
        Preferences.Set(RegistrationKey(provider), JsonSerializer.Serialize(registration));
        return registration;
    }

    private static string RegistrationKey(CloudProvider provider) => $"Email.OAuthRegistration.{ProviderName(provider)}";

    internal static OAuthEmailAccount? Load()
    {
        try { return JsonSerializer.Deserialize<OAuthEmailAccount>(File.ReadAllText(AccountPath)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static void Disconnect() => ChangeAccount(() => File.Delete(AccountPath));

    internal static async Task<OAuthEmailAccount> ConnectAsync(CloudProvider provider, OAuthMailRegistration registration, CancellationToken ct)
    {
        var tokens = await CloudStorageService.AuthorizeAsync(provider, registration.ClientId,
            TaskSecretProtector.UnprotectValue(registration.ProtectedClientSecret), Scope(provider), ct, chooseAccount: true);
        CheckGmailScope(provider, tokens);
        if (string.IsNullOrWhiteSpace(tokens.RefreshToken))
            throw new InvalidOperationException("El proveedor no concedió acceso para enviar avisos cuando YBackup esté cerrado.");

        var google = provider == CloudProvider.GoogleDrive;
        using var request = new HttpRequestMessage(HttpMethod.Get, google
            ? "https://openidconnect.googleapis.com/v1/userinfo"
            : "https://graph.microsoft.com/v1.0/me?$select=mail,userPrincipalName");
        using var response = await SendAsync(request, tokens.AccessToken, ct);
        using var profile = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var address = ReadString(profile.RootElement, google ? "email" : "mail")
            ?? ReadString(profile.RootElement, "userPrincipalName");
        if (!MailAddress.TryCreate(address, out var mailbox))
            throw new InvalidOperationException("El proveedor no devolvió una dirección de correo válida.");
        var account = new OAuthEmailAccount(provider, mailbox.Address, registration.ClientId,
            registration.ProtectedClientSecret, TaskSecretProtector.ProtectValue(tokens.RefreshToken), Guid.NewGuid());
        ChangeAccount(() => Save(account));
        return account;
    }

    internal static async Task SendMailAsync(OAuthEmailAccount account, MailMessage message, CancellationToken ct)
    {
        var google = account.Provider == CloudProvider.GoogleDrive;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var tokens = await CloudStorageService.RefreshAsync(account.Provider, account.ClientId,
            TaskSecretProtector.UnprotectValue(account.ProtectedClientSecret),
            TaskSecretProtector.UnprotectValue(account.ProtectedRefreshToken), timeout.Token,
            Scope(account.Provider));
        CheckGmailScope(account.Provider, tokens);
        if (!string.IsNullOrEmpty(tokens.RefreshToken))
        {
            ChangeAccount(() =>
            {
                if (Load() == account)
                    Save(account with { ProtectedRefreshToken = TaskSecretProtector.ProtectValue(tokens.RefreshToken) });
            });
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, google
            ? "https://gmail.googleapis.com/gmail/v1/users/me/messages/send"
            : "https://graph.microsoft.com/v1.0/me/sendMail");
        if (google)
        {
            var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(TaskEmailService.BuildMimeMessage(message)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            request.Content = JsonContent.Create(new { raw });
        }
        else
        {
            var recipients = message.To.Select(item => new { emailAddress = new { address = item.Address } }).ToArray();
            request.Content = JsonContent.Create(new
            {
                message = new { subject = message.Subject, body = new { contentType = "Text", content = message.Body }, toRecipients = recipients }
            });
        }
        using var response = await SendAsync(request, tokens.AccessToken, timeout.Token);
    }

    private static string Scope(CloudProvider provider) => provider == CloudProvider.GoogleDrive
        ? $"openid email {GmailSendScope}"
        : "offline_access https://graph.microsoft.com/Mail.Send https://graph.microsoft.com/User.Read";

    private static void CheckGmailScope(CloudProvider provider, CloudStorageService.OAuthTokens tokens)
    {
        if (provider == CloudProvider.GoogleDrive && tokens.Scope is { } scope &&
            !scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(GmailSendScope, StringComparer.Ordinal))
            throw new InvalidOperationException(GmailMissingPermission);
    }

    private static string? ReadString(JsonElement profile, string key) =>
        profile.ValueKind == JsonValueKind.Object && profile.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string token, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await Http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            var status = (int)response.StatusCode;
            var reason = ReadErrorReason(await response.Content.ReadAsStringAsync(ct));
            var detail = reason is null ? $"HTTP {status}" : $"HTTP {status} · {reason}";
            var message = reason switch
            {
                "SERVICE_DISABLED" or "accessNotConfigured" => "Activa la API de Gmail en el mismo proyecto de Google Cloud donde creaste el Client ID y vuelve a enviar la prueba.",
                "ACCESS_TOKEN_SCOPE_INSUFFICIENT" or "insufficientPermissions" => GmailMissingPermission,
                "domainPolicy" => "La organización de Google Workspace bloqueó el envío desde YBackup. Pide al administrador que autorice la aplicación.",
                "dailyLimitExceeded" or "rateLimitExceeded" or "userRateLimitExceeded" or "quotaExceeded" => "Google ha aplicado un límite de envío. Revisa las cuotas de Gmail antes de volver a intentarlo.",
                _ => "El proveedor de correo rechazó la solicitud OAuth. Comprueba los permisos de envío."
            };
            throw new InvalidOperationException($"{message} ({detail})");
        }
    }

    private static string? ReadErrorReason(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object) return null;

            foreach (var key in new[] { "details", "errors" })
            {
                if (!error.TryGetProperty(key, out var entries) || entries.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in entries.EnumerateArray())
                {
                    if (SafeErrorCode(ReadString(entry, "reason")) is { } reason) return reason;
                }
            }
            return SafeErrorCode(ReadString(error, "code")) ?? SafeErrorCode(ReadString(error, "status"));
        }
        catch (JsonException) { return null; }
    }

    private static string? SafeErrorCode(string? code) =>
        code is { Length: > 0 and <= 80 } && char.IsAsciiLetter(code[0]) &&
        code.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') ? code : null;

    private static void ChangeAccount(Action change)
    {
        using var mutex = new Mutex(false, MutexName);
        try
        {
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                    throw new IOException("No se pudo actualizar la cuenta de correo porque está en uso.");
            }
            catch (AbandonedMutexException) { }
            try { change(); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException("Windows no permitió actualizar la cuenta de correo.", ex);
        }
    }

    private static void Save(OAuthEmailAccount account)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AccountPath)!);
        var temporary = AccountPath + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(account));
            File.Move(temporary, AccountPath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
