#pragma once

#include <windows.h>

// 호출한 스레드만 잠시 Per-Monitor V2 DPI 인식으로 바꿨다가 되돌림.
// UI(WPF) 프로세스는 System Aware로 시작하므로, 게임이 시스템 배율과 다른 배율의 모니터에 있으면
// 창 좌표가 환산된 값으로 나와 캡처와 클릭이 어긋남. 창 좌표/캡처/입력은 모두 이 범위 안에서 처리
class DpiAwareScope {
public:
    DpiAwareScope()
        : previous_(SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)) {}
    ~DpiAwareScope() {
        if (previous_) SetThreadDpiAwarenessContext(previous_);
    }
    DpiAwareScope(const DpiAwareScope&) = delete;
    DpiAwareScope& operator=(const DpiAwareScope&) = delete;

private:
    DPI_AWARENESS_CONTEXT previous_;
};
