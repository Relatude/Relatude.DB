using System.Diagnostics;
using Relatude.DB.Cli.Ui;

namespace Relatude.DB.Cli.Commands;

/// <summary>"relatude ui": the tool as a page in the browser, for now publishing a project to Relatude hosting.</summary>
public static class UiCommand {
    public static async Task<int> RunAsync(CommandArgs args) {
        args.Accept("port", "from", "no-browser");
        var folder = Path.GetFullPath(args.SinglePositional("folder") ?? Directory.GetCurrentDirectory());
        if (!Directory.Exists(folder)) throw new UsageException("There is no folder " + folder + ".");
        var service = (args.Get("from") ?? NewFromRecipe.DefaultService).TrimEnd('/');
        if (!Uri.TryCreate(service, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")) {
            throw new UsageException("--from takes the address of a Relatude service, such as " + NewFromRecipe.DefaultService + ".");
        }
        var port = args.GetInt("port") ?? 0;
        if (port is < 0 or > 65535) throw new UsageException("--port takes a port number, or 0 for any free one.");

        await using var server = new UiServer(folder, service);
        try {
            await server.StartAsync(port);
        } catch (IOException e) {
            throw new CliException("The page could not be served on port " + port + ": " + e.Message);
        }
        Output.WriteLine("Relatude UI for " + folder);
        Output.WriteLine("  " + server.PageAddress);
        Output.WriteLine("Press Ctrl+C to stop.");
        Output.Flush();
        if (!args.Flag("no-browser")) openBrowser(server.PageAddress);

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => {
            e.Cancel = true;
            stop.Cancel();
        };
        try {
            await Task.Delay(Timeout.Infinite, stop.Token);
        } catch (OperationCanceledException) { }
        return 0;
    }

    static void openBrowser(string url) {
        try {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", [url]);
            else Process.Start("xdg-open", [url]);
        } catch (Exception) {
            Output.Info("Open the address above in a browser.");
        }
    }
}
