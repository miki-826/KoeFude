using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace KoeFude.Core;

public enum AsrMode { Verbatim = 0, Intended = 1 }

/// <summary>Haas-ja v1.5（ONNX）を CPU だけで動かす。Intended はフィラーや言い直しをモデル側で落とす。</summary>
public sealed class HaasRecognizer : IDisposable
{
    private readonly InferenceSession _enc, _dec, _join;
    private readonly string[] _tokens;
    private readonly int _blank, _layers, _stateDim;
    private readonly MelFeatures _mel = new();
    private readonly object _gate = new();

    public HaasRecognizer(string dir, int threads = 4)
    {
        string Pick(string stem) => new[] { "int8", "int4" }.Select(q => Path.Combine(dir, $"{stem}.{q}.onnx")).First(File.Exists);
        OrtEnv.Instance().DisableTelemetryEvents(); // 通信しない約束を、部品にも守らせる
        using var eo = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1 };
        // 待機中にスレッドが空回りすると、ゲームの CPU 時間を奪うので切る
        eo.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        // 既定では一度使ったメモリを抱え続け、長く話すほど膨らむ。ゲームに返すほうを優先する（1.2GB → 0.7GB、20秒の発話で +0.5秒）
        eo.EnableCpuMemArena = false; eo.EnableMemoryPattern = false;
        using var so = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        _enc = new InferenceSession(Pick("encoder"), eo);
        _dec = new InferenceSession(Pick("decoder"), so);
        _join = new InferenceSession(Pick("joiner"), so);
        var meta = _enc.ModelMetadata.CustomMetadataMap;
        _layers = int.Parse(meta["pred_rnn_layers"]);
        _stateDim = int.Parse(meta["decoder_state_dim"]);
        var lines = File.ReadAllLines(Path.Combine(dir, "tokens.txt")).Where(l => l.Length > 0).ToArray();
        _tokens = new string[lines.Length];
        foreach (var l in lines) { int sp = l.LastIndexOf(' '); _tokens[int.Parse(l[(sp + 1)..])] = l[..sp]; }
        _blank = _tokens.Length - 1;
    }

    public string Transcribe(ReadOnlySpan<float> pcm16k, AsrMode mode)
    {
        if (pcm16k.Length < 1600) return "";
        lock (_gate)
        {
            // 語尾が切れないよう 0.5 秒の無音を足す
            var padded = new float[pcm16k.Length + 8000];
            pcm16k.CopyTo(padded);
            var (feat, frames) = _mel.Compute(padded);
            var ei = _enc.InputMetadata.Keys.ToArray();
            using var er = _enc.Run(new[]
            {
                NamedOnnxValue.CreateFromTensor(ei[0], new DenseTensor<float>(feat, new[] { 1, MelFeatures.Bins, frames })),
                NamedOnnxValue.CreateFromTensor(ei[1], new DenseTensor<long>(new long[] { frames }, new[] { 1 })),
            });
            return Decode(er.First().AsTensor<float>().ToDenseTensor(), (int)mode);
        }
    }

    private string Decode(DenseTensor<float> enc, int mode)
    {
        int dim = enc.Dimensions[1], T = enc.Dimensions[2];
        var e = enc.Buffer.Span;
        var ids = new List<int>();
        var s0 = new DenseTensor<float>(new[] { _layers, 1, _stateDim });
        var s1 = new DenseTensor<float>(new[] { _layers, 1, _stateDim });
        var g = Predict(_blank, mode, ref s0, ref s1);
        var ji = _join.InputMetadata.Keys.ToArray();
        int t = 0, atFrame = 0;
        while (t < T)
        {
            var frame = new float[dim];
            for (int d = 0; d < dim; d++) frame[d] = e[d * T + t];
            using var jr = _join.Run(new[]
            {
                NamedOnnxValue.CreateFromTensor(ji[0], new DenseTensor<float>(frame, new[] { 1, dim, 1 })),
                NamedOnnxValue.CreateFromTensor(ji[1], g),
            });
            var logits = jr.First().AsTensor<float>().ToDenseTensor().Buffer.Span;
            int id = ArgMax(logits[.._tokens.Length]);
            int skip = ArgMax(logits[_tokens.Length..]);
            if (id != _blank) { ids.Add(id); g = Predict(id, mode, ref s0, ref s1); atFrame++; }
            if (skip > 0) atFrame = 0;
            if (atFrame >= 5 || (id == _blank && skip == 0)) { atFrame = 0; skip = 1; }
            t += skip;
        }
        return Detokenize(ids);
    }

    private DenseTensor<float> Predict(int token, int mode, ref DenseTensor<float> s0, ref DenseTensor<float> s1)
    {
        var n = _dec.InputMetadata.Keys.ToArray();
        using var r = _dec.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(n[0], new DenseTensor<int>(new[] { token }, new[] { 1, 1 })),
            NamedOnnxValue.CreateFromTensor(n[1], new DenseTensor<int>(new[] { 1 }, new[] { 1 })),
            NamedOnnxValue.CreateFromTensor(n[2], s0),
            NamedOnnxValue.CreateFromTensor(n[3], s1),
            NamedOnnxValue.CreateFromTensor("mode", new DenseTensor<int>(new[] { mode }, new[] { 1 })),
        });
        var o = _dec.OutputMetadata.Keys.ToArray();
        DenseTensor<float> Get(string k) => r.First(v => v.Name == k).AsTensor<float>().ToDenseTensor();
        s0 = Get(o[2]); s1 = Get(o[3]);
        return Get(o[0]);
    }

    private static int ArgMax(ReadOnlySpan<float> v)
    {
        int b = 0;
        for (int i = 1; i < v.Length; i++) if (v[i] > v[b]) b = i;
        return b;
    }

    private string Detokenize(List<int> ids)
    {
        var bytes = new List<byte>();
        foreach (var id in ids.Where(i => _tokens[i] != "<unk>"))
        {
            var s = _tokens[id];
            if (s.Length == 6 && s.StartsWith("<0x") && s[5] == '>') bytes.Add(Convert.ToByte(s.Substring(3, 2), 16));
            else bytes.AddRange(Encoding.UTF8.GetBytes(s));
        }
        return Encoding.UTF8.GetString(bytes.ToArray()).Replace('▁', ' ').Trim();
    }

    public void Dispose() { _enc.Dispose(); _dec.Dispose(); _join.Dispose(); }
}
