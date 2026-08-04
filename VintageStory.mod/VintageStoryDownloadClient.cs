using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace WindowsGSH.Modules.VintageStory;

internal sealed class VintageStoryDownloadClient
{
    private const long MaximumArchiveBytes = 1L * 1024 * 1024 * 1024;
    private const long MaximumExtractedBytes = 4L * 1024 * 1024 * 1024;
    private const int MaximumEntryCount = 20_000;
    private static readonly HttpClient HttpClient = CreateHttpClient();

    public async Task<VintageStoryRelease> ResolveAsync(
        string channel,
        string requestedVersion,
        CancellationToken cancellationToken)
    {
        channel = NormalizeChannel(channel);
        var releases = await ReadCatalogueAsync(channel, cancellationToken);
        var candidates = releases.Where(release => release.DownloadUrl != null).ToArray();
        if (candidates.Length == 0)
        {
            throw new InvalidOperationException($"Vintage Story returned no Windows server downloads for the {channel} channel.");
        }

        VintageStoryRelease? selected;
        if (string.IsNullOrWhiteSpace(requestedVersion) ||
            string.Equals(requestedVersion.Trim(), "latest", StringComparison.OrdinalIgnoreCase))
        {
            selected = candidates.FirstOrDefault(release => release.IsLatest) ??
                candidates.OrderByDescending(release => ParseVersion(release.Version)).First();
        }
        else
        {
            var exactVersion = requestedVersion.Trim().TrimStart('v', 'V');
            selected = candidates.FirstOrDefault(release =>
                string.Equals(release.Version.TrimStart('v', 'V'), exactVersion, StringComparison.OrdinalIgnoreCase));
        }

        return selected ?? throw new InvalidOperationException(
            $"Vintage Story version '{requestedVersion}' was not found in the official {channel} catalogue.");
    }

    public async Task DownloadAndExtractAsync(
        VintageStoryRelease release,
        string stagingPath,
        CancellationToken cancellationToken)
    {
        if (release.DownloadUrl == null)
        {
            throw new InvalidOperationException("The selected Vintage Story release has no Windows server download URL.");
        }

        ValidateDownloadUri(release.DownloadUrl);
        Directory.CreateDirectory(stagingPath);
        var archivePath = Path.Combine(stagingPath, "vintage-story-server.zip");

        using (var response = await HttpClient.GetAsync(
            release.DownloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumArchiveBytes)
            {
                throw new InvalidDataException("The Vintage Story server archive exceeds the allowed download size.");
            }

            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await CopyWithLimitAsync(input, output, MaximumArchiveBytes, cancellationToken);
        }

        VerifyMd5(archivePath, release.Md5);
        var extractedPath = Path.Combine(stagingPath, "extracted");
        ExtractSafely(archivePath, extractedPath);
    }

    public static void Deploy(string extractedPath, string installPath)
    {
        var contentRoot = ResolveContentRoot(extractedPath);
        var executable = Path.Combine(contentRoot, "VintagestoryServer.exe");
        if (!File.Exists(executable))
        {
            throw new InvalidDataException("The official archive did not contain VintagestoryServer.exe.");
        }

        Directory.CreateDirectory(installPath);
        CopyDirectory(contentRoot, installPath);
    }

    private async Task<IReadOnlyList<VintageStoryRelease>> ReadCatalogueAsync(
        string channel,
        CancellationToken cancellationToken)
    {
        var uri = new Uri($"https://api.vintagestory.at/{channel}.json");
        using var response = await HttpClient.GetAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The Vintage Story release catalogue had an unexpected format.");
        }

        var releases = new List<VintageStoryRelease>();
        foreach (var versionProperty in document.RootElement.EnumerateObject())
        {
            if (versionProperty.Value.ValueKind != JsonValueKind.Object ||
                !versionProperty.Value.TryGetProperty("windowsserver", out var download) ||
                download.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var url = ReadDownloadUrl(download);
            releases.Add(new VintageStoryRelease(
                versionProperty.Name,
                url,
                ReadString(download, "filename"),
                ReadString(download, "md5"),
                ReadBoolean(download, "latest")));
        }

        return releases;
    }

    private static Uri? ReadDownloadUrl(JsonElement download)
    {
        if (!download.TryGetProperty("urls", out var urls) || urls.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var preferredName in new[] { "cdn", "local" })
        {
            if (urls.TryGetProperty(preferredName, out var value) &&
                value.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri))
            {
                return uri;
            }
        }

        return null;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool ReadBoolean(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => value.TryGetInt32(out var number) && number == 1,
            JsonValueKind.String => value.GetString() is "1" or "true" or "True",
            _ => false
        };
    }

    private static async Task CopyWithLimitAsync(
        Stream input,
        Stream output,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            if (total > maximumBytes)
            {
                throw new InvalidDataException("The Vintage Story server archive exceeds the allowed download size.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    private static void VerifyMd5(string archivePath, string expectedMd5)
    {
        if (string.IsNullOrWhiteSpace(expectedMd5))
        {
            throw new InvalidDataException("The official catalogue did not provide an archive checksum.");
        }

        using var input = File.OpenRead(archivePath);
        var actual = Convert.ToHexString(MD5.HashData(input));
        if (!actual.Equals(expectedMd5.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The Vintage Story server archive checksum did not match the official catalogue.");
        }
    }

    private static void ExtractSafely(string archivePath, string destinationPath)
    {
        Directory.CreateDirectory(destinationPath);
        var destinationRoot = Path.GetFullPath(destinationPath) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > MaximumEntryCount)
        {
            throw new InvalidDataException("The Vintage Story server archive contains too many files.");
        }

        long extractedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            extractedBytes += entry.Length;
            if (extractedBytes > MaximumExtractedBytes)
            {
                throw new InvalidDataException("The extracted Vintage Story server archive exceeds the allowed size.");
            }

            var targetPath = Path.GetFullPath(Path.Combine(destinationPath, entry.FullName));
            if (!targetPath.StartsWith(destinationRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The Vintage Story server archive contains an unsafe path.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            entry.ExtractToFile(targetPath, overwrite: false);
        }
    }

    private static string ResolveContentRoot(string extractedPath)
    {
        if (File.Exists(Path.Combine(extractedPath, "VintagestoryServer.exe")))
        {
            return extractedPath;
        }

        var children = Directory.GetDirectories(extractedPath);
        return children.Length == 1 && File.Exists(Path.Combine(children[0], "VintagestoryServer.exe"))
            ? children[0]
            : extractedPath;
    }

    private static void CopyDirectory(string sourcePath, string destinationPath)
    {
        foreach (var directory in Directory.GetDirectories(sourcePath, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourcePath, directory);
            if (IsDataPath(relative))
            {
                continue;
            }

            Directory.CreateDirectory(Path.Combine(destinationPath, relative));
        }

        foreach (var file in Directory.GetFiles(sourcePath, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourcePath, file);
            if (IsDataPath(relative))
            {
                continue;
            }

            var target = Path.Combine(destinationPath, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static bool IsDataPath(string relativePath) =>
        relativePath.Equals("VintagestoryData", StringComparison.OrdinalIgnoreCase) ||
        relativePath.StartsWith("VintagestoryData" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void ValidateDownloadUri(Uri uri)
    {
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.Host.Equals("cdn.vintagestory.at", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The official catalogue returned an untrusted download address.");
        }
    }

    private static string NormalizeChannel(string channel) => channel.Trim().ToLowerInvariant() switch
    {
        "stable" => "stable",
        "unstable" => "unstable",
        _ => throw new InvalidOperationException("Release Channel must be stable or unstable.")
    };

    private static Version ParseVersion(string value) =>
        Version.TryParse(value.TrimStart('v', 'V').Split('-', '+')[0], out var version)
            ? version
            : new Version(0, 0);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WindowsGSH", "0.1.0"));
        return client;
    }
}

internal sealed record VintageStoryRelease(
    string Version,
    Uri? DownloadUrl,
    string FileName,
    string Md5,
    bool IsLatest);
