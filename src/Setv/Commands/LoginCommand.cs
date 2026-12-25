using System.CommandLine;
using System.Text;
using SporteuropeTV.Cli.Api;

namespace SporteuropeTV.Cli.Commands;

/// <summary>Signing in and out.</summary>
internal static class LoginCommand
{
    private const string HowToProvide =
        "Provide SETV_EMAIL and SETV_PASSWORD, pass --password or pipe the password in with --password-stdin, " +
        "or configure a credential command (setv config set credential-command ...).";

    public static Command Create()
    {
        var email = new Option<string?>("--email") { Description = "E-mail address of the account. Defaults to SETV_EMAIL, then the configured email." };
        var password = new Option<string?>("--password") { Description = "Password of the account. Visible in the process list and the shell history; prefer --password-stdin or SETV_PASSWORD." };
        var passwordStdin = new Option<bool>("--password-stdin") { Description = "Read the password from standard input (first line)." };
        var replaceOldest = new Option<bool>("--replace-oldest-device") { Description = "If the account's device limit is reached, sign out the least recently used device to make room." };
        var command = new Command("login", "Sign in to sporteurope.tv and store the session.") { email, password, passwordStdin, replaceOldest };
        command.SetAction(async (parse, _) =>
        {
            var settings = CommandSupport.ResolveSettings(parse);
            var givenEmail = parse.GetValue(email);
            var givenPassword = parse.GetValue(password);
            if (parse.GetValue(passwordStdin))
            {
                if (givenPassword is not null) throw new SetvException("Give either --password or --password-stdin, not both.");
                givenPassword = ReadPasswordFromStdin();
            }
            var provider = new CredentialProvider(settings, givenEmail, givenPassword);
            var credentials = provider.Resolve() ?? Prompt(settings, givenEmail);

            using var client = new SporteuropeClient(settings, SessionStore.Default, provider);
            await client.SignInAsync(credentials, parse.GetValue(replaceOldest) ? DeviceLimitPolicy.ReplaceOldest : null);
            var user = await client.UserAsync();
            Console.WriteLine($"Signed in as {user.Str("name")} | channel: {user.At("profile").Str("name") ?? "-"}");
            return ExitCodes.Ok;
        });
        return command;
    }

    public static Command Logout()
    {
        var command = new Command("logout", "End the session on sporteurope.tv (frees its device slot) and delete it locally.");
        command.SetAction(async (parse, _) =>
        {
            var settings = CommandSupport.ResolveSettings(parse);
            using var client = new SporteuropeClient(settings, SessionStore.Default, new NoCredentials());
            var hadSession = client.HasSession;
            await client.SignOutAsync();
            Console.WriteLine(hadSession ? "Signed out." : "There was no session.");
            return ExitCodes.Ok;
        });
        return command;
    }

    private static string ReadPasswordFromStdin()
    {
        var line = Console.In.ReadLine();
        return string.IsNullOrEmpty(line)
            ? throw new SetvException("--password-stdin was given, but standard input was empty.", ExitCodes.NotSignedIn)
            : line;
    }

    /// <summary>Asks at the terminal. Without a terminal there is nobody to ask, so that is an error.</summary>
    private static Credentials Prompt(Settings settings, string? givenEmail)
    {
        if (Console.IsInputRedirected)
            throw new SetvException("No sign-in data available. " + HowToProvide, ExitCodes.NotSignedIn);

        var mail = FirstNonEmpty(givenEmail, Environment.GetEnvironmentVariable("SETV_EMAIL"), settings.Email);
        if (mail is null)
        {
            Console.Write("E-mail: ");
            mail = FirstNonEmpty(Console.ReadLine()?.Trim()) ?? throw new SetvException("No e-mail address entered.", ExitCodes.NotSignedIn);
        }
        Console.Write($"Password for {mail}: ");
        var password = ReadHidden();
        Console.WriteLine();
        if (password.Length == 0) throw new SetvException("No password entered.", ExitCodes.NotSignedIn);
        return new Credentials(mail, password);
    }

    private static string ReadHidden()
    {
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) return text.ToString();
            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0) text.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>Signing out must never trigger a sign-in.</summary>
    private sealed class NoCredentials : ICredentialProvider
    {
        public Credentials? Resolve() => null;
    }
}
