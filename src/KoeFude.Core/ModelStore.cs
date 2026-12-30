using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace KoeFude.Core;

public sealed record ModelFile(string Path, string Url, long Size, string Sha256);

/// <summary>AI のデータを初回だけ取りに行く。版を固定し、中身を照合してから使う。</summary>
public sealed class ModelStore(string dir)
{
    public const string AsrFolder = "sherpa-onnx-nemo-haas-ja-v1.5-int8", LlmFile = "Qwen3.5-2B-Q4_K_M.gguf";
    private const string Asr = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-haas-ja-v1.5-int8/resolve/b86d934f312809ab20a0abf92c59cc2bbb0c098c/";
    private const string Llm = "https://huggingface.co/unsloth/Qwen3.5-2B-GGUF/resolve/f6d5376be1edb4d416d56da11e5397a961aca8ae/";

    public static readonly ModelFile[] Files =
    [
        new($"asr/{AsrFolder}/tokens.txt", Asr + "tokens.txt", 28704, "ec78b13c5d9f156cf0d5fdbd6b5aec5785680f319c92630c11d5d11b14b83a84"),
        new($"asr/{AsrFolder}/decoder.int8.onnx", Asr + "decoder.int8.onnx", 4000983, "8ec1cfb14a591e15c4733073148c9bbf51bfa5f802b0026ce00b5609a4977ce3"),
        new($"asr/{AsrFolder}/joiner.int8.onnx", Asr + "joiner.int8.onnx", 3057993, "7c0b79d8e7191984aef2e41e30fd53e3e36c398ce8e9fbbbd621e11063064b2b"),
        new($"asr/{AsrFolder}/encoder.int8.onnx", Asr + "encoder.int8.onnx", 42503437, "bafc370aeb5fdd521f85c329fd0798139f430f1eeb6e6c3433fc43aee386c843"),
        new($"asr/{AsrFolder}/encoder.int8.weights", Asr + "encoder.int8.weights", 609820416, "75d89966eddd675e7d780e1e95bbd456d78e0caba82a425898dba263b31a31ae"),
        new($"llm/{LlmFile}", Llm + LlmFile, 1280835840, "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223"),
    ];

    public string Dir => dir;
    public string AsrDir => Path.Combine(dir, "asr", AsrFolder);
    public string LlmPath => Path.Combine(dir, "llm", LlmFile);

    /// <summary>起動のたびに 2GB を照合すると遅いので、ふだんは大きさだけ見る。中身は取得したときに確かめてある。</summary>
    public bool IsComplete => Files.All(IsHere);
    private bool IsHere(ModelFile f) => new FileInfo(Full(f)) is { Exists: true } i && i.Length == f.Size;
    private string Full(ModelFile f) => Path.Combine(dir, f.Path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>読み込めなかったときに呼ぶ。中身を照合し、壊れたファイルを消して取り直せるようにする。</summary>
    /// <returns>壊れたファイルがあったか</returns>
    public async Task<bool> RemoveBrokenAsync(IReadOnlyList<ModelFile>? files = null)
    {
        bool broken = false;
        foreach (var f in (files ?? Files).Where(f => File.Exists(Full(f))))
        {
            string sha = "";
            try { using var s = File.OpenRead(Full(f)); sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(s)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // 読めないものは壊れているのと同じ
            if (sha == f.Sha256) continue;
            broken = true;
            try { File.Delete(Full(f)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return broken;
    }

    public Task DownloadAsync(IProgress<double> progress, CancellationToken ct) => DownloadAsync(Files, progress, ct);

    /// <summary>途中で切れても、続きから取り直す。</summary>
    public async Task DownloadAsync(IReadOnlyList<ModelFile> files, IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        long total = files.Sum(f => f.Size), done = files.Where(IsHere).Sum(f => f.Size);
        long need = files.Where(f => !IsHere(f)).Sum(f => f.Size - PartLength(f)) + 200_000_000;
        if (new DriveInfo(Path.GetFullPath(dir)).AvailableFreeSpace < need) throw new IOException($"空き容量が足りません。{need / 1e9:0.0}GB 必要です。");
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("KoeFude");
        foreach (var f in files.Where(f => !IsHere(f)))
        {
            ct.ThrowIfCancellationRequested();
            long best = 0;
            for (int attempt = 1; ; attempt++)
                // 少しでも進んでいるうちは、何度切れてもあきらめない
                try { await GetAsync(http, f, n => progress.Report((double)(done + n) / total), n => { if (n > best) { best = n; attempt = 1; } progress.Report((double)(done + n) / total); }, ct); break; }
                catch (Exception e) when (e is HttpRequestException or HttpIOException or InvalidDataException or TimeoutException && attempt < 5) { await Task.Delay(attempt * 1500, ct); }
            done += f.Size;
        }
        progress.Report(1);
    }

    private long PartLength(ModelFile f) => new FileInfo(Full(f) + ".part") is { Exists: true } i ? Math.Min(i.Length, f.Size) : 0;

    private async Task GetAsync(HttpClient http, ModelFile f, Action<long> check, Action<long> report, CancellationToken ct)
    {
        var path = Full(f); var part = path + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1 << 20, true))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 20]; int n;
            if (file.Length > f.Size) file.SetLength(0);
            while ((n = await file.ReadAsync(buf, ct)) > 0) { hash.AppendData(buf, 0, n); check(file.Position); }
            if (file.Length < f.Size)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, f.Url);
                if (file.Length > 0) req.Headers.Range = new RangeHeaderValue(file.Length, null);
                using var slow = CancellationTokenSource.CreateLinkedTokenSource(ct); slow.CancelAfter(30000);
                HttpResponseMessage got;
                try { got = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, slow.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(); }
                using var res = got;
                res.EnsureSuccessStatusCode();
                // 接続確認の画面など、別のものを返されたら保存しない
                long whole = res.StatusCode == HttpStatusCode.PartialContent ? res.Content.Headers.ContentRange?.Length ?? f.Size : res.Content.Headers.ContentLength ?? f.Size;
                if (whole != f.Size) throw new InvalidDataException("別のものが返ってきた");
                if (file.Length > 0 && res.StatusCode != HttpStatusCode.PartialContent) { file.SetLength(0); hash.GetHashAndReset(); }
                await using var body = await res.Content.ReadAsStreamAsync(ct);
                while (true)
                {
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct); stall.CancelAfter(30000); // 黙って止まった通信を見切る
                    try { n = await body.ReadAsync(buf, stall.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(); }
                    catch (IOException e) { throw new HttpRequestException("途中で切れた", e); } // 保存先の失敗と区別する
                    if (n == 0) break;
                    if (file.Length + n > f.Size) { file.SetLength(0); throw new InvalidDataException("大きさが違う"); }
                    hash.AppendData(buf, 0, n); await file.WriteAsync(buf.AsMemory(0, n), ct); report(file.Position);
                }
            }
            if (file.Length < f.Size) throw new HttpRequestException("途中で切れた"); // 続きは次の試行で
            if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(f.Sha256)) { file.SetLength(0); throw new InvalidDataException("中身が違う"); }
            file.Flush(true); // 直後に電源が落ちても、名前だけ正しい壊れたファイルを残さない
        }
        File.Move(part, path, true);
    }
}
