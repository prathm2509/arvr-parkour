using UnityEngine;

// What counts as a rowing pull: a gripped hand moving BACKWARDS, opposite to the way you face, wherever the hand is.
// Until 29 Dec 2026 it was "toward the head". With quick short strokes close to the chest the hands end up behind the head, and
// then their way forward again also counted as a pull and pushed you backwards: in the run of 29 Dec, 23:01, the player stood
// still and then moved back 1.5 m while rowing hard.
// No scene objects here, so it can be tested on a laptop (Tools/obstacle_tests).
public static class RowRule
{
    // hand: its horizontal speed relative to the room (m/s). forward: the way you face (level, length 1).
    // A pull starts above `start` and lasts until it falls below `stop` (m/s).
    public static bool Pulls(Vector3 hand, Vector3 forward, bool already, float start, float stop) =>
        -(hand.x * forward.x + hand.z * forward.z) > (already ? stop : start);

    // The way you face, averaged over about half a second, so a glance to the side doesn't disturb your rowing.
    public static Vector3 Facing(Vector3 before, Vector3 look, float dt)
    {
        look.y = 0f;
        if (look.sqrMagnitude < 0.01f) return before; // looking straight up or down
        look = look.normalized;
        if (before == Vector3.zero) return look;
        Vector3 f = Vector3.Lerp(before, look, 1f - Mathf.Exp(-dt / 0.5f));
        return f.sqrMagnitude > 0.01f ? f.normalized : look; // turned right around
    }
}
