#pragma once

#include <windows.h>
#include <cwchar>
#include <vector>

// 모니터의 색 모드
// Wcg는 '앱의 색 자동 관리' 등으로 고급 색이 켜졌지만 HDR은 아닌 상태 (캡처 색은 SDR과 거의 같음)
enum class DisplayColorMode { Unknown = -1, Sdr = 0, Hdr = 1, Wcg = 2 };

namespace display_color_detail {
    // Windows 11 22H2부터 지원하는 DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2와 같은 배치.
    // SDK에는 NTDDI_WIN11_GA 이상에서만 정의되므로, SDK나 대상 버전 설정과 관계없이 빌드되도록 직접 정의
    struct AdvancedColorInfo2 {
        DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        UINT32 value;
        DISPLAYCONFIG_COLOR_ENCODING colorEncoding;
        UINT32 bitsPerColorChannel;
        UINT32 activeColorMode;   // 0: SDR, 1: WCG, 2: HDR
    };
    static_assert(sizeof(AdvancedColorInfo2) == sizeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO) + sizeof(UINT32),
        "DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2와 배치가 달라짐");

    constexpr auto kGetAdvancedColorInfo2 = static_cast<DISPLAYCONFIG_DEVICE_INFO_TYPE>(15);
}

// handle 모니터의 색 모드
inline DisplayColorMode GetDisplayColorMode(HMONITOR handle) {
    using namespace display_color_detail;

    MONITORINFOEXW monitor{};
    monitor.cbSize = sizeof(monitor);
    if (!handle || !GetMonitorInfoW(handle, &monitor)) return DisplayColorMode::Unknown;

    // 모니터 연결이 바뀌면 두 호출 사이에 개수가 달라질 수 있어 몇 번 다시 시도
    std::vector<DISPLAYCONFIG_PATH_INFO> paths;
    std::vector<DISPLAYCONFIG_MODE_INFO> modes;
    LONG status = ERROR_INSUFFICIENT_BUFFER;
    for (int attempt = 0; attempt < 3 && status == ERROR_INSUFFICIENT_BUFFER; ++attempt) {
        UINT32 pathCount = 0, modeCount = 0;
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &pathCount, &modeCount) != ERROR_SUCCESS) return DisplayColorMode::Unknown;
        paths.resize(pathCount);
        modes.resize(modeCount);
        status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &pathCount, paths.data(), &modeCount, modes.data(), nullptr);
        paths.resize(pathCount);
    }
    if (status != ERROR_SUCCESS) return DisplayColorMode::Unknown;

    for (const auto& displayPath : paths) {
        DISPLAYCONFIG_SOURCE_DEVICE_NAME source{};
        source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        source.header.size = sizeof(source);
        source.header.adapterId = displayPath.sourceInfo.adapterId;
        source.header.id = displayPath.sourceInfo.id;
        if (DisplayConfigGetDeviceInfo(&source.header) != ERROR_SUCCESS) continue;
        if (wcscmp(source.viewGdiDeviceName, monitor.szDevice) != 0) continue;

        // Windows 11 22H2 이상: 실제로 쓰이는 색 모드를 그대로 확인
        AdvancedColorInfo2 info2{};
        info2.header.type = kGetAdvancedColorInfo2;
        info2.header.size = sizeof(info2);
        info2.header.adapterId = displayPath.targetInfo.adapterId;
        info2.header.id = displayPath.targetInfo.id;
        if (DisplayConfigGetDeviceInfo(&info2.header) == ERROR_SUCCESS) {
            switch (info2.activeColorMode) {
            case 2: return DisplayColorMode::Hdr;
            case 1: return DisplayColorMode::Wcg;
            default: return DisplayColorMode::Sdr;
            }
        }

        // 이전 Windows: advancedColorEnabled는 HDR이 아닌 고급 색(색 자동 관리)에서도 켜지므로,
        // 넓은 색 영역(wideColorEnforced)으로 켜진 경우는 HDR에서 제외
        DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO color{};
        color.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
        color.header.size = sizeof(color);
        color.header.adapterId = displayPath.targetInfo.adapterId;
        color.header.id = displayPath.targetInfo.id;
        if (DisplayConfigGetDeviceInfo(&color.header) != ERROR_SUCCESS) return DisplayColorMode::Unknown;
        if (!color.advancedColorEnabled) return DisplayColorMode::Sdr;
        return color.wideColorEnforced ? DisplayColorMode::Wcg : DisplayColorMode::Hdr;
    }
    return DisplayColorMode::Unknown;
}
