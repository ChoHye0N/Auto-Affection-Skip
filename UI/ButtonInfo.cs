using System.Runtime.InteropServices;

namespace UI
{
    public struct ButtonInfo
    {
        public int x, y;               // 이미지의 좌표
        [MarshalAs(UnmanagedType.I1)]
        public bool found;             // 이미지 찾음 여부
        public double score;           // 이미지 정확도
    }
}
