using System.Diagnostics;
using System.IO.Compression;

namespace Relatude.DB.Cli.Ui;

/// <summary>
/// How a publish goes: <see cref="Source"/> sends the files below <see cref="Root"/> for the service to build, in place
/// of building here; without <see cref="Follow"/> it ends once the service has taken the zip.
/// </summary>
public sealed record PublishOptions(bool Source = false, string? Root = null, bool Follow = true, Action<string>? OnLine = null);

/// <summary>
/// One publish to Relatude hosting: dotnet publish of the project in Release, its output zipped with the files at the
/// root, the zip sent to the app, then the service's operation followed until the deployment is live or has failed.
/// The page reads <see cref="Snapshot"/> as it goes; the command line is told each line of the log.
/// </summary>
public sealed class PublishJob {
    public static readonly string[] Steps = ["build", "zip", "upload", "deploy"];
    static readonly string[] _dataFolders = ["Relatude.Data", "Relatude.Data.Temp", "relatude.db"];
    static readonly string[] _notSource = ["bin", "obj", "node_modules", ".git", ".vs", ".idea", "Relatude.Data", "Relatude.Data.Temp"];
    const int MaxLogLines = 5000;

    readonly Lock _lock = new();
    readonly List<string> _log = [];
    readonly CancellationTokenSource _cancel = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly PublishOptions _options;

    public Guid Id { get; } = Guid.NewGuid();
    public string Project { get; }
    public Guid AppId { get; }
    public string State { get; private set; } = "running";
    public string Step { get; private set; } = "build";
    public string Message { get; private set; } = "Starting";
    public string? Error { get; private set; }
    public long ZipBytes { get; private set; }
    public long SentBytes { get; private set; }
    public int? Deployment { get; private set; }
    public string? Address { get; private set; }
    public string[] Warnings { get; private set; } = [];
    public string[] DeploySteps { get; private set; } = [];
    public int DeployStep { get; private set; }
    public string? DeployState { get; private set; }

    /// <summary>Done when the publish has ended, however it went: <see cref="State"/> says how.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    PublishJob(string project, Guid appId, PublishOptions options) {
        Project = project;
        AppId = appId;
        _options = options;
    }

    public static PublishJob Start(string project, Guid appId, HostingClient hosting, long maxUploadBytes, PublishOptions? options = null) {
        var job = new PublishJob(project, appId, options ?? new());
        job.Completion = Task.Run(() => job.runAsync(hosting, maxUploadBytes));
        return job;
    }

    public void Cancel() => _cancel.Cancel();

    public bool Finished => State != "running";

    public object Snapshot(int after) {
        lock (_lock) {
            var from = Math.Clamp(after, 0, _log.Count);
            return new {
                Id, AppId, State, Step, Steps, Message, Error, ZipBytes, SentBytes, Deployment, Address, Warnings, DeploySteps, DeployStep, DeployState,
                Seconds = (int)_clock.Elapsed.TotalSeconds,
                LogFrom = from,
                Log = _log.Skip(from).ToArray(),
            };
        }
    }

    void say(string message) {
        lock (_lock) Message = message;
        log(message);
    }

    void log(string line) {
        lock (_lock) {
            _log.Add(line);
            if (_log.Count > MaxLogLines) _log.RemoveRange(0, _log.Count - MaxLogLines);
        }
        _options.OnLine?.Invoke(line);
    }

    async Task runAsync(HostingClient hosting, long maxUploadBytes) {
        var ct = _cancel.Token;
        var work = Path.Combine(Path.GetTempPath(), "relatude-publish-" + Id.ToString("N")[..12]);
        try {
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, LocalProject.NameOf(Project) + ".zip");
            int files;
            string? projectInZip = null;
            if (_options.Source) {
                var root = Path.GetFullPath(_options.Root ?? Path.GetDirectoryName(Project)!);
                projectInZip = Path.GetRelativePath(root, Project).Replace('\\', '/');
                if (projectInZip.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(projectInZip)) throw new HostingCallException("The project is not in " + root + ".", 0);
                Step = "zip";
                say("Zipping the source in " + root);
                files = ZipSource(root, zip);
            } else {
                var output = Path.Combine(work, "out");
                await buildAsync(output, ct);
                Step = "zip";
                say("Zipping the published files");
                files = Zip(output, zip);
            }
            ZipBytes = new FileInfo(zip).Length;
            log($"{files} files, {Output.Bytes(ZipBytes)}");
            if (maxUploadBytes > 0 && ZipBytes > maxUploadBytes) throw new HostingCallException($"The zip is {Output.Bytes(ZipBytes)}, more than the {Output.Bytes(maxUploadBytes)} hosting takes.", 413);

            Step = "upload";
            say("Sending the zip to Relatude hosting");
            var name = LocalProject.NameOf(Project) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip";
            var taken = await hosting.UploadAsync(AppId, zip, name, projectInZip, new Progress<long>(n => SentBytes = n), ct);
            SentBytes = ZipBytes;
            Deployment = taken.Number;
            Warnings = taken.Warnings;
            foreach (var warning in Warnings) log("warning: " + warning);
            if (!_options.Follow) {
                Step = "done";
                say($"Deployment #{Deployment} taken; the service " + (taken.Source ? "builds and deploys it" : "deploys it"));
                State = "succeeded";
                return;
            }
            if (taken.OperationId is null) throw new HostingCallException("The service took the zip but named no operation to follow.", 0);

            Step = "deploy";
            say($"Deployment #{Deployment} taken; following it on the server" + (taken.Source ? ", which builds it first" : ""));
            await followAsync(hosting, taken.OperationId.Value, ct);

            Address = await hosting.AddressAsync(AppId, ct);
            Step = "done";
            say($"Deployment #{Deployment} is live" + (Address is { Length: > 0 } ? " at " + Address : ""));
            State = "succeeded";
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            Error = Step == "deploy" ? "Stopped following it here. The deployment goes on on the server." : "Stopped.";
            log(Error);
            State = "cancelled";
        } catch (Exception e) {
            Error = e.Message;
            log("error: " + e.Message);
            State = "failed";
        } finally {
            hosting.Dispose();
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    async Task buildAsync(string output, CancellationToken ct) {
        say("Building " + LocalProject.NameOf(Project) + " in Release with dotnet publish");
        var start = new ProcessStartInfo("dotnet") {
            WorkingDirectory = Path.GetDirectoryName(Project)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "publish", Project, "-c", "Release", "-o", output, "--nologo", "--no-self-contained", "-tl:off", "-nodeReuse:false" }) start.ArgumentList.Add(a);
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["NO_COLOR"] = "1";
        start.Environment["MSBUILDTERMINALLOGGER"] = "off";
        using var process = Process.Start(start) ?? throw new HostingCallException("dotnet could not be started.", 0);
        var errors = new List<string>();
        void line(string? text, bool error) {
            if (string.IsNullOrWhiteSpace(text)) return;
            log(text);
            if (error || text.Contains(": error ", StringComparison.Ordinal)) lock (errors) errors.Add(text.Trim());
        }
        var reading = Task.WhenAll(
            Task.Run(async () => { while (await process.StandardOutput.ReadLineAsync(ct) is { } l) line(l, false); }, ct),
            Task.Run(async () => { while (await process.StandardError.ReadLineAsync(ct) is { } l) line(l, true); }, ct));
        try {
            await process.WaitForExitAsync(ct);
            await reading;
        } catch (OperationCanceledException) {
            try { process.Kill(entireProcessTree: true); } catch (Exception) { }
            throw;
        }
        if (process.ExitCode != 0) {
            var first = errors.Distinct().Take(3).ToList();
            throw new HostingCallException("dotnet publish failed" + (first.Count > 0 ? ": " + string.Join(" ", first) : $" (exit code {process.ExitCode}). The log says why."), 0);
        }
    }

    /// <summary>Zips a publish folder with its files at the root and forward slashes, leaving out a database's own folders.</summary>
    public static int Zip(string folder, string zipPath) {
        var count = 0;
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) {
            var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (_dataFolders.Contains(relative.Split('/')[0], StringComparer.OrdinalIgnoreCase)) continue;
            zip.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
            count++;
        }
        if (count == 0) throw new HostingCallException("dotnet publish wrote no files.", 0);
        return count;
    }

    /// <summary>Zips a project's source from its root, leaving out what a build makes and a database's own folders.</summary>
    public static int ZipSource(string root, string zipPath) {
        var count = 0;
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            var parts = relative.Split('/');
            if (parts[..^1].Any(folder => _notSource.Contains(folder, StringComparer.OrdinalIgnoreCase))) continue;
            zip.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
            count++;
        }
        if (count == 0) throw new HostingCallException("There are no files to send in " + root + ".", 0);
        return count;
    }

    async Task followAsync(HostingClient hosting, Guid operationId, CancellationToken ct) {
        var lastLog = 0;
        while (true) {
            var answer = await hosting.OperationAsync(operationId, ct);
            var op = answer.GetProperty("operation");
            var state = op.GetProperty("state").GetString() ?? "";
            var steps = op.GetProperty("steps").EnumerateArray().Select(s => s.GetString() ?? "").ToArray();
            lock (_lock) {
                DeploySteps = steps;
                DeployStep = op.GetProperty("step").GetInt32();
                DeployState = state;
            }
            var serverLog = (answer.GetProperty("log").GetString() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in serverLog.Skip(lastLog)) log("server: " + line);
            lastLog = Math.Max(lastLog, serverLog.Length);
            var activity = op.TryGetProperty("activity", out var a) ? a.GetString() : null;
            lock (_lock) Message = state switch {
                "queued" => "Waiting for its turn on the server",
                "waiting" => "The server will try again" + (activity is { Length: > 0 } ? ": " + activity : ""),
                _ => activity is { Length: > 0 } ? activity : "Deploying",
            };
            switch (state) {
                case "succeeded": return;
                case "failed":
                case "cancelled":
                    var error = op.GetProperty("error").GetString();
                    throw new HostingCallException("The deployment " + state + (error is { Length: > 0 } ? ": " + error : "."), 0);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
}
