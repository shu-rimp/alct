using AlctClient.Core;
using System.Diagnostics;
using Xunit;

namespace AlctClient.Tests;

public class GeminiLiveTranslationServiceTests
{
    private static GeminiLiveTranslationService Connect(TranslationMockServer server) =>
        new("test-key", server.WsEndpoint);

    [Fact]
    public async Task TranslateToUserAsync_CompletesHandshakeAndReturnsText()
    {
        using var server = new TranslationMockServer { Response = "안녕하세요." };
        server.Start();
        using var svc = Connect(server);

        var result = await svc.TranslateToUserAsync("hello", "en-US", "ko-KR");

        Assert.Equal("안녕하세요.", result);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task TranslateToUserAsync_ReusesSession_AcrossCalls()
    {
        using var server = new TranslationMockServer();
        server.Start();
        using var svc = Connect(server);

        await svc.TranslateToUserAsync("a", "en-US", "ko-KR");
        await svc.TranslateToUserAsync("b", "en-US", "ko-KR");

        Assert.Equal(1, server.ConnectionCount);  // 같은 소켓 재사용 → 연결 1회
    }

    [Fact]
    public async Task TranslateToUserAsync_ReturnsInput_WhenEmptyOrNoKey()
    {
        using var server = new TranslationMockServer();
        server.Start();

        using var noKey = new GeminiLiveTranslationService("", server.WsEndpoint);
        Assert.Equal("hi", await noKey.TranslateToUserAsync("hi", "en-US", "ko-KR"));  // 키 없음 → 호출 안 함

        using var svc = Connect(server);
        Assert.Equal("   ", await svc.TranslateToUserAsync("   ", "en-US", "ko-KR"));  // 공백 → 그대로
        Assert.Equal(0, server.ConnectionCount);
    }

    [Fact]
    public async Task TranslateToUserAsync_ReconnectsAndRetries_AfterSocketDrop()
    {
        using var server = new TranslationMockServer { FailFirstConnection = true };
        server.Start();
        using var svc = Connect(server);

        var result = await svc.TranslateToUserAsync("hello", "en-US", "ko-KR");

        Assert.Equal("안녕하세요.", result);     // 드롭 후 재연결한 두 번째 세션이 응답
        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task TranslateToUserAsync_RecyclesSession_WhenTokenThresholdExceeded()
    {
        using var server = new TranslationMockServer { EmitTokenCount = 30000 };  // 임계(24k) 초과 보고
        server.Start();
        using var svc = Connect(server);

        await svc.TranslateToUserAsync("a", "en-US", "ko-KR");  // 첫 턴에서 누적 토큰이 임계 초과로 보고됨
        await svc.TranslateToUserAsync("b", "en-US", "ko-KR");  // 다음 턴 전에 세션 재생성

        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task TranslateToUserAsync_FinishesTurnThenRecycles_OnGoAway()
    {
        using var server = new TranslationMockServer { EmitGoAwayOnFirstTurn = true };
        server.Start();
        using var svc = Connect(server);

        var first  = await svc.TranslateToUserAsync("a", "en-US", "ko-KR");  // goAway 예고에도 이번 턴은 정상 응답(예전엔 NRE)
        var second = await svc.TranslateToUserAsync("b", "en-US", "ko-KR");  // 다음 턴은 재생성된 새 세션에서 응답

        Assert.Equal("안녕하세요.", first);
        Assert.Equal("안녕하세요.", second);
        Assert.Equal(2, server.ConnectionCount);  // goAway 후 세션 재생성
    }

    // 블랙홀 회귀 테스트 - 서버가 응답하지 않을 때 호출이 무한정 매달리면 _gate와 호출부의 번역 큐가
    // 함께 잡힌 채 풀리지 않아, 뒤따르는 발화의 원문만 오버레이에 쌓이다가 통째로 버려진다.
    [Fact]
    public async Task TranslateToUserAsync_GivesUpWithinBudget_WhenServerNeverResponds()
    {
        using var server = new TranslationMockServer { StallHandshake = true };
        server.Start();
        using var svc = new GeminiLiveTranslationService("test-key", server.WsEndpoint, totalBudgetMs: 1500);

        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.TranslateToUserAsync("hello", "en-US", "ko-KR"));
        sw.Stop();

        // 예산이 없으면 setup 대기(8초)가 재시도까지 겹쳐 훨씬 오래 잡히고, 연결 단계가 물리면 영영 안 풀린다.
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds}ms");
        Assert.Equal(1, server.ConnectionCount);  // 예산 소진 후엔 재시도하지 않는다
    }

    [Fact]
    public async Task TranslateToUserAsync_ThrowsRateLimit_OnResourceExhaustedClose()
    {
        using var server = new TranslationMockServer { RateLimitClose = true };
        server.Start();
        using var svc = Connect(server);

        await Assert.ThrowsAsync<TranslationRateLimitException>(
            () => svc.TranslateToUserAsync("hello", "en-US", "ko-KR"));
    }

    // 번역문은 왔는데 턴이 끝나지 않는 문장이 있다 — 받은 번역을 쓰고, 다음 문장은 새 세션에서 시작한다
    [Fact]
    public async Task MissingTurnComplete_UsesTheTextReceived_AndOpensANewSession()
    {
        using var server = new TranslationMockServer { OmitFirstTurnComplete = true, Response = "뭐야" };
        server.Start();
        using var service = new GeminiLiveTranslationService("k", server.WsEndpoint);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("뭐야", await service.TranslateToUserAsync("え、なんか", "ja-JP", "ko-KR"));
        Assert.True(clock.ElapsedMilliseconds < 5000, clock.ElapsedMilliseconds.ToString());
        Assert.Single(server.Turns);  // 다시 보내지 않는다

        server.Response = "던졌다";
        Assert.Equal("던졌다", await service.TranslateToUserAsync("投げた。", "ja-JP", "ko-KR"));
        Assert.Equal(2, server.ConnectionCount);
    }
}
