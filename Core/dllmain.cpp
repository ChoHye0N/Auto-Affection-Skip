#include "pch.h"
#include "imageProcessing.h"

BOOL APIENTRY DllMain( HMODULE /*hModule*/,
                       DWORD  ul_reason_for_call,
                       LPVOID /*lpReserved*/
                     )
{
    switch (ul_reason_for_call)
    {
    case DLL_PROCESS_ATTACH:
        // 프로세스 DPI 설정은 UI가 먼저 정하므로 여기서 바꿀 수 없음. 각 함수에서 DpiAwareScope 사용
        break;
    case DLL_THREAD_ATTACH:
    case DLL_THREAD_DETACH:
        break;
    case DLL_PROCESS_DETACH:
        ReleaseCaptureResources();
        break;
    }
    return TRUE;
}