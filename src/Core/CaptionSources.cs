namespace AlctClient.Core;

public enum CaptionMode { Off, LiveCaptions, AutoDetect }

// 자동 감지 중 화면에 알릴 상태. Sending = PC 소리를 보내는 중, Retrying = 연결하지 못해 다시 시도하는 중
public enum AutoCaptionStatus { None, Sending, Retrying, NeedKey }

// 음성 번역이 지금 어떤 상태여야 하는지. Lang은 Live Captions, ApiKey는 자동 감지에서만 쓴다.
public sealed record CaptionTarget(CaptionMode Mode, string Lang = "", string ApiKey = "")
{
    public static readonly CaptionTarget Off = new(CaptionMode.Off);
    public override string ToString() => Mode.ToString();  // 키가 로그에 섞이지 않게
}

// 말을 글로 바꿔 문장 단위로 넘기는 것. StartAsync와 StopAsync는 CaptionService가 겹치지 않게 부른다.
public interface ICaptionSource : IDisposable
{
    event Action<string>? CaptionUpdating;
    event Action<string>? CaptionStabilized;
    Task StartAsync(CaptionTarget target);
    Task StopAsync();
}
