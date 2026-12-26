"""Pure predicates shared by live measurements and read-only diagnosis."""


def coverage(log):
    # An aligned scroll offset is insufficient if TextKit is still painting
    # the preceding paragraphs. These samples keep the same reading line.
    stages = log["stages"]
    offsets = {p[2] for p in stages.get("anchorOrigin", [])}
    ranges = stages.get("liveRange", [])
    paints = stages.get("livePaint", [])
    misses = sum(not start <= offset < end for _, _, start, end in ranges for offset in offsets)
    return (len(offsets) == 1 and len(ranges) == len(paints) >= 8 and misses == 0,
            dict(frames=len(paints), ranges=len(ranges), misses=misses))


def thumb_back(down):
    return max((a[5] - b[5]) * 100 for a, b in zip(down, down[1:]))


def reversal(before, released, steps, down):
    # The first command can precede mouse-up. Account for every applied delta.
    assert len(steps) == 10 and all(f[2] == -125 for f in steps)
    early = sum(f[2] for f in steps if f[0] < released[0])
    starts = (down[0][1] > before[3]
              and all(abs(f[3] - (before[1] - 125 * i)) <= 1 for i, f in enumerate(steps))
              and abs(before[1] - down[0][1] - 1250) <= 1)
    restores = abs(released[2] - (before[1] + early)) <= 1 and abs(down[0][2] - before[2]) <= 1
    return starts, restores, early


def adjacent(rows, stamp, clock=lambda row: row[0]):
    """Last sample before the layout switch and up to two following samples."""
    for pos, row in enumerate(rows):
        if clock(row) >= stamp:
            return rows[pos - 1:pos + 2] if pos else []
    return []


def first_wrap(log):
    """Descriptive readings only. Never pair unrelated clocks or bridge gaps."""
    retained = log.get("spans", {}).get("retained", [])
    stages = log["stages"]
    paints, bars = stages.get("livePaint", []), stages.get("liveScrollRange", [])
    if not retained or len(bars) != len(paints):
        return []
    pairs = []
    for draw, bar in adjacent(list(zip(paints, bars)), retained[0][0], lambda pair: pair[0][0]):
        if not (0 <= bar[0] - draw[0] <= 1 and 0 <= bar[3] <= 1 and bar[2] > 0):
            return []
        pairs.append([draw[2], bar[2], bar[3]])
    return pairs


def scroll_range(log):
    """One coherent NSClipView/NSScroller sample per live draw, in points."""
    stages = log["stages"]
    rows = stages.get("liveGeometry", [])
    # ReadingClip is flipped and has no scroll insets. The drawing frame
    # can be larger than the scroll range and must not enter either ratio.
    errors = []
    for row in rows:
        _, y, viewport, origin, height, frame, value, knob = row
        if not (0 < viewport < height <= frame and origin == 0 and 0 <= y <= height - viewport + 1e-6
                and 0 <= value <= 1 and 0 < knob <= 1
                and abs(y - value * (height - viewport)) <= 1e-5
                and abs(viewport - knob * height) <= 1e-5):
            errors.append(row)
    return (not errors and not stages.get("overflow")
            and len(rows) == len(stages.get("livePaint", [])) > 0,
            dict(samples=len(rows), mismatches=len(errors), first=errors[:1]))
