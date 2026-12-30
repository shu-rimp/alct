namespace AlctClient.Core;

// 글자 종류로 한 줄의 언어를 추정한다. 한자만으로는 중국어와 일본어를, 로마자만으로는 영어와 로마자 일본어(gomen)를
// 구분할 수 없어 그때는 상대 언어 설정을 따른다.
public static class LanguageDetector
{
    // 채팅 한 줄. 화면엔 상대 언어 설정과 다른 언어(게임 UI, 다른 팀원)도 섞여 있다.
    public static string DetectChat(string text, string sourceLang)
    {
        var (hangul, kana, han, latin) = Count(text);
        if (kana > 0) return "ja-JP";
        if (han > 0) return sourceLang == "ja-JP" ? "ja-JP" : "zh-CN";
        if (hangul > 0 && hangul >= latin) return "ko-KR";
        return sourceLang == "ko-KR" ? "en-US" : sourceLang;
    }

    // 받아쓴 음성 한 문장(언어 자동 감지용). 채팅과 달리 로마자 일본어는 나오지 않으므로 로마자만 있으면 영어로 본다.
    public static string DetectSpeech(string text)
    {
        var (hangul, kana, han, latin) = Count(text);
        if (hangul > kana + han && hangul * 3 > latin) return "ko-KR";
        if (kana > 0) return "ja-JP";
        return han > 0 ? "zh-CN" : "en-US";
    }

    // 약어를 바꾸고 나니 전체가 한국어가 된 줄(lol → ㅋㅋ)처럼, 더 번역할 것이 없는지
    public static bool IsAllKorean(string text)
    {
        var (hangul, kana, han, latin) = Count(text);
        return hangul > 0 && kana == 0 && han == 0 && latin == 0;
    }

    private static (int Hangul, int Kana, int Han, int Latin) Count(string text)
    {
        int hangul = 0, kana = 0, han = 0, latin = 0;
        foreach (var c in text)
        {
            if (IsHangul(c)) hangul++;
            else if (IsKana(c)) kana++;
            else if (IsHan(c)) han++;
            else if (IsLatin(c)) latin++;
        }
        return (hangul, kana, han, latin);
    }

    private static bool IsHangul(char c) =>
        c is >= '\uAC00' and <= '\uD7A3' or >= '\u3131' and <= '\u318E' or >= '\u1100' and <= '\u11FF';

    // 'ー'와 '・'는 다른 언어 줄에도 장식으로 나와 세지 않는다
    private static bool IsKana(char c) =>
        c is >= '\u3041' and <= '\u3096' or >= '\u30A1' and <= '\u30FA' or >= '\uFF66' and <= '\uFF9D' and not '\uFF70';

    private static bool IsHan(char c) =>
        c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF' or >= '\uF900' and <= '\uFAFF' or '\u3005' or '\u3007';

    private static bool IsLatin(char c) =>
        char.IsAsciiLetter(c) || c is >= '\u00C0' and <= '\u024F' and not ('\u00D7' or '\u00F7')
        || c is >= '\uFF21' and <= '\uFF3A' or >= '\uFF41' and <= '\uFF5A';
}
