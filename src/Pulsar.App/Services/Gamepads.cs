using System.Runtime.InteropServices;
using Pulsar.Core.Peripherals;

namespace Pulsar.App.Services;

/// <summary>Manettes compatibles XInput (Xbox, et la plupart des manettes PC) : présence, batterie, test de vibration. Lecture seule, hors la vibration que vous déclenchez.</summary>
public static class Gamepads
{
    [StructLayout(LayoutKind.Sequential)] private struct Pad { public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] private struct State { public uint Packet; public Pad Gamepad; }
    [StructLayout(LayoutKind.Sequential)] private struct Battery { public byte Type, Level; }
    [StructLayout(LayoutKind.Sequential)] private struct Vibration { public ushort Left, Right; }

    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out State state);
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetBatteryInformation(uint index, byte devType, out Battery battery);
    [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint index, ref Vibration vibration);

    public sealed record Slot(int Index, bool Connected, string Battery, bool BatteryLow);

    public static IReadOnlyList<Slot> Read()
    {
        var list = new List<Slot>();
        try
        {
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != 0) { list.Add(new Slot((int)i + 1, false, "", false)); continue; }
                byte type = 0, level = 0;
                if (XInputGetBatteryInformation(i, 0, out var b) == 0) { type = b.Type; level = b.Level; }
                list.Add(new Slot((int)i + 1, true, GamepadInfo.BatteryText(type, level), GamepadInfo.IsLow(type, level)));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            App.Log("Manettes : XInput indisponible : " + ex.Message);
        }
        return list;
    }

    /// <summary>Fait vibrer la manette une demi-seconde, puis arrête. Retourne faux si la manette ne répond pas.</summary>
    public static async Task<bool> VibrateAsync(int slot)
    {
        try
        {
            var idx = (uint)(slot - 1);
            var on = new Vibration { Left = 40000, Right = 40000 };
            if (XInputSetState(idx, ref on) != 0) return false;
            await Task.Delay(500);
            var off = new Vibration();
            XInputSetState(idx, ref off);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
