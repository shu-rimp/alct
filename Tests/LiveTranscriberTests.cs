using AlctClient.Core;
using System.Text.Json;

namespace AlctClient.Tests;

// 언어 자동 감지 받아쓰기의 구간·연결 관리. 서버를 흉내 내고 소리 조각 수로 시간을 흘린다 (조각 하나 = 100ms).
public class LiveTranscriberTests : IDisposable
{
    private sealed class FakeServer(TranscriptionSocketEvents events) : ITranscriptionSocket
    {
        public bool IsOpen { get; private set; }
        public bool ClosedByClient { get; private set; }
        public List<string> Sent { get; } = [];
        public List<string> Audio { get; } = [];
        public string? Setup { get; private set; }

        public void Open() { IsOpen = true; events.Opened(); }

        public void Send(object message)
        {
            var json = JsonSerializer.SerializeToElement(message);
            if (json.TryGetProperty("setup", out var setup))
            {
                Setup = setup.GetRawText();
                Say("""{ "setupComplete": {} }""");
                return;
            }
            var input = json.GetProperty("realtimeInput").EnumerateObject().Single();
            Sent.Add(input.Name);
            if (input.Name == "audio") Audio.Add(input.Value.GetProperty("data").GetString()!);
            if (input.Name == "activityEnd") Say("""{ "serverContent": { "generationComplete": true } }""");
        }

        public void Say(string json) => events.Message(JsonDocument.Parse(json).RootElement);
        public void Interim(string text) =>
            Say(JsonSerializer.Serialize(new { serverContent = new { interimInputTranscription = new { text } } }));
        public void Drop(string reason) { IsOpen = false; events.Closed(reason); }
        public void Close() { IsOpen = false; ClosedByClient = true; }
        public int Count(string kind) => Sent.Count(k => k == kind);
    }

    private readonly List<FakeServer> _servers = [];
    private readonly List<string> _texts = [];
    private readonly List<bool> _connected = [];
    private readonly List<string> _logs = [];
    private readonly LiveTranscriber _transcriber;
    private bool _accept = true;
    private byte _next = 1;

    public LiveTranscriberTests()
    {
        _transcriber = new LiveTranscriber(events =>
        {
            var server = new FakeServer(events);
            _servers.Add(server);
            if (_accept) server.Open(); else server.Drop("no");
            return server;
        }, _texts.Add, _connected.Add, _logs.Add);
    }

    public void Dispose() => _transcriber.Dispose();

    private FakeServer Last => _servers[^1];

    private async Task PushAsync(int count, bool silent = false)
    {
        for (int i = 0; i < count; i++)
        {
            _transcriber.Push(silent ? null : [_next++]);
            await SettleAsync();
        }
    }

    // 응답이 다시 응답을 부르는 경우(연결 → 설정 완료)까지 모두 처리되게 한다
    private async Task SettleAsync()
    {
        for (int i = 0; i < 3; i++) await _transcriber.DrainAsync();
    }

    private async Task InterimAsync(FakeServer server, string text)
    {
        server.Interim(text);
        await SettleAsync();
    }

    [Fact]
    public async Task Connects_OnlyWhenThereIsSound_AndSendsFromTheStart()
    {
        await PushAsync(50, silent: true);
        Assert.Empty(_servers);

        await PushAsync(5);
        Assert.Equal(["activityStart", "audio"], Last.Sent.Take(2));
        Assert.Equal(5, Last.Count("audio"));
        Assert.Contains("\"disabled\":true", Last.Setup);
        Assert.Contains("cmn-Hans-CN", Last.Setup);
    }

    [Fact]
    public async Task WhenSpeechStops_EndsTheLine_AndSwitchesToANewSession()
    {
        await PushAsync(3);
        var first = Last;
        await InterimAsync(first, "こん");
        await InterimAsync(first, "こんにちは。");
        await PushAsync(20);

        Assert.Equal(1, first.Count("activityEnd"));
        Assert.Equal("こんにちは。\n", _texts[^1]);
        Assert.Equal(2, _servers.Count);
        Assert.True(first.ClosedByClient);

        await InterimAsync(Last, "안녕하세요.");
        Assert.Equal("こんにちは。\n안녕하세요.", _texts[^1]);
    }

    [Fact]
    public async Task SwitchingSessions_LosesNoAudio()
    {
        await PushAsync(3);
        await InterimAsync(Last, "hello.");
        await PushAsync(40);

        var sent = _servers.SelectMany(s => s.Audio).ToHashSet();
        Assert.All(Enumerable.Range(1, 43), i => Assert.Contains(Convert.ToBase64String([(byte)i]), sent));
    }

    [Fact]
    public async Task MadeUpText_IsDropped_AndSwitchesSession()
    {
        await PushAsync(3);
        await InterimAsync(Last, "Step 1:\n**Identify** the speaker");
        await PushAsync(3);
        Assert.Empty(_texts);
        Assert.Equal(2, _servers.Count);
    }

    [Fact]
    public async Task TextRepeatedFromThePreviousWindow_IsRemoved()
    {
        await PushAsync(3);
        await InterimAsync(Last, "よろしくお願いします。");
        await PushAsync(20);
        await InterimAsync(Last, "よろしくお願いします。はい。");
        Assert.Equal("よろしくお願いします。\nはい。", _texts[^1]);
    }

    [Fact]
    public async Task ContinuousSilence_ClosesTheWindow_AndSendsNothingMore()
    {
        await PushAsync(5);
        await PushAsync(30, silent: true);
        int sent = Last.Count("audio");
        await PushAsync(30, silent: true);
        Assert.Equal(1, Last.Count("activityEnd"));
        Assert.Equal(sent, Last.Count("audio"));
    }

    [Fact]
    public async Task SoundWithoutText_SwitchesSessionEarly_AndLogsNumbersOnly()
    {
        await PushAsync(150);
        Assert.Single(_servers);
        await PushAsync(50);
        Assert.Equal(2, _servers.Count);
        Assert.True(Last.Count("audio") > 0);

        await InterimAsync(Last, "비밀");
        Assert.Equal("비밀", _texts[^1]);
        var gap = Assert.Single(_logs, l => l.Contains("Transcription gap"));
        Assert.Matches("resumed.*sound=20s sessions=2 emptyWindows=2 ", gap);
        Assert.DoesNotContain("비밀", string.Join('\n', _logs));
    }

    [Fact]
    public async Task DroppedConnection_Reconnects_AndBacksOffWhileFailing()
    {
        await PushAsync(5);
        Last.Drop("quota");
        await PushAsync(12);
        Assert.Equal(2, _servers.Count);
        Assert.True(Last.Count("audio") >= 5);

        _accept = false;
        Last.Drop("quota");
        await PushAsync(300);
        Assert.True(_servers.Count < 12, _servers.Count.ToString());
        Assert.Equal([true, false], _connected);

        _accept = true;
        await PushAsync(320);
        Assert.True(_connected[^1]);
    }

    [Fact]
    public async Task AfterDispose_ClosesTheConnection_AndDoesNothing()
    {
        await PushAsync(5);
        int sent = Last.Sent.Count;
        _transcriber.Dispose();
        await PushAsync(20);
        Assert.True(Last.ClosedByClient);
        Assert.Single(_servers);
        Assert.Equal(sent, Last.Sent.Count);
    }

    // 소리와 응답은 서로 다른 스레드에서 온다
    [Fact]
    public async Task ChunksAndResponses_FromManyThreads_StayConsistent()
    {
        await PushAsync(3);
        await Task.WhenAll(
            Task.Run(() => { for (int i = 0; i < 2000; i++) _transcriber.Push([1]); }),
            Task.Run(() => { for (int i = 0; i < 2000; i++) _servers[0].Interim("line " + i + "."); }));
        await SettleAsync();
        await PushAsync(30);
        Assert.All(_texts, t => Assert.True(t.Split('\n').Length <= 6));
        Assert.All(_servers.SkipLast(1), s => Assert.True(s.ClosedByClient));
    }

    [Theory]
    [InlineData("日本 語 です 。 はい", "日本語です。はい")]
    [InlineData("hello  world", "hello world")]
    [InlineData("안녕 하세요", "안녕 하세요")]
    public void Spaces_NextToCjk_AreRemoved(string raw, string expected)
        => Assert.Equal(expected, LiveTranscript.NormalizeSpaces(raw));

    // 실제 WebSocket으로: 설정을 보내고, 소리를 순서대로 보내고, 닫으면 서버도 끝난 것을 안다
    [Fact]
    public async Task RealSocket_SendsInOrder_AndReportsClose()
    {
        using var server = new TranslationMockServer();
        server.Start();
        var opened = new TaskCompletionSource();
        var ready = new TaskCompletionSource<JsonElement>();
        var closed = new TaskCompletionSource<string>();
        var socket = new TranscriptionSocket(new Uri(server.WsEndpoint), new(
            () => opened.TrySetResult(), m => ready.TrySetResult(m), r => closed.TrySetResult(r)));

        await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        socket.Send(new { setup = new { model = "m" } });
        Assert.True((await ready.Task.WaitAsync(TimeSpan.FromSeconds(5))).TryGetProperty("setupComplete", out _));
        for (int i = 0; i < 50; i++) socket.Send(new { n = i });
        for (int i = 0; i < 100 && server.Turns.Count < 50; i++) await Task.Delay(50);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"{{\"n\":{i}}}"), server.Turns);

        socket.Close();
        socket.Send(new { n = 99 });
        await Task.Delay(300);
        Assert.False(socket.IsOpen);
        Assert.Equal(50, server.Turns.Count);
        Assert.False(closed.Task.IsCompleted);  // 우리가 닫은 것은 끊김으로 알리지 않는다
    }

    [Fact]
    public async Task RealSocket_FailureReason_DoesNotContainTheKey()
    {
        var closed = new TaskCompletionSource<string>();
        _ = new TranscriptionSocket(new Uri("ws://localhost:1/ws?key=SECRET"), new(() => { }, _ => { }, r => closed.TrySetResult(r)));
        var reason = await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.NotEmpty(reason);
        Assert.DoesNotContain("SECRET", reason);
    }
}
