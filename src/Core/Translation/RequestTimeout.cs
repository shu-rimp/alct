namespace AlctClient.Core;

// 채팅·입력 번역 요청 한 번의 시간 제한. 보통 0.4~1.5초면 오지만 드물게 1분 넘게 걸리는 요청이 있고,
// 그때는 기다리는 것보다 단축키를 다시 누르는 편이 빠르다. 음성 자막은 호출부의 총 예산이 따로 있어 쓰지 않는다.
internal static class RequestTimeout
{
    internal const int DEFAULT_MS = 5000;

    public static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken ct, int timeoutMs = DEFAULT_MS)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeoutMs);
        try
        {
            return await request(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && limit.IsCancellationRequested)
        {
            throw new TranslationTimeoutException(timeoutMs);
        }
    }
}
