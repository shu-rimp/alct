using AlctClient.Utils;
using System.Diagnostics;
using System.Windows.Automation;

namespace AlctClient.Core;

// Live Captions를 POLL_MS마다 읽어, 발화를 번역하기 좋은 단위로 잘라 발송한다.
// 자세한 설계·과거 폭탄 버그·튜닝 근거는 docs/caption_monitor_logic.md 참고.
public sealed class CaptionMonitorService : IDisposable
{
    private const int POLL_MS = 50;            // Live Captions 텍스트를 가져오는 주기. 낮출수록 시각적 피드백이 빨라지지만 cpu 사용량이 증가함(미미한 수준이긴 함), 25미만은 의미 없음
    private const int DEBOUNCE_MS = 800;       // 이 시간동안 발화가 없으면 마지막 발화로 간주하고 번역을 보냄. 너무 낮추면 발화 중간 숨 고르기(~0.8초)에 조각이 발사되므로 여유있게. 너무 늘리면 번역이 느리다고 느껴짐.
    private const int MIN_COMMIT_LENGTH = 100;  // uncommitted가 이 가중 길이(CJK=2) 이상 쌓이면 강제 커밋 고려 - CJK ~50자, 라틴 ~100자
    private const int SHORT_COMMIT_LENGTH = 20; // 완결 문장/타임아웃 flush의 최소 가중 길이 - CJK ~10자, 라틴 ~20자
    private const int PREFIX_STABLE_COUNT = 3;  // 앞부분이 이 횟수만큼 연속 안정이면 확정으로 간주
    private const int MAX_PARTIAL_MS = 6000;    // 이 시간 초과 시 무조건 flush
    private const int FIRE_DEDUP_MS = 150;      // 청크 커밋 직후 \n 완성 등으로 같은 줄이 즉시 재발사되는 기계적 중복만 차단

    private static readonly CacheRequest _nameCache = BuildCacheRequest();
    private static readonly PropertyCondition _captionsTextBlockCondition =
        new(AutomationElement.AutomationIdProperty, "CaptionsTextBlock");

    private static CacheRequest BuildCacheRequest()
    {
        var req = new CacheRequest();
        req.Add(AutomationElement.NameProperty);
        return req;
    }

    // --- 폴링 상태 ---
    private string _lastText = "";

    // --- 줄 처리 상태 ---
    private int _firedLineCount;
    // 마지막으로 발송한 완성 줄의 "텍스트". Live Captions는 롤링 버퍼라 앞줄이 밀려나면 인덱스가 어긋난다.
    // 특히 새 줄이 완성되는 poll에서 동시에 앞줄이 밀려나면 줄 수가 그대로여서 인덱스만으로는 새 줄을 통째로 놓친다.
    private string _lastFiredCompletedLine = "";
    private string _lastPartialLine = "";
    private DateTime _lastPartialChangeTime = DateTime.MinValue;
    private bool _debounceFired;

    // --- stable prefix 커밋 상태 ---
    // 현재 partial 중 이미 번역 발송된 앞부분 "텍스트". 원시 문자 인덱스(offset)가 아니라 텍스트로 들고 있어야
    // STT가 줄을 재작성(후행 수정)했을 때 prefix 불일치를 감지해 잘림을 막을 수 있다.
    private string _committedText = "";
    private string _lastRemaining = "";    // 직전 poll의 uncommitted remaining
    private int _stableCount;             // 앞부분이 변화 없이 뒤만 늘어난 연속 횟수
    private DateTime _partialStartTime = DateTime.MinValue;

    // --- 중복 발송 방지 ---
    private string _lastFiredLine = "";
    private DateTime _lastFiredTime = DateTime.MinValue;

    // Live Captions 창 대신 읽을 글과, 문장 부호 없이 멈춘 말을 기다리는 시간. 기본값이면 Live Captions를 읽는다
    private readonly Func<string?> _readText;
    private readonly int _unfinishedPauseMs;

    private CancellationTokenSource? _cts;
    private bool _disposed;
    private AutomationElement? _captionsWindow;
    private AutomationElement? _captionsTextBlock;
    private bool _rebaselineOnNextPoll;   // 요소 무효화 후 재탐색 시: 갭 동안 누적된 텍스트를 한꺼번에 발사하지 않고 현재 텍스트를 새 baseline으로 삼는다

    public event Action<string>? CaptionUpdating;
    public event Action<string>? CaptionStabilized;

    public CaptionMonitorService(Func<string?>? readText = null, int unfinishedPauseMs = DEBOUNCE_MS)
    {
        _readText = readText ?? GetLiveCaptionsText;
        _unfinishedPauseMs = unfinishedPauseMs;
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = RunAsync(_cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _lastText = _lastPartialLine = _lastFiredLine = _lastFiredCompletedLine = "";
        _lastFiredTime = DateTime.MinValue;
        _firedLineCount = 0;
        _debounceFired = false;
        ResetStableState();
        _captionsWindow = null;
        _captionsTextBlock = null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        // 유효한 텍스트를 얻을 때까지 대기 - 빈 상태로 시작하면 기존 누적된 문장이 한번에 재번역됨
        string? initial = null;
        while (!ct.IsCancellationRequested && initial is null)
        {
            initial = _readText();
            if (initial is null)
            {
                try { await Task.Delay(POLL_MS, ct); }
                catch (OperationCanceledException) { return; }
            }
        }

        _lastText = initial ?? "";
        InitLineState(_lastText);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(POLL_MS, ct);
                Poll();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Logger.Error("CaptionMonitor", ex);
                _captionsTextBlock = null;
                _captionsWindow = null;
                _rebaselineOnNextPoll = true;
            }
        }
    }

    private void Poll()
    {
        var text = _readText();
        if (text is null) return;

        // 요소 재탐색 직후: 무효화 갭에 쌓인 누적 텍스트를 diff로 쏟아내지 않도록 현재 텍스트를 새 기준선으로
        if (_rebaselineOnNextPoll)
        {
            _lastText = text;
            InitLineState(text);
            return;
        }

        if (text == _lastText) { CheckDebounce(); return; }

        _lastText = text;
        ProcessTextChange(text);
    }

    // 텍스트가 변화했을 때: 완성 줄 발송 + partial 줄 갱신
    private void ProcessTextChange(string text)
    {
        var lines = text.Split('\n');
        var completedCount = lines.Length - 1; // 마지막 요소는 현재 진행 중인 partial
        var partialLine = lines[^1].Trim();

        // [DEBUG] 잘림/누적 진단용. 단, 매 poll마다 transcript 전체를 동기 I/O로 기록하면 폴링 타이밍이
        // 바뀌어 타이밍 의존 버그가 가려지므로(하이젠버그) 잠깐만 켤 것.
        // Logger.Info("Caption", $"raw=[{text.Replace("\n", "\\n")}] committed=[{_committedText}] lastPartial=[{_lastPartialLine}] newPartial=[{partialLine}]");

        var start = FindResumeIndex(lines, completedCount);
        bool hasNewLines = start < completedCount;

        // 새로 완성된 줄 즉시 발송
        // 첫 번째 줄은 이전 partial이었으므로 committed offset 이후 분만 발송
        for (int i = start; i < completedCount; i++)
        {
            var line = lines[i].Trim();
            _lastFiredCompletedLine = line;   // 스트립 전 원문 기준 - 다음 poll에서 이 텍스트로 위치를 찾는다
            if (i == start)
                line = StripCommittedLine(line);
            TryFireLine(line);
        }
        _firedLineCount = completedCount;

        if (hasNewLines)
            ResetStableState();

        // partial 변경 또는 완성 줄 소화 시 pending 갱신
        // hasNewLines 케이스: \n 소화 즉시 이전 발화 꼬리를 pending에서 제거
        if (partialLine != _lastPartialLine || hasNewLines)
        {
            bool partialChanged = partialLine != _lastPartialLine;
            _lastPartialLine = partialLine;
            if (partialChanged)
            {
                _lastPartialChangeTime = DateTime.UtcNow;
                _debounceFired = false;
                CheckStablePrefix(partialLine); // _committedText 갱신될 수 있음
            }
            // 커밋된 앞부분을 제외한 remaining만 pending에 표시 (전부 커밋이면 빈 문자열)
            var pending = GetRemaining(partialLine).TrimStart();
            CaptionUpdating?.Invoke(pending);
        }
    }

    // 발송을 재개할 완성 줄 인덱스. 마지막으로 발송한 줄을 텍스트로 되찾아 그 다음부터 본다.
    // 롤링으로 앞줄이 밀려나도 위치가 따라가므로, 줄 수가 그대로여서 새 줄을 놓치던 문제가 사라진다.
    // 못 찾으면(STT가 그 줄을 재작성했거나 통째로 밀려남) 종전대로 인덱스 기준으로 폴백한다.
    private int FindResumeIndex(string[] lines, int completedCount)
    {
        if (_lastFiredCompletedLine.Length > 0)
        {
            for (int i = completedCount - 1; i >= 0; i--)
            {
                if (lines[i].Trim() == _lastFiredCompletedLine)
                    return i + 1;
            }
        }
        return Math.Min(_firedLineCount, completedCount);
    }

    // 텍스트가 변화 없을 때: 마지막 발화 디바운스 fallback 체크
    private void CheckDebounce()
    {
        if (_debounceFired) return;
        if (string.IsNullOrWhiteSpace(_lastPartialLine)) return;
        var pauseMs = IsSentenceEnd(_lastPartialLine[^1]) ? DEBOUNCE_MS : _unfinishedPauseMs;
        if ((DateTime.UtcNow - _lastPartialChangeTime).TotalMilliseconds < pauseMs) return;

        _debounceFired = true;
        TryFireLine(StripCommittedLine(_lastPartialLine));

        // 줄은 아직 살아있음 - 발화 재개 시 같은 줄에 이어붙을 수 있으므로
        // 현재까지 전체를 커밋 처리 (앞부분 재발송 방지). 단 STT가 줄을 재작성하면
        // GetRemaining이 prefix 불일치를 감지해 커밋을 무효화하므로 잘림이 발생하지 않는다.
        _committedText = _lastPartialLine;
        _lastRemaining = "";
        _stableCount = 0;
        _partialStartTime = DateTime.UtcNow;

        // 발사된 내용이 pending에 남아있지 않도록 비움
        CaptionUpdating?.Invoke("");
    }

    // partial이 계속 자라기만 할 때: stable prefix를 경계 기준으로 부분 커밋
    private void CheckStablePrefix(string partialLine)
    {
        // GetRemaining: 줄이 커밋 prefix로 시작하면 그 뒤만, 재작성됐으면 커밋을 무효화하고 전체 반환
        var remaining = GetRemaining(partialLine);

        // 앞부분 유지된 채 뒤만 늘어났는지 확인
        var common = CommonPrefixLength(_lastRemaining, remaining);
        bool onlyGrew = common >= _lastRemaining.Length && remaining.Length > _lastRemaining.Length;
        _stableCount = onlyGrew ? _stableCount + 1 : 0;
        _lastRemaining = remaining;

        bool timedOut = (DateTime.UtcNow - _partialStartTime).TotalMilliseconds >= MAX_PARTIAL_MS;

        // 끝 10자는 아직 흔들릴 수 있으니 제외하고 전체 remaining에서 마지막 안전 경계 탐색.
        // (탐색 범위를 MIN_COMMIT_LENGTH로 좁히면 앞부분에 경계가 없는 긴 무구두점 발화에서 영영 커밋을
        //  못 해 누적 폭탄이 되므로 좁히지 않는다. 청크 크기는 6초 타임아웃이 remaining을 묶어 자연 제한됨.)
        var tail = Math.Max(0, remaining.Length - 10);
        var cut = FindLastBoundary(remaining, tail);

        // 경계가 하나도 없는 경우(띄어쓰기·구두점 없이 이어지는 CJK 발화)엔 타임아웃 후 흔들리는 꼬리만
        // 남기고 강제로 끊는다. 안 그러면 \n이 뜰 때까지 pending에 무한정 쌓이고, 그 사이 줄이 롤링되면
        // 쌓인 덩어리가 통째로 사라진다. 경계가 없다는 건 곧 띄어쓰기가 없다는 뜻이라 단어를 쪼갤 위험도 없다.
        if (cut <= 0)
        {
            if (!timedOut || EffectiveLength(remaining) < MIN_COMMIT_LENGTH) return;
            cut = tail;
            if (cut <= 0) return;
        }

        bool sentenceCut = IsSentenceEnd(remaining[cut - 1]);
        int chunkLength = EffectiveLength(remaining[..cut]);

        // 커밋에 필요한 길이. 근거는 docs/caption_monitor_logic.md §4·§5-3
        //  - 종결부호 컷: 이미 완결된 문장이라 remaining이 MIN_COMMIT_LENGTH를 채우길 기다리지 않는다
        //  - 타임아웃: 길이가 안 차도 내보내 번역이 멈추는 구간을 MAX_PARTIAL_MS로 묶는다
        bool longEnough = sentenceCut
            ? chunkLength >= SHORT_COMMIT_LENGTH
            : EffectiveLength(remaining) >= (timedOut ? SHORT_COMMIT_LENGTH : MIN_COMMIT_LENGTH);

        if (!longEnough) return;
        if (_stableCount < PREFIX_STABLE_COUNT && !timedOut) return;

        // 약한 경계(쉼표/공백) 컷은 너무 짧은 조각을 만들면 보류 - 문장 종결부호 컷은 항상 허용
        if (!sentenceCut && chunkLength < (timedOut ? SHORT_COMMIT_LENGTH : MIN_COMMIT_LENGTH / 2))
            return;

        var chunk = remaining[..cut].Trim();
        if (string.IsNullOrWhiteSpace(chunk)) return;

        TryFireLine(chunk);
        _committedText += remaining[..cut];   // 커밋 prefix를 누적 (항상 현재 partialLine의 실제 접두사)
        _lastRemaining = remaining[cut..];
        _stableCount = 0;
        _partialStartTime = DateTime.UtcNow;
    }

    // 줄에서 이미 커밋된 앞부분(_committedText)을 제거한 나머지를 반환.
    // 줄이 더 이상 커밋 prefix로 시작하지 않으면(STT 후행 수정/재구두점) 바뀌지 않은 공통 접두사까지만
    // 커밋으로 유지하고 실제로 달라진 꼬리만 반환한다.
    //   → 커밋 전체를 버리면 이미 발사한 줄 전체가 remaining으로 되살아나 한꺼번에 재발사(폭탄)되던 버그를 방지.
    //     (빠른 발화에서 Live Captions가 확정부에 쉼표를 끼워넣는 등 재구두점할 때 누적 줄 전체가 재번역되던 현상)
    //   → 앞부분 자체가 재작성된 경우(common=0)엔 종전처럼 전체를 반환하므로 첫 단어 잘림 방지도 유지된다.
    // 재발송이 생겨도 TryFireLine의 dedup + 내용 비교가 기계적 중복을 막아준다.
    private string GetRemaining(string line)
    {
        if (_committedText.Length == 0) return line;
        if (line.StartsWith(_committedText, StringComparison.Ordinal))
            return line[_committedText.Length..];
        // prefix 불일치 = 줄이 재작성됨. 공통 접두사까지만 커밋 유지, 달라진 꼬리만 remaining으로.
        var common = CommonPrefixLength(_committedText, line);
        _committedText = line[..common];
        return line[common..];
    }

    // 완성 줄에서 이미 커밋된 앞부분을 제거. 전부 커밋됐으면 빈 문자열
    private string StripCommittedLine(string line) => GetRemaining(line).TrimStart();

    private void ResetStableState()
    {
        _committedText = "";
        _lastRemaining = "";
        _stableCount = 0;
        _partialStartTime = DateTime.UtcNow;
    }

    // 중복 발송 방지 후 CaptionStabilized 발생
    // FIRE_DEDUP_MS(짧은 윈도우) 이내 동일 문장만 차단 - 기계적 재발사만 막고,
    // 발화 내 의도적 단어 반복(예: "go go")은 정상 입력이므로 재발송 허용
    private void TryFireLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (line.All(c => char.IsPunctuation(c) || char.IsSymbol(c))) return;

        var now = DateTime.UtcNow;
        if (line == _lastFiredLine && (now - _lastFiredTime).TotalMilliseconds < FIRE_DEDUP_MS) return;

        _lastFiredLine = line;
        _lastFiredTime = now;
        // [DEBUG] 실제 발송되는 줄 - raw 로그와 대조하면 잘림/누적 여부를 즉시 확인 (필요 시 주석 해제)
        // Logger.Info("Caption", $"FIRE committed=[{_committedText}] line=[{line}]");
        CaptionStabilized?.Invoke(line);
    }

    private void InitLineState(string text)
    {
        _rebaselineOnNextPoll = false;
        var lines = text.Split('\n');
        _firedLineCount = lines.Length - 1;
        // 기준선의 마지막 완성 줄을 발송 완료로 표시 - 여기서부터 롤링을 추적한다
        _lastFiredCompletedLine = lines.Length >= 2 ? lines[^2].Trim() : "";
        _lastPartialLine = lines[^1].Trim();
        // 시작 시 심은 partial에 변경 시각을 찍어줌 - 안 찍으면 MinValue라 첫 Poll의 CheckDebounce가
        // DEBOUNCE_MS를 안 기다리고 즉시 발사해버림(앱 실행 직후 첫 발화 선두가 단독 발송(예: "Hello. Nice to meet you." -> "Hello."(전송) "Nice to meet you.")되던 버그)
        _lastPartialChangeTime = DateTime.UtcNow;
        ResetStableState();
    }

    // text 내에서 maxPos 이전의 마지막 안전한 잘라내기 위치 반환
    // 우선순위: 문장 종결부호 > 절 구분(쉼표류) > 공백(단어 경계)
    private static int FindLastBoundary(string text, int maxPos)
    {
        maxPos = Math.Min(maxPos, text.Length);

        for (int i = maxPos - 1; i >= 0; i--)
        {
            if (IsSentenceEnd(text[i]))
                return i + 1;
        }

        for (int i = maxPos - 1; i >= 0; i--)
        {
            if (IsClauseBreak(text[i]))
                return i + 1;
        }

        for (int i = maxPos - 1; i >= 0; i--)
        {
            if (text[i] == ' ')
                return i + 1;
        }

        return 0;
    }

    private static bool IsSentenceEnd(char c) =>
        c is '.' or '?' or '!' or '。' or '？' or '！' or '．';

    private static bool IsClauseBreak(char c) =>
        c is ',' or '、' or '，';

    // CJK는 문자당 정보량이 라틴의 ~2배 - 길이 기준을 언어 불문 일관되게 적용하기 위한 가중 길이
    private static int EffectiveLength(string text)
    {
        int len = 0;
        foreach (var c in text)
            len += IsCjk(c) ? 2 : 1;
        return len;
    }

    private static bool IsCjk(char c) =>
        (c >= 0x3040 && c <= 0x30FF) ||  // 히라가나·가타카나
        (c >= 0x3400 && c <= 0x9FFF) ||  // CJK 한자
        (c >= 0xAC00 && c <= 0xD7AF) ||  // 한글
        (c >= 0xFF00 && c <= 0xFF60);    // 전각 영숫자·부호

    private static int CommonPrefixLength(string a, string b)
    {
        int len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i++)
        {
            if (a[i] != b[i]) return i;
        }
        return len;
    }

    private string? GetLiveCaptionsText()
    {
        try
        {
            // 캐싱된 CaptionsTextBlock이 있으면 트리 탐색 없이 Name만 갱신.
            // 매 poll(50ms)마다 FindFirst(Descendants)로 트리를 훑으면 대상(LiveCaptions)이
            // 그때마다 UIA peer를 새로 만들어 메모리가 계속 증가한다(측정상 +1.7MB/분 vs 단독 +0.5MB/분).
            // GetUpdatedCache는 동일 element의 캐시 속성만 새로고침하므로 provider 측 누적이 없다.
            if (_captionsTextBlock is not null)
            {
                var refreshed = _captionsTextBlock.GetUpdatedCache(_nameCache);
                var cachedName = refreshed.Cached.Name;
                return string.IsNullOrEmpty(cachedName) ? null : cachedName;
            }

            _captionsWindow ??= FindLiveCaptionsWindow();
            if (_captionsWindow is null) return null;

            using (_nameCache.Activate())
            {
                var el = _captionsWindow.FindFirst(TreeScope.Descendants, _captionsTextBlockCondition);
                if (el is null) return null;
                _captionsTextBlock = el;   // 최초 1회만 탐색, 이후엔 GetUpdatedCache로 재사용
                var name = el.Cached.Name;
                return string.IsNullOrEmpty(name) ? null : name;
            }
        }
        catch
        {
            // element 무효화(창 닫힘/재생성, LiveCaptions 재시작) - 캐시 비우고 다음 poll에 재탐색.
            // 무효화 갭 동안 캡션이 누적됐을 수 있으므로, 재탐색 후엔 누적분을 한꺼번에 발사하지 않고 재baseline 한다.
            _captionsTextBlock = null;
            _captionsWindow = null;
            _rebaselineOnNextPoll = true;
            return null;
        }
    }

    private static AutomationElement? FindLiveCaptionsWindow()
    {
        var processes = Process.GetProcessesByName("LiveCaptions");
        if (processes.Length == 0) return null;
        var pid = processes[0].Id;
        foreach (var p in processes) p.Dispose();
        return AutomationElement.RootElement.FindFirst(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }

    // ── 여기서부터는 테스트 전용 ── UIA 폴링 없이 텍스트 변화/디바운스를 결정적으로 주입한다.
    internal void InitForTest(string text)
    {
        _lastText = text;
        InitLineState(text);
    }

    // Poll()의 "텍스트 변경" 분기와 동일 - 새 캡션 텍스트를 주입한다.
    internal void FeedForTest(string text)
    {
        if (text == _lastText) return;
        _lastText = text;
        ProcessTextChange(text);
    }

    // 발화 멈춤(디바운스 경과)을 강제로 트리거한다 - 시간 의존성 제거용.
    internal void ForceDebounceForTest()
    {
        _lastPartialChangeTime = DateTime.MinValue;
        CheckDebounce();
    }

    // MAX_PARTIAL_MS 경과 상태로 만든다 - 다음 FeedForTest가 타임아웃 경로를 타게 한다.
    internal void ForcePartialTimeoutForTest() => _partialStartTime = DateTime.MinValue;
}
