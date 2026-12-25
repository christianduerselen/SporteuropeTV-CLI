namespace SporteuropeTV.Cli;

/// <summary>Process exit codes of the tool.</summary>
internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Error = 1;

    /// <summary>No usable session: never signed in, session expired, or sign-in not completed.</summary>
    public const int NotSignedIn = 3;
}

/// <summary>An error that is reported to the user as a plain message, without a stack trace.</summary>
internal sealed class SetvException(string message, int exitCode = ExitCodes.Error) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}
