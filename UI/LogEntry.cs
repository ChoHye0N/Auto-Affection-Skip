namespace UI
{
    public enum LogLevel
    {
        Info,
        Warning,
        Error
    }

    // ListBox 자동 스크롤이 항목을 구분할 수 있도록 값 비교(record)가 아닌 클래스를 사용
    public sealed class LogEntry
    {
        public DateTime Time { get; } = DateTime.Now;
        public LogLevel Level { get; }
        public string Step { get; }
        public string Message { get; }

        public bool IsUser { get; init; }        // 사용자의 시작/중지 (홈 화면에서 오른쪽 말풍선)
        public bool IsGroupStart { get; set; }   // 연속된 말풍선의 첫 번째 (프로필 표시)

        public string TimeText => Time.ToString("HH:mm:ss");
        public string DetailTimeText => Time.ToString("HH:mm:ss.fff");
        public string LevelText => Level switch
        {
            LogLevel.Warning => "경고",
            LogLevel.Error => "오류",
            _ => "정보"
        };

        public LogEntry(LogLevel level, string step, string message)
        {
            Level = level;
            Step = step;
            Message = message;
        }

        public override string ToString() => $"{DetailTimeText} [{LevelText}] [{Step}] {Message}";
    }
}
