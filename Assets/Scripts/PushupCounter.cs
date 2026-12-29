using System.Collections.Generic;
using UnityEngine;

// Live push-up counter from the headset alone (head height above the real floor + head tilt).
// C# version of ideas/pushup_test/detector.py, which counted 10/10 push-ups, 10/10 knee push-ups,
// 0 of 10 nods and 0 of 10 squats on the 29 Nov 2026 recording.
// A rep counts when, with the face toward the floor, the head drops at least 20 cm below the
// recent top, gets within 30 cm of the floor, and rises 20 cm again, with the tilt steady.
public class PushupCounter
{
    public float minPitch = 60f, drop = 0.20f, rise = 0.20f, maxPitchRange = 35f, maxBottom = 0.30f;
    public float smoothSeconds = 0.10f, topWindow = 3f;

    public int Count { get; private set; }
    public float LastDepth { get; private set; }

    struct Sample { public float t, h, p; }
    readonly List<Sample> recent = new();
    bool down, started;
    float hs, top, bottom, tBottom, pMin, pMax;

    // Call once per frame. height = head height above the real floor (m); pitch = degrees looking down.
    // Returns true on the frame a push-up is counted.
    public bool Step(float t, float dt, float height, float pitch)
    {
        hs = started ? hs + Mathf.Clamp01(dt / smoothSeconds) * (height - hs) : height;
        started = true;

        if (!down)
        {
            if (pitch < minPitch) recent.Clear(); // not face-down: getting into position is never a rep
            recent.Add(new Sample { t = t, h = hs, p = pitch });
            while (recent.Count > 0 && recent[0].t < t - topWindow) recent.RemoveAt(0);

            int iTop = 0;
            for (int i = 1; i < recent.Count; i++) if (recent[i].h > recent[iTop].h) iTop = i;
            top = recent[iTop].h;
            pMin = pMax = pitch;
            for (int i = iTop; i < recent.Count; i++) { pMin = Mathf.Min(pMin, recent[i].p); pMax = Mathf.Max(pMax, recent[i].p); }

            if (hs < top - drop && pitch >= minPitch) { down = true; bottom = hs; tBottom = t; }
            return false;
        }

        pMin = Mathf.Min(pMin, pitch); pMax = Mathf.Max(pMax, pitch);
        if (hs < bottom - 0.01f) { bottom = hs; tBottom = t; }
        if (bottom > maxBottom && t - tBottom > 1f) { down = false; recent.Clear(); return false; } // stopped above the floor
        if (hs > bottom + rise)
        {
            down = false; recent.Clear();
            if (pMax - pMin <= maxPitchRange && bottom <= maxBottom) { Count++; LastDepth = top - bottom; return true; }
        }
        return false;
    }
}
