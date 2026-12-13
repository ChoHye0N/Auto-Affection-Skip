namespace UI
{
    public enum ActionKind
    {
        Wait,
        Click,
        Key,
        Finish,     // 정상 종료 (Key가 있으면 누르고 종료)
        Fail        // 진행할 수 없어 중단
    }

    public readonly record struct MacroAction(
        ActionKind Kind,
        string? Progress = null,        // 홈 화면에 표시할 내용
        ushort Key = 0,
        ButtonInfo Target = default,
        string? Warning = null);

    // 인식한 화면을 보고 다음 행동 하나를 결정. 입력/캡처를 하지 않아 게임 없이 시험할 수 있음.
    // 매크로를 시작할 때마다 새로 만들므로 이전 실행의 좌표가 남지 않음
    public sealed class MacroLogic
    {
        public const ushort KeyEsc = 0x01;
        public const ushort KeyOne = 0x02;
        public const ushort KeySpace = 0x39;

        private const int StableTicks = 2;          // 전환 중인 화면에 반응하지 않도록 연속으로 확인
        private const int EmptyTicks = 3;           // 안 읽은 메시지가 없다고 판단하기까지의 확인 횟수
        // 렉이나 통신 지연으로 입력이 반영되지 않을 수 있어, 화면이 그대로일 때만 같은 행동을 다시 함
        private const int MaxRepeat = 5;
        private readonly TimeSpan _compareInterval;   // 채팅창을 비교하는 간격
        private static readonly TimeSpan ChatTimeout = TimeSpan.FromSeconds(180);    // 대화창이 계속 바뀌어도 이 시간이 지나면 다음 대화로
        private static readonly TimeSpan UnknownTimeout = TimeSpan.FromSeconds(90);
        // ESC를 누른 뒤 모모톡이 닫히는 동안 다시 누르면 닫힌 뒤의 메인화면에 들어가 게임 종료 창이 뜨므로 충분히 기다린 뒤 다시 누름
        private static readonly TimeSpan CloseRetryInterval = TimeSpan.FromSeconds(3);
        private const int SameRowPixels = 10;       // 같은 대화의 안 읽음 표시로 보는 세로 위치 차이

        private GameScreen _screen = GameScreen.Unknown;
        private int _stable;
        private TimeSpan? _unknownSince;

        private GameScreen _actedScreen = GameScreen.Unknown;
        private int _repeat;

        // 한 번 검색한 안 읽은 메시지를 모모톡을 닫지 않고 위에서부터 차례로 처리
        private readonly Queue<ButtonInfo> _messages = new();
        private bool _scanned;                      // 검색한 목록을 처리하는 중
        private bool _progressed;                   // 이번 목록에서 답장/입력/스토리 등 진행이 있었는지
        private int _closing;                       // 목록을 다 처리해 모모톡을 닫으려고 ESC를 누른 횟수
        private TimeSpan _closedAt;                 // 마지막으로 모모톡을 닫으려고 ESC를 누른 시각
        private int _emptyCount;

        private bool _awaitingChat;                 // 대화를 연 뒤 답장/스토리를 기다리는 중
        private TimeSpan? _comparedAt;              // 비교 기준이 되는 채팅창 이미지를 저장한 시각
        private TimeSpan _chatSince;                // 대화를 연 시각
        private ButtonInfo? _openedRow;             // 방금 누른 대화. 대화창이 바뀌지 않으면 클릭이 반영되지 않은 것
        private ButtonInfo? _currentRow;            // 진행 중인 대화. 끝난 뒤 안 읽음 표시가 사라졌으면 읽은 것
        private int _rowTries;

        public MacroLogic(TimeSpan? compareInterval = null)
        {
            _compareInterval = compareInterval ?? TimeSpan.FromSeconds(3);
        }

        public MacroAction Next(GameScreen screen, ButtonInfo target, IReadOnlyList<ButtonInfo> unread, TimeSpan now,
            Func<bool>? chatChanged = null)
        {
            if (screen != _screen)
            {
                _screen = screen;
                _stable = 0;
                _emptyCount = 0;
            }
            _stable++;

            if (screen == GameScreen.Unknown)
            {
                _unknownSince ??= now;
                return now - _unknownSince > UnknownTimeout
                    ? new(ActionKind.Fail, Warning: $"{UnknownTimeout.TotalSeconds:F0}초 동안 화면을 인식하지 못함")
                    : new(ActionKind.Wait);
            }
            _unknownSince = null;

            if (screen is GameScreen.ChatReply or GameScreen.ChatStoryButton or GameScreen.StoryPopup)
            {
                _progressed = true;
            }

            if (_stable < StableTicks) return new(ActionKind.Wait);
            if (screen != _actedScreen) _repeat = 0;

            switch (screen)
            {
                case GameScreen.SkipDialog:
                    Touch();   // 스토리 직후 잠깐 보이는 목록에서 클릭하지 않도록
                    return Act(new(ActionKind.Key, "스토리 스킵 확인", KeySpace));

                case GameScreen.Reward:
                    Touch();
                    return Act(new(ActionKind.Key, "보상 획득", KeySpace));

                case GameScreen.Story:
                    Touch();
                    return Act(new(ActionKind.Key, "스토리 스킵 시작", KeyEsc));

                case GameScreen.StoryPopup:
                    Touch();
                    return Act(new(ActionKind.Key, "인연 스토리 입장", KeySpace));

                case GameScreen.ChatStoryButton:
                    Touch();
                    return Act(new(ActionKind.Key, "인연 스토리로 이동", KeySpace));

                case GameScreen.ChatReply:
                    Touch();
                    return Act(new(ActionKind.Key, "답장 선택", KeyOne));

                case GameScreen.MomotalkOtherTab:
                    return Act(new(ActionKind.Click, "메시지 탭 열기", Target: target));

                case GameScreen.Lobby:
                    // 메인화면에서 모모톡을 새로 열면 다시 검색
                    _messages.Clear();
                    _scanned = false;
                    _closing = 0;
                    _awaitingChat = false;
                    _currentRow = null;
                    return Act(new(ActionKind.Click, "모모톡 입장", Target: target));

                default:
                    return OnMessageList(unread, now, chatChanged);
            }
        }

        private MacroAction OnMessageList(IReadOnlyList<ButtonInfo> unread, TimeSpan now, Func<bool>? chatChanged)
        {
            _repeat = 0;
            _actedScreen = GameScreen.MessageList;

            if (_closing > 0) return now - _closedAt < CloseRetryInterval ? new(ActionKind.Wait) : Close(now);

            string? warning = null;
            if (_awaitingChat)
            {
                // 이전 채팅창 이미지와 지금 이미지가 같으면 더 진행할 대화가 없는 것
                if (_comparedAt is { } at && now - at < _compareInterval) return new(ActionKind.Wait);

                bool first = _comparedAt == null;
                bool confirming = _openedRow != null;            // 대화를 누른 직후의 비교 (클릭 반영 확인)
                bool changed = chatChanged?.Invoke() ?? false;   // 호출할 때마다 지금 이미지를 다음 비교 기준으로 저장
                _comparedAt = now;

                // 대화를 누른 뒤 대화창이 전혀 바뀌지 않았으면 클릭이 반영되지 않은 것. 같은 대화를 다시 누름
                if (_openedRow is { } row && !changed)
                {
                    if (++_rowTries < MaxRepeat)
                    {
                        _stable = 0;
                        return new(ActionKind.Click, "대화가 열리지 않아 다시 클릭", Target: row);
                    }
                    _openedRow = null;
                    _currentRow = null;
                    _awaitingChat = false;
                    warning = $"대화를 {MaxRepeat}번 눌렀지만 열리지 않아 다음 대화로";
                }
                else
                {
                    _openedRow = null;
                    // 대화를 연 직후의 변화는 대화창이 열린 것일 뿐이라 진행으로 보지 않음
                    // (진행으로 보면 열어도 읽히지 않는 대화가 있을 때 닫고 다시 열기를 끝없이 반복함)
                    if (changed && !first && !confirming) _progressed = true;

                    bool timedOut = now - _chatSince > ChatTimeout;
                    if ((first || changed) && !timedOut) return new(ActionKind.Wait);

                    _awaitingChat = false;
                    if (timedOut) warning = $"대화가 {ChatTimeout.TotalSeconds:F0}초 넘게 끝나지 않아 다음 대화로";

                    // 메시지가 비교 간격보다 빨리 모두 도착한 짧은 대화도, 끝난 뒤 안 읽음 표시가 사라졌으면 읽은 것
                    if (_currentRow is { } current && !unread.Any(m => Math.Abs(m.y - current.y) <= SameRowPixels))
                    {
                        _progressed = true;
                    }
                    _currentRow = null;
                }
            }

            string? progress = null;
            if (!_scanned)
            {
                if (unread.Count == 0)
                {
                    return ++_emptyCount < EmptyTicks
                        ? new(ActionKind.Wait, Warning: warning)
                        : new(ActionKind.Finish, "읽을 메시지 없음, 모모톡 종료 후 매크로 종료", KeyEsc, Warning: warning);
                }

                foreach (var message in unread.OrderBy(m => m.y)) _messages.Enqueue(message);
                _scanned = true;
                _progressed = false;
                progress = $"안 읽은 메시지 {unread.Count}개 발견";
            }

            if (_messages.Count > 0)
            {
                _stable = 0;
                Touch();
                var target = _messages.Dequeue();

                // 누르기 전 대화창을 비교 기준으로 저장해 두고, 다음 비교에서 바뀌었는지로 클릭 반영 여부를 확인
                chatChanged?.Invoke();
                _comparedAt = now;
                _chatSince = now;
                _openedRow = target;
                _currentRow = target;
                _rowTries = 0;

                return new(ActionKind.Click, progress == null ? "대화 열기" : $"{progress}, 대화 열기", Target: target, Warning: warning);
            }

            // 한 바퀴 동안 아무 진행이 없었다면 다시 열어도 같으므로 종료
            if (!_progressed)
            {
                return new(ActionKind.Finish, "남은 대화를 진행할 수 없어 모모톡 종료 후 매크로 종료", KeyEsc, Warning: warning);
            }

            return Close(now);
        }

        private MacroAction Close(TimeSpan now)
        {
            _stable = 0;
            _closedAt = now;

            return ++_closing > MaxRepeat
                ? new(ActionKind.Fail, Warning: $"모모톡 닫기를 {MaxRepeat}번 시도했지만 화면이 바뀌지 않음")
                : new(ActionKind.Key, "목록을 모두 확인해 모모톡 닫기", KeyEsc);
        }

        private void Touch()
        {
            _awaitingChat = true;
            _comparedAt = null;
            _openedRow = null;   // 대화 화면이 보였으면 클릭은 반영된 것
        }

        private MacroAction Act(MacroAction action)
        {
            _actedScreen = _screen;
            _stable = 0;   // 행동 후에는 화면을 다시 연속으로 확인

            return ++_repeat > MaxRepeat
                ? new(ActionKind.Fail, Warning: $"'{action.Progress}'를 {MaxRepeat}번 시도했지만 화면이 바뀌지 않음")
                : action;
        }
    }
}
