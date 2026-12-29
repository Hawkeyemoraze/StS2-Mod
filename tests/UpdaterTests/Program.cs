using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UnlimitedGameplay.Updating;

const string Dll = "UnlimitedGameplay.dll";
var failures = 0;

await Test("newer release installs, keeps extra files, cleans up", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0", root: "UnlimitedGameplay/", extra: [("UnlimitedGameplay/a.pck", "newpck"), ("UnlimitedGameplay/sub/x.txt", "x"), ("README.md", "not part of the mod")]));
    var r = await t.Updater.CheckAndDownloadAsync();
    Equal(UpdateStatus.Ready, r.Status, r.Error);
    Equal("old", t.Read(Dll), "must not change mid-session");
    Equal(UpdateStatus.Ready, t.Updater.ApplyPending().Status);
    t.IsInstalled("1.4.0"); Equal("newpck", t.Read("a.pck")); Equal("x", t.Read("sub/x.txt")); Equal("mine", t.Read("extra.txt"));
    t.Updater.CleanUp();
    Equal(5, Directory.GetFiles(t.Mod, "*", SearchOption.AllDirectories).Length);
    Equal(UpdateStatus.UpToDate, t.Updater.ApplyPending().Status);
});
await Test("mismatched tag, manifest or DLL version is refused", async t =>
{
    t.Release("v1.5.0", Mod("1.4.0")); await Refused(t);
    t.Release("v1.4.0", Mod("1.4.0", dll: "1.3.7")); await Refused(t);
    t.Release("v1.4.0", Mod("1.4.0", manifest: "1.3.7")); await Refused(t);
});
await Test("release for a newer game is refused", async t => { t.Release("v1.4.0", Mod("1.4.0", minGame: "0.116.0")); await Refused(t); });
await Test("withdrawn release is not installed", async t =>
{
    foreach (var withdraw in new Action[] { () => t.Release("v1.3.7", Mod("1.3.7")), () => t.Status = 404 })
    {
        t.Status = 200;
        t.Release("v1.4.0", Mod("1.4.0"));
        Equal(UpdateStatus.Ready, (await t.Updater.CheckAndDownloadAsync()).Status);
        withdraw();
        await t.Updater.CheckAndDownloadAsync();
        t.Updater.ApplyPending();
        Equal("old", t.Read(Dll));
    }
});
await Test("being offline keeps a finished download", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0"));
    await t.Updater.CheckAndDownloadAsync();
    t.Status = 503;
    await t.Updater.CheckAndDownloadAsync();
    Equal(UpdateStatus.Ready, t.Updater.ApplyPending().Status);
    t.IsInstalled("1.4.0");
});
await Test("stalled download times out", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0"));
    t.Stall = true;
    await Refused(t);
});
await Test("DLL is swapped last", async t =>
{
    // DLL first in the zip; blocking a later file must leave the old DLL never touched.
    t.Release("v1.4.0", Mod("1.4.0", extra: [("z.pck", "newpck")]));
    await t.Updater.CheckAndDownloadAsync();
    Directory.CreateDirectory(Path.Combine(t.Mod, Dll + ".ug-old"));
    Directory.CreateDirectory(Path.Combine(t.Mod, "z.pck"));
    var r = t.Updater.ApplyPending();
    Equal(UpdateStatus.Failed, r.Status);
    Equal(true, r.Error!.Contains("z.pck"), r.Error);
    Equal("old", t.Read(Dll));
});
await Test("same or older release does nothing", async t =>
{
    foreach (var tag in new[] { "v1.3.7", "1.3", "v1.2.9" })
    {
        t.Release(tag, Mod(tag.TrimStart('v')));
        Equal(UpdateStatus.UpToDate, (await t.Updater.CheckAndDownloadAsync()).Status);
    }
    Equal(0, t.Downloads);
});
await Test("second check reuses the download", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0"));
    await t.Updater.CheckAndDownloadAsync();
    Equal(UpdateStatus.Ready, (await t.Updater.CheckAndDownloadAsync()).Status);
    Equal(1, t.Downloads);
});
await Test("bad checksum is refused", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0"), digest: "sha256:" + new string('0', 64));
    await Refused(t);
});
await Test("missing checksum is refused", async t => { t.Release("v1.4.0", Mod("1.4.0"), digest: null); await Refused(t); });
await Test("zip escaping the mod folder is refused", async t => { t.Release("v1.4.0", Mod("1.4.0", extra: [("../evil.txt", "x")])); await Refused(t); });
await Test("zip without the mod is refused", async t => { t.Release("v1.4.0", Zip(("readme.txt", "x"))); await Refused(t); });
await Test("offline or HTTP error leaves the mod alone", async t => { t.Status = 404; await Refused(t); });
await Test("zip changed after download is not installed", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0"));
    await t.Updater.CheckAndDownloadAsync();
    File.AppendAllText(Path.Combine(t.Staging, "update.zip"), "x");
    t.Updater.ApplyPending();
    Equal("old", t.Read(Dll));
});
await Test("failed swap restores every old file", async t =>
{
    t.Release("v1.4.0", Mod("1.4.0", extra: [("a.pck", "newpck")]));
    await t.Updater.CheckAndDownloadAsync();
    // A directory where a.pck belongs makes the second swap fail after the first succeeded.
    File.Delete(Path.Combine(t.Mod, "a.pck")); Directory.CreateDirectory(Path.Combine(t.Mod, "a.pck"));
    Equal(UpdateStatus.Failed, t.Updater.ApplyPending().Status);
    Equal("old", t.Read(Dll));
    Equal(0, Directory.GetFiles(t.Mod, "*.ug-*", SearchOption.AllDirectories).Length);
});

Console.WriteLine(failures == 0 ? "All passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;

async Task Refused(Fixture t)
{
    Equal(UpdateStatus.Failed, (await t.Updater.CheckAndDownloadAsync()).Status);
    t.Updater.ApplyPending();
    Equal("old", t.Read(Dll));
}

async Task Test(string name, Func<Fixture, Task> body)
{
    using var t = new Fixture();
    try { await body(t); Console.WriteLine($"ok    {name}"); }
    catch (Exception e) { failures++; Console.WriteLine($"FAIL  {name}: {e.Message}"); }
}

static void Equal<T>(T want, T got, string? note = null)
{
    if (!EqualityComparer<T>.Default.Equals(want, got)) throw new Exception($"wanted {want}, got {got}. {note}");
}

static byte[] Mod(string version, string root = "", string? dll = null, string? manifest = null, string minGame = "0.115.0", (string, string)[]? extra = null)
{
    var json = JsonSerializer.Serialize(new { version = manifest ?? version, min_game_version = minGame });
    return ZipBytes([(root + Dll, Assembly(dll ?? version)), (root + "UnlimitedGameplay.json", Encoding.UTF8.GetBytes(json)),
        .. (extra ?? []).Select(f => (f.Item1, Encoding.UTF8.GetBytes(f.Item2)))]);
}

static byte[] Assembly(string version)
{
    var builder = new PersistedAssemblyBuilder(new AssemblyName("UnlimitedGameplay") { Version = Version.Parse(version) }, typeof(object).Assembly);
    builder.DefineDynamicModule("m");
    using var ms = new MemoryStream();
    builder.Save(ms);
    return ms.ToArray();
}

static byte[] Zip(params (string Name, string Text)[] files) => ZipBytes(files.Select(f => (f.Name, Encoding.UTF8.GetBytes(f.Text))).ToArray());

static byte[] ZipBytes((string Name, byte[] Data)[] files)
{
    using var ms = new MemoryStream();
    using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        foreach (var (name, data) in files)
            using (var w = zip.CreateEntry(name).Open()) w.Write(data);
    return ms.ToArray();
}

sealed class Fixture : HttpMessageHandler
{
    private readonly string _root = Directory.CreateTempSubdirectory("ug-updater-").FullName;
    private byte[] _zip = [];
    private string _json = "{}";
    public int Status = 200, Downloads;
    public bool Stall;
    public string Mod => Path.Combine(_root, "mod");
    public string Staging => Path.Combine(_root, "staging");
    public ModUpdater Updater { get; }

    public Fixture()
    {
        Directory.CreateDirectory(Mod);
        File.WriteAllText(Path.Combine(Mod, "UnlimitedGameplay.dll"), "old");
        File.WriteAllText(Path.Combine(Mod, "a.pck"), "oldpck");
        File.WriteAllText(Path.Combine(Mod, "extra.txt"), "mine");
        Updater = new ModUpdater("http://test/latest", Mod, Staging, "UnlimitedGameplay.dll", new Version(1, 3, 7), new Version(0, 115, 0), new HttpClient(this, false))
            { DownloadTimeout = TimeSpan.FromSeconds(2) };
    }

    public string Read(string path) => File.ReadAllText(Path.Combine(Mod, path));

    public void IsInstalled(string version)
    {
        var got = AssemblyName.GetAssemblyName(Path.Combine(Mod, "UnlimitedGameplay.dll")).Version!.ToString(3);
        if (got != version) throw new Exception($"wanted DLL {version}, got {got}");
    }

    public void Release(string tag, byte[] zip, string? digest = "")
    {
        _zip = zip;
        if (digest == "") digest = "sha256:" + Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        _json = JsonSerializer.Serialize(new { tag_name = tag, assets = new[] { new { name = "mod.zip", url = "http://test/asset", digest } } });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var asset = request.RequestUri!.AbsolutePath == "/asset";
        if (asset) Downloads++;
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)Status)
        {
            Content = asset ? Stall ? new StreamContent(new StalledStream()) : new ByteArrayContent(_zip) : new StringContent(_json, Encoding.UTF8, "application/json"),
        });
    }

    protected override void Dispose(bool disposing) { base.Dispose(disposing); if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}

sealed class StalledStream : MemoryStream
{
    public override bool CanSeek => false;
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return 0;
    }
}
