using System;
using System.IO;
using System.Text.Json;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace PromptHannis;

public sealed partial class VoiceSettingsWindow
{
    private record Placement(int Left, int Top, int Right, int Bottom, bool Maximized);

    private void ConfigurePlacement(double scale)
    {
        var file = Path.Combine(FancyZonesHost.Home, "settings-placement.json");
        Placement? saved = null;
        try
        {
            if (File.Exists(file)) saved = JsonSerializer.Deserialize<Placement>(File.ReadAllText(file));
            else
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(FancyZonesHost.Original, "settings-placement.json")));
                saved = doc.RootElement.GetProperty("NormalPosition").Deserialize<Placement>();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Collections.Generic.KeyNotFoundException or InvalidOperationException) { }

        var area = saved == null
            ? DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea
            : DisplayArea.GetFromPoint(new PointInt32(saved.Left, saved.Top), DisplayAreaFallback.Primary).WorkArea;
        int minW = Math.Min(area.Width, (int)(780 * scale)), minH = Math.Min(area.Height, (int)(500 * scale));
        int w = Math.Clamp(saved == null ? (int)(1196 * scale) : saved.Right - saved.Left, minW, area.Width);
        int h = Math.Clamp(saved == null ? (int)(760 * scale) : saved.Bottom - saved.Top, minH, area.Height);
        int x = Math.Clamp(saved?.Left ?? area.X + (area.Width - w) / 2, area.X, area.X + area.Width - w);
        int y = Math.Clamp(saved?.Top ?? area.Y + (area.Height - h) / 2, area.Y, area.Y + area.Height - h);
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        presenter.PreferredMinimumWidth = minW;
        presenter.PreferredMinimumHeight = minH;
        var normal = new Placement(x, y, x + w, y + h, false);
        if (saved?.Maximized == true) presenter.Maximize();
        AppWindow.Changed += (_, args) =>
        {
            if ((!args.DidPositionChange && !args.DidSizeChange) || presenter.State != OverlappedPresenterState.Restored) return;
            var pos = AppWindow.Position;
            normal = new(pos.X, pos.Y, pos.X + AppWindow.Size.Width, pos.Y + AppWindow.Size.Height, false);
        };
        AppWindow.Closing += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(FancyZonesHost.Home);
                File.WriteAllText(file, JsonSerializer.Serialize(normal with { Maximized = presenter.State == OverlappedPresenterState.Maximized }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}
