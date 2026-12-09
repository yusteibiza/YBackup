using System.Net;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace YBackup.Services;

public sealed record SmtpAccount(string Server, int Port, string Sender, string Username, string ProtectedPassword, string Security = "StartTls");

public static class TaskEmailService
{
    private const string AccountKey = "Email.SmtpAccount";
    public static bool HasAccount() => OAuthEmailService.Load() is not null || LoadAccount() is not null;

    public static SmtpAccount? LoadAccount()
    {
        var stored = Preferences.Get(AccountKey, "");
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try { return JsonSerializer.Deserialize<SmtpAccount>(stored); }
        catch (JsonException) { return null; }
    }

    public static void SaveAccount(string server, int port, string sender, string username, string password, string security)
    {
        if (string.IsNullOrWhiteSpace(server)) throw new ArgumentException("Indica el servidor SMTP.");
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "El puerto SMTP debe estar entre 1 y 65535.");
        if (!string.IsNullOrWhiteSpace(username) && string.IsNullOrEmpty(password)) throw new ArgumentException("Indica la contraseña SMTP del usuario configurado.");
        ValidateAddress(sender, "remitente");
        if (security is not ("StartTls" or "SslTls")) throw new ArgumentException("Elige STARTTLS o SSL/TLS para la conexión SMTP.");
        var account = new SmtpAccount(server.Trim(), port, sender.Trim(), username.Trim(), TaskSecretProtector.ProtectValue(password), security);
        Preferences.Set(AccountKey, JsonSerializer.Serialize(account));
    }

    public static async Task SendCompletionAsync(string recipients, string subject, string body, CancellationToken cancellationToken = default)
    {
        var oauth = OAuthEmailService.Load();
        var account = oauth is null ? LoadAccount() ?? throw new InvalidOperationException("Configura primero una cuenta de correo en Ajustes.") : null;
        using var message = new MailMessage { From = new MailAddress(oauth?.Address ?? account!.Sender), Subject = subject, Body = body };
        foreach (var address in recipients.Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
            message.To.Add(new MailAddress(address));
        if (message.To.Count == 0) throw new InvalidOperationException("Indica al menos una dirección de correo en la tarea.");
        cancellationToken.ThrowIfCancellationRequested();
        if (oauth is not null)
        {
            await OAuthEmailService.SendMailAsync(oauth, message, cancellationToken);
            return;
        }
        var password = TaskSecretProtector.UnprotectValue(account!.ProtectedPassword);
        var security = account.Port == 465 && account.Security == "StartTls" ? "SslTls" : account.Security;
        await SendAsync(message, account.Server, account.Port, account.Username, password, security, cancellationToken);
    }

    public static async Task SendTestAsync(string server, int port, string sender, string username, string password, string recipient, string security, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(server)) throw new ArgumentException("Indica el servidor SMTP.");
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "El puerto SMTP debe estar entre 1 y 65535.");
        if (!string.IsNullOrWhiteSpace(username) && string.IsNullOrEmpty(password)) throw new ArgumentException("Indica la contraseña SMTP del usuario configurado.");
        ValidateAddress(sender, "remitente");
        ValidateAddress(recipient, "destinatario de prueba");
        using var message = new MailMessage(new MailAddress(sender.Trim()), new MailAddress(recipient.Trim()))
        {
            Subject = "Prueba de correo de YBackup",
            Body = "La configuración SMTP de YBackup funciona."
        };
        var effectiveSecurity = port == 465 && security == "StartTls" ? "SslTls" : security;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await SendAsync(message, server.Trim(), port, username.Trim(), password, effectiveSecurity, timeout.Token);
    }

    private static async Task SendAsync(MailMessage message, string server, int port, string username, string password, string security, CancellationToken cancellationToken)
    {
        if (security != "SslTls")
        {
#pragma warning disable SYSLIB0014
            using var client = new SmtpClient(server, port)
            {
                EnableSsl = true,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Timeout = 30000,
            };
#pragma warning restore SYSLIB0014
            if (!string.IsNullOrWhiteSpace(username)) client.Credentials = new NetworkCredential(username, password);
            cancellationToken.ThrowIfCancellationRequested();
            await client.SendMailAsync(message, cancellationToken);
            return;
        }

        await SendWithImplicitTlsAsync(message, server, port, username, password, cancellationToken);
    }

    private static async Task SendWithImplicitTlsAsync(MailMessage message, string server, int port, string username, string password, CancellationToken cancellationToken)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(server, port, cancellationToken);
        await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = server,
            EnabledSslProtocols = SslProtocols.None
        }, cancellationToken);

        await ExpectReplyAsync(tls, [220], cancellationToken);
        await SendCommandAsync(tls, "EHLO ybackup.local", [250], cancellationToken);
        if (!string.IsNullOrWhiteSpace(username))
        {
            await SendCommandAsync(tls, "AUTH LOGIN", [334], cancellationToken, authentication: true);
            await SendCommandAsync(tls, Convert.ToBase64String(Encoding.UTF8.GetBytes(username)), [334], cancellationToken, authentication: true);
            await SendCommandAsync(tls, Convert.ToBase64String(Encoding.UTF8.GetBytes(password)), [235], cancellationToken, authentication: true);
        }

        await SendCommandAsync(tls, $"MAIL FROM:<{message.From!.Address}>", [250], cancellationToken);
        foreach (MailAddress recipient in message.To)
            await SendCommandAsync(tls, $"RCPT TO:<{recipient.Address}>", [250, 251], cancellationToken);
        await SendCommandAsync(tls, "DATA", [354], cancellationToken);
        await WriteMessageDataAsync(tls, BuildMimeMessage(message), cancellationToken);
        await ExpectReplyAsync(tls, [250], cancellationToken);
        await SendCommandAsync(tls, "QUIT", [221], cancellationToken);
    }

    internal static string BuildMimeMessage(MailMessage message)
    {
        static string EncodeHeader(string value) => "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value.Replace("\r", " ").Replace("\n", " "))) + "?=";
        var recipients = string.Join(", ", message.To.Select(item => $"<{item.Address}>"));
        var body = Convert.ToBase64String(Encoding.UTF8.GetBytes(message.Body ?? ""));
        var wrappedBody = string.Join("\r\n", Enumerable.Range(0, (body.Length + 75) / 76).Select(i => body.Substring(i * 76, Math.Min(76, body.Length - i * 76))));
        return $"From: <{message.From!.Address}>\r\nTo: {recipients}\r\nSubject: {EncodeHeader(message.Subject)}\r\nDate: {DateTimeOffset.UtcNow:R}\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n{wrappedBody}\r\n";
    }

    private static async Task SendCommandAsync(Stream stream, string command, int[] acceptedCodes, CancellationToken cancellationToken, bool authentication = false)
    {
        await WriteAsciiAsync(stream, command + "\r\n", cancellationToken);
        await ExpectReplyAsync(stream, acceptedCodes, cancellationToken, authentication);
    }

    private static async Task ExpectReplyAsync(Stream stream, int[] acceptedCodes, CancellationToken cancellationToken, bool authentication = false)
    {
        var response = await ReadReplyAsync(stream, cancellationToken);
        var codeText = response.Length >= 3 ? response[..3] : response;
        if (codeText.Length == 3 && int.TryParse(codeText, out var code) && acceptedCodes.Contains(code)) return;
        if (authentication)
            throw new SmtpException($"El servidor SMTP rechazó la autenticación (código {(int.TryParse(codeText, out var status) ? status.ToString() : "desconocido")}). Respuesta del proveedor: {response}");
        else
            throw new SmtpException($"El servidor SMTP rechazó un paso de la conexión (código {codeText}). Respuesta: {response}");
    }

    private static async Task<string> ReadReplyAsync(Stream stream, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        string line;
        do
        {
            line = await ReadLineAsync(stream, cancellationToken);
            lines.Add(line);
        } while (line.Length >= 4 && line[3] == '-');
        return string.Join(" ", lines);
    }

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(one, cancellationToken);
            if (read == 0) throw new SmtpException("El servidor SMTP cerró la conexión inesperadamente.");
            if (one[0] == (byte)'\n') break;
            if (one[0] != (byte)'\r') bytes.Add(one[0]);
            if (bytes.Count > 8192) throw new SmtpException("El servidor SMTP envió una respuesta demasiado larga.");
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static Task WriteMessageDataAsync(Stream stream, string mime, CancellationToken cancellationToken)
    {
        // Escape dots inside DATA before appending the SMTP end-of-data marker.
        var escaped = mime.Replace("\r\n.", "\r\n..", StringComparison.Ordinal);
        if (escaped.StartsWith('.')) escaped = "." + escaped;
        return WriteAsciiAsync(stream, escaped + ".\r\n", cancellationToken);
    }

    private static async Task WriteAsciiAsync(Stream stream, string value, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static void ValidateAddress(string value, string description)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"Indica la dirección de correo del {description}.");
        try { _ = new MailAddress(value.Trim()); }
        catch (FormatException) { throw new ArgumentException($"La dirección de correo del {description} no tiene un formato válido."); }
        catch (ArgumentException) { throw new ArgumentException($"La dirección de correo del {description} no tiene un formato válido."); }
    }
}
