// #Misfits Change - Reworked to use IGameTiming for deterministic, jitter-free day/night cycle
// Time is computed from absolute game time on the client; no per-frame dirty calls.
using System.Linq;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Shared._NC14.DayNightCycle
{
    public sealed class DayNightCycleSystem : EntitySystem
    {
        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<DayNightCycleComponent, MapInitEvent>(OnMapInit);
        }

        private void OnMapInit(EntityUid uid, DayNightCycleComponent component, MapInitEvent args)
        {
            if (component.TimeEntries.Count < 2)
            {
                // #Misfits Change - Fallback curve kept in sync with DayNightCycleComponent defaults:
                // 4h dawn-to-dawn cycle (0 = dawn/round start, 1 = dawn/round end, darker nights).
                component.TimeEntries = new List<TimeEntry>
                {
                    // #Cythisiax Edited - fallback now matches the component curve (neutral day, gentle gold, blue hour, cool blue night)
                    new() { Time = 0.00f, ColorHex = "#9A8A7A" },  // Dawn (round start)
                    new() { Time = 0.03f, ColorHex = "#D2BC96" },  // Golden hour start
                    new() { Time = 0.06f, ColorHex = "#D6C09C" },  // Sunrise
                    new() { Time = 0.10f, ColorHex = "#DDCDB0" },  // Golden hour fade
                    new() { Time = 0.15f, ColorHex = "#E0DAD0" },  // Early morning
                    new() { Time = 0.25f, ColorHex = "#EDEAE4" },  // Morning
                    new() { Time = 0.375f, ColorHex = "#F3F2EE" }, // Late morning
                    new() { Time = 0.50f, ColorHex = "#F6F6F3" },  // Noon (peak)
                    new() { Time = 0.56f, ColorHex = "#F1F0EC" },  // Early afternoon
                    new() { Time = 0.60f, ColorHex = "#E9DEC8" },  // Golden hour start
                    new() { Time = 0.63f, ColorHex = "#E2CFA8" },  // Late afternoon
                    new() { Time = 0.66f, ColorHex = "#B09A78" },  // Sunset
                    new() { Time = 0.68f, ColorHex = "#6E6A7C" },  // Sun just gone
                    new() { Time = 0.70f, ColorHex = "#435274" },  // Blue hour
                    new() { Time = 0.73f, ColorHex = "#303C5E" },  // Blue hour fade
                    new() { Time = 0.75f, ColorHex = "#26304A" },  // Night falls
                    new() { Time = 0.82f, ColorHex = "#192236" },  // Night
                    new() { Time = 0.89f, ColorHex = "#0E1423" }, // Deep night
                    new() { Time = 0.93f, ColorHex = "#1F2A48" },  // Pre-dawn blue hour start
                    new() { Time = 0.95f, ColorHex = "#34456C" },  // Pre-dawn blue hour
                    new() { Time = 0.97f, ColorHex = "#566686" },  // Pre-dawn blue fading
                    new() { Time = 0.985f, ColorHex = "#7E7270" }, // Dawn
                    new() { Time = 1.00f, ColorHex = "#9A8A7A" }   // Full dawn (round end)
                };
            }
        }

        /// <summary>
        /// Returns the interpolated ambient light color for <paramref name="time"/> (0–1 normalized
        /// position within the cycle). Used by the client-side rendering system.
        /// </summary>
        public static Color GetInterpolatedColor(DayNightCycleComponent component, float time)
        {
            var entries = component.TimeEntries;

            for (int i = 0; i < entries.Count - 1; i++)
            {
                if (time >= entries[i].Time && time <= entries[i + 1].Time)
                {
                    var t = (time - entries[i].Time) / (entries[i + 1].Time - entries[i].Time);
                    return InterpolateHexColors(entries[i].ColorHex, entries[i + 1].ColorHex, t);
                }
            }

            // Wrap between the last and first entry
            var lastEntry = entries.Last();
            var firstEntry = entries.First();
            var wrappedT = (time - lastEntry.Time) / (1f + firstEntry.Time - lastEntry.Time);
            return InterpolateHexColors(lastEntry.ColorHex, firstEntry.ColorHex, wrappedT);
        }

        private static Color InterpolateHexColors(string hexColor1, string hexColor2, float t)
        {
            var color1 = Color.FromHex(hexColor1);
            var color2 = Color.FromHex(hexColor2);
            return new Color(
                color1.R + (color2.R - color1.R) * t,
                color1.G + (color2.G - color1.G) * t,
                color1.B + (color2.B - color1.B) * t);
        }
    }
}
