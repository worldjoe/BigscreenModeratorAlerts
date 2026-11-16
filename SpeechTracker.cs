using System;
using System.Collections.Generic;

namespace BigscreenModeratorAlerts
{
    internal enum AlertMode
    {
        FirstTenMinutes,
        Always,
        Off
    }

    internal sealed class SpeechTracker
    {
        private const double SilenceSeconds = 0.8;
        private readonly Dictionary<string, Speaker> speakers = new Dictionary<string, Speaker>();

        private sealed class Speaker
        {
            public bool Active;
            public bool Announced;
            public double LastLoud;
        }

        public void Sample(string id, bool loud, double now)
        {
            if (!speakers.TryGetValue(id, out Speaker? speaker))
            {
                speaker = new Speaker();
                speakers.Add(id, speaker);
            }
            if (speaker.Active && now - speaker.LastLoud >= SilenceSeconds)
                speaker.Active = false;
            if (!loud)
                return;
            if (!speaker.Active)
            {
                speaker.Active = true;
                speaker.Announced = false;
            }
            speaker.LastLoud = now;
        }

        public bool IsPending(string id, double now)
        {
            if (!speakers.TryGetValue(id, out Speaker? speaker))
                return false;
            if (speaker.Active && now - speaker.LastLoud >= SilenceSeconds)
                speaker.Active = false;
            return speaker.Active && !speaker.Announced;
        }

        public void MarkAnnounced(string id) => speakers[id].Announced = true;
        public void Remove(string id) => speakers.Remove(id);
        public void Clear() => speakers.Clear();

        public static bool WithinWindow(float secondsInRoom)
        {
            return !float.IsNaN(secondsInRoom) && !float.IsInfinity(secondsInRoom) &&
                secondsInRoom >= 0f && secondsInRoom < 600f;
        }

        public static bool WithinObservedWindow(double secondsSinceArrival, float secondsInRoom)
        {
            return (!double.IsNaN(secondsSinceArrival) && !double.IsInfinity(secondsSinceArrival) &&
                secondsSinceArrival >= 0 && secondsSinceArrival < 600) || WithinWindow(secondsInRoom);
        }

        public static bool Eligible(bool enabled, AlertMode mode, bool withinWindow, bool isFriend)
        {
            return enabled && !isFriend &&
                (mode == AlertMode.Always || (mode == AlertMode.FirstTenMinutes && withinWindow));
        }

        public static bool TryParseMode(string value, out AlertMode mode)
        {
            switch (value)
            {
                case "first": mode = AlertMode.FirstTenMinutes; return true;
                case "always": mode = AlertMode.Always; return true;
                case "off": mode = AlertMode.Off; return true;
                default: mode = AlertMode.FirstTenMinutes; return false;
            }
        }
    }
}
