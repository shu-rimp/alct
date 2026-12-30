using System.Text.RegularExpressions;

namespace AlctClient.Core;

// 받아쓴 글을 Live Captions 창과 같은 모양("완성 줄\n...\n말하는 중인 줄")으로 모은다. 문장 자르기는 CaptionMonitorService 몫이다.
internal sealed partial class LiveTranscript(Action<string> onChange)
{
    private const int MAX_LINES = 5;
    private const int MIN_REPEAT_LENGTH = 6;

    private readonly List<string> _lines = [];
    private string _partial = "";
    private string _heard = "";     // 이번 구간에서 받은 글 (앞 구간에서 딸려온 부분 포함)
    private string _previous = "";  // 앞 구간에서 받은 글
    private bool _repeated;

    public void Update(string raw)
    {
        var text = NormalizeSpaces(raw);
        // 앞 구간의 글이 새 구간 첫 응답에 통째로 다시 붙어 오곤 한다. 실제로 되풀이한 말은 조금씩 늘어나며 온다
        bool startsWithPrevious = text.StartsWith(_previous, StringComparison.Ordinal);
        if (_heard == "" && _previous.Length >= MIN_REPEAT_LENGTH && startsWithPrevious) _repeated = true;
        _heard = text;
        if (_repeated && startsWithPrevious) text = text[_previous.Length..].Trim();
        if (text == _partial) return;
        _partial = text;
        Publish();
    }

    public void EndLine()
    {
        if (_heard != "") _previous = _heard;
        _heard = "";
        _repeated = false;
        if (_partial == "") return;
        _lines.Add(_partial);
        if (_lines.Count > MAX_LINES) _lines.RemoveAt(0);
        _partial = "";
        Publish();
    }

    private void Publish() => onChange(string.Join('\n', _lines.Append(_partial)));

    // 받아쓰는 중인 글은 한자·가나 옆 띄어쓰기가 매번 바뀐다 — 없애야 앞부분이 그대로인지 비교할 수 있다
    internal static string NormalizeSpaces(string text) =>
        CjkSpace().Replace(Spaces().Replace(text, " "), "").Trim();

    private const string CJK = @"\u3005\u3007\u3041-\u3096\u309D-\u309F\u30A1-\u30FA\u30FD-\u30FF\u3400-\u4DBF\u4E00-\u9FFF\uF900-\uFAFF\uFF66-\uFF9D";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(?<=[^\x00-\x7F]) (?=[" + CJK + @"])|(?<=[" + CJK + @"。、？！]) ")]
    private static partial Regex CjkSpace();
}
