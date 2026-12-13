#pragma once

#include <windows.h>

// 게임 창을 템플릿을 만든 크기(1920x1080)로 맞춘 결과
enum class WindowFitResult {
    Failed = -1,        // 창이 없거나 최소화됨, 크기를 바꾸지 못함 (게임이 관리자 권한 등)
    AlreadyFit = 0,     // 이미 1920x1080 또는 1280x720
    Resizing1080 = 1,   // 1920x1080으로 바꾸도록 요청함
    Resizing720 = 2,    // 모니터 작업 영역에 1920x1080이 들어가지 않아 1280x720으로 바꾸도록 요청함
    Fullscreen = 3      // 화면 전체를 덮는 창이라 바꾸지 않음
};

// 창 테두리를 끌어 만든 크기에서는 게임이 UI를 다르게 그려 인식 점수가 떨어지므로 표준 크기로 바꿈.
// 호출하는 스레드는 Per-Monitor DPI 인식이어야 함 (창 좌표가 실제 픽셀이어야 테두리 계산이 맞음)
inline WindowFitResult FitWindowToStandardSize(HWND hwnd) {
    if (!hwnd || !IsWindow(hwnd) || IsIconic(hwnd)) return WindowFitResult::Failed;

    MONITORINFO monitor{};
    monitor.cbSize = sizeof(monitor);
    if (!GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), &monitor)) return WindowFitResult::Failed;

    RECT client{};
    if (!GetClientRect(hwnd, &client)) return WindowFitResult::Failed;
    int width = client.right - client.left;
    int height = client.bottom - client.top;

    if (width == monitor.rcMonitor.right - monitor.rcMonitor.left &&
        height == monitor.rcMonitor.bottom - monitor.rcMonitor.top) return WindowFitResult::Fullscreen;
    if ((width == 1920 && height == 1080) || (width == 1280 && height == 720)) return WindowFitResult::AlreadyFit;

    // 최대화된 창은 제목 표시줄 때문에 16:9가 아니므로 원래 크기로 되돌린 뒤 맞춤
    if (IsZoomed(hwnd)) {
        ShowWindow(hwnd, SW_RESTORE);
        Sleep(300);
        if (!GetClientRect(hwnd, &client)) return WindowFitResult::Failed;
        width = client.right - client.left;
        height = client.bottom - client.top;
    }

    // 창 테두리 두께는 측정한 값을 쓰므로 화면 배율과 관계없이 맞음
    RECT outer{};
    if (!GetWindowRect(hwnd, &outer)) return WindowFitResult::Failed;
    const int frameWidth = (outer.right - outer.left) - width;
    const int frameHeight = (outer.bottom - outer.top) - height;
    const RECT& work = monitor.rcWork;

    const bool large = 1920 + frameWidth <= work.right - work.left && 1080 + frameHeight <= work.bottom - work.top;
    const int newWidth = (large ? 1920 : 1280) + frameWidth;
    const int newHeight = (large ? 1080 : 720) + frameHeight;

    // 커진 창이 화면 밖으로 나가면 그 부분이 검게 캡처되므로 작업 영역 안으로 옮김
    LONG left = outer.left, top = outer.top;
    if (left + newWidth > work.right) left = work.right - newWidth;
    if (top + newHeight > work.bottom) top = work.bottom - newHeight;
    if (left < work.left) left = work.left;
    if (top < work.top) top = work.top;

    if (!SetWindowPos(hwnd, nullptr, left, top, newWidth, newHeight, SWP_NOZORDER | SWP_NOACTIVATE)) {
        return WindowFitResult::Failed;
    }
    return large ? WindowFitResult::Resizing1080 : WindowFitResult::Resizing720;
}
