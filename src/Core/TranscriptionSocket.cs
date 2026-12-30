using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace AlctClient.Core;

// 받아쓰기 연결 하나. 만들자마자 연결을 시작하고, 일어난 일은 콜백으로 알린다(어느 스레드에서든 올 수 있다).
public interface ITranscriptionSocket
{
    bool IsOpen { get; }
    void Send(object message);
    void Close();
}

public sealed record TranscriptionSocketEvents(Action Opened, Action<JsonElement> Message, Action<string> Closed);

// ClientWebSocket은 동시에 두 번 보낼 수 없어, 보낼 것을 한 줄로 세워 차례로 보낸다.
public sealed class TranscriptionSocket : ITranscriptionSocket
{
    private const int CLOSE_TIMEOUT_MS = 2000;
    private const int RECEIVE_BUFFER_SIZE = 16384;

    private readonly ClientWebSocket _ws = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<object> _outgoing =
        Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TranscriptionSocketEvents _events;
    private volatile bool _closed;

    // uri에 API 키가 들어 있다 — 로그나 예외 문구에 넣지 말 것
    public TranscriptionSocket(Uri uri, TranscriptionSocketEvents events)
    {
        _events = events;
        _ = Task.Run(() => RunAsync(uri));
    }

    public bool IsOpen => !_closed && _ws.State == WebSocketState.Open;

    public void Send(object message) => _outgoing.Writer.TryWrite(message);

    // 아직 보내지 않은 소리는 버린다
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _outgoing.Writer.TryComplete();
        _cts.CancelAfter(CLOSE_TIMEOUT_MS);  // 서버가 닫기에 답하지 않아도 여기서 끊긴다
    }

    private async Task RunAsync(Uri uri)
    {
        var reason = "";
        try
        {
            await _ws.ConnectAsync(uri, _cts.Token);
            if (!_closed) _events.Opened();
            var sending = SendLoopAsync();
            reason = await ReceiveLoopAsync();
            _outgoing.Writer.TryComplete();
            await sending;
        }
        catch (Exception ex) { reason = ex.Message; }
        finally
        {
            _outgoing.Writer.TryComplete();
            _ws.Dispose();
        }
        if (!_closed) _events.Closed(reason);
        _closed = true;
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var message in _outgoing.Reader.ReadAllAsync(_cts.Token))
            {
                if (_closed) break;
                await _ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, _cts.Token);
            }
            if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, _cts.Token);
        }
        catch { _cts.Cancel(); }  // 보내지 못하면 받기도 끝낸다 — 끊긴 이유는 받는 쪽이 알린다
    }

    private async Task<string> ReceiveLoopAsync()
    {
        var buffer = new byte[RECEIVE_BUFFER_SIZE];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await _ws.ReceiveAsync(buffer, _cts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
                return $"{(int?)result.CloseStatus} {result.CloseStatusDescription}".Trim();
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            var json = Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
            message.SetLength(0);
            if (json is { } root && !_closed) _events.Message(root);
        }
    }

    private static JsonElement? Parse(ReadOnlyMemory<byte> utf8)
    {
        try
        {
            using var doc = JsonDocument.Parse(utf8);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }
}
