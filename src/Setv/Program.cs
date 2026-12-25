using System.CommandLine;
using System.Text;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Commands;
using SporteuropeTV.Cli.Update;

Console.OutputEncoding = Encoding.UTF8;
if (Console.IsInputRedirected) Console.InputEncoding = Encoding.UTF8; // a piped password may contain non-ASCII characters

SelfUpdater.RemoveLeftover(); // what a self-update on Windows had to leave behind

var root = new RootCommand("Unofficial command-line client for the creator area of sporteurope.tv.")
{
    LoginCommand.Create(),
    LoginCommand.Logout(),
    ReadCommands.WhoAmI(),
    ReadCommands.Devices(),
    ReadCommands.List(),
    ReadCommands.Show(),
    ReadCommands.Livestreams(),
    WriteCommands.Create(),
    WriteCommands.Update(),
    WriteCommands.Publish(),
    WriteCommands.Unpublish(),
    WriteCommands.Delete(),
    ConfigCommand.Create(),
    SelfUpdateCommand.Create(),
};
root.Options.Add(CommandSupport.Language);
root.Options.Add(CommandSupport.TimeZone);

try
{
    // Errors are reported below as plain messages, so the library's stack-trace handler stays off.
    return await root.Parse(args).InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
}
catch (SetvException e)
{
    Console.Error.WriteLine(e.Message);
    return e.ExitCode;
}
catch (HttpRequestException e)
{
    Console.Error.WriteLine($"Network error: {e.Message}");
    return ExitCodes.Error;
}
catch (TaskCanceledException)
{
    Console.Error.WriteLine("Network error: sporteurope.tv did not answer in time.");
    return ExitCodes.Error;
}
