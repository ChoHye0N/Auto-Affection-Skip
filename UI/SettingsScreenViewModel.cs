using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace UI
{
    public class SettingsScreenViewModel : INotifyPropertyChanged
    {
        public event EventHandler<AppSettings>? Saved;
        public event EventHandler? Cancelled;

        private int _selectedCaptureOption;
        public int SelectedCaptureOption
        {
            get => _selectedCaptureOption;
            set { _selectedCaptureOption = value; OnPropertyChanged(); }
        }

        private bool _fitWindow;
        public bool FitWindow
        {
            get => _fitWindow;
            set { _fitWindow = value; OnPropertyChanged(); }
        }

        private int _tickMs;
        public int TickMs
        {
            get => _tickMs;
            set { _tickMs = value; OnPropertyChanged(); }
        }

        private int _chatCheckMs;
        public int ChatCheckMs
        {
            get => _chatCheckMs;
            set { _chatCheckMs = value; OnPropertyChanged(); }
        }

        // 프로필 사진은 저장을 눌러야 적용되므로, 그 전까지는 미리보기와 선택 내용만 보관
        private string? _pendingImagePath;
        private bool _pendingImageReset;

        private Brush _profilePreview = ProfileImage.Instance.Fill;
        public Brush ProfilePreview
        {
            get => _profilePreview;
            private set { _profilePreview = value; OnPropertyChanged(); }
        }

        public ICommand SelectImageCommand { get; }
        public ICommand ResetImageCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand ResetDefaultsCommand { get; }

        public SettingsScreenViewModel(AppSettings current)
        {
            _selectedCaptureOption = current.CaptureOption;
            _tickMs = Math.Clamp(current.TickMs, AppSettings.MinTickMs, AppSettings.MaxTickMs);
            _chatCheckMs = Math.Clamp(current.ChatCheckMs, AppSettings.MinChatCheckMs, AppSettings.MaxChatCheckMs);
            _fitWindow = current.FitWindow;

            SelectImageCommand = new RelayCommand(_ => SelectImage());
            ResetImageCommand = new RelayCommand(_ => ResetImage());
            SaveCommand = new RelayCommand(_ => Save());
            CancelCommand = new RelayCommand(_ => Cancelled?.Invoke(this, EventArgs.Empty));
            ResetDefaultsCommand = new RelayCommand(_ => ResetDefaults());
        }

        private void SelectImage()
        {
            var dialog = new OpenFileDialog
            {
                Title = "프로필 사진 선택",
                Filter = "이미지 파일|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                ProfilePreview = ProfileImage.CreateFill(dialog.FileName);
                _pendingImagePath = dialog.FileName;
                _pendingImageReset = false;
            }
            catch (Exception ex)
            {
                ShowWarning($"이미지를 읽을 수 없습니다.\n{ex.Message}");
            }
        }

        private void ResetImage()
        {
            ProfilePreview = ProfileImage.Default;
            _pendingImagePath = null;
            _pendingImageReset = true;
        }

        // 선택값만 기본값으로 되돌림 (저장 버튼을 눌러야 반영됨)
        private void ResetDefaults()
        {
            var defaults = new AppSettings();
            SelectedCaptureOption = defaults.CaptureOption;
            TickMs = defaults.TickMs;
            ChatCheckMs = defaults.ChatCheckMs;
            FitWindow = defaults.FitWindow;
            ResetImage();
        }

        private static void ShowWarning(string message, string caption = "프로필 사진")
            => MessageBox.Show(message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);

        private void Save()
        {
            try
            {
                if (_pendingImagePath != null) ProfileImage.Instance.Set(_pendingImagePath);
                else if (_pendingImageReset) ProfileImage.Instance.Reset();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                ShowWarning($"프로필 사진을 저장하지 못했습니다.\n{ex.Message}");
                return;
            }

            var settings = new AppSettings { CaptureOption = SelectedCaptureOption, TickMs = TickMs, ChatCheckMs = ChatCheckMs, FitWindow = FitWindow };

            // 파일에 쓰지 못해도(읽기 전용, 다른 프로그램이 사용 중 등) 고른 값은 이번 실행에 적용
            try
            {
                settings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowWarning($"설정 파일을 저장하지 못해 이번 실행에만 적용됩니다.\n{ex.Message}", "설정");
            }
            Saved?.Invoke(this, settings);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
