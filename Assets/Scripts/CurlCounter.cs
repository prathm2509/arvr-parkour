using UnityEngine;

// Live bicep-curl counter from one controller, measured relative to the head in the real room.
// A curl is counted at the top of the lift (when the hand starts coming down) if:
//   - the hand rose at least 25 cm from the bottom,
//   - at the top the hand is close to the body: within 35 cm of the head horizontally
//     (side raises and front raises end at arm's length, 50-60 cm out),
//   - at the top the hand is below the eyes (at least 5 cm) but not low (within 45 cm):
//     overhead presses end above the head.
// On the 29 Nov 2026 recording this accepted 25 of 25 real curls and rejected 7 of 7 other raises.
public class CurlCounter
{
    public float minRise = 0.25f, maxHorizontal = 0.35f, topBelowEyesMin = 0.05f, topBelowEyesMax = 0.45f, turnDown = 0.05f;

    public int Count { get; private set; }
    public int Rejected { get; private set; }
    public float LastRise { get; private set; }
    public string LastReason { get; private set; } = "";

    float bottom = float.MaxValue, top = float.MinValue, topHoriz, rearmBelow = float.MaxValue;
    bool rising;

    // handRel = hand position minus head position, in the real room (metres).
    // Returns +1 on the frame a curl is counted, -1 when a lift is rejected, 0 otherwise.
    public int Step(Vector3 handRel)
    {
        float y = handRel.y;
        float horiz = new Vector2(handRel.x, handRel.z).magnitude;

        if (!rising)
        {
            bottom = Mathf.Min(bottom, y);
            // After a lift, the arm must come back down (half the lift, at least 15 cm) before the next
            // one can start. Without this, a curl with a pause halfway up was counted twice (29 Nov).
            if (y > bottom + 0.08f && bottom < rearmBelow) { rising = true; top = y; topHoriz = horiz; }
            return 0;
        }

        if (y > top) { top = y; topHoriz = horiz; }
        if (y > top - turnDown) return 0;

        // The hand has started coming down: judge this lift.
        rising = false;
        float rise = top - bottom;
        bottom = y;
        if (rise < minRise) return 0; // a small movement, not a rep at all
        rearmBelow = top - Mathf.Max(0.15f, 0.5f * rise);

        LastRise = rise;
        if (topHoriz > maxHorizontal) { Rejected++; LastReason = "arm too far out"; return -1; }
        if (top > -topBelowEyesMin) { Rejected++; LastReason = "too high"; return -1; }
        if (top < -topBelowEyesMax) { Rejected++; LastReason = "too low"; return -1; }
        Count++; LastReason = "";
        return 1;
    }

    public void Reset() { bottom = float.MaxValue; rising = false; rearmBelow = float.MaxValue; }

    // Start a new set: also zero the counts (Reset alone keeps them, for continuous sessions).
    public void NewSet() { Reset(); Count = 0; Rejected = 0; LastReason = ""; }
}
