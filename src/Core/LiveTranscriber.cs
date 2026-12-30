using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using AlctClient.Utils;

namespace AlctClient.Core;

// 언어 자동 감지 음성 번역의 받아쓰기 (gemini-transcribe-live-1, WebSocket). LoopbackCapture가 100ms마다 주는 소리 조각을 보내고
// 받아쓴 글을 돌려준다. 아래 규칙은 모두 실제 게임·대화 녹음으로 실험해 정한 것이라, 바꾸면 긴 녹음(2분 이상)으로 다시 확인할 것.
//
// - 소리 조각과 서버 응답은 서로 다른 스레드에서 온다. 모두 _inbox에 넣고 한 곳에서 차례로 처리하므로 상태에 잠금이 필요 없다.
// - 시간은 소리 조각 수로 센다. 조각은 100ms마다 하나씩 온다.
// - 받아쓴 내용과 연결 주소(API 키 포함)는 로그에 남기지 않는다.
public sealed partial class LiveTranscriber : IDisposable
{
    private const string ENDPOINT =
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
    private const string MODEL = "models/gemini-transcribe-live-1";

    // 비워 두면 언어가 바뀔 때 한동안 놓친다
    private static readonly string[] _languages = ["en-US", "ja-JP", "ko-KR", "cmn-Hans-CN"];
    // 없으면 3パ를 サンパ처럼 소리 나는 대로 받아쓴다
    private static readonly string[] _vocabulary =
        ["3パ", "2パ", "漁夫", "激ロー", "アーマー", "開掛", "Apex", "Wraith", "Octane", "third party", "one shot", "cracked", "knocked"];

    // 아래 값의 단위는 조각(100ms)이다
    private const int QUIET_SENTENCE = 9;      // 말이 멎으면 구간을 닫는다. CaptionMonitorService가 문장을 먼저 보내도록 그쪽(0.8초/1.2초)보다 조금 길게
    private const int QUIET_UNFINISHED = 13;
    private const int MAX_WINDOW_TEXT = 150;   // 말이 이어지거나 아무 글자가 없어도 이 길이에서는 닫는다
    private const int MAX_WINDOW_EMPTY = 80;
    private const int CLOSE_WAIT = 5;          // 닫은 구간이 끝났다는 응답을 기다리는 한도
    private const int SILENCE_CLOSE = 10;      // 완전한 무음이 이만큼 이어지면 닫는다
    private const int MAX_SESSION_AGE = 900;   // 오래된 연결은 말 대신 엉뚱한 글을 지어낸다. 글자가 나온 구간마다 어차피 바꾸므로 글자가 안 나오는 동안의 상한이다
    private const int MAX_EMPTY_WINDOWS = 2;   // 소리는 나는데 글자 없이 끝난 구간이 이만큼 이어지면 연결을 바꾼다
    private const int GAP_LOG = 150;           // 글자가 이만큼 안 나왔으면 다시 나올 때 원인을 가릴 숫자를 로그에 남긴다
    private const int MAX_SWAP_WAIT = 300;     // 새 연결로 갈아타려고 말이 끊기기를 기다리는 한도
    private const int CONNECT_TIMEOUT = 80;
    private const int RETRY_MIN = 5;
    private const int RETRY_MAX = 300;
    private const int MAX_CATCH_UP = 100;      // 끊긴 동안의 소리는 최근 10초까지만 이어서 보낸다
    private const int SWAP_OVERLAP = 3;        // 구간 밖에서 갈아탈 때 겹쳐 보내는 길이
    private const int KEEP_CHUNKS = 400;

    private static readonly string _silentPcm = Convert.ToBase64String(new byte[LoopbackCapture.CHUNK_BYTES]);

    private sealed class SpeechWindow(int start, int from)
    {
        public readonly int Start = start;  // 연 시각
        public readonly int From = from;    // 첫 소리 조각
        public int ChangedAt = start;
        public string Text = "";
    }

    private sealed class Session(int startedAt)
    {
        public ITranscriptionSocket Socket = null!;
        public readonly int StartedAt = startedAt;
        public int OpenedAt;                // 0 = 아직 연결 중
        public int Sent;                    // 다음에 보낼 소리 조각
        public SpeechWindow? Window;
        public int? ClosingAt;              // 구간을 닫고 끝났다는 응답을 기다리는 중
        public bool ClosingDone;
        public int EmptyWindows;            // 소리는 나는데 글자 없이 끝난 구간이 이어진 횟수
        public bool Stale;                  // 말이 끊기는 대로 새 연결로 갈아탄다
    }

    // 글자가 마지막으로 나온 뒤로 있었던 일
    private sealed class Gap(int at)
    {
        public readonly int At = at;
        public readonly long WallMs = Environment.TickCount64;
        public int Sound, Sessions, EmptyWindows, FinalChars, MadeUp;
    }

    private readonly Func<TranscriptionSocketEvents, ITranscriptionSocket> _connect;
    private readonly Action<bool> _onConnected;
    private readonly Action<string> _log;
    private readonly LiveTranscript _transcript;
    private readonly Channel<Action> _inbox = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _loop;
    private volatile bool _stopped;

    // ── 여기부터는 _loop에서만 만진다 ──
    private Session? _active;
    private Session? _next;                 // 연결 중이거나 갈아탈 차례를 기다리는 연결
    private readonly List<byte[]?> _chunks = [];
    private int _dropped;                   // _chunks 앞에서 버린 개수
    private int _now;                       // 지금까지 받은 소리 조각 수 = 시각
    private int _resumeFrom;                // 연결이 없을 때 다음 연결이 이어서 보낼 위치
    private int _retryAt;
    private int _retryDelay = RETRY_MIN;
    private bool? _connected;
    private Gap _gap = new(0);

    // onTranscript: 지금까지 받아쓴 글 전체, onConnected: 연결됐는지(true) 연결하지 못해 다시 시도하는 중인지(false)
    public LiveTranscriber(string apiKey, Action<string> onTranscript, Action<bool> onConnected)
        : this(events => new TranscriptionSocket(new Uri($"{ENDPOINT}?key={Uri.EscapeDataString(apiKey)}"), events),
            onTranscript, onConnected, message => Logger.Info("LiveTranscriber", message)) { }

    internal LiveTranscriber(Func<TranscriptionSocketEvents, ITranscriptionSocket> connect,
        Action<string> onTranscript, Action<bool> onConnected, Action<string> log)
    {
        _connect = connect;
        _onConnected = onConnected;
        _log = log;
        _transcript = new LiveTranscript(text => { if (!_stopped) onTranscript(text); });
        _loop = Task.Run(RunAsync);
    }

    // pcm: s16le 16kHz 모노 100ms. 무음이면 null
    public void Push(byte[]? pcm) => Post(() => OnChunk(pcm));

    // 이 뒤로는 소리를 더 보내지 않는다
    public void Dispose()
    {
        if (_stopped) return;
        _stopped = true;
        _inbox.Writer.TryComplete();
    }

    private void Post(Action action)
    {
        if (!_stopped) _inbox.Writer.TryWrite(action);
    }

    // 지금까지 넣은 일을 모두 처리할 때까지 기다린다 (테스트용)
    internal Task DrainAsync()
    {
        var done = new TaskCompletionSource();
        if (!_inbox.Writer.TryWrite(done.SetResult)) return _loop;
        return done.Task;
    }

    private async Task RunAsync()
    {
        await foreach (var action in _inbox.Reader.ReadAllAsync())
        {
            if (_stopped) break;
            try { action(); }
            catch (Exception ex) { Logger.Error("LiveTranscriber", ex); }
        }
        Shutdown();
    }

    private void Shutdown()
    {
        LogGap("stopped");
        Discard(_active);
        Discard(_next);
        _active = _next = null;
        _chunks.Clear();
    }

    private void OnChunk(byte[]? pcm)
    {
        _chunks.Add(pcm);
        _now++;
        if (pcm is not null) _gap.Sound++;
        if (_chunks.Count > KEEP_CHUNKS)
        {
            _chunks.RemoveAt(0);
            _dropped++;
        }
        ConnectIfNeeded(hasSound: pcm is not null);
        SwapIfReady();
        if (_active is not null) Feed(_active);
    }

    // ── 연결 ──

    private void ConnectIfNeeded(bool hasSound)
    {
        if (_next is not null)
        {
            if (_next.OpenedAt == 0 && _now - _next.StartedAt >= CONNECT_TIMEOUT)
            {
                Discard(_next);
                ConnectFailed("timed out");
            }
            return;
        }
        if (_active is not null && _now - _active.OpenedAt >= MAX_SESSION_AGE) _active.Stale = true;
        // 아무 소리도 안 나는 동안에는 연결하지 않는다
        if (_active is null or { Stale: true } && hasSound && _now >= _retryAt) _next = Open();
    }

    private Session Open()
    {
        var s = new Session(_now);
        s.Socket = _connect(new TranscriptionSocketEvents(
            Opened: () => Post(() => { if (IsCurrent(s)) SendSetup(s); }),
            Message: message => Post(() => { if (IsCurrent(s)) OnMessage(s, message); }),
            Closed: reason => Post(() => OnClosed(s, reason))));
        return s;
    }

    private bool IsCurrent(Session s) => s == _active || s == _next;

    private static void SendSetup(Session s) => s.Socket.Send(new
    {
        setup = new
        {
            model = MODEL,
            generationConfig = new { responseModalities = new[] { "TEXT" } },
            // 서버의 말소리 감지는 게임 소리에 묻힌 말을 놓친다 — 끄고 구간을 우리가 열고 닫는다
            realtimeInputConfig = new { automaticActivityDetection = new { disabled = true } },
            inputAudioTranscription = new { languageCodes = _languages, customVocabulary = _vocabulary },
        },
    });

    private void OnClosed(Session s, string reason)
    {
        if (s == _next) ConnectFailed(reason);
        else if (s == _active)
        {
            // 글자가 아직 안 나온 구간은 처음부터 다시 보낸다
            _resumeFrom = s.Window is { Text: "" } w ? w.From : s.Sent;
            _active = null;
            _transcript.EndLine();
            BackOff();
            _log($"Transcription session closed: {reason}");
        }
    }

    private void ConnectFailed(string reason)
    {
        _next = null;
        BackOff();
        _log($"Transcription connect failed: {reason}");
        if (_active is null) SetConnected(false);
    }

    // 연결되자마자 끊기기를 되풀이할 수 있어, 간격은 연결이 아니라 글자를 받았을 때 되돌린다
    private void BackOff()
    {
        _retryAt = _now + _retryDelay;
        _retryDelay = Math.Min(_retryDelay * 2, RETRY_MAX);
    }

    private void SetConnected(bool connected)
    {
        if (connected == _connected) return;
        _connected = connected;
        _onConnected(connected);
    }

    private void SwapIfReady()
    {
        if (_next is not { OpenedAt: > 0 } next) return;
        if (_active is { } old)
        {
            bool speaking = old.ClosingAt is not null || old.Window is { Text: not "" };
            if (speaking && _now - next.StartedAt < MAX_SWAP_WAIT) return;
            next.Sent = old.Window?.From ?? old.Sent - SWAP_OVERLAP;
            _transcript.EndLine();
            Discard(old);
        }
        else next.Sent = Math.Max(_resumeFrom, _now - MAX_CATCH_UP);

        next.Sent = Math.Max(next.Sent, _dropped);
        _active = next;
        _next = null;
        _gap.Sessions++;
    }

    private static void Discard(Session? s) => s?.Socket.Close();

    // ── 소리 보내기 ──

    private void Feed(Session s)
    {
        if (!s.Socket.IsOpen || !UpdateWindow(s)) return;
        for (; s.Sent < _now; s.Sent++)
        {
            var data = ChunkAt(s.Sent) is { } pcm ? Convert.ToBase64String(pcm) : _silentPcm;
            SendInput(s, new { audio = new { data, mimeType = "audio/pcm;rate=16000" } });
        }
    }

    private static void SendInput(Session s, object realtimeInput) => s.Socket.Send(new { realtimeInput });

    private byte[]? ChunkAt(int index)
    {
        int i = index - _dropped;
        return i >= 0 && i < _chunks.Count ? _chunks[i] : null;
    }

    // 닫자마자 열면 서버가 다음 구간을 통째로 무시한다. 끝났다는 응답을 받은 뒤 열고, 그 사이 소리는 쌓아 두었다가 이어서 보낸다.
    // 소리를 보내도 되면 true
    private bool UpdateWindow(Session s)
    {
        if (s.ClosingAt is { } closingAt)
        {
            if (!s.ClosingDone && _now - closingAt < CLOSE_WAIT) return false;
            s.ClosingAt = null;
            _transcript.EndLine();
        }
        if (s.Window is { } w)
        {
            if (!ShouldClose(w)) return true;
            CloseWindow(s, w);
            return false;
        }
        // 완전한 무음을 받으면 모델이 글을 지어낸다 — 구간을 열지 않는다
        while (s.Sent < _now && ChunkAt(s.Sent) is null) s.Sent++;
        if (s.Sent == _now) return false;
        SendInput(s, new { activityStart = new { } });
        s.Window = new SpeechWindow(_now, s.Sent);
        return true;
    }

    private bool ShouldClose(SpeechWindow w)
    {
        int age = _now - w.Start;
        if (age >= SILENCE_CLOSE && IsSilentLately()) return true;
        if (w.Text == "") return age >= MAX_WINDOW_EMPTY;
        int quiet = SentenceEnd().IsMatch(w.Text) ? QUIET_SENTENCE : QUIET_UNFINISHED;
        return age >= MAX_WINDOW_TEXT || _now - w.ChangedAt >= quiet;
    }

    private void CloseWindow(Session s, SpeechWindow w)
    {
        SendInput(s, new { activityEnd = new { } });
        // 연결은 먼저 나온 언어에 갇혀 뒤에 나오는 다른 언어까지 그 언어로 받아쓴다 — 글자가 나온 구간마다 바꾼다
        if (w.Text != "") s.Stale = true;
        else if (_now - w.Start >= MAX_WINDOW_EMPTY)
        {
            _gap.EmptyWindows++;
            if (++s.EmptyWindows >= MAX_EMPTY_WINDOWS) s.Stale = true;
        }
        s.ClosingAt = _now;
        s.ClosingDone = false;
        s.Window = null;
    }

    private bool IsSilentLately() => _chunks.TakeLast(SILENCE_CLOSE).All(c => c is null);

    // ── 받아쓴 글 ──

    private void OnMessage(Session s, JsonElement message)
    {
        if (message.TryGetProperty("setupComplete", out _))
        {
            s.OpenedAt = Math.Max(1, _now);
            SetConnected(true);
            return;
        }
        if (s != _active || !message.TryGetProperty("serverContent", out var content)) return;
        if (s.ClosingAt is not null && (IsTrue(content, "generationComplete") || IsTrue(content, "turnComplete"))) s.ClosingDone = true;

        // 확정문(inputTranscription)은 늦게 오고 지난 대화까지 합쳐져 오기도 해서 쓰지 않는다. 임시 자막만 빠진 것인지 알 수 있게 길이만 센다
        _gap.FinalChars += TextOf(content, "inputTranscription").Length;
        var text = TextOf(content, "interimInputTranscription");
        if (text == "") return;
        if (MadeUpText().IsMatch(text.Trim()))
        {
            _gap.MadeUp++;
            s.Stale = true;  // 한 번 지어내기 시작한 연결은 계속 그런다
            return;
        }
        _retryDelay = RETRY_MIN;
        LogGap("resumed");
        _gap = new Gap(_now);
        _transcript.Update(text);
        if (s.Window is not { } w) return;
        if (text != w.Text) w.ChangedAt = _now;
        w.Text = text;
    }

    // 자막이 멈춘 원인을 가린다: audio가 wall보다 훨씬 짧으면 캡처, finalChars가 있으면 임시 자막만 빠진 것,
    // sound가 길고 나머지가 0이면 서버가 말을 못 알아들은 것
    private void LogGap(string how)
    {
        double wall = (Environment.TickCount64 - _gap.WallMs) / 1000.0;
        int audio = _now - _gap.At;
        bool captureStalled = wall * 10 >= GAP_LOG && audio < wall * 7;
        if (_gap.Sound < GAP_LOG && !captureStalled) return;
        _log(FormattableString.Invariant(
            $"Transcription gap ({how}): wall={wall:F1}s audio={audio / 10.0}s sound={_gap.Sound / 10.0}s sessions={_gap.Sessions} emptyWindows={_gap.EmptyWindows} finalChars={_gap.FinalChars} madeUp={_gap.MadeUp}"));
    }

    private static string TextOf(JsonElement content, string property) =>
        content.TryGetProperty(property, out var t) && t.ValueKind == JsonValueKind.Object
        && t.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()! : "";

    private static bool IsTrue(JsonElement content, string property) =>
        content.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"[.?!。？！]\s*$")]
    private static partial Regex SentenceEnd();

    // 모델이 말 대신 풀이 과정이나 코드를 지어낸 글. 받아쓴 말에는 줄바꿈이나 마크다운이 없다
    [GeneratedRegex(@"\n|```|\*\*|^[*#]\s")]
    private static partial Regex MadeUpText();
}
