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

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowW(string className, string windowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        // 로그 기록용 게임 화면 크기 (Core의 Initialize와 같은 창을 찾음)
        public static (int Width, int Height)? GetGameClientSize()
        {
            var hWnd = FindWindowW("UnityWndClass", "Blue Archive");
            if (hWnd == IntPtr.Zero || !GetClientRect(hWnd, out var rect)) return null;
            return (rect.Right, rect.Bottom);
        }
    }
}