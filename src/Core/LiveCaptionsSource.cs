using System.Diagnostics;
using System.Management;
using AlctClient.Utils;

namespace AlctClient.Core;

// Windows Live Captions를 띄워 화면 밖에 두고 자막을 읽는다. 사용자가 창을 닫으면 다시 띄운다.
public sealed class LiveCaptionsSource : ICaptionSource
{
    private readonly CaptionMonitorService _monitor = new();
    private readonly SemaphoreSlim _lock = new(1, 1);  // 다시 띄우는 중에 끄거나 언어를 바꾸지 않도록
    private ManagementEventWatcher? _watcher;
    private string _lang = "";
    private volatile bool _running;

    public event Action<string>? CaptionUpdating;
    public event Action<string>? CaptionStabilized;

    public LiveCaptionsSource()
    {
        _monitor.CaptionUpdating += text => CaptionUpdating?.Invoke(text);
        _monitor.CaptionStabilized += text => CaptionStabilized?.Invoke(text);
    }

    public async Task StartAsync(CaptionTarget target)
    {
        await _lock.WaitAsync();
        try
        {
            _lang = target.Lang;
            _running = true;
            // 라이브 캡션은 언어를 시작할 때만 읽는다. 이미 떠 있으면(온보딩의 설치 안내, 사용자가 직접 켠 것) 끄고 새로 시작한다.
            if (Process.GetProcessesByName("LiveCaptions").Length > 0)
                await WindowsApiHelper.StopLiveCaptionsAsync();
            await LaunchAsync();
            StartWatcher();
        }
        finally { _lock.Release(); }
    }

    public async Task StopAsync()
    {
        _running = false;
        StopWatcher();
        await _lock.WaitAsync();
        try
        {
            _monitor.Stop();
            await WindowsApiHelper.StopLiveCaptionsAsync();
        }
        finally { _lock.Release(); }
    }

    private async Task LaunchAsync()
    {
        WindowsApiHelper.SetLiveCaptionsLanguage(_lang);
        await WindowsApiHelper.StartLiveCaptionsAsync();
        await WindowsApiHelper.WaitForLiveCaptionsWindowAsync();
        WindowsApiHelper.SetLiveCaptionsVisible(false);
        _monitor.Start();
    }

    // UWP 앱이라 Process.Exited로는 종료를 알 수 없어 WMI로 감시한다
    private void StartWatcher()
    {
        StopWatcher();
        _watcher = new ManagementEventWatcher(new WqlEventQuery(
            "SELECT * FROM __InstanceDeletionEvent WITHIN 1 " +
            "WHERE TargetInstance ISA 'Win32_Process' " +
            "AND TargetInstance.Name = 'LiveCaptions.exe'"));
        _watcher.EventArrived += OnProcessExited;
        _watcher.Start();
    }

    private void StopWatcher()
    {
        if (_watcher is null) return;
        _watcher.Stop();
        _watcher.Dispose();
        _watcher = null;
    }

    private async void OnProcessExited(object sender, EventArrivedEventArgs e)
    {
        if (!_running || !await _lock.WaitAsync(0)) return;
        try
        {
            if (!_running) return;
            _monitor.Stop();
            await LaunchAsync();
        }
        catch (Exception ex) { Logger.Error("LiveCaptionsRestart", ex); }
        finally { _lock.Release(); }
    }

    public void Dispose()
    {
        StopWatcher();
        if (_running) WindowsApiHelper.StopLiveCaptions();
        _running = false;
        _monitor.Dispose();
    }
}
