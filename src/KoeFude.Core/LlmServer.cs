using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace KoeFude.Core;

public enum LlmPlacement { Auto, CpuOnly }

/// <summary>llama-server を子プロセスとして管理し、空き VRAM に応じて GPU / CPU を選ぶ。</summary>
public sealed class LlmServer(string toolsDir, string modelPath) : IDisposable
{
    private const long NeedForGpu = 2400, EvictBelow = 700; // MB
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _switch = new(1, 1);
    private readonly KillOnCloseJob _job = new();
    private Process? _proc;
    private readonly object _life = new(); // 起動と終了処理が入れ違わないようにする
    private bool _disposed;
    private readonly string _exe = Path.Combine(toolsDir, "llama-vulkan", "llama-server.exe");
    private string? _gpuName;

    public string BaseUrl { get; private set; } = "";
    public string ApiKey { get; private set; } = "";
    public bool OnGpu { get; private set; }
    public bool IsReady { get; private set; }
    public bool Failed { get; private set; }
    public event Action? StateChanged;

    public async Task StartAsync(LlmPlacement placement)
    {
        await _switch.WaitAsync();
        try
        {
            if (_disposed) return;
            bool gpu = placement == LlmPlacement.Auto && Vram.FreeMb() >= NeedForGpu && (_gpuName ??= FindGpu()) is not null;
            Failed = false; WantsCpu = false; _slow = 0;
            Failed = !(await LaunchAsync(gpu) || (gpu && await LaunchAsync(false))) && !_disposed;
        }
        finally { _switch.Release(); StateChanged?.Invoke(); }
    }

    /// <summary>ゲームが VRAM を欲しがっていたら CPU へ退く。GPU へ戻すのは再起動時だけ（往復を防ぐ）。</summary>
    public async Task YieldIfNeededAsync()
    {
        if (_disposed || !IsReady) return;
        if (OnGpu && (WantsCpu || Vram.FreeMb() is >= 0 and < EvictBelow)) await StartAsync(LlmPlacement.CpuOnly);
        else if (HasDied()) await StartAsync(LlmPlacement.CpuOnly);
    }

    private int _slow;
    public bool WantsCpu { get; private set; }
    /// <summary>空きがあるように見えても、ゲームと取り合うと GPU は CPU の何倍も遅くなる。2回続いたら CPU に移る。</summary>
    public void ReportSpeed(TimeSpan took, int outputLength)
    {
        if (!OnGpu) return;
        _slow = took.TotalMilliseconds > 2500 + 40 * outputLength ? _slow + 1 : 0;
        if (_slow >= 2) { _slow = 0; WantsCpu = true; } // 処理の途中で止めないよう、移るのは文を入れ終えてから
    }

    private int _retries;
    /// <summary>起動直後はメモリが足りないことがある。間を空けて数回だけやり直す。</summary>
    public async Task RetryIfFailedAsync(LlmPlacement placement)
    {
        if (_disposed || !Failed || _retries >= 3) return;
        _retries++; await StartAsync(placement); if (IsReady) _retries = 0;
    }

    /// <summary>空き VRAM は NVIDIA の値を見ているので、動かす先も同じ GPU にそろえる。内蔵 GPU が先頭に並ぶ PC がある。</summary>
    private string? FindGpu()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(_exe, "--list-devices") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            _job.Add(p);
            var text = new StringBuilder(); object gate = new();
            p.OutputDataReceived += (_, e) => { lock (gate) text.AppendLine(e.Data); }; p.ErrorDataReceived += (_, e) => { lock (gate) text.AppendLine(e.Data); };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            if (!p.WaitForExit(15000)) { p.Kill(); return null; }
            p.WaitForExit();
            var m = Regex.Match(text.ToString(), @"^\s*(\w+): NVIDIA", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    private bool HasDied()
    {
        lock (_life) try { return _proc is { HasExited: true }; } catch (InvalidOperationException) { return false; }
    }

    private async Task<bool> LaunchAsync(bool gpu)
    {
        Stop();
        int port = FreePort();
        BaseUrl = $"http://127.0.0.1:{port}";
        ApiKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var psi = new ProcessStartInfo(_exe)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-m", modelPath, "--host", "127.0.0.1", "--port", $"{port}", "-c", "4096", "-np", "1", "-t", "4", "--poll", "0", "--no-ui", "-ngl", gpu ? "99" : "0" })
            psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--device"); psi.ArgumentList.Add(gpu ? _gpuName! : "none"); // none なら VRAM に触れない
        if (!gpu) psi.ArgumentList.Add("--no-repack"); // 重みの写しを作らせない。速さは同じで、メモリが約0.5GB減る
        psi.Environment["LLAMA_API_KEY"] = ApiKey; // 引数に書くと他のプロセスから見える
        Process proc;
        lock (_life)
        {
            if (_disposed) return false;
            try { _proc = proc = Process.Start(psi)!; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { return false; }
            if (!_job.Add(proc)) { Stop(); return false; } // 後始末を保証できないなら動かさない
            PowerHint.DisableThrottling(proc.Handle);
            proc.BeginErrorReadLine(); proc.BeginOutputReadLine(); // 読み捨てる（溜めると止まる）
        }
        var until = DateTime.UtcNow.AddSeconds(gpu ? 45 : 60);
        while (DateTime.UtcNow < until && !_disposed && !HasDied())
        {
            try { if ((await _http.GetAsync(BaseUrl + "/health")).IsSuccessStatusCode) { OnGpu = gpu; IsReady = true; return true; } }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            await Task.Delay(200);
        }
        Stop();
        return false;
    }

    private void Stop()
    {
        lock (_life)
        {
            IsReady = false; OnGpu = false;
            if (_proc is null) return;
            try { if (!_proc.HasExited) { _proc.Kill(); _proc.WaitForExit(3000); } }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _proc.Dispose(); _proc = null;
        }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p;
    }

    public void Dispose() { lock (_life) { _disposed = true; Stop(); _job.Dispose(); } }
}

/// <summary>本体が異常終了しても llama-server を残さない。</summary>
internal sealed class KillOnCloseJob : IDisposable
{
    private IntPtr _h = CreateJobObject(IntPtr.Zero, null);
    public KillOnCloseJob()
    {
        var info = new ExtInfo { Flags = 0x2000 };
        SetInformationJobObject(_h, 9, ref info, Marshal.SizeOf<ExtInfo>());
    }
    public bool Add(Process p) => AssignProcessToJobObject(_h, p.Handle);
    public void Dispose() { if (_h != IntPtr.Zero) { CloseHandle(_h); _h = IntPtr.Zero; } }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION（x64）
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ExtInfo { [FieldOffset(16)] public uint Flags; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr a, string? n);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr h, int c, ref ExtInfo i, int s);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr h, IntPtr p);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}

public static class Vram
{
    [StructLayout(LayoutKind.Sequential)] private struct Mem { public ulong Total, Free, Used; }
    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out Mem m);
    private static readonly Lazy<IntPtr> Device = new(() => nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out var d) == 0 ? d : IntPtr.Zero);

    /// <returns>空き MB。NVIDIA GPU が無ければ -1</returns>
    public static long FreeMb()
    {
        try { return Device.Value != IntPtr.Zero && nvmlDeviceGetMemoryInfo(Device.Value, out var m) == 0 ? (long)(m.Free / 1048576) : -1; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return -1; }
    }
}
