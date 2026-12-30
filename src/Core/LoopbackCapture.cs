using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AlctClient.Core;

// 기본 출력 장치에서 재생 중인 소리를 16kHz 모노 s16le로 캡처한다 (WASAPI 루프백). 마이크는 열지 않고, 파일로 남기지 않는다.
// 100ms마다 조각 하나를 넘긴다. 소리가 없는 조각은 null이다 - 받아쓰기 모델은 완전한 무음을 받으면 글을 지어내므로 구분이 필요하다.
internal sealed class LoopbackCapture : IDisposable
{
    public const int CHUNK_BYTES = 3200;    // 100ms
    private const int IDLE_MS = 200;        // 재생 중인 소리가 없으면 루프백은 데이터를 주지 않는다. 이만큼 끊기면 무음으로 채운다
    private const int SILENCE_PEAK = 8;     // 아주 작은 소리도 이보다 크다
    private const int DEVICE_CHECK_MS = 2000;
    private const int RETRY_MS = 2000;

    private readonly Action<byte[]?> _onChunk;
    private readonly Action<string> _onError;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;

    public LoopbackCapture(Action<byte[]?> onChunk, Action<string> onError)
    {
        _onChunk = onChunk;
        _onError = onError;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var thread = new Thread(() => Run(ct)) { IsBackground = true, Name = "ALCT loopback" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts = null;
        }
    }

    public void Dispose() => Stop();

    // 출력 장치가 바뀌거나 사라지면(헤드셋 연결 등) 새 기본 장치로 다시 연다
    private void Run(CancellationToken ct)
    {
        var lastError = "";
        while (!ct.IsCancellationRequested)
        {
            try
            {
                CaptureDefaultDevice(ct);
                lastError = "";
            }
            catch (Exception ex)
            {
                if (ex.Message != lastError) _onError("audio capture failed: " + ex.Message);
                lastError = ex.Message;
                ct.WaitHandle.WaitOne(RETRY_MS);
            }
        }
    }

    private void CaptureDefaultDevice(CancellationToken ct)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(0, 0, out device); // eRender, eConsole
            device.GetId(out var deviceId);

            var iid = typeof(IAudioClient).GUID;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var activated);
            client = (IAudioClient)activated;
            var format = new WaveFormat { Tag = 1, Channels = 1, Rate = 16000, BytesPerSec = 32000, BlockAlign = 2, Bits = 16 };
            // LOOPBACK | AUTOCONVERTPCM | SRC_DEFAULT_QUALITY - 샘플레이트·채널 변환은 Windows가 한다
            client.Initialize(0, 0x00020000u | 0x80000000u | 0x08000000u, 5000000, 0, ref format, IntPtr.Zero);
            iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref iid, out var service);
            capture = (IAudioCaptureClient)service;
            client.Start();
            Pump(enumerator, deviceId, capture, ct);
            client.Stop();
        }
        finally
        {
            Release(capture);
            Release(client);
            Release(device);
            Release(enumerator);
        }
    }

    private void Pump(IMMDeviceEnumerator enumerator, string deviceId, IAudioCaptureClient capture, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var chunk = new byte[CHUNK_BYTES];
        int filled = 0;
        long lastEmit = 0, lastDeviceCheck = 0;

        void Emit()
        {
            var full = chunk;
            chunk = new byte[CHUNK_BYTES];
            filled = 0;
            lastEmit = clock.ElapsedMilliseconds;
            _onChunk(IsSilent(full) ? null : full);
        }

        while (!ct.IsCancellationRequested)
        {
            capture.GetNextPacketSize(out var available);
            if (available > 0)
            {
                capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                var packet = new byte[frames * 2];
                if ((flags & 2) == 0) Marshal.Copy(data, packet, 0, packet.Length); // 2 = AUDCLNT_BUFFERFLAGS_SILENT
                capture.ReleaseBuffer(frames);
                for (int read = 0; read < packet.Length && !ct.IsCancellationRequested;)
                {
                    int n = Math.Min(packet.Length - read, CHUNK_BYTES - filled);
                    Buffer.BlockCopy(packet, read, chunk, filled, n);
                    read += n;
                    filled += n;
                    if (filled == CHUNK_BYTES) Emit();
                }
                continue;
            }

            var now = clock.ElapsedMilliseconds;
            if (now - lastEmit >= IDLE_MS)
            {
                Emit(); // 덜 찬 조각의 나머지는 0이라 그대로 무음이다
                lastEmit = now - IDLE_MS + 100; // 끊긴 동안에도 100ms 간격을 지킨다
            }
            if (now - lastDeviceCheck >= DEVICE_CHECK_MS)
            {
                lastDeviceCheck = now;
                enumerator.GetDefaultAudioEndpoint(0, 0, out var current);
                try
                {
                    current.GetId(out var currentId);
                    if (currentId != deviceId) return;
                }
                finally { Release(current); }
            }
            ct.WaitHandle.WaitOne(10);
        }
    }

    private static bool IsSilent(byte[] pcm)
    {
        for (int i = 0; i < pcm.Length; i += 2)
        {
            int sample = (short)(pcm[i] | (pcm[i + 1] << 8));
            if (sample > SILENCE_PEAK || sample < -SILENCE_PEAK) return false;
        }
        return true;
    }

    private static void Release(object? com)
    {
        if (com is not null) Marshal.ReleaseComObject(com);
    }

    // --- Core Audio COM 선언. 메서드 순서가 vtable 순서이므로 쓰지 않는 것도 지우거나 옮기면 안 된다 ---

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(int access, out IntPtr properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long duration, long period, ref WaveFormat format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint padding);
        void IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSec;
        public ushort BlockAlign, Bits, Extra;
    }
}
