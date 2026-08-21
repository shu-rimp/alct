using AlctClient.Core;

namespace AlctClient.Tests;

// 첫 단어 잘림 회귀 테스트 - Live Captions가 진행 중인 줄을 재작성(STT 후행 수정)할 때
// 커밋된 prefix를 원시 char offset으로 잘라내면 새 줄의 앞 글자가 잘리던 버그를 방지하는지 검증.
public class CaptionMonitorServiceTests
{
    private static (CaptionMonitorService svc, List<string> fired) MakeService()
    {
        var svc = new CaptionMonitorService();
        var fired = new List<string>();
        svc.CaptionStabilized += fired.Add;
        svc.InitForTest("");
        return (svc, fired);
    }

    [Fact]
    public void RevisedLine_DoesNotTruncateFirstWord()
    {
        var (svc, fired) = MakeService();

        // 1) 짧은 조각이 떠 있다가 멈춤 → 디바운스로 발송 + 커밋
        svc.FeedForTest("During our star");
        svc.ForceDebounceForTest();

        // 2) STT가 줄을 통째로 재작성 (prefix 불일치) 후 멈춤 → 발송
        svc.FeedForTest("Throwing our star.");
        svc.ForceDebounceForTest();

        // 재작성된 줄은 통째로 발송돼야 한다. 단어 중간이 잘린 "ar." 같은 조각이 나오면 안 됨.
        Assert.Contains("Throwing our star.", fired);
        Assert.DoesNotContain(fired, f => f == "ar.");
    }

    [Fact]
    public void GenuineContinuation_StripsCommittedPrefix_NoDuplicate()
    {
        var (svc, fired) = MakeService();

        // 1) 짧은 조각 발송 + 커밋
        svc.FeedForTest("I am");
        svc.ForceDebounceForTest();

        // 2) 같은 줄이 실제로 이어짐(커밋 prefix 유지) → 뒷부분만 발송, "I am" 재발송 없음
        svc.FeedForTest("I am powered up. Come to overtake");
        svc.ForceDebounceForTest();

        Assert.Equal(new[] { "I am", "powered up. Come to overtake" }, fired);
    }

    [Fact]
    public void CompletedLine_WithNewline_NotTruncated()
    {
        var (svc, fired) = MakeService();

        // 짧은 조각 커밋 후, \n으로 줄이 완성되면서 동시에 재작성된 케이스
        svc.FeedForTest("During our star");
        svc.ForceDebounceForTest();
        svc.FeedForTest("Throwing our star.\nNext");

        // 완성된 첫 줄이 "ar." 처럼 잘리지 않고 온전히 발송돼야 함
        Assert.Contains("Throwing our star.", fired);
        Assert.DoesNotContain(fired, f => f == "ar.");
    }

    // 폭탄 회귀 테스트 - Live Captions가 이미 확정된 줄의 뒷부분만 재구두점(쉼표 삽입 등)할 때
    // 커밋 전체를 무효화하면 누적 줄 전체가 한꺼번에 재발사(재번역)되던 버그를 방지하는지 검증.
    [Fact]
    public void RepunctuatedTail_DoesNotRefireWholeLine()
    {
        var (svc, fired) = MakeService();

        // 1) 한 줄을 발송 + 커밋
        svc.FeedForTest("I am powered up come on");
        svc.ForceDebounceForTest();

        // 2) 확정부 뒤쪽에 쉼표가 끼워지고 단어가 덧붙음(꼬리만 변경) 후 멈춤
        svc.FeedForTest("I am powered up, come on now");
        svc.ForceDebounceForTest();

        // 바뀐 꼬리만 발송돼야 함 - 누적 줄 전체("I am powered up, come on now")가 통째로 재발사되면 안 됨
        // (삽입된 쉼표가 공통 접두사 경계라 꼬리는 ", come on now"; 줄 전체 재발사가 아니라는 게 핵심)
        Assert.Equal(new[] { "I am powered up come on", ", come on now" }, fired);
    }

    // 기아(starvation) 회귀 테스트 - 앞부분에 경계(쉼표 등)가 없는 긴 무구두점 발화에서
    // 커밋 경계 탐색 범위를 좁히면 머리를 영영 못 끊어 누적됐다 통째로 발사되던 폭탄을 방지.
    [Fact]
    public void LongUnpunctuatedRun_DoesNotStarve_CommitsAtFirstBoundary()
    {
        var (svc, fired) = MakeService();

        // 앞 60자에 경계가 전혀 없는 발화(가중 120 > MIN_COMMIT_LENGTH). 이후 쉼표가 등장하며 자라기만 함.
        var head = new string('가', 60);
        for (int i = 1; i <= 14; i++)
            svc.FeedForTest(head + "，" + new string('나', i));

        // 머리(60자)가 첫 쉼표 경계에서 끊겨 발송돼야 함 - 굶어서 누적되면 이 조각이 없음
        Assert.Contains(fired, f => f.StartsWith(head) && f.EndsWith("，"));
    }

    // 정체(stall) 회귀 테스트 - 마침표에서 커밋된 직후 remaining이 리셋되는데, 커밋 게이트가
    // MIN_COMMIT_LENGTH(가중 100)를 요구하면 쉼 없는 빠른 발화 구간에서 완결된 문장을 손에 쥐고도
    // 길이가 다시 찰 때까지 번역이 통째로 멈추던 버그를 방지.
    [Fact]
    public void CompletedSentence_CommitsWithoutWaitingForMinLength()
    {
        var (svc, fired) = MakeService();

        // 마침표로 끝난 짧은 문장(가중 22) 뒤로 발화가 쉼 없이 이어짐.
        // \n도 없고 디바운스(멈춤)도 없으므로, 부분 커밋이 유일한 발송 경로다.
        var sentence = "今日はいい天気ですね。";
        for (int i = 1; i <= 12; i++)
            svc.FeedForTest(sentence + new string('あ', i));

        // remaining이 가중 100에 한참 못 미쳐도 완결 문장은 발송돼야 함
        Assert.Contains(sentence, fired);
    }

    // 롤링 버퍼 회귀 테스트 - Live Captions는 앞줄을 버리는 롤링 버퍼라, 새 줄이 완성되는 poll에서
    // 동시에 앞줄이 밀려나면 줄 수가 그대로다. 완성 줄을 인덱스로만 추적하면 그 발화를 통째로 놓친다.
    [Fact]
    public void RolledOffLine_StillFires_WhenLineCountUnchanged()
    {
        var (svc, fired) = MakeService();

        svc.InitForTest("First line here.\nSecond line here.\npartial");

        // 세 번째 줄이 완성되는 동시에 맨 앞줄이 밀려남 → 줄 수는 3으로 그대로
        svc.FeedForTest("Second line here.\nThird line here.\nnext partial");

        Assert.Contains("Third line here.", fired);
    }

    // 정체 회귀 테스트 - 띄어쓰기도 구두점도 없는 CJK 연속 발화는 FindLastBoundary가 자를 곳을 못 찾아
    // \n이 뜰 때까지 pending에 무한정 쌓인다. 그 사이 줄이 롤링되면 쌓인 덩어리가 통째로 사라진다.
    [Fact]
    public void BoundarylessRun_ForceCommits_AfterTimeout()
    {
        var (svc, fired) = MakeService();

        for (int i = 60; i <= 70; i++)
            svc.FeedForTest(new string('가', i));

        Assert.Empty(fired);  // 타임아웃 전에는 경계가 없어 커밋하지 않는다(기존 동작)

        svc.ForcePartialTimeoutForTest();
        svc.FeedForTest(new string('가', 71));

        // 타임아웃 후엔 흔들리는 꼬리(끝 10자)만 남기고 강제로 끊어 보낸다
        Assert.Single(fired);
        Assert.Equal(new string('가', 61), fired[0]);
    }
}
