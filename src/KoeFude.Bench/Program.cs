using System.Diagnostics;
using KoeFude.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

// 使い方: bench <モデルフォルダ> <スレッド数> <wav...>
Console.OutputEncoding = System.Text.Encoding.UTF8;
if (Environment.GetEnvironmentVariable("KF_ECO") != "1") Console.WriteLine($"no-throttle={PowerHint.DisableThrottling()}");
var sw = Stopwatch.StartNew();
using var asr = new HaasRecognizer(args[0], int.Parse(args[1]));
Console.WriteLine($"load {sw.ElapsedMilliseconds}ms threads={args[1]} {Path.GetFileName(args[0])}");
asr.Transcribe(new float[16000], AsrMode.Intended);
foreach (var f in args[2..])
{
    using var r = new AudioFileReader(f);
    ISampleProvider p = r.WaveFormat.Channels == 1 ? r : new StereoToMonoSampleProvider(r);
    if (p.WaveFormat.SampleRate != 16000) p = new WdlResamplingSampleProvider(p, 16000);
    var all = new List<float>(); var b = new float[16000]; int n;
    while ((n = p.Read(b, 0, b.Length)) > 0) all.AddRange(b.AsSpan(0, n).ToArray());
    var pcm = all.ToArray();
    foreach (var m in new[] { AsrMode.Verbatim, AsrMode.Intended })
    {
        sw.Restart(); var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var text = asr.Transcribe(pcm, m);
        var ms = sw.ElapsedMilliseconds; var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
        Console.WriteLine($"{Path.GetFileNameWithoutExtension(f)} {pcm.Length / 16000.0:F1}s {m,-8} {ms}ms cpu={cpu:F0}ms RTF={ms / (pcm.Length / 16.0):F3} | {text}");
    }
}
Console.WriteLine($"RAM {Process.GetCurrentProcess().WorkingSet64 / 1048576}MB private {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576}MB");
