using AlctClient.Core;

namespace AlctClient.Tests;

public class CaptionServiceTests
{
    private sealed class FakeSource : ICaptionSource
    {
        public event Action<string>? CaptionUpdating;
        public event Action<string>? CaptionStabilized;
        public List<string> Calls { get; } = [];
        public bool Running { get; private set; }
        public TaskCompletionSource? HoldStart { get; set; }

        public async Task StartAsync(CaptionTarget target)
        {
            Calls.Add("start " + target.Lang + target.ApiKey);
            Running = true;
            if (HoldStart is not null) await HoldStart.Task;
        }

        public Task StopAsync() { Calls.Add("stop"); Running = false; return Task.CompletedTask; }
        public void Say(string text) { CaptionUpdating?.Invoke(text); CaptionStabilized?.Invoke(text); }
        public void Dispose() => Running = false;
    }

    private static readonly CaptionTarget Japanese = new(CaptionMode.LiveCaptions, Lang: "ja-JP");
    private static readonly CaptionTarget Auto = new(CaptionMode.AutoDetect, ApiKey: "k");

    private readonly FakeSource _live = new();
    private readonly FakeSource _auto = new();
    private readonly CaptionService _service;

    public CaptionServiceTests() => _service = new CaptionService(_live, _auto);

    [Fact]
    public async Task SwitchingMode_StopsOneBeforeStartingTheOther()
    {
        await _service.ApplyAsync(Japanese);
        await _service.ApplyAsync(Auto);
        Assert.False(_live.Running);
        Assert.True(_auto.Running);
        Assert.Equal(CaptionMode.AutoDetect, _service.Mode);

        await _service.ApplyAsync(Japanese);
        Assert.True(_live.Running);
        Assert.False(_auto.Running);
    }

    [Fact]
    public async Task TurningOff_WhileStarting_IsNotIgnored()
    {
        _live.HoldStart = new TaskCompletionSource();
        var starting = _service.ApplyAsync(Japanese);
        var stopping = _service.ApplyAsync(CaptionTarget.Off);
        Assert.True(_live.Running);

        _live.HoldStart.SetResult();
        await Task.WhenAll(starting, stopping);
        Assert.False(_live.Running);
        Assert.Equal(CaptionMode.Off, _service.Mode);
    }

    [Fact]
    public async Task ManyChanges_WhileStarting_ApplyOnlyTheLast()
    {
        _live.HoldStart = new TaskCompletionSource();
        var all = new List<Task>
        {
            _service.ApplyAsync(Japanese),
            _service.ApplyAsync(Auto),
            _service.ApplyAsync(CaptionTarget.Off),
            _service.ApplyAsync(Japanese with { Lang = "en-US" }),
        };
        _live.HoldStart.SetResult();
        await Task.WhenAll(all);
        Assert.Empty(_auto.Calls);
        Assert.Equal(["start ja-JP", "stop", "start en-US"], _live.Calls);
    }

    [Fact]
    public async Task SameTarget_DoesNotRestart_ButANewKeyDoes()
    {
        await _service.ApplyAsync(Auto);
        await _service.ApplyAsync(Auto);
        Assert.Equal(["start k"], _auto.Calls);

        await _service.ApplyAsync(Auto with { ApiKey = "k2" });
        Assert.Equal(["start k", "stop", "start k2"], _auto.Calls);
    }

    [Fact]
    public async Task Captions_ComeOnlyFromTheCurrentSource()
    {
        var heard = new List<(string, CaptionMode)>();
        _service.CaptionStabilized += (text, mode) => heard.Add((text, mode));

        await _service.ApplyAsync(Auto);
        _auto.Say("a");
        _live.Say("b");
        await _service.ApplyAsync(CaptionTarget.Off);
        _auto.Say("late");
        Assert.Equal([("a", CaptionMode.AutoDetect)], heard);
    }

    [Fact]
    public void Target_NeverPrintsTheKey()
        => Assert.DoesNotContain("SECRET", new CaptionTarget(CaptionMode.AutoDetect, ApiKey: "SECRET").ToString());
}
