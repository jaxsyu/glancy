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
