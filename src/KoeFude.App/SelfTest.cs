using System.Diagnostics;
using System.IO;
using System.Text;
using KoeFude.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KoeFude;

/// <summary>KoeFude.exe --self-test 結果.txt [--cpu] wav... ：認識から清書までを画面なしで通す。</summary>
internal static class SelfTest
{
    public static async Task<int> RunAsync(string root, LlmServer llm, Refiner refiner, string[] args)
    {
        var rest = args.Where(a => !a.StartsWith("--")).ToArray();
        var log = new StringBuilder(); bool failed = false;
        var words = new Glossary(new Settings().Glossary);
        using (var asr = new HaasRecognizer(Path.Combine(root, "models", "asr", "sherpa-onnx-nemo-haas-ja-v1.5-int8")))
        {
            await llm.StartAsync(args.Contains("--cpu") ? LlmPlacement.CpuOnly : LlmPlacement.Auto);
            log.AppendLine($"llm ready={llm.IsReady} gpu={llm.OnGpu}"); failed |= !llm.IsReady;
            foreach (var mode in new[] { WriteMode.Clean, WriteMode.Polite, WriteMode.Organize })
            {
                await refiner.WarmUpAsync(mode, words.Words);
                foreach (var f in rest.Skip(1))
                {
                    var pcm = Load(f); var t = Stopwatch.StartNew();
                    var heard = TextTidy.JoinScripts(words.Apply(asr.Transcribe(pcm, AsrMode.Intended))); long a = t.ElapsedMilliseconds;
                    var r = await refiner.RefineAsync(heard, mode, words.Words); long b = t.ElapsedMilliseconds - a;
                    log.AppendLine($"[{Names.Of(mode)}] {Path.GetFileNameWithoutExtension(f)} 認識{a}ms 清書{b}ms {(r.UsedLlm ? "" : "戻し:" + r.FallbackReason)}\n  聞: {heard}\n  出: {words.Apply(r.Text).Replace("\n", "\n      ")}");
                    failed |= heard.Length == 0;
                }
            }
        }
        File.WriteAllText(rest[0], log.ToString());
        return failed ? 1 : 0;
    }

    private static float[] Load(string path)
    {
        using var r = new AudioFileReader(path);
        var p = new WdlResamplingSampleProvider(r.WaveFormat.Channels == 1 ? r : new StereoToMonoSampleProvider(r), 16000);
        var all = new List<float>(); var b = new float[16000]; int n;
        while ((n = p.Read(b, 0, b.Length)) > 0) all.AddRange(b[..n]);
        return [.. all];
    }
}
