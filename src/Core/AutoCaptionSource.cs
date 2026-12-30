using AlctClient.Utils;

namespace AlctClient.Core;

// 언어 자동 감지. PC에서 나는 소리를 Gemini로 받아쓰고, Live Captions 자막과 같은 문장 자르기 로직에 넣는다.
public sealed class AutoCaptionSource : ICaptionSource
{
    // 받아쓰는 중인 글은 문장 중간에도 1초까지 갱신이 뜸하다 — 문장 부호 없이 멈춘 말은 Live Captions(800ms)보다 더 기다린다
    private const int UNFINISHED_PAUSE_MS = 1200;

    private readonly CaptionMonitorService _monitor;
    private LoopbackCapture? _capture;
    private LiveTranscriber? _transcriber;
    private volatile string _transcript = "";

    public event Action<string>? CaptionUpdating;
    public event Action<string>? CaptionStabilized;
    public event Action<bool>? ConnectionChanged;  // false = 연결하지 못해 다시 시도하는 중

    public AutoCaptionSource()
    {
        _monitor = new CaptionMonitorService(() => _transcript, UNFINISHED_PAUSE_MS);
        _monitor.CaptionUpdating += text => CaptionUpdating?.Invoke(text);
        _monitor.CaptionStabilized += text => CaptionStabilized?.Invoke(text);
    }

    public Task StartAsync(CaptionTarget target)
    {
        _transcript = "";
        var transcriber = new LiveTranscriber(target.ApiKey, text => _transcript = text, connected => ConnectionChanged?.Invoke(connected));
        _transcriber = transcriber;
        _capture = new LoopbackCapture(transcriber.Push, message => Logger.Info("LoopbackCapture", message));
        _monitor.Start();
        _capture.Start();
        Logger.Info("AutoCaption", "Audio capture started.");
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    private void Stop()
    {
        if (_capture is null) return;
        _capture.Dispose();
        _capture = null;
        _transcriber?.Dispose();
        _transcriber = null;
        _monitor.Stop();
        Logger.Info("AutoCaption", "Audio capture stopped.");
    }

    public void Dispose()
    {
        Stop();
        _monitor.Dispose();
    }
}
