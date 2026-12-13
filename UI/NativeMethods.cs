using System.Runtime.InteropServices;

namespace UI
{
    internal static class NativeMethods
    {
        // DLL 오류 및 이름 바꿔야 할 경우 생기면 수정
        const string dllPath = "AasCore.dll";
        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern int Initialize(int captureOption);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public static extern ButtonInfo FindImage(string templatePath, double threshold);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public static extern int FindMultiImage(string templatePath, double threshold, [In, Out] ButtonInfo[] results, int maxCount);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool MouseClick(int x, int y);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool KeyPressScan(ushort scan);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool IsGameForeground();

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ActivateGame();

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern void SetROI(int x, int y, int width, int height);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern void ClearROI();

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool IsROIEnabled();

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern double GetRegionChange(int x, int y, int width, int height);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl, EntryPoint = "GetGameClientSize")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool GetGameClientSizeNative(out int width, out int height);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern int GetGameDpi();

        // 0: 이미 표준 크기, 1: 1920x1080으로 바꾸는 중, 2: 1280x720으로 바꾸는 중, 3: 전체화면이라 그대로, -1: 실패
        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern int FitGameWindow();

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool GetCaptureInfo(out int width, out int height, out double meanValue, out double maxValue);

        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SaveCaptureImage(string path);

        // 1: HDR 켜짐, 0: 꺼짐, 2: HDR은 꺼져 있고 색 자동 관리 등 다른 고급 색이 켜짐, -1: 확인 불가
        [DllImport(dllPath, CallingConvention = CallingConvention.Cdecl)]
        public static extern int IsGameOnHdrDisplay();

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        // 게임 화면의 실제 픽셀 크기 (Initialize 이후). UI 프로세스의 배율 환산 없이 Core에서 읽음
        public static (int Width, int Height)? GetGameClientSize()
            => GetGameClientSizeNative(out int width, out int height) ? (width, height) : null;

        public static int GetSystemDpi() => (int)GetDpiForSystem();
    }
}