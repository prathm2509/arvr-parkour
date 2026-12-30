using System;

// The workout you picked (29 Dec 2026): a routine and a number of rounds. One round is one run through the course; every
// round is harder than the one before. The professor (15 Dec): a user should be able to pick a workout routine and just go
// through it.
// Between rounds the scene is loaded again (it is winter again), so what must survive that is static here.
// No scene objects in this file, so the routines can be tested on a laptop (Tools/obstacle_tests).
public static class WorkoutPlan
{
    public enum Routine { AllRound, Endurance, Strength, Power }

    // What one round of a routine asks for.
    public class Level
    {
        public float spacing;       // metres between two obstacles
        public ObstacleRules.Kind[] order; // which kinds, repeated along the course; null = the fixed course of version 26
        public int wallsPerPad;     // high walls behind each jump pad (1-3)
        public int squatsPerWall;   // squats needed to jump the first wall
        public bool oneByOne;       // every wall needs its own squats and its own jump (12 jumps a round instead of 4)
        public float beam;          // your eyes must come down to this share of standing height (beams and tunnels)
        public int tunnels = 3;     // how many ice tunnels: one per part, or 6
        public float tunnelLength;  // metres you have to stay down (where the course has room for it)
        public float pull;          // how far one rowing pull carries you (1 = as usual; less = more pulls)
        public int rest;            // seconds of rest after this round
    }

    public class Info
    {
        public string name, line;   // for the menu
        public int row, squat, jump, punch; // 1-3 dots in the menu
        public string letter;       // for the course version: every routine and round has its own best run
    }

    public static readonly Info[] Infos =
    {
        new() { name = "ALL-ROUND", line = "A bit of everything",            row = 2, squat = 2, jump = 2, punch = 2, letter = "a" },
        new() { name = "ENDURANCE", line = "Keep rowing, few stops",         row = 3, squat = 1, jump = 1, punch = 1, letter = "e" },
        new() { name = "STRENGTH",  line = "More squats, and deeper ones",   row = 1, squat = 3, jump = 2, punch = 1, letter = "s" },
        new() { name = "POWER",     line = "Jumps and hard punches",         row = 1, squat = 2, jump = 3, punch = 3, letter = "p" },
    };

    const ObstacleRules.Kind B = ObstacleRules.Kind.Beam, L = ObstacleRules.Kind.WallLeft, R = ObstacleRules.Kind.WallRight,
                             P = ObstacleRules.Kind.Block;

    public static Level For(Routine routine, int round)
    {
        int r = Math.Clamp(round, 1, 3) - 1;
        T Pick<T>(params T[] perRound) => perRound[r];
        float longer = Pick(12f, 13.5f, 15f); // about 2 s in the squat at top speed, more when you row slower
        return routine switch
        {
            Routine.Endurance => new Level
            {
                order = new[] { L, B, R, P, L, R, B }, spacing = Pick(10.5f, 9.5f, 8.7f), wallsPerPad = 1, oneByOne = true,
                squatsPerWall = Pick(2, 2, 3), beam = 0.78f, tunnelLength = longer, pull = Pick(0.85f, 0.8f, 0.75f), rest = 20
            },
            Routine.Strength => new Level
            {
                order = new[] { B, B, L, B, P, B, R }, spacing = Pick(10f, 9.2f, 8.7f), wallsPerPad = 3,
                squatsPerWall = Pick(3, 4, 5), beam = Pick(0.74f, 0.72f, 0.70f), tunnels = 6, tunnelLength = longer, pull = 1f, rest = 45
            },
            Routine.Power => new Level
            {
                order = new[] { P, B, P, L, P, B, P, R }, oneByOne = true, spacing = Pick(10.5f, 9.8f, 9.2f), wallsPerPad = 3,
                squatsPerWall = Pick(2, 3, 3), beam = 0.78f, tunnelLength = longer, pull = 1f, rest = 40
            },
            _ => new Level
            {
                // Round 1 is the course of version 26, the one that worked (test 20), plus three tunnels. Don't change it.
                order = r == 0 ? null : new[] { P, B, L, B, P, R, B, L }, spacing = Pick(9.5f, 9f, 8.7f), wallsPerPad = 3,
                squatsPerWall = Pick(2, 2, 3), beam = 0.78f, tunnelLength = longer, pull = 1f, rest = 30
            },
        };
    }

    // How many Ts you lock at the station of part 1, 2 and 3. One is enough in the middle of a workout: with three everywhere,
    // the stations were a third of the run and too much rest (tests 22 and 23, 30 Dec). At the end they serve as a cool-down.
    public static int StationTries(int part) => part == 3 ? 3 : 1;
    public static int StationTriesInAll => StationTries(1) + StationTries(2) + StationTries(3);

    // What is harder in this round than in the one before (for the rest screen).
    public static string Harder(Routine routine, int round)
    {
        Level a = For(routine, round - 1), b = For(routine, round);
        string s = "obstacles closer together";
        if (b.squatsPerWall > a.squatsPerWall) s += $", {b.squatsPerWall} squats for a wall";
        if (b.beam < a.beam - 0.001f) s += ", lower beams";
        if (b.tunnelLength > a.tunnelLength) s += ", longer tunnels";
        if (b.pull < a.pull - 0.001f) s += ", more pulls needed";
        return s;
    }

    // ------------------------------------------------------------------ the running workout

    public static Routine Chosen = Routine.AllRound;
    public static int Rounds = 1;
    public static int Round = 0;       // 0 = nothing chosen yet: show the menu
    public static int Stone = 1;       // which stone you took (kept for the next rounds)
    public static Level Now => For(Chosen, Math.Max(1, Round));
    public static string Suffix => Infos[(int)Chosen].letter + Math.Max(1, Round);

    // What you did, over all rounds.
    public struct Work
    {
        public int pulls, squats, jumps, punches, curls, cleared, met;
        public float seconds;
        public static Work operator +(Work a, Work b) => new()
        {
            pulls = a.pulls + b.pulls, squats = a.squats + b.squats, jumps = a.jumps + b.jumps, punches = a.punches + b.punches,
            curls = a.curls + b.curls, cleared = a.cleared + b.cleared, met = a.met + b.met, seconds = a.seconds + b.seconds
        };
    }
    public static Work Total;

    public static void Begin(Routine routine, int rounds)
    {
        Chosen = routine;
        Rounds = Math.Clamp(rounds, 1, 3);
        Round = 1;
        Total = default;
    }

    // A round is finished: add it up. Returns true if another round follows.
    public static bool FinishRound(Work done)
    {
        Total += done;
        return Round < Rounds;
    }

    public static void NextRound() => Round = Math.Min(Round + 1, Rounds);
    public static void Reset() { Round = 0; Total = default; }
}
