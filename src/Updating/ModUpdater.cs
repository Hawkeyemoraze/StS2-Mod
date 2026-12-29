#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnlimitedGameplay.Updating;

public enum UpdateStatus { UpToDate, Ready, Failed }

public sealed record UpdateResult(UpdateStatus Status, Version? Version = null, string? Error = null);

/// <summary>
/// Downloads the newest GitHub release and swaps it in when the game exits. Has no game dependencies.
///
/// The swap must not happen mid-session: Godot reads the .pck lazily using offsets it cached at launch,
/// so replacing it under a running game would load garbage. A loaded .dll can be renamed on Windows but
/// not overwritten, so old files are renamed to *.ug-old and deleted on the next launch.
/// </summary>
public sealed class ModUpdater
{
    private const string OldSuffix = ".ug-old";
    private const string NewSuffix = ".ug-new";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);
    private const long MaxDownloadBytes = 200L * 1024 * 1024;

    private readonly string _latestReleaseUrl;
    private readonly string _modDir;
    private readonly string _stagingDir;
    private readonly string _mainFile;
    private readonly Version _current;
    private readonly Version? _game;
    private readonly HttpClient _http;

    /// <summary>Limits the whole download. HttpClient.Timeout stops counting once the headers arrive.</summary>
    internal TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(10);

    private string ZipPath => Path.Combine(_stagingDir, "update.zip");
    private string PendingPath => Path.Combine(_stagingDir, "pending.json");

    private sealed record Pending(string Version, string Sha256);

    /// <param name="stagingDir">Must be outside the mods folder, which the game scans.</param>
    /// <param name="mainFile">The mod's DLL. Its folder in the zip is the mod's root; the manifest beside it has the same name.</param>
    /// <param name="game">The running game version, or null if unknown.</param>
    public ModUpdater(string latestReleaseUrl, string modDir, string stagingDir, string mainFile,
        Version current, Version? game, HttpClient http)
    {
        _latestReleaseUrl = latestReleaseUrl;
        _modDir = Path.GetFullPath(modDir);
        _stagingDir = Path.GetFullPath(stagingDir);
        _mainFile = mainFile;
        _current = Normalize(current);
        _game = game is null ? null : Normalize(game);
        _http = http;
    }

    /// <summary>Call at launch, before checking: removes files the last update replaced.</summary>
    public void CleanUp()
    {
        if (!Directory.Exists(_modDir)) return;
        foreach (var file in Directory.EnumerateFiles(_modDir, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(OldSuffix) || file.EndsWith(NewSuffix)) TryDelete(file);
        }
    }

    /// <summary>Checks for a newer release and downloads it. Never throws; safe to run in the background.</summary>
    public async Task<UpdateResult> CheckAndDownloadAsync(CancellationToken ct = default)
    {
        try
        {
            using var json = JsonDocument.Parse(await GetReleaseAsync(ct));
            var release = json.RootElement;

            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
                return Fail($"Release tag '{tag}' is not a version.");
            var latest = Normalize(parsed);
            if (latest <= _current)
            {
                // Also drops a downloaded release that has since been withdrawn.
                ClearStaging();
                return new UpdateResult(UpdateStatus.UpToDate, latest);
            }

            var zips = release.GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("name").GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (zips.Count != 1) return Fail($"Release {tag} has {zips.Count} zip files, expected 1.");

            const string prefix = "sha256:";
            var digest = zips[0].TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (digest is null || !digest.StartsWith(prefix)) return Fail($"Release {tag} has no SHA-256 digest.");

            var next = new Pending(latest.ToString(), digest[prefix.Length..].ToLowerInvariant());
            if (next == ReadPending() && ZipMatches(next)) return new UpdateResult(UpdateStatus.Ready, latest);

            Directory.CreateDirectory(_stagingDir);
            ClearStaging();
            var part = ZipPath + ".part";
            await DownloadAsync(zips[0].GetProperty("url").GetString()!, part, ct);

            if (!HashMatches(part, next.Sha256))
            {
                TryDelete(part);
                return Fail("The download did not match its checksum.");
            }
            using (var zip = ZipFile.OpenRead(part)) CheckContents(PlanFiles(zip), latest);

            File.Move(part, ZipPath, overwrite: true);
            // Written last: its presence means the zip is complete and verified.
            File.WriteAllText(PendingPath, JsonSerializer.Serialize(next));
            return new UpdateResult(UpdateStatus.Ready, latest);
        }
        catch (Exception e)
        {
            return Fail(e.Message);
        }
    }

    /// <summary>
    /// Call while the game is quitting. Installs a downloaded update, or restores the old files if any step
    /// fails. Do not call while another copy of the game is running from the same folder.
    /// </summary>
    public UpdateResult ApplyPending()
    {
        var swapped = new List<(string Target, bool HadOld)>();
        var written = new List<string>();
        try
        {
            if (ReadPending() is not { } pending) return new UpdateResult(UpdateStatus.UpToDate);
            var version = Version.Parse(pending.Version);
            if (version <= _current || !ZipMatches(pending))
            {
                ClearStaging();
                return new UpdateResult(UpdateStatus.UpToDate);
            }

            using (var zip = ZipFile.OpenRead(ZipPath))
            {
                var files = PlanFiles(zip);
                foreach (var (entry, target) in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    written.Add(target + NewSuffix);
                    entry.ExtractToFile(target + NewSuffix, overwrite: true);
                }
                foreach (var (_, target) in files)
                {
                    var hadOld = File.Exists(target);
                    if (hadOld) File.Move(target, target + OldSuffix, overwrite: true);
                    swapped.Add((target, hadOld));
                    File.Move(target + NewSuffix, target);
                }
            }
            ClearStaging();
            return new UpdateResult(UpdateStatus.Ready, version);
        }
        catch (Exception e)
        {
            var error = e.Message;
            foreach (var (target, hadOld) in Enumerable.Reverse(swapped))
            {
                try
                {
                    if (hadOld) File.Move(target + OldSuffix, target, overwrite: true);
                    else File.Delete(target);
                }
                catch (Exception restore) { error += $" Could not restore {target}: {restore.Message}"; }
            }
            written.ForEach(TryDelete);
            return Fail(error);
        }
    }

    private List<(ZipArchiveEntry Entry, string Target)> PlanFiles(ZipArchive zip)
    {
        var mains = zip.Entries.Where(e => e.Name.Equals(_mainFile, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mains.Count != 1) throw new InvalidDataException($"The zip must contain exactly one {_mainFile}.");
        var main = mains[0].FullName.Replace('\\', '/');
        var root = main[..^mains[0].Name.Length];

        var files = new List<(ZipArchiveEntry, string)>();
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.EndsWith('/') || !name.StartsWith(root, StringComparison.Ordinal)) continue;
            var target = Path.GetFullPath(Path.Combine(_modDir, name[root.Length..]));
            if (!target.StartsWith(_modDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The zip has a file outside the mod folder: {name}");
            files.Add((entry, target));
        }
        // The DLL goes last: it carries the version, so an install killed halfway still counts as the old
        // version and is repeated on the next exit.
        return files.OrderBy(f => f.Item1 == mains[0]).ToList();
    }

    private void CheckContents(List<(ZipArchiveEntry Entry, string Target)> files, Version expected)
    {
        var manifestName = Path.ChangeExtension(_mainFile, ".json");
        var manifest = files.FirstOrDefault(f => f.Target == Path.Combine(_modDir, manifestName)).Entry
            ?? throw new InvalidDataException($"The zip has no {manifestName}.");
        using var json = JsonDocument.Parse(ReadAll(manifest));

        // A release whose DLL reports an older version than its tag would be installed again on every launch.
        var manifestVersion = Normalize(Version.Parse(json.RootElement.GetProperty("version").GetString()!));
        using var pe = new PEReader(new MemoryStream(ReadAll(files[^1].Entry)));
        var dllVersion = Normalize(pe.GetMetadataReader().GetAssemblyDefinition().Version);
        if (manifestVersion != expected || dllVersion != expected)
            throw new InvalidDataException($"Release {expected} contains manifest {manifestVersion} and DLL {dllVersion}.");

        if (_game is not null && json.RootElement.TryGetProperty("min_game_version", out var min)
            && Normalize(Version.Parse(min.GetString()!)) > _game)
            throw new InvalidDataException($"Version {expected} needs game version {min.GetString()}; this is {_game}.");
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private async Task<string> GetReleaseAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeout);
        try
        {
            using var response = await SendAsync(_latestReleaseUrl, "application/vnd.github+json", limit.Token);
            return await response.Content.ReadAsStringAsync(limit.Token);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            // No published release at all, so a downloaded one was withdrawn.
            ClearStaging();
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string url, string accept, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("UnlimitedGameplay", _current.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.IsSuccessStatusCode) return response;
        response.Dispose();
        throw new HttpRequestException($"GitHub answered {(int)response.StatusCode}.", null, response.StatusCode);
    }

    private async Task DownloadAsync(string url, string path, CancellationToken outer)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(outer);
        limit.CancelAfter(DownloadTimeout);
        var ct = limit.Token;
        using var response = await SendAsync(url, "application/octet-stream", ct);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            if ((total += read) > MaxDownloadBytes) throw new InvalidDataException("The download is too large.");
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }

    private Pending? ReadPending()
    {
        try
        {
            var pending = JsonSerializer.Deserialize<Pending>(File.ReadAllText(PendingPath));
            return Version.TryParse(pending?.Version, out _) && pending!.Sha256 is not null ? pending : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private bool ZipMatches(Pending pending) => File.Exists(ZipPath) && HashMatches(ZipPath, pending.Sha256);

    private static bool HashMatches(string path, string sha256)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    private void ClearStaging()
    {
        TryDelete(PendingPath);
        TryDelete(ZipPath);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // 1.4 and 1.4.0 must compare equal.
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private static UpdateResult Fail(string error) => new(UpdateStatus.Failed, Error: error);
}
