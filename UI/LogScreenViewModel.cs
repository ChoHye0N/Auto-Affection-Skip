using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace UI
{
    // 상세 로그 화면. 로그 목록은 MainScreenViewModel이 보관하고 여기서는 보여주기만 함
    public class LogScreenViewModel
    {
        public ObservableCollection<LogEntry> Logs { get; }
        public ICommand CopyCommand { get; }
        public ICommand ClearCommand { get; }

        public LogScreenViewModel(ObservableCollection<LogEntry> logs)
        {
            Logs = logs;
            CopyCommand = new RelayCommand(_ => Copy(), _ => Logs.Count > 0);
            ClearCommand = new RelayCommand(_ => Logs.Clear(), _ => Logs.Count > 0);
        }

        private void Copy()
        {
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, Logs));
            }
            catch (ExternalException)
            {
                MessageBox.Show("클립보드를 사용할 수 없습니다. 잠시 후 다시 시도해주세요.", "복사 실패", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
