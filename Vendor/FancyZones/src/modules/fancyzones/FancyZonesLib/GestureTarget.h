#pragma once

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <optional>
#include <utility>

namespace GestureTarget
{
    // Snap a stroke to one of eight compass directions, independent of monitor aspect.
    inline std::pair<int, int> Direction(long dx, long dy)
    {
        constexpr double tangent = 0.414213562373095; // tan(22.5 degrees)
        auto x = std::abs(static_cast<double>(dx)), y = std::abs(static_cast<double>(dy));
        return { x <= y * tangent ? 0 : (dx < 0 ? -1 : 1),
                 y <= x * tangent ? 0 : (dy < 0 ? -1 : 1) };
    }

    inline bool Moved(long dx, long dy, int threshold)
    {
        return double(dx) * dx + double(dy) * dy >= double(threshold) * threshold;
    }

    // Aim at an edge midpoint or corner of the active work area. Rank by
    // distance to a real zone rectangle (not its center), so a full-height
    // left zone wins for NW, W and SW even with several small zones to its right.
    template<typename Zones>
    std::optional<int64_t> Select(const Zones& zones, int width, int height, long dx, long dy)
    {
        if (width <= 0 || height <= 0 || (!dx && !dy)) return {};
        const auto [sx, sy] = Direction(dx, dy);
        const double x = (sx + 1) * width * 0.5;
        const double y = (sy + 1) * height * 0.5;
        std::optional<int64_t> result;
        std::pair<double, double> best{};
        for (const auto& [id, zone] : zones)
        {
            const auto r = zone.GetZoneRect();
            if (r.right <= r.left || r.bottom <= r.top) continue;
            const double gapX = (x - std::clamp<double>(x, r.left, r.right)) / width;
            const double gapY = (y - std::clamp<double>(y, r.top, r.bottom)) / height;
            const double cx = (x - (r.left + r.right) * 0.5) / width;
            const double cy = (y - (r.top + r.bottom) * 0.5) / height;
            const auto score = std::pair{ gapX * gapX + gapY * gapY, cx * cx + cy * cy };
            if (!result || score < best)
            {
                best = score;
                result = id;
            }
        }
        return result;
    }
}
