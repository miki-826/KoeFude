using System.Net;
using System.Security.Cryptography;
using KoeFude.Core;
using Xunit;

public class ModelStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "koefude-test-" + Guid.NewGuid().ToString("N"));
    private readonly HttpListener _web = new();
    private readonly byte[] _data = RandomNumberGenerator.GetBytes(3_000_000);
    private readonly string _url;
    private readonly List<string?> _ranges = [];
    private int _cutAt = -1;

    public ModelStoreTests()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        _url = $"http://127.0.0.1:{port}/"; _web.Prefixes.Add(_url); _web.Start();
        _ = Task.Run(async () =>
        {
            while (_web.IsListening)
            {
                HttpListenerContext c; try { c = await _web.GetContextAsync(); } catch { return; }
                var r = c.Request.Headers["Range"]; _ranges.Add(r);
                int from = r is null ? 0 : int.Parse(r["bytes=".Length..^1]);
                c.Response.StatusCode = r is null ? 200 : 206; c.Response.ContentLength64 = _data.Length - from;
                try
                {
                    if (_cutAt > from) { c.Response.OutputStream.Write(_data, from, _cutAt - from); c.Response.OutputStream.Flush(); await Task.Delay(100); _cutAt = -1; c.Response.Abort(); }
                    else { c.Response.OutputStream.Write(_data, from, _data.Length - from); c.Response.Close(); }
                }
                catch { }
            }
        });
    }

    private ModelFile F(string? sha = null) => new("a/b.bin", _url + "b.bin", _data.Length, sha ?? Convert.ToHexStringLower(SHA256.HashData(_data)));
    private string Saved => Path.Combine(_dir, "a", "b.bin");

    [Fact]
    public async Task 通信が切れても続きから取り直す()
    {
        _cutAt = 1_500_000;
        await new ModelStore(_dir).DownloadAsync([F()], new Progress<double>(), default);
        Assert.Equal(_data, File.ReadAllBytes(Saved));
        Assert.Null(_ranges[0]); Assert.NotNull(_ranges[1]);
        Assert.False(File.Exists(Saved + ".part"));
    }

    [Fact]
    public async Task 中身が違うファイルは使わない()
    {
        using var c = new CancellationTokenSource(2500);
        await Assert.ThrowsAnyAsync<Exception>(() => new ModelStore(_dir).DownloadAsync([F(new string('0', 64))], new Progress<double>(), c.Token));
        Assert.False(File.Exists(Saved));
    }

    [Fact]
    public async Task 壊れたファイルを見つけて取り直せる()
    {
        var store = new ModelStore(_dir); var f = F();
        Directory.CreateDirectory(Path.GetDirectoryName(Saved)!); File.WriteAllBytes(Saved, new byte[_data.Length]); // 大きさだけ合っている
        Assert.True(await store.RemoveBrokenAsync([f]));
        await store.DownloadAsync([f], new Progress<double>(), default);
        Assert.Equal(_data, File.ReadAllBytes(Saved));
        Assert.False(await store.RemoveBrokenAsync([f]));
    }

    [Fact]
    public async Task 別のものを返されたら保存しない()
    {
        using var c = new CancellationTokenSource(1000);
        await Assert.ThrowsAnyAsync<Exception>(() => new ModelStore(_dir).DownloadAsync([F() with { Size = 9_000_000 }], new Progress<double>(), c.Token));
        Assert.Equal(0, new FileInfo(Saved + ".part").Length);
    }

    public void Dispose() { _web.Close(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
}
