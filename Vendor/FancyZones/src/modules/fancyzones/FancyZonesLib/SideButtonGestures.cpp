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

    void ReplayClick(WORD button)
    {
        INPUT events[2]{};
        for (auto& event : events)
        {
            event.type = INPUT_MOUSE;
            event.mi.mouseData = button;
            event.mi.dwExtraInfo = replayTag;
        }
        events[0].mi.dwFlags = MOUSEEVENTF_XDOWN;
        events[1].mi.dwFlags = MOUSEEVENTF_XUP;
        SendInput(2, events, sizeof(INPUT));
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
        (message == WM_XBUTTONDOWN || message == WM_XBUTTONUP || (message == WM_MOUSEMOVE && s_owner->Active())) &&
        s_owner->InputEvent(message, *reinterpret_cast<const MSLLHOOKSTRUCT*>(data))) return 1;
    return CallNextHookEx(nullptr, code, message, data);
}

bool SideButtonGestures::InputEvent(WPARAM message, const MSLLHOOKSTRUCT& mouse)
{
    if (mouse.dwExtraInfo == replayTag) return false;
    const WORD button = HIWORD(mouse.mouseData);
    const auto& settings = FancyZonesSettings::settings();
    if (message == WM_XBUTTONDOWN)
    {
        // Let the original FancyZones mouse switch handle conventional title-bar drags.
        if (Active() || (GetAsyncKeyState(VK_LBUTTON) & 0x8000) || (GetAsyncKeyState(VK_RBUTTON) & 0x8000))
            return false;
        if (button != XBUTTON1 && button != XBUTTON2) return false;
        const bool freeDrag = (button == XBUTTON2) != settings.swapSideButtons;
        if (freeDrag ? !settings.sideDrag : !settings.sideGestures) return false;

        m_free = freeDrag;
        m_button = button;
        m_start = m_point = mouse.pt;
        m_target = freeDrag ? nullptr : GetForegroundWindow();
        m_moved = m_released = m_cancelled = m_ready = m_dragged = false;
        return true;
    }

    if (!Active() || m_released || (message == WM_XBUTTONUP && button != m_button)) return false;
    m_point = mouse.pt;
    m_moved |= GestureTarget::Moved(m_point.x - m_start.x, m_point.y - m_start.y, settings.sideThreshold);
    m_released = message == WM_XBUTTONUP;
    if (m_moved || m_released) QueueUpdate();
    return m_released;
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
    const WORD button = m_button;
    m_button = 0;
    if (!m_moved && !m_cancelled) ReplayClick(button);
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
