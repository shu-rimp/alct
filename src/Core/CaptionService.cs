using AlctClient.Utils;

namespace AlctClient.Core;

// 음성 자막의 켜기·끄기·방식 전환을 한 곳에서 한다. 두 방식이 동시에 켜지는 일이 없고, 시작하는 몇 초 사이에
// 끄거나 바꾸면 시작이 끝나기를 기다렸다가 마지막 요청대로 맞춘다.
public sealed class CaptionService : IDisposable
{
    private readonly ICaptionSource _liveCaptions;
    private readonly ICaptionSource _autoDetect;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile CaptionTarget _wanted = CaptionTarget.Off;
    private volatile CaptionTarget _current = CaptionTarget.Off;

    public event Action<string>? CaptionUpdating;
    public event Action<string, CaptionMode>? CaptionStabilized;
    public event Action? ModeChanged;

    public CaptionMode Mode => _current.Mode;

    public CaptionService(ICaptionSource liveCaptions, ICaptionSource autoDetect)
    {
        _liveCaptions = liveCaptions;
        _autoDetect = autoDetect;
        Forward(liveCaptions, CaptionMode.LiveCaptions);
        Forward(autoDetect, CaptionMode.AutoDetect);
    }

    // 끄는 도중에 늦게 온 자막은 버린다
    private void Forward(ICaptionSource source, CaptionMode mode)
    {
        source.CaptionUpdating += text => { if (IsLive(mode)) CaptionUpdating?.Invoke(text); };
        source.CaptionStabilized += text => { if (IsLive(mode)) CaptionStabilized?.Invoke(text, mode); };
    }

    private bool IsLive(CaptionMode mode) => _wanted.Mode == mode && _current.Mode == mode;

    public async Task ApplyAsync(CaptionTarget target)
    {
        _wanted = target;
        bool changed = false;
        await _lock.WaitAsync();
        try
        {
            if (_wanted != target || _current == target) return;  // 기다리는 사이 다시 바뀌었으면 나중 요청이 처리한다
            changed = true;
            await StopCurrentAsync();
            if (target.Mode == CaptionMode.Off || _wanted != target) return;
            _current = target;  // 시작하다 실패해도 끌 때 정리되도록 먼저 바꾼다
            await SourceOf(target.Mode)!.StartAsync(target);
        }
        catch (Exception ex) { Logger.Error("CaptionService", ex); }
        finally
        {
            _lock.Release();
            if (changed) ModeChanged?.Invoke();
        }
    }

    private async Task StopCurrentAsync()
    {
        var source = SourceOf(_current.Mode);
        _current = CaptionTarget.Off;
        if (source is not null) await source.StopAsync();
    }

    private ICaptionSource? SourceOf(CaptionMode mode) => mode switch
    {
        CaptionMode.LiveCaptions => _liveCaptions,
        CaptionMode.AutoDetect   => _autoDetect,
        _                        => null,
    };

    public void Dispose()
    {
        _wanted = CaptionTarget.Off;
        _liveCaptions.Dispose();
        _autoDetect.Dispose();
    }
}
