using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SporteuropeTV.Cli.Api;

/// <summary>Sign-in data. Only ever held in memory and sent to the sign-in call.</summary>
internal sealed record Credentials(string Email, string Password)
{
    // Keeps the password out of logs and exception messages that print the record.
    public override string ToString() => $"Credentials {{ Email = {Email} }}";
}

internal interface ICredentialProvider
{
    /// <summary>The sign-in data, or null when none is configured. Never asks the user.</summary>
    Credentials? Resolve();
}

/// <summary>
/// Finds the sign-in data for unattended use. E-mail: given value, then SETV_EMAIL, then the setting
/// "email", then the credential command. Password: given value, then SETV_PASSWORD, then the credential
/// command. There is deliberately no way to pass the password as a command-line argument, where it
/// would end up in the process list and the shell history.
/// </summary>
internal sealed class CredentialProvider(Settings settings, string? email = null, string? password = null) : ICredentialProvider
{
    private bool _resolved;
    private Credentials? _credentials;

    public Credentials? Resolve()
    {
        if (_resolved) return _credentials;
        _resolved = true;

        var mail = NullIfEmpty(email) ?? NullIfEmpty(Environment.GetEnvironmentVariable("SETV_EMAIL")) ?? NullIfEmpty(settings.Email);
        var secret = NullIfEmpty(password) ?? NullIfEmpty(Environment.GetEnvironmentVariable("SETV_PASSWORD"));
        if (secret is null && NullIfEmpty(settings.CredentialCommand) is { } command)
        {
            var (helperMail, helperSecret) = ParseHelperOutput(RunHelper(command));
            secret = helperSecret;
            mail ??= helperMail;
        }

        if (secret is null) return null;
        if (mail is null)
            throw new SetvException("A password is available but no e-mail address. Set SETV_EMAIL or run: setv config set email <address>", ExitCodes.NotSignedIn);
        return _credentials = new Credentials(mail, secret);
    }

    /// <summary>
    /// Reads what a credential command printed: either the password on the first line, or a JSON object
    /// with "password" and optionally "username"/"email", bare or below "login" (the form of
    /// "bw get item").
    /// </summary>
    internal static (string? Email, string? Password) ParseHelperOutput(string output)
    {
        var text = output.Trim();
        if (text.StartsWith('{'))
        {
            JsonNode? item;
            try { item = JsonNode.Parse(text); }
            catch (JsonException) { throw new SetvException("The credential command printed JSON that cannot be read."); }
            var login = item.At("login") ?? item;
            return (NullIfEmpty(login.Str("username")) ?? NullIfEmpty(login.Str("email")), Required(login.Str("password")));
        }
        return (null, Required(output.Split('\n')[0].TrimEnd('\r')));

        static string Required(string? value) =>
            NullIfEmpty(value) ?? throw new SetvException("The credential command printed no password.");
    }

    private static string RunHelper(string command)
    {
        var start = new ProcessStartInfo
        {
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        if (OperatingSystem.IsWindows())
        {
            start.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            start.Arguments = $"/d /s /c \"{command}\"";
        }
        else
        {
            start.FileName = "/bin/sh";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
        }

        using var process = Process.Start(start) ?? throw new SetvException("The credential command could not be started.");
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            throw new SetvException("The credential command did not finish within 2 minutes.");
        }
        if (process.ExitCode != 0)
            throw new SetvException($"The credential command failed with exit code {process.ExitCode}.", ExitCodes.NotSignedIn);
        return output.GetAwaiter().GetResult();
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
