using System.Numerics;

namespace KoeFude.Core;

/// <summary>NeMo 互換の 128 次元 log-mel 特徴量（16kHz・窓25ms・シフト10ms・発話単位で正規化）。</summary>
public sealed class MelFeatures
{
    public const int SampleRate = 16000;
    public const int Bins = 128;
    private const int Fft = 512, Win = 400, Hop = 160;
    private readonly float[] _window = new float[Fft];
    private readonly (int start, float[] w)[] _mel;

    public MelFeatures()
    {
        // torch.stft と同じく、400点の窓を512点の中央に置く
        for (int i = 0; i < Win; i++)
            _window[i + (Fft - Win) / 2] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Win - 1)));
        _mel = BuildMel();
    }

    /// <returns>[Bins * frames]（ビン優先の並び）とフレーム数</returns>
    public (float[] data, int frames) Compute(ReadOnlySpan<float> pcm)
    {
        int n = pcm.Length;
        int frames = n / Hop + 1;
        var emph = new float[n + Fft];               // 前後 256 サンプルのゼロ埋め
        int pad = Fft / 2;
        if (n > 0) emph[pad] = pcm[0];
        for (int i = 1; i < n; i++) emph[pad + i] = pcm[i] - 0.97f * pcm[i - 1];

        var feat = new float[Bins * frames];
        var buf = new Complex[Fft];
        var pow = new float[Fft / 2 + 1];
        for (int t = 0; t < frames; t++)
        {
            int off = t * Hop;
            for (int i = 0; i < Fft; i++)
            {
                int p = off + i;
                buf[i] = new Complex(p < emph.Length ? emph[p] * _window[i] : 0, 0);
            }
            FftInPlace(buf);
            for (int k = 0; k < pow.Length; k++)
                pow[k] = (float)(buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary);
            for (int m = 0; m < Bins; m++)
            {
                var (s, w) = _mel[m];
                float e = 0;
                for (int j = 0; j < w.Length; j++) e += w[j] * pow[s + j];
                feat[m * frames + t] = MathF.Log(e + 5.9604645e-8f); // 2^-24
            }
        }
        for (int m = 0; m < Bins; m++)
        {
            var row = feat.AsSpan(m * frames, frames);
            double mean = 0; foreach (var v in row) mean += v; mean /= frames;
            double var = 0; foreach (var v in row) var += (v - mean) * (v - mean);
            double std = Math.Sqrt(var / Math.Max(1, frames - 1)) + 1e-5;
            for (int t = 0; t < frames; t++) row[t] = (float)((row[t] - mean) / std);
        }
        return (feat, frames);
    }

    private static (int, float[])[] BuildMel()
    {
        // librosa の Slaney 尺度 + Slaney 正規化
        static double ToMel(double f) => f < 1000 ? f / (200.0 / 3) : 15 + Math.Log(f / 1000) / (Math.Log(6.4) / 27);
        static double ToHz(double m) => m < 15 ? m * (200.0 / 3) : 1000 * Math.Exp((m - 15) * (Math.Log(6.4) / 27));
        double hi = ToMel(SampleRate / 2.0);
        var pts = Enumerable.Range(0, Bins + 2).Select(i => ToHz(hi * i / (Bins + 1))).ToArray();
        var res = new (int, float[])[Bins];
        for (int m = 0; m < Bins; m++)
        {
            double l = pts[m], c = pts[m + 1], r = pts[m + 2], norm = 2.0 / (r - l);
            int start = -1; var w = new List<float>();
            for (int k = 0; k <= Fft / 2; k++)
            {
                double f = (double)k * SampleRate / Fft;
                double v = Math.Max(0, Math.Min((f - l) / (c - l), (r - f) / (r - c)));
                if (v > 0) { if (start < 0) start = k; w.Add((float)(v * norm)); }
                else if (start >= 0) break;
            }
            res[m] = (Math.Max(0, start), w.ToArray());
        }
        return res;
    }

    private static void FftInPlace(Complex[] a)
    {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            var tw = Twiddles[BitOperations.Log2((uint)len)];
            for (int i = 0; i < n; i += len)
                for (int k = 0; k < len / 2; k++)
                {
                    var u = a[i + k]; var v = a[i + k + len / 2] * tw[k];
                    a[i + k] = u + v; a[i + k + len / 2] = u - v;
                }
        }
    }

    private static readonly Complex[][] Twiddles = Enumerable.Range(0, 10).Select(b =>
        Enumerable.Range(0, Math.Max(1, (1 << b) / 2)).Select(k => Complex.FromPolarCoordinates(1, -2 * Math.PI * k / (1 << b))).ToArray()).ToArray();
}
