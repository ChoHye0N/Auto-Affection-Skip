using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;

namespace UI
{
    public class MainScreenViewModel : INotifyPropertyChanged
    {
        private const int AfterActionMs = 1000;     // 입력 후 화면 전환을 기다리는 시간
        private const double AspectTolerance = 0.01; // 16:9로 보는 비율 오차 (1749x984 등 끌어서 만든 크기도 포함)
        private const int UnknownLogSeconds = 10;   // 화면을 인식하지 못할 때 기록하는 간격
        private const double ChatChangeLevel = 0.5; // 채팅창 이미지가 이 이상 다르면 대화가 진행 중
        private const int MaxProgressCount = 100;
        private const int MaxLogCount = 1000;

        // 설정 화면에서 조절 가능한 값 (캡처 방식)
        private AppSettings _settings = AppSettings.Load();

        private readonly Dictionary<string, string> _images;
        private GameScreen _screen = GameScreen.Unknown;
        private CancellationTokenSource? _cts;
        private int _gamePlatform = -1;

        private bool _isRunning;
        public bool IsRunning
        {
            get => _isRunning;
            set {
                _isRunning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStartEnabled));
            }
        }

        public bool IsStartEnabled => !IsRunning;
        public ObservableCollection<LogEntry> Progress { get; } = new();   // 홈 화면: 진행 상황
        public ObservableCollection<LogEntry> Logs { get; } = new();       // 로그 화면: 상세 기록

        public ICommand StartCommand { get; }
        public ICommand StopCommand { get; }

        public MainScreenViewModel()
        {
            _images = ImagePaths.GetImageDictionary();
            StartCommand = new RelayCommand(async _ => await StartMacroAsync(), _ => !IsRunning);
            StopCommand = new RelayCommand(_ => StopMacro(), _ => IsRunning);

            if (ProfileImage.Instance.LoadError is { } error)
            {
                WriteLog($"프로필 사진을 읽지 못해 기본 모양을 사용합니다: {error}", LogLevel.Warning);
            }
        }

        public AppSettings GetSettingsSnapshot() => _settings.Clone();

        public void ApplySettings(AppSettings settings) => _settings = settings;

        private string StepName => _screen switch
        {
            GameScreen.Lobby => "메인화면",
            GameScreen.MomotalkOtherTab => "모모톡",
            GameScreen.MessageList => "메시지 목록",
            GameScreen.ChatReply or GameScreen.ChatStoryButton => "대화",
            GameScreen.StoryPopup => "스토리 입장",
            GameScreen.Story => "스토리",
            GameScreen.SkipDialog => "스킵 확인",
            GameScreen.Reward => "보상",
            _ => "시스템"
        };

        // 상세 로그 (로그 화면)
        private void WriteLog(string message, LogLevel level = LogLevel.Info)
            => Append(Logs, new LogEntry(level, StepName, message), MaxLogCount);

        // 진행 상황 (홈 화면). 상세 로그에도 함께 남김
        private void ReportProgress(string message, LogLevel level = LogLevel.Info, bool isUser = false)
        {
            var entry = new LogEntry(level, StepName, message) { IsUser = isUser };
            Append(Progress, entry, MaxProgressCount, markGroupStart: true);
            Append(Logs, entry, MaxLogCount);
        }

        private static void Append(ObservableCollection<LogEntry> target, LogEntry entry, int maxCount, bool markGroupStart = false)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 직전 말풍선이 없거나 사용자의 것이면 새 묶음 시작. 같은 항목이 로그에도 들어가므로 홈 화면 목록으로만 판단
                if (markGroupStart && (target.Count == 0 || target[^1].IsUser)) entry.IsGroupStart = true;

                target.Add(entry);
                if (target.Count > maxCount) target.RemoveAt(0);
            }));
        }

        private static string AppVersion =>
            typeof(MainScreenViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? typeof(MainScreenViewModel).Assembly.GetName().Version?.ToString() ?? "알 수 없음";

        private static readonly string DiagnosticImagePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoAffectionSkip", "diagnostic_capture.png");

        // 화면을 인식하지 못할 때 원인을 가리기 위한 정보: 캡처 상태, 템플릿별 점수, 캡처 이미지
        private void WriteDiagnostics()
        {
            if (NativeMethods.GetCaptureInfo(out int width, out int height, out double meanValue, out double maxValue))
            {
                WriteLog($"진단: 캡처 {width}x{height}, 평균 밝기 {meanValue:F1}, 최대 밝기 {maxValue:F0}");
                if (maxValue < 8)
                {
                    ReportProgress("게임 화면이 검은색으로 캡처됩니다. 설정에서 화면 캡처 방식을 바꿔 보세요", LogLevel.Error);
                }
            }
            else
            {
                ReportProgress("게임 화면을 캡처하지 못했습니다", LogLevel.Error);
            }

            WriteLog("진단: 점수(현재/기준) " +
                string.Join(", ", ScreenDetector.All.Select(spec => $"{spec.Name} {Find(spec).score:F3}/{spec.Threshold:F2}")));

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticImagePath)!);
                WriteLog(NativeMethods.SaveCaptureImage(DiagnosticImagePath)
                    ? $"진단: 캡처 이미지 저장 {DiagnosticImagePath}"
                    : "진단: 캡처 이미지를 저장하지 못함", LogLevel.Warning);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WriteLog($"진단: 캡처 이미지 폴더를 만들지 못함 ({ex.Message})", LogLevel.Warning);
            }
        }

        // 게임 창을 1280x720으로 맞추고 16:9인지 확인. 16:9가 아니면 인식할 수 없으므로 시작하지 않음
        private async Task PrepareGameWindowAsync(CancellationToken token)
        {
            var before = NativeMethods.GetGameClientSize();
            string old = before is { } b ? $"{b.Width}x{b.Height}" : "확인 불가";

            if (_settings.FitWindow)
            {
                switch (NativeMethods.FitGameWindow())
                {
                    case 1:
                        var target = (Width: 1280, Height: 720);
                        var size = before;
                        for (int i = 0; i < 20 && size != target; i++)
                        {
                            await Task.Delay(100, token);
                            size = NativeMethods.GetGameClientSize();
                        }
                        if (size == target)
                        {
                            WriteLog($"게임 창 크기 변경: {old} → 1280x720");
                            await Task.Delay(AfterActionMs, token);   // 게임이 화면을 다시 배치할 때까지
                        }
                        else
                        {
                            string after = size is { } s ? $"{s.Width}x{s.Height}" : "확인 불가";
                            WriteLog($"게임 창 크기를 1280x720으로 바꾸지 못함 (변경 전 {old}, 현재 {after})", LogLevel.Warning);
                        }
                        break;
                    case 2:
                        WriteLog("전체화면이라 게임 창 크기를 바꾸지 않음");
                        break;
                    case -1:
                        ReportProgress("게임 창 크기를 바꾸지 못했습니다. 게임이 관리자 권한으로 실행 중이면 이 프로그램도 관리자 권한으로 실행해 주세요", LogLevel.Warning);
                        break;
                }
            }

            if (NativeMethods.GetGameClientSize() is not { } current) return;
            if (Math.Abs((double)current.Width / current.Height - 16.0 / 9.0) > AspectTolerance)
            {
                throw new InvalidOperationException(
                    $"게임 화면이 16:9가 아닙니다 ({current.Width}x{current.Height}). 게임 설정에서 16:9 해상도의 창 모드를 선택해 주세요");
            }
            if (!_settings.FitWindow && current is not (1280, 720) and not (1920, 1080))
            {
                WriteLog($"게임 창이 {current.Width}x{current.Height}입니다. 1280x720이나 1920x1080에서 가장 잘 인식됩니다", LogLevel.Warning);
            }
        }

        // 템플릿에 정해진 영역 안에서만 검색
        private ButtonInfo Find(TemplateSpec spec)
        {
            NativeMethods.SetROI(spec.X, spec.Y, spec.Width, spec.Height);
            try
            {
                return NativeMethods.FindImage(_images[spec.Name], spec.Threshold);
            }
            finally
            {
                NativeMethods.ClearROI();
            }
        }

        // 1920x1080 기준 좌표를 실제 게임 창 좌표로 변환
        private static ButtonInfo ToClient(int x, int y)
        {
            var (width, height) = NativeMethods.GetGameClientSize() ?? (1920, 1080);
            return new ButtonInfo { x = x * width / 1920, y = y * height / 1080, found = true, score = 1.0 };
        }

        private List<ButtonInfo> FindUnreadBoxes()
        {
            var spec = ScreenDetector.UnreadBox;
            var buffer = new ButtonInfo[8];

            NativeMethods.SetROI(spec.X, spec.Y, spec.Width, spec.Height);
            try
            {
                int count = NativeMethods.FindMultiImage(_images[spec.Name], spec.Threshold, buffer, buffer.Length);
                return buffer.Take(count).OrderBy(m => m.y).ToList();
            }
            finally
            {
                NativeMethods.ClearROI();
            }
        }

        private void Click(ButtonInfo target)
        {
            WriteLog($"마우스 클릭: ({target.x}, {target.y})");
            if (!NativeMethods.MouseClick(target.x, target.y))
            {
                WriteLog("게임 창이 맨 앞이 아니거나 가려져 있어 클릭을 보내지 않음", LogLevel.Warning);
            }
        }

        private void PressKey(ushort scan)
        {
            string key = scan switch
            {
                0x01 => "ESC",
                0x02 => "1",
                0x39 => "Space",
                _ => $"0x{scan:X2}"
            };
            WriteLog($"키 입력: {key}");
            if (!NativeMethods.KeyPressScan(scan))
            {
                WriteLog("게임 창이 맨 앞이 아니어서 키 입력을 보내지 않음", LogLevel.Warning);
            }
        }

        public async Task StartMacroAsync()
        {
            if (IsRunning) return;

            IsRunning = true;
            _cts = new CancellationTokenSource();
            _screen = GameScreen.Unknown;
            var elapsed = Stopwatch.StartNew();

            ReportProgress("매크로 시작", isUser: true);

            try
            {
                // '시작'을 누른 지금만 게임을 앞으로 가져올 수 있음 (UI 스레드에서 호출)
                // Core를 처음 부르는 곳이라 DLL을 불러오지 못하면 여기서 예외가 나므로 try 안에서 호출
                if (NativeMethods.Initialize(_settings.CaptureOption) != -1) NativeMethods.ActivateGame();

                // Task.Run 내부를 비동기(async)로 변경하여 Task.Delay 사용 가능하게 함
                await Task.Run(async () => await RunMacroLoopAsync(_cts.Token), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                ReportProgress("매크로 중지", isUser: true);
            }
            catch (DllNotFoundException ex)
            {
                ReportProgress("AasCore.dll이나 OpenCV DLL을 불러오지 못했습니다. 압축을 푼 파일을 모두 같은 폴더에 두었는지 확인해 주세요", LogLevel.Error);
                WriteLog(ex.ToString(), LogLevel.Error);
            }
            catch (Exception ex)
            {
                ReportProgress($"실행 중 오류: {ex.Message}", LogLevel.Error);
                WriteLog(ex.ToString(), LogLevel.Error);
            }
            finally
            {
                WriteLog($"실행 시간: {elapsed.Elapsed:hh\\:mm\\:ss}");
                Cleanup();
            }
        }

        private void StopMacro()
        {
            if (_cts != null)
            {
                WriteLog("사용자 중지 요청");
                _cts.Cancel();
            }
        }

        private void Cleanup()
        {
            _screen = GameScreen.Unknown;
            WriteLog("매크로 상태 초기화 완료");

            _cts?.Dispose();
            _cts = null;

            // IsRunning은 가장 마지막에 변경
            Application.Current.Dispatcher.Invoke(() => IsRunning = false);
            // UI의 활성화 상태를 즉시 갱신
            CommandManager.InvalidateRequerySuggested();
        }

        // void 대신 async Task를 사용하여 내부에서 await Task.Delay 사용
        private async Task RunMacroLoopAsync(CancellationToken token)
        {
            _gamePlatform = NativeMethods.Initialize(_settings.CaptureOption);
            if (_gamePlatform == -1)
            {
                throw new InvalidOperationException("게임 창을 찾을 수 없음");
            }

            ReportProgress("게임 창 확인");
            await PrepareGameWindowAsync(token);
            string capture = _settings.CaptureOption == 0 ? "BitBlt" : "PrintWindow";
            string resolution = NativeMethods.GetGameClientSize() is { } size ? $"{size.Width}x{size.Height}" : "확인 불가";
            WriteLog($"게임 해상도: {resolution}, 캡처 방식: {capture}, 배율: 게임 모니터 {NativeMethods.GetGameDpi() * 100 / 96}% / 시스템 {NativeMethods.GetSystemDpi() * 100 / 96}%");
            WriteLog($"버전: {AppVersion}, OS: {Environment.OSVersion.VersionString}");
            switch (NativeMethods.IsGameOnHdrDisplay())
            {
                case 1:
                    WriteLog("HDR: 켜짐", LogLevel.Warning);
                    ReportProgress("게임 모니터의 HDR이 켜져 있어 화면을 인식하지 못할 수 있습니다. 문제가 있으면 Windows 디스플레이 설정에서 HDR을 꺼주세요", LogLevel.Warning);
                    break;
                case 0:
                    WriteLog("HDR: 꺼짐");
                    break;
                case 2:
                    // 색 자동 관리 등은 HDR이 아니라 캡처 색이 거의 같으므로 안내하지 않음
                    WriteLog("HDR: 꺼짐 (색 자동 관리 등 고급 색 켜짐)");
                    break;
                default:
                    WriteLog("HDR: 확인 불가");
                    break;
            }

            var missing = _images.Where(p => !File.Exists(p.Value)).Select(p => p.Key).ToList();
            if (missing.Count > 0)
            {
                WriteLog($"템플릿 이미지 없음: {string.Join(", ", missing)}", LogLevel.Error);
            }

            int tickMs = Math.Clamp(_settings.TickMs, AppSettings.MinTickMs, AppSettings.MaxTickMs);
            int chatCheckMs = Math.Clamp(_settings.ChatCheckMs, AppSettings.MinChatCheckMs, AppSettings.MaxChatCheckMs);
            WriteLog($"화면 확인 간격: {tickMs}ms, 대화 종료 확인 간격: {chatCheckMs}ms");
            var logic = new MacroLogic(TimeSpan.FromMilliseconds(chatCheckMs));
            var clock = Stopwatch.StartNew();
            var lastUnknownLog = TimeSpan.Zero;
            IReadOnlyList<ButtonInfo> noMessages = Array.Empty<ButtonInfo>();
            bool paused = false;
            bool recognized = false;   // 시작 후 한 번이라도 화면을 인식했는지
            bool hinted = false;

            while (true)
            {
                // 즉시 취소 확인
                token.ThrowIfCancellationRequested();
                await Task.Delay(tickMs, token);

                // 게임이 맨 앞이 아니면 아무것도 하지 않고 대기. 기다린 시간은 제한 시간에 포함하지 않음
                if (!NativeMethods.IsGameForeground())
                {
                    if (NativeMethods.GetGameClientSize() == null)
                    {
                        throw new InvalidOperationException("게임 창이 닫힘");
                    }
                    if (!paused)
                    {
                        paused = true;
                        clock.Stop();
                        ReportProgress("게임 창이 맨 앞이 아니라서 대기 중. 게임 창을 눌러주세요", LogLevel.Warning);
                    }
                    continue;
                }
                if (paused)
                {
                    paused = false;
                    clock.Start();
                    ReportProgress("게임 창 확인, 이어서 진행");
                    await Task.Delay(AfterActionMs, token);
                    continue;
                }

                // 1. 지금 화면 확인
                var detection = ScreenDetector.Detect(Find, ToClient);
                recognized |= detection.Screen != GameScreen.Unknown;
                if (!recognized && !hinted && clock.Elapsed > TimeSpan.FromSeconds(UnknownLogSeconds))
                {
                    hinted = true;
                    ReportProgress("화면을 인식하지 못함. 메인화면의 메뉴가 숨겨져 있다면 게임 화면을 한 번 눌러주세요", LogLevel.Warning);
                    WriteDiagnostics();
                }

                var unread = detection.Screen == GameScreen.MessageList ? FindUnreadBoxes() : noMessages;

                if (detection.Screen != _screen)
                {
                    _screen = detection.Screen;
                    lastUnknownLog = clock.Elapsed;
                    WriteLog(_screen == GameScreen.Unknown
                        ? "화면 인식 대기 (로딩 또는 전환 중)"
                        : $"화면 인식: {StepName} ({detection.Template} {detection.Match.score:F3})");
                    if (_screen == GameScreen.MessageList)
                    {
                        WriteLog($"안 읽은 메시지 {unread.Count}개: " +
                            string.Join(", ", unread.Select(m => $"({m.x},{m.y}) {m.score:F3}")));
                    }
                }
                else if (_screen == GameScreen.Unknown && clock.Elapsed - lastUnknownLog > TimeSpan.FromSeconds(UnknownLogSeconds))
                {
                    lastUnknownLog = clock.Elapsed;
                    WriteLog("계속 화면을 인식하지 못하는 중", LogLevel.Warning);
                }

                // 2. 행동 하나 결정 후 실행
                var action = logic.Next(detection.Screen, detection.Match, unread, clock.Elapsed,
                    () => NativeMethods.GetRegionChange(ScreenDetector.ChatX, ScreenDetector.ChatY, ScreenDetector.ChatWidth, ScreenDetector.ChatHeight) > ChatChangeLevel);
                token.ThrowIfCancellationRequested();

                if (action.Warning != null) ReportProgress(action.Warning, LogLevel.Warning);
                if (action.Progress != null) ReportProgress(action.Progress);

                switch (action.Kind)
                {
                    case ActionKind.Click:
                        Click(action.Target);
                        break;
                    case ActionKind.Key:
                        PressKey(action.Key);
                        break;
                    case ActionKind.Finish:
                        if (action.Key != 0) PressKey(action.Key);
                        return;
                    case ActionKind.Fail:
                        if (detection.Screen == GameScreen.Unknown) WriteDiagnostics();
                        ReportProgress("진행할 수 없어 매크로 중단", LogLevel.Error);
                        return;
                    default:
                        continue;
                }

                await Task.Delay(AfterActionMs, token);
            }
        }

        // UI 데이터 바인딩 시 값 변경을 알리기 위한 이벤트
        public event PropertyChangedEventHandler? PropertyChanged;

        // 프로퍼티 값이 변경될 때 UI에 갱신을 요청하는 메서드
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
