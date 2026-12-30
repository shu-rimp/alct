namespace AlctClient.Core;

// 화면에서 읽은 줄들을 내 언어로 번역한다. 줄마다 언어를 추정해, 이미 내 언어인 줄과 글자가 없는 줄은 보내지도 표시하지도 않는다.
public static class ChatTranslator
{
    // Index = 입력 lines에서의 위치. 표시할 줄만 돌려준다.
    public readonly record struct Line(int Index, string Text);

    public static async Task<IReadOnlyList<Line>> TranslateAsync(
        ITranslationService service, IReadOnlyList<string> lines, string sourceLang, string userLang, CancellationToken ct = default)
    {
        var done = new List<Line>();
        var pending = new List<(int Index, TranslationItem Item)>();
        for (int i = 0; i < lines.Count; i++)
        {
            var from = LanguageDetector.DetectChat(lines[i], sourceLang);
            if (from == userLang || !lines[i].Any(char.IsLetter)) continue;

            // 약어 데이터가 '한국어: [원어]'뿐이라 내 언어가 한국어일 때만 바꾼다. 언어는 바꾸기 전 원문으로 추정한다.
            var prepared = userLang == "ko-KR" ? ChatSlangNormalizer.Normalize(lines[i]) : ChatSlangNormalizer.EscapeXml(lines[i]);
            var plain = ITranslationService.StripXmlTags(prepared);
            if (userLang == "ko-KR" && LanguageDetector.IsAllKorean(plain)) done.Add(new Line(i, plain));
            else pending.Add((i, new TranslationItem(prepared, from)));
        }

        if (pending.Count > 0)
        {
            var translated = await service.TranslateBatchToUserAsync(pending.Select(p => p.Item).ToList(), userLang, ct);
            done.AddRange(pending.Zip(translated, (p, text) => new Line(p.Index, text)));
        }
        return done.OrderBy(l => l.Index).ToList();
    }
}
