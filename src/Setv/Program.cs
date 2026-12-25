using System.CommandLine;
using System.Text;
using Microsoft.Playwright;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Commands;

Console.OutputEncoding = Encoding.UTF8;

var root = new RootCommand("Unofficial command-line client for the creator area of sporteurope.tv.")
{
    LoginCommand.Create(),
    ReadCommands.WhoAmI(),
    ReadCommands.List(),
    ReadCommands.Show(),
    ReadCommands.Livestreams(),
    WriteCommands.Create(),
    WriteCommands.Update(),
    WriteCommands.Publish(),
    WriteCommands.Unpublish(),
    ConfigCommand.Create(),
};
root.Options.Add(CommandSupport.Language);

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
catch (PlaywrightException e)
{
    Console.Error.WriteLine($"Browser error: {e.Message}");
    return ExitCodes.Error;
}
