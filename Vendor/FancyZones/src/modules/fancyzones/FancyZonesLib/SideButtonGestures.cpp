#include "pch.h"
#include "SideButtonGestures.h"
#include "GestureTarget.h"
#include "FancyZonesWindowProcessing.h"
#include "Settings.h"
#include "WorkAreaConfiguration.h"
#include "WorkArea.h"
#include <common/utils/elevation.h>
#include <common/logger/logger.h>

namespace
{
    constexpr ULONG_PTR replayTag = 0x50485A42;

    bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    INPUT KeyInput(WORD key, bool up, bool extended = false)
    {
        INPUT event{ INPUT_KEYBOARD };
        event.ki.wVk = key;
        event.ki.wScan = static_cast<WORD>(MapVirtualKeyW(key, MAPVK_VK_TO_VSC));
        event.ki.dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0);
        event.ki.dwExtraInfo = replayTag;
        return event;
    }

    INPUT MouseInput(uint32_t code, bool up)
    {
        INPUT event{ INPUT_MOUSE };
        if (code == VK_MBUTTON) event.mi.dwFlags = up ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_MIDDLEDOWN;
        else
        {
            event.mi.dwFlags = up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN;
            event.mi.mouseData = code == VK_XBUTTON1 ? XBUTTON1 : XBUTTON2;
        }
        event.mi.dwExtraInfo = replayTag;
        return event;
    }

    void Send(std::vector<INPUT>& events)
    {
        SendInput(static_cast<UINT>(events.size()), events.data(), sizeof(INPUT));
    }

    // Give a tap back to the focused app, with any modifier already released.
    void Replay(const GestureTrigger& trigger, bool extended)
    {
        std::vector<WORD> missing;
        if (trigger.win && !Down(VK_LWIN) && !Down(VK_RWIN)) missing.push_back(VK_LWIN);
        if (trigger.ctrl && !Down(VK_CONTROL)) missing.push_back(VK_CONTROL);
        if (trigger.alt && !Down(VK_MENU)) missing.push_back(VK_MENU);
        if (trigger.shift && !Down(VK_SHIFT)) missing.push_back(VK_SHIFT);
        std::vector<INPUT> events;
        for (auto key : missing) events.push_back(KeyInput(key, false, key == VK_LWIN));
        for (bool up : { false, true })
        {
            events.push_back(GestureTrigger::IsMouse(trigger.code) ? MouseInput(trigger.code, up)
                                                                  : KeyInput(static_cast<WORD>(trigger.code), up, extended));
        }
        for (auto key = missing.rbegin(); key != missing.rend(); ++key) events.push_back(KeyInput(*key, true, *key == VK_LWIN));
        Send(events);
    }
}

void SideButtonGestures::Configure(HWND receiver)
{
    m_receiver = receiver;
    const auto& settings = FancyZonesSettings::settings();
    if (!settings.sideGestures && !settings.sideDrag)
    {
        if (Active()) Cancel();
        else Stop();
    }
    else if (!m_hook)
    {
        s_owner = this;
        m_hook = SetWindowsHookExW(WH_MOUSE_LL, Hook, GetModuleHandleW(nullptr), 0);
        if (!m_hook) Logger::error(L"Side button hook failed: {}", GetLastError());
    }
}

void SideButtonGestures::Stop()
{
    if (m_hook) UnhookWindowsHookEx(m_hook);
    m_hook = nullptr;
    s_owner = nullptr;
}

LRESULT CALLBACK SideButtonGestures::Hook(int code, WPARAM message, LPARAM data)
{
    if (code == HC_ACTION && s_owner &&
        (message == WM_XBUTTONDOWN || message == WM_XBUTTONUP || message == WM_MBUTTONDOWN || message == WM_MBUTTONUP ||
         (message == WM_MOUSEMOVE && s_owner->Active())) &&
        s_owner->MouseEvent(message, *reinterpret_cast<const MSLLHOOKSTRUCT*>(data))) return 1;
    return CallNextHookEx(nullptr, code, message, data);
}

bool SideButtonGestures::MouseEvent(WPARAM message, const MSLLHOOKSTRUCT& mouse)
{
    if (mouse.dwExtraInfo == replayTag) return false;
    if (message == WM_MOUSEMOVE)
    {
        if (!m_released) Move(mouse.pt, false);
        return false;
    }
    const bool middle = message == WM_MBUTTONDOWN || message == WM_MBUTTONUP;
    const uint32_t code = middle ? VK_MBUTTON : HIWORD(mouse.mouseData) == XBUTTON1 ? VK_XBUTTON1 : VK_XBUTTON2;
    if (message == WM_XBUTTONDOWN || message == WM_MBUTTONDOWN) return Press(code, mouse.pt);
    if (m_released || m_trigger.code != code) return false;
    Move(mouse.pt, true);
    return true;
}

bool SideButtonGestures::KeyEvent(const KBDLLHOOKSTRUCT& key, bool down)
{
    if (!m_hook || key.dwExtraInfo == replayTag) return false;
    POINT point{};
    if (Active())
    {
        if (m_released || m_trigger.code != key.vkCode) return false;
        if (down) return true; // auto-repeat while the key is held
        if (!GetCursorPos(&point)) point = m_point;
        Move(point, true);
        return true;
    }
    if (!down || !GetCursorPos(&point) || !Press(key.vkCode, point)) return false;
    m_extended = (key.flags & LLKHF_EXTENDED) != 0;
    if (m_trigger.win || m_trigger.alt)
    {
        // The app never sees the main key, so releasing a lone Win or Alt would
        // open Start or a menu. An unassigned key press in between prevents that.
        std::vector<INPUT> mask{ KeyInput(0xE8, false), KeyInput(0xE8, true) };
        Send(mask);
    }
    return true;
}

bool SideButtonGestures::Press(uint32_t code, POINT point)
{
    // Let the original FancyZones mouse switch handle conventional title-bar drags.
    if (Active() || Down(VK_LBUTTON) || Down(VK_RBUTTON)) return false;
    const auto& settings = FancyZonesSettings::settings();
    const GestureTrigger pressed{ code, Down(VK_LWIN) || Down(VK_RWIN), Down(VK_CONTROL), Down(VK_MENU), Down(VK_SHIFT) };
    const bool gesture = settings.sideGestures && settings.gestureTrigger.Matches(pressed);
    if (!gesture && !(settings.sideDrag && settings.dragTrigger.Matches(pressed))) return false;

    m_free = !gesture;
    m_trigger = gesture ? settings.gestureTrigger : settings.dragTrigger;
    m_extended = false;
    m_start = m_point = point;
    m_target = m_free ? nullptr : GetForegroundWindow();
    m_moved = m_released = m_cancelled = m_ready = m_dragged = false;
    return true;
}

void SideButtonGestures::Move(POINT point, bool released)
{
    m_point = point;
    m_moved |= GestureTarget::Moved(m_point.x - m_start.x, m_point.y - m_start.y, FancyZonesSettings::settings().sideThreshold);
    m_released = released;
    if (m_moved || m_released) QueueUpdate();
}

void SideButtonGestures::QueueUpdate()
{
    // Coalesce high-frequency mouse moves. Never do COM, painting or window
    // positioning in a low-level hook.
    if (!m_queued) m_queued = PostMessageW(m_receiver, UpdateMessage, 0, 0) != FALSE;
}

void SideButtonGestures::Cancel(HWND destroyed)
{
    if (!Active() || (destroyed && m_target != destroyed)) return;
    m_cancelled = true;
    QueueUpdate();
}

void SideButtonGestures::HidePreview(WorkAreaConfiguration& areas)
{
    if (!m_preview) return;
    for (const auto& [monitor, area] : areas.GetAllWorkAreas())
    {
        if (area->GetWorkAreaWindow() == m_preview) area->HideZones();
    }
    m_preview = nullptr;
    m_highlight.clear();
}

void SideButtonGestures::Drag(POINT point)
{
    if (!m_dragged && m_original.showCmd == SW_SHOWMAXIMIZED)
    {
        const auto normal = m_original.rcNormalPosition;
        const auto width = normal.right - normal.left, height = normal.bottom - normal.top;
        const auto x = m_start.x - MulDiv(m_start.x - m_bounds.left, width, m_bounds.right - m_bounds.left);
        const auto y = m_start.y - MulDiv(m_start.y - m_bounds.top, height, m_bounds.bottom - m_bounds.top);
        m_bounds = { x, y, x + width, y + height };
        ShowWindowAsync(m_target, SW_RESTORE);
    }
    m_dragged = true;
    SetWindowPos(m_target, nullptr, m_bounds.left + point.x - m_start.x, m_bounds.top + point.y - m_start.y,
                 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
}

void SideButtonGestures::Finish(WorkAreaConfiguration& areas)
{
    HidePreview(areas);
    if (m_cancelled && m_dragged && IsWindow(m_target))
    {
        m_original.flags |= WPF_ASYNCWINDOWPLACEMENT;
        SetWindowPlacement(m_target, &m_original);
        m_dragged = false;
    }
    if (!m_released) return; // swallow the physical release after Esc
    const auto trigger = m_trigger;
    m_trigger = {};
    if (!m_moved && !m_cancelled) Replay(trigger, m_extended);
    Configure(m_receiver);
}

void SideButtonGestures::Update(WorkAreaConfiguration& areas)
{
    m_queued = false;
    if (!Active()) return;
    const POINT point = m_point;
    const bool releasing = m_released;
    if (m_cancelled || !m_moved) return Finish(areas);

    if (!m_ready)
    {
        if (m_free) m_target = GetAncestor(WindowFromPoint(m_start), GA_ROOT);
        if (!m_target || !FancyZonesWindowProcessing::IsProcessableManually(m_target) ||
            (!is_process_elevated() && IsProcessOfWindowElevated(m_target)) ||
            !GetWindowPlacement(m_target, &m_original) || !GetWindowRect(m_target, &m_bounds))
        {
            m_cancelled = true;
            return Finish(areas);
        }
        m_ready = true;
    }
    if (!IsWindow(m_target) || IsIconic(m_target) || (!m_free && GetForegroundWindow() != m_target))
    {
        m_cancelled = true;
        return Finish(areas);
    }

    auto* area = areas.GetWorkArea(nullptr);
    if (!area) area = m_free ? areas.GetWorkArea(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST))
                             : areas.GetWorkAreaFromWindow(m_target);
    ZoneIndexSet zones;
    if (area && area->GetLayout())
    {
        if (m_free)
        {
            POINT local = point;
            MapWindowPoints(nullptr, area->GetWorkAreaWindow(), &local, 1);
            zones = area->GetLayout()->ZonesFromPoint(local);
        }
        else
        {
            const auto& bounds = area->GetWorkAreaRect();
            const long dx = point.x - m_start.x, dy = point.y - m_start.y;
            if (GestureTarget::Moved(dx, dy, FancyZonesSettings::settings().sideThreshold))
            {
                auto id = GestureTarget::Select(area->GetLayout()->Zones(), bounds.width(), bounds.height(), dx, dy);
                if (id) zones.push_back(*id);
            }
        }
    }

    if (releasing)
    {
        HidePreview(areas);
        if (m_free || !zones.empty())
        {
            // Use the same assignment/history path as a normal drag. A free
            // drag may already have moved the HWND onto another monitor.
            for (const auto& [monitor, other] : areas.GetAllWorkAreas())
            {
                if (!other->GetLayoutWindows().GetZoneIndexSetFromWindow(m_target).empty())
                    other->Unsnap(m_target);
            }
            if (area && !zones.empty()) area->Snap(m_target, zones);
            else if (m_free) Drag(point);
        }
        return Finish(areas);
    }

    if (m_free) Drag(point);
    if (!area || area->GetWorkAreaWindow() != m_preview) HidePreview(areas);
    if (area && (m_free || !zones.empty()))
    {
        if (!m_preview || zones != m_highlight)
        {
            area->ShowZones(zones);
            m_preview = area->GetWorkAreaWindow();
            m_highlight = zones;
        }
    }
    else HidePreview(areas);
}
