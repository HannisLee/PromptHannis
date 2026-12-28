#pragma once

#include "GestureTrigger.h"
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
    bool Active() const { return m_trigger.code != 0; }
    // Feeds the engine's keyboard hook. Returns true to swallow the event.
    bool KeyEvent(const KBDLLHOOKSTRUCT& key, bool down);

private:
    static LRESULT CALLBACK Hook(int code, WPARAM message, LPARAM data);
    bool MouseEvent(WPARAM message, const MSLLHOOKSTRUCT& mouse);
    bool Press(uint32_t code, POINT point);
    void Move(POINT point, bool released);
    void QueueUpdate();
    void HidePreview(WorkAreaConfiguration& areas);
    void Finish(WorkAreaConfiguration& areas);
    void Drag(POINT point);

    static inline SideButtonGestures* s_owner = nullptr;
    HWND m_receiver{};
    HHOOK m_hook{};
    GestureTrigger m_trigger;
    bool m_extended{};
    HWND m_target{};
    HWND m_preview{};
    ZoneIndexSet m_highlight;
    POINT m_start{}, m_point{};
    WINDOWPLACEMENT m_original{ sizeof(WINDOWPLACEMENT) };
    RECT m_bounds{};
    bool m_free{}, m_moved{}, m_released{}, m_cancelled{}, m_queued{}, m_ready{}, m_dragged{};
};
