using System.Diagnostics;
using WindowsGSH.Core.Modules;
using WindowsGSH.Core.Query;
using WindowsGSH.Core.Servers;

namespace WindowsGSH.Modules.VintageStory;

public sealed class VintageStoryModule :
    IGameServerModule,
    IManifestBackedModule,
    IModuleExistingServerImportCapability,
    IModulePortCapability,
    IModuleUpdateCapability
{
    private ModuleManifest? _manifest;
    private string _moduleDirectory = AppContext.BaseDirectory;
    private ModuleManifest Manifest => _manifest ??= ModuleManifest.Load(Path.Combine(_moduleDirectory, "module.json"));

    public string Id => Manifest.Id;
    public string Name => Manifest.Name;
    public string Version => Manifest.Version;
    public ModuleCapabilities Capabilities => Manifest.ToCapabilities(false, false) with { SupportsUpdate = true };
    public SteamInstallDefinition? SteamInstall => null;
    public ModuleRuntimeDefinition Runtime => Manifest.ToRuntime();

    public void Configure(ModuleManifest manifest, string moduleDirectory)
    {
        _manifest = manifest;
        _moduleDirectory = moduleDirectory;
    }

    public IReadOnlyList<ConfigFieldDefinition> GetConfigFields() => Manifest.ToConfigFields();
    public IReadOnlyList<ServerPortDefinition> GetPorts() => Manifest.ToPorts();
    public IReadOnlyList<ServerAddonDefinition> GetAddonDefinitions() => Manifest.ToAddons();
    public IReadOnlyList<ServerBackupTargetDefinition> GetBackupTargets() => Manifest.ToBackupTargets();

    public string GetServerName(IReadOnlyDictionary<string, object?> settings) =>
        settings.TryGetValue("server.name", out var name) && name is not null
            ? name.ToString()!
            : "Vintage Story Dedicated Server";

    public ServerDisplayInfo GetDisplayInfo(ServerInstance instance) =>
        new("0.0.0.0", Get(instance, "network.port", "42420"), string.Empty);

    public Task<IReadOnlyDictionary<string, object?>> ReadConfigFileSettingsAsync(
        ServerInstance instance,
        CancellationToken cancellationToken) =>
        VintageStorySettings.ReadAsync(instance.InstallPath, cancellationToken);

    public Task WriteConfigFileSettingsAsync(ServerInstance instance, CancellationToken cancellationToken) =>
        VintageStorySettings.WriteAsync(instance, cancellationToken);

    public Task<InstallPlan> CreateInstallPlanAsync(ServerInstance instance, CancellationToken cancellationToken) =>
        Task.FromResult(new InstallPlan(
            "Vintage Story official download API",
            string.Empty,
            instance.InstallPath,
            ["WindowsGSH will resolve and download the selected official Vintage Story Windows server release."]));

    public async Task<ModuleUpdateResult> UpdateAsync(
        ServerInstance instance,
        CancellationToken cancellationToken)
    {
        if (IsServerRunning(instance))
        {
            throw new InvalidOperationException("Stop the Vintage Story server before installing or updating it.");
        }

        var channel = Get(instance, "installation.channel", "stable");
        var requestedVersion = Get(instance, "installation.version", "latest");
        var stagingPath = Path.Combine(
            instance.ServerFolder,
            $".vintage-story-install-{Guid.NewGuid():N}");

        try
        {
            var client = new VintageStoryDownloadClient();
            var release = await client.ResolveAsync(channel, requestedVersion, cancellationToken);
            await client.DownloadAndExtractAsync(release, stagingPath, cancellationToken);
            VintageStoryDownloadClient.Deploy(Path.Combine(stagingPath, "extracted"), instance.InstallPath);

            return new ModuleUpdateResult(
                Updated: true,
                Message: $"Vintage Story server {release.Version} ({channel}) installed. VintagestoryData was preserved.",
                InstalledBuildId: release.Version,
                DownloadedFileName: release.FileName);
        }
        finally
        {
            if (Directory.Exists(stagingPath))
            {
                try
                {
                    Directory.Delete(stagingPath, recursive: true);
                }
                catch (IOException)
                {
                    // A failed cleanup must not hide the install result. The uniquely named staging
                    // directory contains only the vendor archive and extracted program files.
                }
                catch (UnauthorizedAccessException)
                {
                    // See the cleanup note above.
                }
            }
        }
    }

    public Task<ProcessStartInfo> CreateStartInfoAsync(ServerInstance instance, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(instance.InstallPath, Runtime.StartPath),
            WorkingDirectory = instance.InstallPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("--dataPath");
        startInfo.ArgumentList.Add(Path.Combine(instance.InstallPath, "VintagestoryData"));
        return Task.FromResult(startInfo);
    }

    public async Task<Process?> StartAsync(ServerInstance instance, CancellationToken cancellationToken)
    {
        if (!IsInstallValid(instance))
        {
            throw new FileNotFoundException("VintagestoryServer.exe was not found. Install or update the server first.");
        }

        await EnsureCompleteServerConfigAsync(instance, cancellationToken);

        var process = new Process
        {
            StartInfo = await CreateStartInfoAsync(instance, cancellationToken),
            EnableRaisingEvents = true
        };
        process.Start();
        return process;
    }

    private async Task EnsureCompleteServerConfigAsync(ServerInstance instance, CancellationToken cancellationToken)
    {
        if (await VintageStorySettings.HasCompleteRoleConfigurationAsync(instance.InstallPath, cancellationToken))
        {
            return;
        }

        var dataPath = Path.Combine(instance.InstallPath, "VintagestoryData");
        var configPath = Path.Combine(dataPath, "serverconfig.json");
        Directory.CreateDirectory(dataPath);
        if (File.Exists(configPath))
        {
            File.Copy(configPath, configPath + ".windowsgsh-incomplete.bak", overwrite: true);
        }

        var generatorInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(instance.InstallPath, Runtime.StartPath),
            WorkingDirectory = instance.InstallPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        generatorInfo.ArgumentList.Add("--dataPath");
        generatorInfo.ArgumentList.Add(dataPath);
        generatorInfo.ArgumentList.Add("--genconfig");

        using var generator = new Process { StartInfo = generatorInfo };
        if (!generator.Start())
        {
            throw new InvalidOperationException("Vintage Story could not start its default configuration generator.");
        }

        var standardOutput = generator.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = generator.StandardError.ReadToEndAsync(cancellationToken);
        await generator.WaitForExitAsync(cancellationToken);
        var output = await standardOutput;
        var error = await standardError;
        if (generator.ExitCode != 0 || !await VintageStorySettings.HasCompleteRoleConfigurationAsync(instance.InstallPath, cancellationToken))
        {
            var detail = string.Join(" ", new[] { output, error }.Where(value => !string.IsNullOrWhiteSpace(value))).Trim();
            throw new InvalidOperationException($"Vintage Story failed to generate a complete server configuration (exit code {generator.ExitCode}).{(detail.Length == 0 ? string.Empty : " " + detail)}");
        }

        await VintageStorySettings.WriteAsync(instance, cancellationToken);
    }

    public async Task StopAsync(ServerInstance instance, CancellationToken cancellationToken)
    {
        foreach (var process in ServerProcessLocator.FindProcesses(this, instance.InstallPath))
        {
            using (process)
            {
                if (process.HasExited)
                {
                    continue;
                }

                process.CloseMainWindow();
                await Task.Delay(5000, cancellationToken);
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(cancellationToken);
                }
            }
        }
    }

    public bool IsInstallValid(ServerInstance instance) =>
        File.Exists(Path.Combine(instance.InstallPath, Runtime.StartPath));

    public string? GetConsoleLogPath(ServerInstance instance) => instance.InstallPath;

    public Task<QueryResult> QueryAsync(ServerInstance instance, CancellationToken cancellationToken) =>
        Task.FromResult(new QueryResult(ModuleServerStatus.Unknown, Message: "WindowsGSH uses process status for Vintage Story."));

    public Task<string> ExecuteRconCommandAsync(
        ServerInstance instance,
        string command,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<Process>> StartAddonProcessesAsync(
        ServerInstance instance,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Process>>([]);

    public ServerAddonStatus GetAddonStatus(ServerInstance instance, string addonId) =>
        new(addonId, false, false, "Unknown addon");

    public Task InstallAddonAsync(ServerInstance instance, string addonId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task RemoveAddonAsync(ServerInstance instance, string addonId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public bool CanImport(string path)
    {
        try
        {
            return File.Exists(Path.Combine(Resolve(path), Runtime.StartPath));
        }
        catch
        {
            return false;
        }
    }

    public Task<ModuleExistingServerImportProbe> PreviewImportAsync(string path, CancellationToken cancellationToken)
    {
        var source = Path.GetFullPath(path);
        var install = Resolve(source);
        if (!File.Exists(Path.Combine(install, Runtime.StartPath)))
        {
            throw new InvalidDataException("VintagestoryServer.exe was not found.");
        }

        return PreviewAsync(source, install, cancellationToken);
    }

    private async Task<ModuleExistingServerImportProbe> PreviewAsync(
        string source,
        string install,
        CancellationToken cancellationToken)
    {
        var values = await VintageStorySettings.ReadAsync(install, cancellationToken);
        var name = values.TryGetValue("server.name", out var configured) && configured is not null
            ? configured.ToString()!
            : Path.GetFileName(source);
        return new ModuleExistingServerImportProbe(
            name,
            install,
            values,
            ["WindowsGSH can update imported program files; VintagestoryData remains preserved."]);
    }

    private string Resolve(string path)
    {
        var source = Path.GetFullPath(path);
        if (File.Exists(Path.Combine(source, Runtime.StartPath)))
        {
            return source;
        }

        var serverFiles = Path.Combine(source, "serverfiles");
        return File.Exists(Path.Combine(serverFiles, Runtime.StartPath)) ? serverFiles : source;
    }

    private bool IsServerRunning(ServerInstance instance)
    {
        var processes = ServerProcessLocator.FindProcesses(this, instance.InstallPath);
        try
        {
            return processes.Any(process => !process.HasExited);
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static string Get(ServerInstance instance, string key, string fallback) =>
        instance.Settings.TryGetValue(key, out var value) && value is not null
            ? value.ToString()!.Trim()
            : fallback;
}
