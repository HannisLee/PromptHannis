#include "../Vendor/FancyZones/src/modules/fancyzones/FancyZonesLib/GestureTarget.h"
#include "../Vendor/FancyZones/src/modules/fancyzones/FancyZonesLib/GestureTrigger.h"
#include <cassert>
#include <map>
#include <iostream>

struct Zone
{
    long left, top, right, bottom;
    Zone GetZoneRect() const { return *this; }
};
using Layout = std::map<int64_t, Zone>;

int main()
{
    using namespace GestureTarget;
    assert(!Moved(20, 20, 32) && Moved(32, 0, 32) && Moved(-24, -24, 32));
    assert(!Select(Layout{}, 1920, 1080, -80, 0));

    const Layout split{{8, {10, 10, 995, 990}}, {1, {1005, 10, 1990, 495}}, {5, {1005, 505, 1990, 990}}};
    for (long dy : {-100, 0, 100}) assert(Select(split, 2000, 1000, -100, dy) == 8);
    assert(Select(split, 2000, 1000, 100, -100) == 1);
    assert(Select(split, 2000, 1000, 100, 100) == 5);
    assert(!Select(split, 2000, 1000, 0, 0));

    const Layout portrait{{10, {5, 5, 995, 795}}, {9, {5, 805, 995, 1995}}};
    for (long dx : {-100, 0, 100})
    {
        assert(Select(portrait, 1000, 2000, dx, -100) == 10);
        assert(Select(portrait, 1000, 2000, dx, 100) == 9);
    }
    const Layout columns{{2, {0, 0, 400, 1200}}, {4, {400, 0, 1600, 1200}}, {0, {1600, 0, 2000, 1200}}};
    assert(Select(columns, 2000, 1200, -100, -30) == 2);
    assert(Select(columns, 2000, 1200, 0, -100) == 4);
    assert(Select(columns, 2000, 1200, 0, 100) == 4);
    assert(Select(columns, 2000, 1200, 100, 25) == 0);

    // A canvas with margins and a narrow central zone uses the actual geometry.
    const Layout canvas{{3, {80, 30, 850, 950}}, {7, {920, 200, 1080, 900}}, {6, {1150, 30, 1920, 950}}};
    assert(Select(canvas, 2000, 1000, 80, -80) == 6);
    assert(Select(canvas, 2000, 1000, -80, 80) == 3);
    const GestureTrigger back{5}, f13{0x7C}, chord{'X', false, true, true};
    assert(back.Matches({5}) && back.Matches({5, false, true}) && !back.Matches({6}));
    assert(f13.Matches({0x7C}) && !f13.Matches({0x7C, false, true}));
    assert(chord.Matches({'X', false, true, true}) && !chord.Matches({'X', false, true}) && !chord.Matches({'X', true, true, true}));
    assert(!GestureTrigger{}.Matches({}) && !(GestureTrigger{4, false, true}.Matches({4})));
    std::cout << "PASS triggers, thresholds, landscape, portrait, T layout, columns, canvas and empty layout\n";
}
