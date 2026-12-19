using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.Wave;

namespace PromptHannis;

internal sealed record Microphone(string Id, string Name);

internal static class Microphones
{
    // WinMM device numbers can change when a USB headset is reconnected.
    private const uint QueryFunctionInstanceId = 0x0811;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint waveInMessage(nint device, uint message, [Out] StringBuilder value, nuint bytes);

    public static IEnumerable<(int Number, Microphone Device)> List()
    {
        int count = WaveInEvent.DeviceCount;
        for (int i = 0; i < count; i++)
        {
            string name;
            try { name = WaveInEvent.GetCapabilities(i).ProductName; }
            catch (NAudio.MmException) { continue; } // Disconnected during enumeration.
            var id = new StringBuilder(512);
            string key = waveInMessage(i, QueryFunctionInstanceId, id, (nuint)(id.Capacity * 2)) == 0 && id.Length > 0
                ? id.ToString() : $"legacy:{i}:{name}";
            yield return (i, new Microphone(key, name));
        }
    }

    public static int? Resolve(Microphone? selected)
    {
        if (selected == null) return -1; // WAVE_MAPPER
        return List().Where(x => x.Device.Id == selected.Id).Select(x => (int?)x.Number).FirstOrDefault();
    }
}
