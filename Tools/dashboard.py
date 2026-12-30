"""Workout dashboard for the VR parkour (11 Dec 2026).

Copies the run logs off the headset (if it's plugged in) and writes one self-contained web page with:
  - headline numbers for the latest run,
  - course time per finished run,
  - speed through the course: latest run vs best run (from the ghost recordings),
  - the dumbbell: lifting speed per curl, and the felt weight over the run (fatigue-adaptive weight),
  - a map from above: latest path vs best path,
  - a table of every run.

Usage (from anywhere):
  python dashboard.py            # copy new logs, build the page once, open it in the browser
  python dashboard.py --watch    # keep copying and rebuilding every 15 s; the page reloads itself (live demo)
  python dashboard.py --no-pull  # use only the logs already on the laptop

Charts are inline SVG (sharp at any size); hover a point for its value. Colours: the validated default palette
(blue = latest run, orange = best run); one axis per chart; a table view of everything.
"""
import csv, datetime as dt, glob, html, math, os, statistics as st, subprocess, sys, time, webbrowser

# The folder above this repository (it holds playtest_logs/ and dashboard/); override with the ARVR_DIR variable.
ARVR = os.environ.get("ARVR_DIR") or os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
LOGS = os.path.join(ARVR, "playtest_logs")
OUT_DIR = os.path.join(ARVR, "dashboard")
OUT = os.path.join(OUT_DIR, "index.html")
LAYOUT = os.path.join(ARVR, "VR-locomotion-parkour", "Builds", "course_layout.csv")
ADB = r"C:\Program Files\Unity\Hub\Editor\6000.0.60f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
HEADSET_DIR = "/sdcard/Android/data/com.DefaultCompany.VRParkour/files"
MODES = {0: "off", 1: "lighter as you tire", 2: "heavier as you tire"}

# Score targets, the same as WorkoutHud's (each part = % of its target, capped; the score is their average).
COINS_ON_COURSE = 69        # older logs; newer ones log the count the game found
TARGET_SECONDS = 240.0      # chosen by the developer, 13 Dec
TARGET_CURLS_10KG = 30.0    # good curls with 10 kg (curls x kg / 10)
TARGET_STROKES = 120.0
TARGET_KCAL_PER_MIN = 5.9   # rowing the whole run
PART_CAP = 110.0


# ---------------------------------------------------------------- copying logs off the headset

def pull_logs():
    """Copy workout and ghost files that are new or have grown. Returns True if anything changed."""
    os.makedirs(LOGS, exist_ok=True)
    try:
        r = subprocess.run([ADB, "shell", "ls", "-l", HEADSET_DIR], capture_output=True, text=True, timeout=20)
    except Exception:
        return False
    if r.returncode != 0:
        return False
    changed = False
    for line in r.stdout.splitlines():
        parts = line.split()
        if len(parts) < 8 or not parts[-1].endswith(".csv"):
            continue
        name, size = parts[-1], int(parts[4]) if parts[4].isdigit() else -1
        if not (name.startswith("workout_") or name.startswith("ghost_")):
            continue
        local = os.path.join(LOGS, name)
        if os.path.exists(local) and os.path.getsize(local) == size:
            continue
        subprocess.run([ADB, "pull", f"{HEADSET_DIR}/{name}", local], capture_output=True, timeout=60)
        changed = True
    return changed


# ---------------------------------------------------------------- reading runs

def num(v, default=float("nan")):
    try:
        return float(v)
    except (TypeError, ValueError):
        return default


def stamp_of(path):
    base = os.path.basename(path).rsplit(".", 1)[0]
    try:
        return dt.datetime.strptime(base[-15:], "%Y%m%d_%H%M%S")
    except ValueError:
        return None


def course_by_date(stamp):
    """Runs before the course version was logged (11 Dec): infer it from when the matching build was installed."""
    if stamp is None:
        return "unknown"
    if stamp >= dt.datetime(2026, 12, 11, 23, 48):
        return "r5h6p4"            # five rivers
    if stamp >= dt.datetime(2026, 12, 9, 16, 30):
        return "r1h6p4"            # one river (9 Dec 16:25 build)
    if stamp >= dt.datetime(2026, 12, 9, 16, 5):
        return "r0h6p4"            # hills, no river yet
    return "early (no hills)"


def read_workout(path):
    with open(path, newline="", encoding="utf-8") as f:
        rows = list(csv.DictReader(f))
    if len(rows) < 30:
        return None
    ev = lambda name: [r for r in rows if r["event"] == name]
    fin = ev("finish")
    speeds = [num(r.get("speed")) for r in rows if r["event"] in ("row", "tick")]
    speeds = [s for s in speeds if not math.isnan(s)]
    ticks = ev("tick")
    watts = [num(r["value"]) for r in ticks if num(r["value"]) > 5]
    locks = ev("lock")  # lock-and-key trials (13 Dec): value = alignment error (m)
    made, missed = len(ev("shot_made")) + len(locks), len(ev("shot_missed"))
    modes = ev("fatigue_mode")
    picks = ev("pick")
    course = next((r["event"].split(":", 1)[1] for r in rows if r["event"].startswith("course:")), None) or course_by_date(stamp_of(path))
    # The score, as in the game (WorkoutHud.Score, version 18, 13 Dec): each part is a % of its target, capped at
    # 110, and the score is their average (100 = every target met). Runs that logged their parts at the finish use
    # those (exactly the game's numbers); older runs are rescored here with the same formula.
    time_s = num(fin[0]["value"]) if fin else float("nan")
    mass = num(picks[0]["value"]) if picks else 5.0
    kcal = num(ticks[-1]["value2"]) if ticks else 0.0
    marker = next((r for r in rows if r["event"] in ("scoring:avg6", "scoring:obstacles")), None)
    # Since 29 Dec coins no longer count; the share of ice obstacles cleared does, when they are on.
    no_coins = marker is not None and marker["event"] == "scoring:obstacles"
    on = ev("obstacles")
    ice_total = num(on[0]["value"]) if on else 0
    coins_total = int(num(marker["value2"])) if marker else COINS_ON_COURSE
    end = fin[0] if fin else (rows[-1] if rows else None)
    strokes = int(num(end["rows"])) if end else len(ev("row"))
    good_curls = int(num(end["curls"])) if end else len(ev("curl"))
    pct = lambda value, target: max(0.0, min(PART_CAP, 100.0 * value / target)) if target > 0 else 0.0
    # Station: a lock = half a trial + up to half for accuracy; a basket = a whole trial. Lock runs expect 3 x 3
    # trials; old basketball runs had different shot counts, so they are judged on the shots they took.
    station_pts = (sum(0.5 + 0.5 * max(0.0, min(1.0, 1 - num(r["value"]) / 0.06)) for r in locks)
                   + len(ev("shot_made")))
    tries = ev("station_tries")  # since 30 Dec: 5 Ts a round (1, 1, 3); before: 9
    expected = int(num(tries[0]["value"])) if tries else 9 if locks else (made + missed)
    parts = {
        "coins": pct(len(ev("coin")), coins_total),
        "curls": pct(good_curls * mass / 10 - len(ev("rep_rejected")) / 3, TARGET_CURLS_10KG),
        "rowing": pct(strokes, TARGET_STROKES),
        "intensity": pct(kcal / max(0.5, (time_s if time_s == time_s else 60) / 60), TARGET_KCAL_PER_MIN),
        "time": pct(TARGET_SECONDS, time_s) if time_s == time_s and time_s > 1 else 0.0,
    }
    if expected > 0:
        parts["station"] = pct(station_pts, expected)
    if no_coins:
        del parts["coins"]
        if ice_total > 0:
            cleared = len([r for r in rows if r["event"].startswith("obstacle_cleared")])
            parts["obstacles"] = pct(cleared, ice_total)
    p1, p2, p3 = ev("score_parts"), ev("score_parts2"), ev("score_parts3")
    if p1 and p2 and p3:  # logged by the game at the finish
        parts = {"coins": num(p1[0]["value"]), "station": num(p1[0]["value2"]), "curls": num(p2[0]["value"]),
                 "rowing": num(p2[0]["value2"]), "intensity": num(p3[0]["value"]), "time": num(p3[0]["value2"])}
        if no_coins:
            first = parts.pop("coins")
            if ice_total > 0:
                parts["obstacles"] = first
    logged = ev("score")
    score = num(logged[0]["value"]) if (logged and marker) else sum(parts.values()) / len(parts)
    return {
        "course": course, "score": score if fin else float("nan"), "parts": parts, "too_fast": len(ev("rep_rejected")),
        "path": path, "stamp": stamp_of(path), "rows": rows,
        "finished": bool(fin), "time": num(fin[0]["value"]) if fin else float("nan"),
        "coins": len(ev("coin")), "strokes": len(ev("row")), "curls": len(ev("curl")),
        "shots": made + missed, "made": made,
        "top_speed": max(speeds) if speeds else float("nan"),
        "kcal": num(ticks[-1]["value2"]) if ticks else float("nan"),
        "watts": st.mean(watts) if watts else float("nan"),
        "mass": num(picks[0]["value"]) if picks else float("nan"),
        "mode": MODES.get(int(num(modes[-1]["value"], -1)), "") if modes else "",
        "launches": len(ev("launch")),
    }


def read_ghost(path):
    samples, finish = [], float("nan")
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line or line.startswith("t,"):
                continue
            p = line.split(",")
            if line.startswith("#finish"):
                finish = num(p[1]) if len(p) > 1 else finish
                continue
            if len(p) >= 4:
                samples.append((num(p[0]), num(p[1]), num(p[2]), num(p[3])))
    return {"path": path, "stamp": stamp_of(path), "samples": samples, "finish": finish}


def speed_series(samples, smooth_s=1.0, every_s=0.5):
    """Horizontal speed of the head over time, smoothed over ~1 s, one point per 0.5 s."""
    pts = []
    for (t0, x0, _, z0), (t1, x1, _, z1) in zip(samples, samples[1:]):
        if t1 > t0:
            pts.append(((t0 + t1) / 2, math.hypot(x1 - x0, z1 - z0) / (t1 - t0)))
    out, nxt = [], 0.0
    for i, (t, _) in enumerate(pts):
        if t < nxt:
            continue
        window = [v for (tt, v) in pts[max(0, i - 15): i + 15] if abs(tt - t) <= smooth_s / 2]
        out.append((t, min(st.mean(window), 15.0)))
        nxt = t + every_s
    return out


# ---------------------------------------------------------------- SVG charts

def nice_ticks(lo, hi, n=5):
    if hi <= lo:
        hi = lo + 1
    raw = (hi - lo) / n
    mag = 10 ** math.floor(math.log10(raw))
    step = next(m * mag for m in (1, 2, 2.5, 5, 10) if m * mag >= raw)
    start = math.floor(lo / step) * step
    ticks, v = [], start
    while v <= hi + step * 0.001:
        ticks.append(round(v, 6))
        v += step
    if ticks[-1] < hi:
        ticks.append(round(ticks[-1] + step, 6))
    return ticks


def fmt(v):
    return f"{v:,.0f}" if abs(v) >= 100 or float(v).is_integer() else f"{v:,.1f}"


def line_chart(series, xlabel, ylabel, width=660, height=250, y_from_zero=True, dots=False, desc=""):
    """series: [{name, var, points:[(x,y)], tip:fn(x,y)->str}] -> SVG. One y-axis; direct end labels."""
    ml, mr, mt, mb = 52, 118, 14, 42
    allx = [x for s in series for x, _ in s["points"]]
    ally = [y for s in series for _, y in s["points"]]
    if not allx:
        return '<p class="empty">No data yet.</p>'
    xt = nice_ticks(min(allx), max(allx))
    yt = nice_ticks(0 if y_from_zero else min(ally), max(ally))
    X = lambda x: ml + (x - xt[0]) / (xt[-1] - xt[0]) * (width - ml - mr)
    Y = lambda y: height - mb - (y - yt[0]) / (yt[-1] - yt[0]) * (height - mt - mb)
    o = [f'<svg viewBox="0 0 {width} {height}" role="img" aria-label="{html.escape(desc)}" class="chart">']
    for y in yt:  # recessive hairline grid + y tick labels
        o.append(f'<line x1="{ml}" x2="{width - mr}" y1="{Y(y):.1f}" y2="{Y(y):.1f}" class="grid"/>')
        o.append(f'<text x="{ml - 8}" y="{Y(y) + 4:.1f}" class="tick" text-anchor="end">{fmt(y)}</text>')
    for x in xt:
        o.append(f'<text x="{X(x):.1f}" y="{height - mb + 16}" class="tick" text-anchor="middle">{fmt(x)}</text>')
    o.append(f'<text x="{(ml + width - mr) / 2:.0f}" y="{height - 6}" class="axis" text-anchor="middle">{html.escape(xlabel)}</text>')
    o.append(f'<text x="14" y="{(mt + height - mb) / 2:.0f}" class="axis" text-anchor="middle" '
             f'transform="rotate(-90 14 {(mt + height - mb) / 2:.0f})">{html.escape(ylabel)}</text>')
    label_ys = []
    for s in series:
        pts = sorted(s["points"])
        if not dots and len(pts) > 1:
            d = " ".join(f'{"M" if i == 0 else "L"}{X(x):.1f},{Y(y):.1f}' for i, (x, y) in enumerate(pts))
            o.append(f'<path d="{d}" class="line" style="stroke:var({s["var"]})"/>')
        step = max(1, len(pts) // 120)
        for i, (x, y) in enumerate(pts):  # dots (or hover targets on a line)
            tip = html.escape(s["tip"](x, y))
            if dots:
                o.append(f'<circle cx="{X(x):.1f}" cy="{Y(y):.1f}" r="4" class="dot" style="fill:var({s["var"]})"><title>{tip}</title></circle>')
            elif i % step == 0 or i == len(pts) - 1:
                o.append(f'<circle cx="{X(x):.1f}" cy="{Y(y):.1f}" r="9" class="hit"><title>{tip}</title></circle>')
        if not dots and pts:  # end dot with a surface ring, and a direct label
            ex, ey = pts[-1]
            o.append(f'<circle cx="{X(ex):.1f}" cy="{Y(ey):.1f}" r="4" class="dot" style="fill:var({s["var"]})"/>')
            ly = Y(ey) + 4
            while any(abs(ly - u) < 14 for u in label_ys):
                ly += 14
            label_ys.append(ly)
            o.append(f'<text x="{X(ex) + 10:.1f}" y="{ly:.1f}" class="label">{html.escape(s["name"])}</text>')
    o.append("</svg>")
    return "".join(o)


def map_chart(paths, marks, width=660, height=520, desc=""):
    """Top-down paths (x east, z north) at equal scale. paths: [{name,var,pts:[(x,z)]}]; marks: [(x,z,label)]."""
    allx = [x for p in paths for x, _ in p["pts"]] + [m[0] for m in marks]
    allz = [z for p in paths for _, z in p["pts"]] + [m[1] for m in marks]
    if not allx:
        return '<p class="empty">No path recordings yet (they start with the build of 11 Dec).</p>'
    m = 30
    span = max(max(allx) - min(allx), max(allz) - min(allz)) or 1
    s = min((width - 2 * m) / (max(allx) - min(allx) or 1), (height - 2 * m) / (max(allz) - min(allz) or 1))
    X = lambda x: m + (x - min(allx)) * s
    Z = lambda z: height - m - (z - min(allz)) * s
    o = [f'<svg viewBox="0 0 {width} {height}" role="img" aria-label="{html.escape(desc)}" class="chart">']
    # Boxes already taken (every marker, then each label as it's placed): labels avoid all of them.
    placed = [(X(x) - 5, X(x) + 5, Z(z) + 4) for (x, z, _) in marks]
    for (x, z, lab) in marks:
        o.append(f'<rect x="{X(x) - 4:.1f}" y="{Z(z) - 4:.1f}" width="8" height="8" rx="2" class="mark"><title>{html.escape(lab)}</title></rect>')
        w = 6.5 * len(lab)
        # Try right, left, above, below; take the first spot that doesn't overlap a label already placed.
        spots = [(X(x) + 8, Z(z) + 4), (X(x) - 8 - w, Z(z) + 4), (X(x) - w / 2, Z(z) - 10), (X(x) - w / 2, Z(z) + 18)]
        free = lambda sx, sy: not any(abs(sy - py) < 13 and sx < px1 and sx + w > px0 for (px0, px1, py) in placed)
        sx, sy = next((s for s in spots if free(*s)), spots[-1])
        o.append(f'<text x="{sx:.1f}" y="{sy:.1f}" class="tick">{html.escape(lab)}</text>')
        placed.append((sx, sx + w, sy))
    for p in paths:
        pts = p["pts"][:: max(1, len(p["pts"]) // 900)]
        if len(pts) < 2:
            continue
        d = " ".join(f'{"M" if i == 0 else "L"}{X(x):.1f},{Z(z):.1f}' for i, (x, z) in enumerate(pts))
        o.append(f'<path d="{d}" class="line" style="stroke:var({p["var"]})"><title>{html.escape(p["name"])}</title></path>')
        ex, ez = pts[-1]
        o.append(f'<circle cx="{X(ex):.1f}" cy="{Z(ez):.1f}" r="4" class="dot" style="fill:var({p["var"]})"/>')
    o.append(f'<text x="{width - m}" y="{height - 8}" class="tick" text-anchor="end">north is up · {span:,.0f} m across</text>')
    o.append("</svg>")
    return "".join(o)


# ---------------------------------------------------------------- the page

CSS = """
.viz-root{color-scheme:light;--surface-1:#ffffff;--surface-2:#f6f6f4;--text-primary:#191919;--text-secondary:#666666;
 --grid:#e6e6e6;--mark:#b5b5b5;--series-1:#257de0;--series-2:#f47230;
 font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;background:var(--surface-2);color:var(--text-primary);margin:0;padding:24px}
@media (prefers-color-scheme:dark){:root:where(:not([data-theme="light"])) .viz-root{color-scheme:dark;--surface-1:#191919;--surface-2:#111111;
 --text-primary:#efefef;--text-secondary:#9c9c9c;--grid:#2e2e2e;--mark:#5a5a5a;--series-1:#338ced;--series-2:#e76624}}
:root[data-theme="dark"] .viz-root{color-scheme:dark;--surface-1:#191919;--surface-2:#111111;--text-primary:#efefef;
 --text-secondary:#9c9c9c;--grid:#2e2e2e;--mark:#5a5a5a;--series-1:#338ced;--series-2:#e76624}
h1{font-size:22px;margin:0 0 4px} .sub{color:var(--text-secondary);margin:0 0 20px;font-size:14px}
.tiles{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:12px;margin-bottom:20px}
.tile{background:var(--surface-1);border-radius:10px;padding:14px 16px}
.tile .label{font-size:13px;color:var(--text-secondary)} .tile .value{font-size:30px;font-weight:600;margin-top:4px}
.tile .note{font-size:12px;color:var(--text-secondary);margin-top:2px}
.grid2{display:grid;grid-template-columns:repeat(auto-fit,minmax(560px,1fr));gap:16px}
.card{background:var(--surface-1);border-radius:10px;padding:16px 18px;margin-bottom:16px}
.card h2{font-size:15px;margin:0 0 2px} .card p.what{font-size:13px;color:var(--text-secondary);margin:0 0 10px}
svg.chart{width:100%;height:auto;display:block}
.grid{stroke:var(--grid);stroke-width:1} .tick{fill:var(--text-secondary);font-size:11px} .axis{fill:var(--text-secondary);font-size:12px}
.label{fill:var(--text-primary);font-size:12px;font-weight:600} .line{fill:none;stroke-width:2;stroke-linejoin:round;stroke-linecap:round}
.dot{stroke:var(--surface-1);stroke-width:2} .hit{fill:transparent} .hit:hover{fill:var(--grid)} .mark{fill:var(--mark)}
.key{display:inline-block;width:10px;height:10px;border-radius:50%;margin-right:6px;vertical-align:middle}
table{border-collapse:collapse;width:100%;font-size:13px} th,td{padding:6px 8px;text-align:right;border-bottom:1px solid var(--grid)}
th:first-child,td:first-child{text-align:left} th{color:var(--text-secondary);font-weight:500}
.empty{color:var(--text-secondary);font-size:13px}
"""


def tile(label, value, note=""):
    return f'<div class="tile"><div class="label">{html.escape(label)}</div><div class="value">{html.escape(value)}</div>' \
           + (f'<div class="note">{html.escape(note)}</div>' if note else "") + "</div>"


def mmss(sec):
    return "–" if sec != sec else f"{int(sec // 60)}:{int(sec % 60):02d}"


def build(watch=False):
    runs = [r for r in (read_workout(p) for p in sorted(glob.glob(os.path.join(LOGS, "workout_*.csv")))) if r]
    ghosts = [read_ghost(p) for p in sorted(glob.glob(os.path.join(LOGS, "ghost_run_*.csv")))]
    latest = runs[-1] if runs else None
    # The best run to compare with: the best-scoring finished run on the SAME course version (as in the game).
    best_file = os.path.join(LOGS, f'ghost_best_{latest["course"]}.csv') if latest else ""
    best = read_ghost(best_file) if best_file and os.path.exists(best_file) else None
    if best is not None and best["finish"] != best["finish"]:
        best = None
    # The ghost recording of the latest run starts within 30 minutes after the app started.
    latest_ghost = None
    if latest and latest["stamp"]:
        after = [g for g in ghosts if g["stamp"] and 0 <= (g["stamp"] - latest["stamp"]).total_seconds() <= 1800]
        latest_ghost = after[0] if after else None

    done = [r for r in runs if r["finished"]]
    best_time = min((r["time"] for r in done), default=float("nan"))
    same_course = [r for r in done if latest and r["course"] == latest["course"]]
    best_score = max((r["score"] for r in same_course), default=float("nan"))

    parts = [f'<!doctype html><html><head><meta charset="utf-8"><title>VR parkour workout dashboard</title>'
             + ('<meta http-equiv="refresh" content="15">' if watch else "")
             + f'<style>{CSS}</style></head><body class="viz-root">',
             '<h1>VR parkour: workout dashboard</h1>',
             f'<p class="sub">{len(runs)} runs logged, {len(done)} finished. Updated {dt.datetime.now():%d %b %Y, %H:%M:%S}'
             + (" · refreshing every 15 s" if watch else "") + "</p>"]

    if latest:
        t = latest["time"]
        parts.append('<div class="tiles">' + "".join([
            tile("Latest score", "–" if latest["score"] != latest["score"] else f'{latest["score"]:,.0f}',
                 f'{mmss(t)} · {latest["stamp"]:%d %b, %H:%M}' if latest["stamp"] and t == t else "not finished"),
            tile("Best score, this course", "–" if best_score != best_score else f"{best_score:,.0f}",
                 f'course {latest["course"]}, {len(same_course)} finished run' + ("" if len(same_course) == 1 else "s")),
            tile("Coins", f'{latest["coins"]}', f'of {COINS_ON_COURSE}'),
            tile("Rowing strokes", f'{latest["strokes"]}'),
            tile("Curls", f'{latest["curls"]}', f'{latest["mass"]:.0f} kg dumbbell' if latest["mass"] == latest["mass"] else ""),
            tile("Calories", "–" if latest["kcal"] != latest["kcal"] else f'{latest["kcal"]:.0f} kcal', "estimate from activity type"),
            tile("Rowing power", "–" if latest["watts"] != latest["watts"] else f'{latest["watts"]:.0f} W', "game value, rowing-machine formula"),
            tile("Station task", f'{latest["made"]} of {latest["shots"]}' if latest["shots"] else "–", "baskets or locks"),
        ]) + "</div>")

    # Score per finished run (the combined "best"); runs before the score existed are scored from their logs.
    pts = [(i + 1, r["score"]) for i, r in enumerate(done)]
    tip = lambda x, y: (f'Run {int(x)}: score {y:,.0f} of 100 ('
                        + ", ".join(f'{k} {v:.0f}' for k, v in done[int(x) - 1]["parts"].items())
                        + f'), {mmss(done[int(x) - 1]["time"])}, course {done[int(x) - 1]["course"]}'
                        + (f' ({done[int(x) - 1]["stamp"]:%d %b %H:%M})' if done[int(x) - 1]["stamp"] else ""))
    chart_time = line_chart([{"name": "score", "var": "--series-1", "points": pts, "tip": tip}],
                            "finished run (in order)", "score (of 100)", desc="Score per finished run")

    # Speed through the course: latest vs best.
    sp = []
    if latest_ghost:
        sp.append({"name": "latest run", "var": "--series-1", "points": speed_series(latest_ghost["samples"]),
                   "tip": lambda x, y: f"latest run, {x:.0f} s: {y:.1f} m/s"})
    if best and best is not latest_ghost and best["path"] != (latest_ghost or {}).get("path"):
        sp.append({"name": f'best run ({best["finish"]:.0f} s)', "var": "--series-2", "points": speed_series(best["samples"]),
                   "tip": lambda x, y: f"best run, {x:.0f} s: {y:.1f} m/s"})
    chart_speed = line_chart(sp, "course time (s)", "speed (m/s)", desc="Speed through the course, latest vs best") if sp else \
        '<p class="empty">Speed traces come from the ghost recordings, which start with the build of 11 Dec.</p>'

    # The dumbbell: lifting speed per curl, felt weight over time.
    reps, felt = [], []
    if latest:
        for r in latest["rows"]:
            tt = num(r.get("run_time_s"))
            if r["event"] == "rep":
                reps.append((tt, num(r["value"]), num(r["value2"])))
            if r["event"] == "tick" and r.get("felt_weight") not in (None, ""):
                felt.append((tt, 100 * num(r["felt_weight"])))
    chart_reps = line_chart([{"name": "curls", "var": "--series-1", "points": [(x, y) for x, y, _ in reps],
                              "tip": lambda x, y: next((f"{x:.0f} s: lifting speed {y:.2f} m/s, slowed {100 * l:.0f}%"
                                                        for (a, b, l) in reps if a == x and b == y), f"{y:.2f} m/s")}],
                            "course time (s)", "lifting speed (m/s)", dots=True, desc="Lifting speed of each curl") if reps else \
        '<p class="empty">No measured curls in the latest run (curl speed is logged from the build of 11 Dec).</p>'
    chart_felt = line_chart([{"name": "felt weight", "var": "--series-1", "points": felt,
                              "tip": lambda x, y: f"{x:.0f} s: felt weight {y:.0f}%"}],
                            "course time (s)", "felt weight (%)", desc="Felt weight of the dumbbell over the run") if felt else ""

    # Map from above.
    marks = []
    if os.path.exists(LAYOUT):
        with open(LAYOUT, newline="", encoding="utf-8") as f:
            for r in csv.DictReader(f):
                if r["kind"] == "station":
                    marks.append((num(r["x"]), num(r["z"]), "station " + r["name"][-1]))
                elif r["kind"] == "banner" and r["name"] in ("StartBanner", "FinalBanner"):
                    marks.append((num(r["x"]), num(r["z"]), "start" if r["name"] == "StartBanner" else "finish"))
    paths = []
    if best:
        paths.append({"name": f'best run ({best["finish"]:.0f} s)', "var": "--series-2", "pts": [(x, z) for _, x, _, z in best["samples"]]})
    if latest_ghost and (not best or latest_ghost["path"] != best["path"]):
        paths.append({"name": "latest run", "var": "--series-1", "pts": [(x, z) for _, x, _, z in latest_ghost["samples"]]})
    chart_map = map_chart(paths, marks, desc="Paths from above, latest vs best")

    key = lambda var, name: f'<span class="key" style="background:var({var})"></span>{html.escape(name)}'
    legend = " &nbsp; ".join(key(p["var"], p["name"]) for p in paths)

    parts.append('<div class="grid2">')
    parts.append(f'<div class="card"><h2>Score per finished run</h2><p class="what">The average of six parts, each a % of its '
                 f'target (at most {PART_CAP:.0f}): ice obstacles cleared (until 29 Dec: coins collected); station trials (a lock = 50 + up to 50 for accuracy); '
                 f'{TARGET_CURLS_10KG:.0f} good 10 kg curls (a too-fast curl takes off a third of one); {TARGET_STROKES:.0f} strokes; '
                 f'{TARGET_KCAL_PER_MIN} kcal per minute; time = 100 x {TARGET_SECONDS:.0f} s / your time. 100 = every target met. '
                 f'Runs before 11 Dec have no calorie data. Hover a point for the parts.</p>{chart_time}</div>')
    parts.append(f'<div class="card"><h2>Speed through the course</h2><p class="what">Head speed from the ghost recordings, smoothed over 1 s.</p>{chart_speed}</div>')
    parts.append(f'<div class="card"><h2>The dumbbell: lifting speed per curl</h2><p class="what">Curls slow down as you tire. '
                 f'Fatigue mode: {html.escape(latest["mode"] or "not logged") if latest else "-"}.</p>{chart_reps}'
                 + (f'<h2 style="margin-top:14px">Felt weight</h2><p class="what">100% = the dumbbell as picked. '
                    f'It changes with your slowdown, depending on the fatigue mode.</p>{chart_felt}' if chart_felt else "") + "</div>")
    parts.append(f'<div class="card"><h2>Your path from above</h2><p class="what">{legend or "No recordings yet."}</p>{chart_map}</div>')
    parts.append("</div>")

    # Table view of every run.
    rows_html = []
    for r in reversed(runs):
        rows_html.append("<tr>" + "".join(f"<td>{c}</td>" for c in [
            f'{r["stamp"]:%d %b %H:%M}' if r["stamp"] else os.path.basename(r["path"]),
            "–" if r["score"] != r["score"] else f'{r["score"]:,.0f}', html.escape(r["course"]),
            mmss(r["time"]) if r["finished"] else "not finished", r["coins"], r["strokes"], f'{r["curls"]} ({r["too_fast"]} too fast)' if r["too_fast"] else r["curls"],
            f'{r["made"]}/{r["shots"]}' if r["shots"] else "–", r["launches"],
            "–" if r["top_speed"] != r["top_speed"] else f'{r["top_speed"]:.1f}',
            "–" if r["kcal"] != r["kcal"] else f'{r["kcal"]:.0f}',
            "–" if r["watts"] != r["watts"] else f'{r["watts"]:.0f}',
            "–" if r["mass"] != r["mass"] else f'{r["mass"]:.0f}', html.escape(r["mode"] or "–")]) + "</tr>")
    parts.append('<div class="card"><h2>Every run</h2><table><tr><th>Run</th><th>Score</th><th>Course</th><th>Time</th><th>Coins</th><th>Strokes</th>'
                 '<th>Curls</th><th>Station</th><th>Launches</th><th>Top speed (m/s)</th><th>kcal</th><th>Watts</th>'
                 '<th>Dumbbell (kg)</th><th>Fatigue mode</th></tr>' + "".join(rows_html) + "</table></div>")
    parts.append("</body></html>")
    os.makedirs(OUT_DIR, exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("\n".join(parts))
    return OUT


def main():
    watch = "--watch" in sys.argv
    if "--no-pull" not in sys.argv:
        pull_logs()
    path = build(watch)
    print("Dashboard written to", path)
    if "--no-open" not in sys.argv:
        webbrowser.open("file:///" + path.replace("\\", "/"))
    while watch:
        time.sleep(15)
        if pull_logs():
            build(True)
            print(dt.datetime.now().strftime("%H:%M:%S"), "updated")


if __name__ == "__main__":
    main()
