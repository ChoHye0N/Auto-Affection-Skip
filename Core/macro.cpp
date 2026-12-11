#include "pch.h"
#include "macro.h"
#include "dpiScope.h"
#include <cstdio>
#include <cwchar>
#include <string>
#include <unordered_map>
#include <vector>

using namespace std;
using namespace cv;

HWND g_hwnd = nullptr;
int g_captureOption = NULL;
ROI g_roi = {};

// 같은 틱(짧은 시간) 안에서 여러 템플릿을 검사할 때 화면 캡처를 재사용하기 위한 캐시
namespace {
    constexpr DWORD FRAME_CACHE_TTL_MS = 100;

    struct FrameCache {
        Mat frame; // 리사이즈까지 끝난 1920x1080 기준 전체 화면 (ROI 적용 전)
        double scaleX = 1.0;
        double scaleY = 1.0;
        DWORD timestamp = 0;
    } g_frameCache;

    struct TemplateEntry {
        Mat button;
        Mat mask;
    };
    unordered_map<string, TemplateEntry> g_templateCache;

    Mat g_previousRegion; // GetRegionChange가 직전에 본 영역
}

// ROI 설정 (1920x1080 기준 좌표/크기)
extern "C" __declspec(dllexport)
void SetROI(int x, int y, int width, int height) {
    g_roi.x = x;
    g_roi.y = y;
    g_roi.width = width;
    g_roi.height = height;
    g_roi.enabled = true;
}

// ROI 해제 (다시 전체 화면 검색)
extern "C" __declspec(dllexport)
void ClearROI() {
    g_roi.enabled = false;
}

// ROI 활성화 여부
extern "C" __declspec(dllexport)
bool IsROIEnabled() {
    return g_roi.enabled;
}

extern "C" __declspec(dllexport)
int Initialize(int captureOption) {
    // 추후 에뮬레이터 도입 예정
    g_captureOption = captureOption;
    wstring winName[] = { L"Blue Archive"};

    // 매크로를 새로 시작할 때 이전 실행에서 남은 캡처 캐시를 사용하지 않도록 초기화
    g_frameCache.timestamp = 0;
    g_frameCache.frame.release();
    g_previousRegion.release();

    for (int i = 0; i < 1; i++) {
        g_hwnd = FindWindowW(L"UnityWndClass", winName[i].c_str());
        if (g_hwnd) return i;
    }

    return -1;
}

// 캡처 후 1920x1080으로 리사이즈 및 스케일 정보 반환
// ROI가 설정되어 있으면 해당 영역만 잘라서 반환하고, 오프셋을 ctx에 저장
SearchContext PrepareSearch() {
    DpiAwareScope dpi;
    SearchContext ctx = { Mat(), 1.0, 1.0, 0, 0 };

    DWORD now = GetTickCount();

    // 직전 캡처가 아직 유효하면(같은 루프 틱 안에서의 반복 호출) 재캡처하지 않고 재사용
    if (!g_frameCache.frame.empty() && (now - g_frameCache.timestamp) < FRAME_CACHE_TTL_MS) {
        ctx.screen = g_frameCache.frame;
        ctx.scaleX = g_frameCache.scaleX;
        ctx.scaleY = g_frameCache.scaleY;
    }
    else {
        RECT clientRect;
        GetClientRect(g_hwnd, &clientRect);

        Mat captured = CaptureGameWindow(g_hwnd, g_captureOption);
        if (captured.empty()) return ctx;

        double scaleX = clientRect.right / 1920.0;
        double scaleY = clientRect.bottom / 1080.0;

        // 이미 1920x1080이면 리사이즈를 건너뜀. 리사이즈가 필요한 경우도 매칭 목적이면
        // INTER_CUBIC보다 훨씬 저렴한 INTER_LINEAR로 충분함
        if (captured.cols != 1920 || captured.rows != 1080) {
            resize(captured, captured, Size(1920, 1080), 0, 0, INTER_LINEAR);
        }

        g_frameCache.frame = captured;
        g_frameCache.scaleX = scaleX;
        g_frameCache.scaleY = scaleY;
        g_frameCache.timestamp = now;

        ctx.screen = captured;
        ctx.scaleX = scaleX;
        ctx.scaleY = scaleY;
    }

    // ROI 적용 (1920x1080 좌표 기준)
    if (g_roi.enabled) {
        Rect roiRect(g_roi.x, g_roi.y, g_roi.width, g_roi.height);
        // 화면 범위로 클램프
        roiRect &= Rect(0, 0, ctx.screen.cols, ctx.screen.rows);

        if (roiRect.width > 0 && roiRect.height > 0) {
            ctx.screen = ctx.screen(roiRect).clone();
            ctx.roiOffsetX = roiRect.x;
            ctx.roiOffsetY = roiRect.y;
        }
        // ROI가 화면 밖으로 완전히 벗어난 경우엔 그냥 전체 화면으로 검색
    }

    return ctx;
}

// 템플릿 이미지 로드 및 알파 채널 처리 (경로별로 한 번만 디코딩하고 이후엔 캐시에서 반환)
bool LoadTemplate(const char* path, Mat& btn, Mat& mask) {
    auto cached = g_templateCache.find(path);
    if (cached != g_templateCache.end()) {
        btn = cached->second.button;
        mask = cached->second.mask;
        return true;
    }

    Mat raw = imread(path, IMREAD_UNCHANGED);
    if (raw.empty()) return false;

    Mat button, alphaMask;
    if (raw.channels() == 4) {
        vector<Mat> channels;
        split(raw, channels);
        alphaMask = channels[3];
        cvtColor(raw, button, COLOR_BGRA2BGR);
        cv::threshold(alphaMask, alphaMask, 1, 255, THRESH_BINARY);
    }
    else {
        button = raw;
    }

    g_templateCache.emplace(string(path), TemplateEntry{ button, alphaMask });
    btn = button;
    mask = alphaMask;

    return true;
}

// FindImage/FindMultiImage 공통 준비 과정 (캡처 확보 + 템플릿 로드 + 크기 검증)
static bool PrepareMatch(const char* templatePath, SearchContext& ctx, Mat& button, Mat& mask) {
    ctx = PrepareSearch();
    if (ctx.screen.empty() || !LoadTemplate(templatePath, button, mask)) return false;

    // ROI가 템플릿보다 작으면 매칭 불가
    if (ctx.screen.cols < button.cols || ctx.screen.rows < button.rows) return false;

    return true;
}

// 평균을 뺀 상관계수(TM_CCOEFF_NORMED)로 비교. 밝기만 비슷한 영역은 낮은 점수가 나옴
static void MatchScores(const Mat& screen, const Mat& button, const Mat& mask, Mat& result) {
    if (mask.empty()) {
        matchTemplate(screen, button, result, TM_CCOEFF_NORMED);
    }
    else {
        matchTemplate(screen, button, result, TM_CCOEFF_NORMED, mask);
    }

    // 단색 영역에서는 분산이 0이라 NaN/inf 또는 범위를 벗어난 값이 나오므로 일치하지 않음으로 처리
    patchNaNs(result, 0.0);
    result.setTo(0.0, result > 1.0 + 1e-5);
    result.setTo(0.0, result < -1.0 - 1e-5);
}

// 단일 객체 검출 (객체 정보 반환)
extern "C" __declspec(dllexport)
ButtonInfo FindImage(const char* templatePath, double threshold) {
    ButtonInfo info = { 0, 0, false, 0.0 };

    // C++ 예외가 C# 쪽으로 넘어가면 프로그램이 종료되므로 여기서 막음
    try {
        SearchContext ctx;
        Mat button, mask, result;

        if (!PrepareMatch(templatePath, ctx, button, mask)) return info;

        MatchScores(ctx.screen, button, mask, result);

        double maxVal;
        Point maxLoc;

        minMaxLoc(result, nullptr, &maxVal, nullptr, &maxLoc);

        info.score = maxVal;
        if (maxVal >= threshold) {
            info.isFound = true;
            // ROI 오프셋을 더해서 전체 화면(1920x1080) 기준 좌표로 복원 후 실제 창 크기로 스케일
            info.x = (int)((maxLoc.x + ctx.roiOffsetX + button.cols / 2.0) * ctx.scaleX);
            info.y = (int)((maxLoc.y + ctx.roiOffsetY + button.rows / 2.0) * ctx.scaleY);
        }
    }
    catch (const std::exception& e) {
        OutputDebugStringA(e.what());
    }

    return info;
}

// 복수 객체 검출 (객체 개수 반환)
extern "C" __declspec(dllexport)
int FindMultiImage(const char* templatePath, double threshold, ButtonInfo* outResults, int maxCount) {
    int count = 0;

    try {
        SearchContext ctx;
        Mat button, mask, result;

        if (!PrepareMatch(templatePath, ctx, button, mask)) return 0;

        MatchScores(ctx.screen, button, mask, result);

        while (count < maxCount) {
            double maxVal;
            Point maxLoc;

            minMaxLoc(result, nullptr, &maxVal, nullptr, &maxLoc);

            if (maxVal < threshold) break;

            outResults[count] = {
                (int)((maxLoc.x + ctx.roiOffsetX + button.cols / 2.0) * ctx.scaleX),
                (int)((maxLoc.y + ctx.roiOffsetY + button.rows / 2.0) * ctx.scaleY),
                true, maxVal
            };

            count++;

            // 이번 검출과 겹치는 위치를 상하좌우 모두 제외
            Rect ignoreRect(maxLoc.x - button.cols + 1, maxLoc.y - button.rows + 1,
                            button.cols * 2 - 1, button.rows * 2 - 1);
            result(ignoreRect & Rect(0, 0, result.cols, result.rows)).setTo(-1.0);
        }
    }
    catch (const std::exception& e) {
        OutputDebugStringA(e.what());
    }

    return count;
}

// 지정 영역(1920x1080 기준)이 직전 호출 이후 얼마나 바뀌었는지 반환 (픽셀 평균 차이, 0이면 동일)
// 채팅창에 말풍선이 계속 도착하는지 확인하는 용도
extern "C" __declspec(dllexport)
double GetRegionChange(int x, int y, int width, int height) {
    try {
        SearchContext ctx = PrepareSearch();
        if (ctx.screen.empty()) return 0.0;

        // ROI가 설정돼 있지 않은 상태에서 전체 화면 기준으로 자름
        Rect area = Rect(x, y, width, height) & Rect(0, 0, ctx.screen.cols, ctx.screen.rows);
        if (area.width <= 0 || area.height <= 0) return 0.0;

        Mat current = ctx.screen(area).clone();
        double change = 0.0;
        if (g_previousRegion.size() == current.size() && g_previousRegion.type() == current.type()) {
            change = norm(current, g_previousRegion, NORM_L1) / (static_cast<double>(current.total()) * current.channels());
        }
        g_previousRegion = current;

        return change;
    }
    catch (const std::exception& e) {
        OutputDebugStringA(e.what());
        return 0.0;
    }
}

// 게임 창이 맨 앞(입력을 받는 창)인지 확인
extern "C" __declspec(dllexport)
bool IsGameForeground() {
    return g_hwnd && GetForegroundWindow() == g_hwnd;
}

// 게임 창을 앞으로 가져옴. Windows는 방금 입력을 받은 프로그램만 허용하므로 '시작'을 누른 직후에 호출
extern "C" __declspec(dllexport)
void ActivateGame() {
    DpiAwareScope dpi;
    if (!g_hwnd) return;
    if (IsIconic(g_hwnd)) ShowWindow(g_hwnd, SW_RESTORE);
    SetForegroundWindow(g_hwnd);
}

// 게임 화면(클라이언트 영역)의 실제 픽셀 크기
extern "C" __declspec(dllexport)
bool GetGameClientSize(int* width, int* height) {
    DpiAwareScope dpi;
    RECT rc{};
    if (!g_hwnd || !IsWindow(g_hwnd) || !GetClientRect(g_hwnd, &rc)) return false;
    *width = rc.right - rc.left;
    *height = rc.bottom - rc.top;
    return true;
}

// 게임 창이 있는 모니터의 DPI (96 = 100%)
extern "C" __declspec(dllexport)
int GetGameDpi() {
    return g_hwnd ? static_cast<int>(GetDpiForWindow(g_hwnd)) : 0;
}

// ---------------- 진단 (화면을 인식하지 못할 때 원인을 가리기 위한 정보) ----------------

// 지금 캡처한 원본 화면의 크기와 밝기. 최대 밝기가 매우 낮으면 캡처가 검은 화면으로 나오는 것
extern "C" __declspec(dllexport)
bool GetCaptureInfo(int* width, int* height, double* meanValue, double* maxValue) {
    try {
        if (!g_hwnd) return false;
        Mat captured = CaptureGameWindow(g_hwnd, g_captureOption);
        if (captured.empty()) return false;

        Mat gray;
        cvtColor(captured, gray, COLOR_BGR2GRAY);
        double maxVal = 0;
        minMaxLoc(gray, nullptr, &maxVal);

        *width = captured.cols;
        *height = captured.rows;
        *meanValue = mean(gray)[0];
        *maxValue = maxVal;
        return true;
    }
    catch (const std::exception& e) {
        OutputDebugStringA(e.what());
        return false;
    }
}

// 지금 캡처한 원본 화면을 PNG로 저장 (경로에 한글이 있어도 되도록 직접 기록)
extern "C" __declspec(dllexport)
bool SaveCaptureImage(const wchar_t* path) {
    try {
        if (!g_hwnd || !path) return false;
        Mat captured = CaptureGameWindow(g_hwnd, g_captureOption);
        if (captured.empty()) return false;

        vector<uchar> bytes;
        if (!imencode(".png", captured, bytes)) return false;

        FILE* file = _wfopen(path, L"wb");
        if (!file) return false;
        size_t written = fwrite(bytes.data(), 1, bytes.size(), file);
        fclose(file);
        return written == bytes.size();
    }
    catch (const std::exception& e) {
        OutputDebugStringA(e.what());
        return false;
    }
}

// 게임 창이 있는 모니터의 HDR 사용 여부 (1: 켜짐, 0: 꺼짐, -1: 확인 불가). HDR이면 캡처 색이 달라짐
extern "C" __declspec(dllexport)
int IsGameOnHdrDisplay() {
    if (!g_hwnd) return -1;

    MONITORINFOEXW monitor{};
    monitor.cbSize = sizeof(monitor);
    HMONITOR handle = MonitorFromWindow(g_hwnd, MONITOR_DEFAULTTONEAREST);
    if (!handle || !GetMonitorInfoW(handle, &monitor)) return -1;

    // 모니터 연결이 바뀌면 두 호출 사이에 개수가 달라질 수 있어 몇 번 다시 시도
    vector<DISPLAYCONFIG_PATH_INFO> paths;
    vector<DISPLAYCONFIG_MODE_INFO> modes;
    LONG status = ERROR_INSUFFICIENT_BUFFER;
    for (int attempt = 0; attempt < 3 && status == ERROR_INSUFFICIENT_BUFFER; ++attempt) {
        UINT32 pathCount = 0, modeCount = 0;
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &pathCount, &modeCount) != ERROR_SUCCESS) return -1;
        paths.resize(pathCount);
        modes.resize(modeCount);
        status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &pathCount, paths.data(), &modeCount, modes.data(), nullptr);
        paths.resize(pathCount);
    }
    if (status != ERROR_SUCCESS) return -1;

    for (const auto& displayPath : paths) {
        DISPLAYCONFIG_SOURCE_DEVICE_NAME source{};
        source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        source.header.size = sizeof(source);
        source.header.adapterId = displayPath.sourceInfo.adapterId;
        source.header.id = displayPath.sourceInfo.id;
        if (DisplayConfigGetDeviceInfo(&source.header) != ERROR_SUCCESS) continue;
        if (wcscmp(source.viewGdiDeviceName, monitor.szDevice) != 0) continue;

        DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO color{};
        color.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
        color.header.size = sizeof(color);
        color.header.adapterId = displayPath.targetInfo.adapterId;
        color.header.id = displayPath.targetInfo.id;
        if (DisplayConfigGetDeviceInfo(&color.header) != ERROR_SUCCESS) return -1;
        return color.advancedColorEnabled ? 1 : 0;
    }
    return -1;
}

// 마우스 클릭 (Win32). 입력은 맨 앞 창으로 가므로 게임이 아니면 보내지 않음
extern "C" __declspec(dllexport)
bool MouseClick(int x, int y) {
    DpiAwareScope dpi;
    if (!IsGameForeground()) return false;

    POINT pt = { x, y };
    ClientToScreen(g_hwnd, &pt);

    // 알림 등 다른 창이 클릭할 지점을 가리고 있으면 보내지 않음
    if (GetAncestor(WindowFromPoint(pt), GA_ROOT) != g_hwnd) return false;

    // 절대 좌표는 모든 모니터를 합친 가상 화면 기준 (게임이 주 모니터가 아니어도 맞는 위치)
    double vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
    double vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
    INPUT in[3] = {};

    in[0].type = INPUT_MOUSE;
    in[0].mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
    in[0].mi.dx = (long)((pt.x - vx) * 65535.0 / (vw - 1));
    in[0].mi.dy = (long)((pt.y - vy) * 65535.0 / (vh - 1));

    in[1].type = in[2].type = INPUT_MOUSE;
    in[1].mi.dwFlags = MOUSEEVENTF_LEFTDOWN;

    in[2].mi.dwFlags = MOUSEEVENTF_LEFTUP;

    return SendInput(3, in, sizeof(INPUT)) == 3;
}

// 키 입력 (Win32)
extern "C" __declspec(dllexport)
bool KeyPressScan(WORD scan) {
    if (!IsGameForeground()) return false;

    INPUT in[2] = {};

    in[0].type = in[1].type = INPUT_KEYBOARD;
    in[0].ki.wScan = in[1].ki.wScan = scan;
    in[0].ki.dwFlags = KEYEVENTF_SCANCODE;

    in[1].ki.dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP;

    return SendInput(2, in, sizeof(INPUT)) == 2;
}
