#pragma once

#include "Zone.h"

class WorkAreaConfiguration;
class WorkArea;

// One instance, owned and pumped by the native FancyZones window thread.
class SideButtonGestures
{
public:
    static constexpr UINT UpdateMessage = WM_APP + 0x528;
    void Configure(HWND receiver);
    void Stop();
    void Update(WorkAreaConfiguration& areas);
    void Cancel(HWND destroyed = nullptr);
    bool Active() const { return m_button != 0; }

private:
    static LRESULT CALLBACK Hook(int code, WPARAM message, LPARAM data);
    bool InputEvent(WPARAM message, const MSLLHOOKSTRUCT& mouse);
    void QueueUpdate();
    void HidePreview(WorkAreaConfiguration& areas);
    void Finish(WorkAreaConfiguration& areas);
    void Drag(POINT point);

    static inline SideButtonGestures* s_owner = nullptr;
    HWND m_receiver{};
    HHOOK m_hook{};
    WORD m_button{};
    HWND m_target{};
    HWND m_preview{};
    ZoneIndexSet m_highlight;
    POINT m_start{}, m_point{};
    WINDOWPLACEMENT m_original{ sizeof(WINDOWPLACEMENT) };
    RECT m_bounds{};
    bool m_free{}, m_moved{}, m_released{}, m_cancelled{}, m_queued{}, m_ready{}, m_dragged{};
};
