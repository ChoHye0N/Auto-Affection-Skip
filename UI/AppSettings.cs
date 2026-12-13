using System.IO;
using System.Text.Json;

namespace UI
{
    // 사용자가 설정 창에서 조절 가능한 매크로 옵션
    public class AppSettings
    {
        public const int DefaultTickMs = 500;
        public const int DefaultChatCheckMs = 3000;
        public const int MinTickMs = 100, MaxTickMs = 2000;
        public const int MinChatCheckMs = 500, MaxChatCheckMs = 6000;

        public int CaptureOption { get; set; } = 0; // 0: BitBlt, 1: PrintWindow
        public bool FitWindow { get; set; } = true;  // 시작할 때 게임 창을 1920x1080(안 들어가면 1280x720)으로 맞춤
        public int TickMs { get; set; } = DefaultTickMs;             // 화면을 확인하는 간격. 화면 인식부터 입력까지의 시간에 영향
        public int ChatCheckMs { get; set; } = DefaultChatCheckMs;   // 대화창이 멈췄는지 확인하는 간격. 대화가 끝난 뒤 다음 대화로 넘어가는 시간에 영향

        private static readonly string SettingsDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoAffectionSkip");
        private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded != null) return loaded;
                }
            }
            catch (Exception) { /* 파일이 손상된 경우 기본값 사용 */ }

            return new AppSettings();
        }

        public void Save()
        {
            Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }

        public AppSettings Clone() => (AppSettings)MemberwiseClone();
    }
}
