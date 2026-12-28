#pragma once

#include <cstdint>

// The mouse button or key chord that starts a drag gesture. Codes are Win32
// virtual keys: 4 = middle, 5 = XButton1 (back), 6 = XButton2 (forward).
struct GestureTrigger
{
    uint32_t code{};
    bool win{}, ctrl{}, alt{}, shift{};

    static constexpr bool IsMouse(uint32_t key) { return key >= 4 && key <= 6; }
    constexpr bool Modified() const { return win || ctrl || alt || shift; }

    // A plain mouse button works whatever modifiers are held. Everything else
    // needs the exact chord, so F13 does not also claim Ctrl + F13.
    constexpr bool Matches(const GestureTrigger& pressed) const
    {
        if (!code || code != pressed.code) return false;
        if (IsMouse(code) && !Modified()) return true;
        return win == pressed.win && ctrl == pressed.ctrl && alt == pressed.alt && shift == pressed.shift;
    }
};
