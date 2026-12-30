using NAudio;
using NAudio.Wave;

namespace KoeFude;

/// <summary>押している間だけマイクを開く。音声はメモリにだけ置く。</summary>
public sealed class Recorder
{
    private const int MaxSamples = 16000 * 120;

    private sealed class Take(WaveInEvent device)
    {
        public readonly WaveInEvent Device = device;
        public readonly List<float> Pcm = [];
        // 録音スレッドが動き出す前に止めると、停止が無視されてマイクが開いたままになる。最初の音か停止まで待つ
        public readonly TaskCompletionSource Running = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _gate = new();
    private Take? _take;

    public event Action? Started;       // 最初の音が届いた＝話してよい
    public event Action<float>? Level;  // 0〜1
    public event Action<string>? Interrupted; // 上限時間・切断。録れた分は StopAsync で取り出せる。引数は利用者への説明
    public event Action<string>? Failed;

    public static List<string> Devices()
    {
        var list = new List<string>();
        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
            try { list.Add(WaveInEvent.GetCapabilities(i).ProductName); } catch (MmException) { list.Add(""); } // 番号をずらさない
        return list;
    }

    /// <returns>選んだマイクがあれば true。無ければ Windows の既定で録る</returns>
    public bool Start(string? name)
    {
        Abort();
        int number = name is null ? -1 : Devices().IndexOf(name);
        var w = new WaveInEvent { DeviceNumber = number, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 30, NumberOfBuffers = 4 };
        var t = new Take(w);
        lock (_gate) _take = t;
        w.DataAvailable += (_, e) =>
        {
            float peak = 0; bool full;
            lock (_gate)
            {
                if (_take != t) { t.Running.TrySetResult(); return; }
                for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                {
                    float v = BitConverter.ToInt16(e.Buffer, i) / 32768f;
                    peak = Math.Max(peak, Math.Abs(v)); t.Pcm.Add(v);
                }
                full = t.Pcm.Count >= MaxSamples;
            }
            if (t.Running.TrySetResult()) Started?.Invoke();
            Level?.Invoke(peak);
            if (full) Interrupted?.Invoke("2分たったので、ここまでで区切りました");
        };
        w.RecordingStopped += (_, _) =>
        {
            t.Running.TrySetResult();
            bool mine; lock (_gate) mine = _take == t;
            if (mine) Interrupted?.Invoke("マイクが外れたので、ここまでで区切りました"); // こちらから止めていないのに止まった
        };
        try { w.StartRecording(); }
        catch (Exception e) when (e is MmException or InvalidOperationException)
        {
            lock (_gate) _take = null;
            w.Dispose();
            Failed?.Invoke("マイクを開けません。設定で選び直してください");
        }
        return name is null || number >= 0;
    }

    /// <summary>語尾が切れないよう、離してから少しだけ録り続けて止める。</summary>
    public async Task<float[]> StopAsync()
    {
        Take? t; lock (_gate) t = _take;
        if (t is null) return [];
        await Task.Delay(120);
        float[] result;
        lock (_gate) { result = [.. t.Pcm]; if (_take == t) _take = null; }
        _ = CloseAsync(t);
        return result;
    }

    public void Abort()
    {
        Take? t; lock (_gate) { t = _take; _take = null; }
        if (t is not null) _ = CloseAsync(t);
    }

    private static async Task CloseAsync(Take t)
    {
        await Task.WhenAny(t.Running.Task, Task.Delay(1500));
        try { t.Device.StopRecording(); } catch (Exception e) when (e is MmException or InvalidOperationException) { }
        await Task.Delay(200);
        try { t.Device.Dispose(); } catch (Exception e) when (e is MmException or InvalidOperationException) { }
    }
}
