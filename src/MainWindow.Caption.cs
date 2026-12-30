using AlctClient.Core;
using AlctClient.Utils;
using AlctClient.Views.Windows;
using System.Diagnostics;
using System.Management;
using System.Windows.Threading;

namespace AlctClient;

public partial class MainWindow
{
    private const int CAPTION_CONTEXT_SIZE = 3; // 번역 컨텍스트로 보낼 직전 발화 수

    // 한 발화의 번역 총 상한(순번 대기 + 실제 번역). 엔진이 물려도 자막 큐가 영구히 막히지 않게 한다.
    // VoiceTranslationOverlay의 AUTO_HIDE_MAX_HOLD_MS보다 짧아야 대기열이 버려지기 전에 짝이 채워진다.
    private const int VOICE_TRANSLATE_BUDGET_MS = 25000;

    private const string TIMEOUT_NOTICE = "번역 응답이 늦어 중단했어요. 다시 시도해주세요.";  // 채팅·입력 번역이 공유

    private readonly CaptionMonitorService _captionMonitor = new();
    private readonly SemaphoreSlim _captionLock = new(1, 1);
    private readonly SemaphoreSlim _translateQueue = new(1, 1);
    private readonly Queue<string> _captionContext = new();
    private ManagementEventWatcher? _liveCaptionsWatcher;

    private void InitOcrHandler()
    {
        _ocr.OcrRegionsReceived += async regions =>
        {
            var captureRegion = _activeCaptureRegion;
            try
            {
                if (regions.Count == 0)
                {
                    _overlay.ShowNotice("번역할 텍스트를 찾지 못했어요.");
                    return;
                }
                var sourceLang = Dispatcher.Invoke(() => _settings.SourceLang);
                var lines = await ChatTranslator.TranslateAsync(
                    _translation.TextService, regions.Select(r => r.Text).ToList(), sourceLang, _userSettings.EffectiveUserLang);
                if (lines.Count == 0)
                {
                    _overlay.ShowNotice("번역할 내용이 없어요.");  // 모두 이미 내 언어이거나 숫자·기호뿐
                    return;
                }

                // 번역문을 각 영역의 박스(캡처 영역 기준 픽셀)와 짝지어 원문 위치 위에 그린다
                var items = lines.Select(l =>
                {
                    var r = regions[l.Index];
                    return (l.Text, Bounds: new System.Drawing.RectangleF(
                        (float)r.Left, (float)r.Top,
                        (float)(r.Right - r.Left), (float)(r.Bottom - r.Top)));
                }).ToList();
                _overlay.ShowTranslations(items, captureRegion);
            }
            catch (TranslationRateLimitException ex)
            {
                Logger.Info("OcrTranslation", $"Translation blocked until {ex.RetryAtUtc:u} — reason: {ex.Message}");
                _overlay.ShowNotice(FormatQuotaNotice(ex));
            }
            catch (TranslationTimeoutException ex)
            {
                Logger.Info("OcrTranslation", $"Translation timed out: {ex.Message}");
                _overlay.ShowNotice(TIMEOUT_NOTICE);
            }
            catch (Exception ex)
            {
                Logger.Error("OcrTranslation", ex);
                _overlay.ShowNotice("번역에 실패했어요. 잠시 후 다시 시도해주세요."); // 빈 화면 대신 안내
            }
            finally { _overlay.HideLoading(); } // 성공/안내 시엔 이미 스피너가 꺼졌고, 그 외 잔여 스피너만 정리
        };
    }

    private void InitVoiceHandler()
    {
        _captionMonitor.CaptionUpdating += delta =>
            _voiceOverlay.ShowPending(delta);

        _captionMonitor.CaptionStabilized += async text =>
        {
            // 번역 엔진 한도 초과 후 재개 시각까지: 요청도 오버레이 갱신도 하지 않음
            // (계속 보내봐야 매번 실패해 에러 로그만 쌓이고, 번역 안 된 원문만 덮어씀)
            if (_translation.IsVoiceQuotaBlocked) return;

            var sourceLang = _userSettings.SourceLang;
            var userLang = _userSettings.EffectiveUserLang;
            // 이미 내 언어면 번역할 게 없다 — 같은 문장을 두 줄로 띄우지 않고 번역 줄 하나만 쓴다.
            // 원문을 비워 자리는 먼저 잡는다. 안 그러면 앞 발화의 번역을 기다리는 사이 그 번역 자리에 들어간다.
            bool alreadyMine = sourceLang == userLang;

            // ShowOriginal 이후엔 어떤 경로로 빠져나가든 ShowTranslation을 정확히 한 번 불러야 한다.
            // 짝이 안 맞으면 오버레이가 번역을 기다리며 정체되고, 밀린 대기열이 통째로 버려진다.
            _voiceOverlay.ShowOriginal(alreadyMine ? "" : text);
            var context = BuildCaptionContext(text);

            using var budget = new CancellationTokenSource(VOICE_TRANSLATE_BUDGET_MS);
            if (!await WaitTranslateTurnAsync(budget.Token))
            {
                _voiceOverlay.ShowTranslation(text);
                return;
            }
            try
            {
                var translation = alreadyMine
                    ? text
                    : await _translation.VoiceService.TranslateToUserAsync(text, sourceLang, userLang, context, budget.Token);
                _voiceOverlay.ShowTranslation(translation);
            }
            catch (TranslationRateLimitException ex) when (ex.RetryAtUtc - DateTime.UtcNow <= TimeSpan.FromMinutes(10))
            {
                // 분당 제한처럼 곧 풀리는 단기 차단 — 안내도 차단도 없이 원문 그대로 통과(더 자연스러움). 곧 회복됨
                _voiceOverlay.ShowTranslation(text);
            }
            catch (TranslationRateLimitException ex)
            {
                // 일일 한도류는 재개 시각까지, 영구 소진(DeepL 무료 요금제의 일회성 한도)은 사실상 무기한 차단 + 1회 안내
                _translation.BlockVoiceQuotaUntil(ex.RetryAtUtc);
                _voiceOverlay.ShowTranslation(FormatQuotaNotice(ex));
                Logger.Info("CaptionTranslation", $"Voice translation blocked until {ex.RetryAtUtc:u} — reason: {ex.Message}");
            }
            catch (OperationCanceledException)
            {
                // 예산 초과 — 실시간 자막에선 한참 늦게 도착할 번역보다 원문이 낫다
                Logger.Info("CaptionTranslation", $"Voice translation exceeded {VOICE_TRANSLATE_BUDGET_MS}ms budget — showing original.");
                _voiceOverlay.ShowTranslation(text);
            }
            catch (Exception ex)
            {
                Logger.Error("CaptionTranslation", ex);
                // 번역 실패 시 원문으로 채움 — 비워두면 다음 번역이 이 발화의 원문과 짝지어짐
                _voiceOverlay.ShowTranslation(text);
            }
            finally { _translateQueue.Release(); }
        };
    }

    // 번역 순번 대기. 앞선 발화가 예산을 다 쓰도록 막혀 있으면 false를 반환해 호출부가 원문으로 짝을 맞춘다.
    // 예산은 발사 순서대로 만료되므로(앞 발화가 먼저 시작 = 먼저 만료) 원문-번역 순서는 뒤집히지 않는다.
    private async Task<bool> WaitTranslateTurnAsync(CancellationToken ct)
    {
        try
        {
            await _translateQueue.WaitAsync(ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            Logger.Info("CaptionTranslation", "Timed out waiting for translation turn — showing original.");
            return false;
        }
    }

    // 한도 초과 안내 문구 — 음성/채팅/입력 번역이 공유. 재개 시각이 사실상 없는(영구 소진) 경우 사유만, 그 외엔 재개 시각 안내
    private static string FormatQuotaNotice(TranslationRateLimitException ex) =>
        ex.RetryAtUtc - DateTime.UtcNow > TimeSpan.FromDays(30)
            ? ex.Message  // 재개 시각이 없는 영구 소진 — 사유만
            : $"{ex.Message} — {ex.RetryAtUtc.ToLocalTime():HH:mm} 이후 다시 사용할 수 있어요.";

    // 직전 발화들을 컨텍스트 문자열로 반환하고 현재 발화를 버퍼에 추가
    // 짧고 맥락 없는 게임 대화의 번역 정확도를 높이기 위한 롤링 컨텍스트
    private string? BuildCaptionContext(string text)
    {
        lock (_captionContext)
        {
            var context = _captionContext.Count > 0 ? string.Join("\n", _captionContext) : null;
            _captionContext.Enqueue(text);
            while (_captionContext.Count > CAPTION_CONTEXT_SIZE)
                _captionContext.Dequeue();
            return context;
        }
    }

    // 언어 변경/캡션 종료 시 이전 언어·세션의 발화가 컨텍스트로 섞이지 않도록 비움
    private void ClearCaptionContext()
    {
        lock (_captionContext) _captionContext.Clear();
    }

    private void StartLiveCaptionsWatcher()
    {
        StopLiveCaptionsWatcher();
        var query = new WqlEventQuery(
            "SELECT * FROM __InstanceDeletionEvent WITHIN 1 " +
            "WHERE TargetInstance ISA 'Win32_Process' " +
            "AND TargetInstance.Name = 'LiveCaptions.exe'");
        _liveCaptionsWatcher = new ManagementEventWatcher(query);
        _liveCaptionsWatcher.EventArrived += OnLiveCaptionsProcessExited;
        _liveCaptionsWatcher.Start();
    }

    internal void StopLiveCaptionsWatcher()
    {
        if (_liveCaptionsWatcher is null) return;
        _liveCaptionsWatcher.Stop();
        _liveCaptionsWatcher.Dispose();
        _liveCaptionsWatcher = null;
    }

    private async void OnLiveCaptionsProcessExited(object sender, EventArrivedEventArgs e)
    {
        if (!_userSettings.CaptionModeEnabled) return;
        if (!await _captionLock.WaitAsync(0)) return;
        try
        {
            _captionMonitor.Stop();
            WindowsApiHelper.SetLiveCaptionsLanguage(_userSettings.SourceLang);
            await WindowsApiHelper.StartLiveCaptionsAsync();
            await WindowsApiHelper.WaitForLiveCaptionsWindowAsync();
            if (!_userSettings.CaptionModeEnabled)
            {
                WindowsApiHelper.StopLiveCaptions();
                return;
            }
            WindowsApiHelper.SetLiveCaptionsVisible(false);
            _captionMonitor.Start();
        }
        catch (Exception ex) { Logger.Error("LiveCaptionsRestart", ex); }
        finally { _captionLock.Release(); }
    }

    private async Task HandleSourceLangChangedAsync(string lang, bool fromQuickOverlay = false)
    {
        // 음성 번역이 켜진 채 언어팩이 없는 언어로 바꾸면 자막이 조용히 멈춘다 — 언어는 그대로 바꾸고(채팅·입력에도 쓰인다)
        // 음성 번역만 끈 뒤 이유를 알린다. 다시 켜면 설치 안내가 나온다.
        if (_userSettings.CaptionModeEnabled && !await LanguagePackService.IsInstalledAsync(lang))
        {
            _userSettings.SourceLang = lang;
            UserSettingsService.Save(_userSettings);
            ClearCaptionContext();
            await TurnOffCaptionsForMissingPackAsync(fromQuickOverlay);
            return;
        }

        // 새 PC에서 음성 번역 ON시 첫 언어 전환이 길어져(라이브 캡션 워밍업) 라디오 버튼이 먹통처럼 보임.
        // 무거운 작업 전 busy 상태(스피너+버튼 잠금)를 켜고 렌더 패스 한 번을 양보해, 피드백이 항상 먼저 그려지게 한다.
        bool restartNeeded = Process.GetProcessesByName("LiveCaptions").Length > 0;
        if (restartNeeded)
        {
            _langOverlay.SetBusy(true);
            await Dispatcher.Yield(DispatcherPriority.Background); // SetBusy + IsChecked가 그려진 뒤 진행
        }

        _userSettings.SourceLang = lang;
        UserSettingsService.Save(_userSettings);
        ClearCaptionContext();

        if (!await _captionLock.WaitAsync(0)) { _langOverlay.SetBusy(false); return; }
        try
        {
            if (Process.GetProcessesByName("LiveCaptions").Length > 0)
            {
                _captionMonitor.Stop();
                await WindowsApiHelper.StopLiveCaptionsAsync();
                WindowsApiHelper.SetLiveCaptionsLanguage(lang);
                await WindowsApiHelper.StartLiveCaptionsAsync();
                await WindowsApiHelper.WaitForLiveCaptionsWindowAsync();
                WindowsApiHelper.SetLiveCaptionsVisible(false);
                _captionMonitor.Start();
            }
            else
            {
                WindowsApiHelper.SetLiveCaptionsLanguage(lang);
            }
        }
        catch (Exception ex) { Logger.Error("CaptionLangChange", ex); }
        finally
        {
            _langOverlay.SetBusy(false);   // 정상 상태 보장
            _captionLock.Release();
        }
    }

    private async Task TurnOffCaptionsForMissingPackAsync(bool fromQuickOverlay)
    {
        ResetCaptionToggles();
        await HandleCaptionModeChangedAsync(false);
        const string message = "이 언어의 언어팩이 없어 음성 번역을 껐어요.";
        if (fromQuickOverlay) _inputOverlay.ShowNotice(message + " 설정에서 다시 켜면 설치할 수 있어요.");
        else WpfMessageBox.Show(_settings, message + "\n음성 번역을 다시 켜면 설치 방법을 안내해드려요.", "ALCT");
    }

    // 두 창의 음성 번역 토글을 끔으로 되돌린다 (변경 이벤트는 처리하지 않음)
    private void ResetCaptionToggles()
    {
        _updatingCaption = true;
        Dispatcher.Invoke(() =>
        {
            _settings.SetCaptionMode(false);
            _langOverlay.SetCaptionMode(false);
        });
        _updatingCaption = false;
    }

    private async Task HandleCaptionModeChangedAsync(bool enabled, bool fromQuickOverlay = false)
    {
        var sourceLang = Dispatcher.Invoke(() => _settings.SourceLang);
        if (enabled && !await IsLanguagePackInstalledAsync(sourceLang))
        {
            // 음성팩 미설치 상태에서 빠른 설정 오버레이의 음성 번역 토글을 킨 경우: 게임의 몰입을 해치는 팝업창 대신 오버레이로 안내하고 토글을 되돌린다.
            // 입력 번역 오버레이 재사용
            if (fromQuickOverlay)
            {
                ResetCaptionToggles();
                _inputOverlay.ShowNotice("먼저 언어팩 설치가 필요해요. 설정에서 설치해주세요.");
                return;
            }

            bool confirmed = await Dispatcher.InvokeAsync(() =>
            {
                var window = OnboardingWindow.ForLanguagePackInstall(sourceLang);
                window.Owner = _settings.IsVisible ? _settings : null;
                return window.ShowDialog() == true;
            });

            if (!confirmed)
            {
                ResetCaptionToggles();
                return;
            }
        }

        _userSettings.CaptionModeEnabled = enabled;
        UserSettingsService.Save(_userSettings);

        // 라이브 캡션이 시작되는 몇 초 사이에 끄더라도 무시하지 않고, 시작이 끝나기를 기다렸다가 끈다.
        await _captionLock.WaitAsync();
        try
        {
            if (_userSettings.CaptionModeEnabled != enabled) return;  // 기다리는 사이 다시 바뀌었다 — 나중 요청이 처리한다
            if (enabled)
            {
                var lang = Dispatcher.Invoke(() => _settings.SourceLang);
                // 온보딩이 언어팩 설치 안내용으로 띄워둔 라이브캡션이 OS 기본 언어(한국어)로 실행 중일 수 있다.
                // 라이브캡션은 언어를 시작 시점에만 읽으므로, 실행 중이면 먼저 종료해 방금 설정한 언어로 새로 시작한다.
                // (이 종료가 빠지면 StartLiveCaptionsAsync가 no-op이 되어 첫 켜짐 시 대상 언어 인식이 안 됨)
                if (Process.GetProcessesByName("LiveCaptions").Length > 0)
                    await WindowsApiHelper.StopLiveCaptionsAsync();
                WindowsApiHelper.SetLiveCaptionsLanguage(lang);
                await WindowsApiHelper.StartLiveCaptionsAsync();
                await WindowsApiHelper.WaitForLiveCaptionsWindowAsync();
                WindowsApiHelper.SetLiveCaptionsVisible(false);
                _captionMonitor.Start();
                StartLiveCaptionsWatcher();
            }
            else
            {
                StopLiveCaptionsWatcher();
                _captionMonitor.Stop();
                WindowsApiHelper.StopLiveCaptions();
                ClearCaptionContext();
            }
        }
        catch (Exception ex) { Logger.Error("CaptionMode", ex); }
        finally { _captionLock.Release(); }
    }

    private static async Task<bool> IsLanguagePackInstalledAsync(string lang)
    {
        var installed = await LanguagePackService.IsInstalledAsync(lang);
        Logger.Info("Preflight", $"Language pack install status — lang={lang}, pack={LanguagePackService.RequiredPack(lang)}, installed={installed}");
        return installed;
    }

    private async Task InitCaptionModeAsync()
    {
        if (!await _captionLock.WaitAsync(0)) return;
        try
        {
            await Task.Delay(500); // 앱 초기화 완료 대기
            if (Process.GetProcessesByName("LiveCaptions").Length > 0)
                await WindowsApiHelper.StopLiveCaptionsAsync();
            WindowsApiHelper.SetLiveCaptionsLanguage(_userSettings.SourceLang);
            await WindowsApiHelper.StartLiveCaptionsAsync();
            await WindowsApiHelper.WaitForLiveCaptionsWindowAsync();
            WindowsApiHelper.SetLiveCaptionsVisible(false);
            _captionMonitor.Start();
            StartLiveCaptionsWatcher();
        }
        catch (Exception ex) { Logger.Error("CaptionModeInit", ex); }
        finally { _captionLock.Release(); }
    }
}
