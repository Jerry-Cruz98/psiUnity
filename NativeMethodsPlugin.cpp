// NativeMethodsPlugin.cpp

#include <windows.h>
#include <mmsystem.h>

extern "C" {

// Multimedia timer callback type
typedef void (CALLBACK* TimeProcPtr)(UINT uTimerID, UINT uMsg, DWORD_PTR dwUser, DWORD_PTR dw1, DWORD_PTR dw2);

// Wrapper for timeSetEvent (multimedia timer)
__declspec(dllexport) UINT CALLBACK timeSetEvent(
    UINT delay,
    UINT resolution,
    TimeProcPtr handler,
    DWORD_PTR userCtx,
    UINT eventType)
{
    return ::timeSetEvent(delay, resolution, handler, userCtx, eventType);
}

// Wrapper for timeKillEvent (stop multimedia timer)
__declspec(dllexport) UINT CALLBACK timeKillEvent(
    UINT timerEventId)
{
    return ::timeKillEvent(timerEventId);
}

} // extern "C"
