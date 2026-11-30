using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UI
{
    // 진행 상황 말풍선의 프로필 사진. 사용자가 고른 파일은 %AppData%에 복사해 보관
    public sealed class ProfileImage : INotifyPropertyChanged
    {
        private const int DecodeSize = 160; // 원(38px)을 고배율 화면에서도 선명하게 그릴 수 있는 크기

        private static readonly string StorePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoAffectionSkip", "profile_image");

        private static readonly Brush DefaultFill = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0xE0)));

        public static ProfileImage Instance { get; } = new ProfileImage();

        public event PropertyChangedEventHandler? PropertyChanged;

        // 현재 적용된 원의 채우기 (기본 단색 또는 사용자 사진)
        public Brush Fill { get; private set; } = DefaultFill;

        public bool HasCustomImage => !ReferenceEquals(Fill, DefaultFill);

        // 저장된 사진을 읽지 못한 경우의 사유 (로그 기록용)
        public string? LoadError { get; private set; }

        private ProfileImage()
        {
            if (!File.Exists(StorePath)) return;

            try
            {
                Fill = CreateFill(StorePath);
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
            }
        }

        public static Brush Default => DefaultFill;

        // 비율을 유지한 채 원을 꽉 채우고, 넘치는 부분은 가운데 기준으로 잘라냄. 이미지가 아니면 예외 발생
        public static Brush CreateFill(string path)
        {
            // 파일을 잠그지 않도록 메모리에 읽은 뒤 디코딩
            byte[] bytes = File.ReadAllBytes(path);

            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            bool landscape = frame.PixelWidth > frame.PixelHeight;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            // 큰 사진을 그대로 들고 있지 않도록 짧은 변 기준으로 줄여서 디코딩
            if (landscape) bitmap.DecodePixelHeight = DecodeSize;
            else bitmap.DecodePixelWidth = DecodeSize;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();

            return Freeze(new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill });
        }

        public void Set(string sourcePath)
        {
            var fill = CreateFill(sourcePath); // 읽을 수 없는 파일이면 복사하기 전에 실패

            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.Copy(sourcePath, StorePath, overwrite: true);
            Apply(fill);
        }

        public void Reset()
        {
            if (File.Exists(StorePath)) File.Delete(StorePath);
            Apply(DefaultFill);
        }

        private void Apply(Brush fill)
        {
            Fill = fill;
            LoadError = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Fill)));
        }

        private static T Freeze<T>(T brush) where T : Brush
        {
            brush.Freeze();
            return brush;
        }
    }
}
