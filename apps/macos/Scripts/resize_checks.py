"""Pure predicates shared by live measurements and read-only diagnosis."""
from bisect import bisect_right
from math import isfinite


def viewport_gaps(ranges):
    """Unobserved half-open intervals on one leg, including both endpoints.

    Supply one revision, column and event kind at a time. A missing draw
    callback can mean cached scrolling, so gaps need visual corroboration.
    """
    if len(ranges) < 3 or any(type(a) is not int or type(b) is not int or not 0 <= a < b
                              for a, b in ranges):
        raise ValueError("缺少首尾、途中样本或有效视口范围")
    left = min(ranges[0][0], ranges[-1][0])
    right = max(ranges[0][1], ranges[-1][1])
    gaps = []
    for start, end in sorted(ranges):
        if start >= right:
            break
        if start > left:
            gaps.append((left, start))
        left = max(left, end)
    return gaps


def visible_attachments(changes, start, end):
    """Recover the initial visible set before counting entries during the leg."""
    if not 0 <= start < end:
        raise ValueError("无效的滚动时间段")
    visible = set()
    previous = 0
    for time, offset, _, zone, *_ in changes:
        if not previous <= time or zone not in (-1, 0, 1, 2):
            raise ValueError("附件状态或时序无效")
        previous = time
        if time > end:
            break
        if zone == 1:
            visible.add(offset)
        elif time <= start:
            visible.discard(offset)
    return visible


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


def release_tail(log):
    """Compare the last live draw with the idle sample before any wheel input."""
    stages, spans = log["stages"], log["spans"]
    draws = stages.get("liveGeometry", [])
    begin = spans.get("dragBegin", [])
    finish = spans.get("resizeFinish", [])
    if not draws or len(begin) != 1 or len(finish) != 1 or stages.get("mdDelta"):
        return False, dict(reason="缺少单次拖动或存在正文输入")
    # The initial window observation also samples the idle scroller.
    frames = [f for f in log["frames"] if f[0] >= begin[0][0]]
    if len(frames) != 1:
        return False, dict(reason="缺少单次松手前后的无输入配对")
    t, y, h, _, height, _, value, _ = draws[-1]
    stamp, top, _, viewport, knob, thumb, phase = frames[0][:7]
    if not (begin[0][0] <= t <= finish[0][0] <= stamp and not phase and h == viewport > 0
            and 0 < knob < 1 and 0 <= thumb <= 1 and 0 <= value <= 1):
        return False, dict(reason="时序、视口或滑块读数无效")
    # The document frame can exceed the scroll range. Infer the released
    # range from the system knob and independently check it against the clip.
    extent = viewport / knob - viewport
    before, after = height - h - y, extent - top
    back = (value - thumb) * 100
    return (abs(top - thumb * extent) <= 1e-5 and -1e-5 <= before <= h and -1e-5 <= after <= h
            and back < 1, dict(before=before, after=after, back=back))


def thumb_residual(a, b):
    """Signed thumb motion after subtracting clip travel on the destination range."""
    return (b[5] - a[5]) - (b[1] - a[1]) / (b[3] / b[4] - b[3])


def _table_handoff(log, first, start, stamp):
    """Compare the last painted line with the sample BEFORE wheel delivery."""
    stages, spans = log["stages"], log["spans"]

    def unknown(reason):
        return dict(status="证据不足", reason=reason)

    begins, ends = spans.get("dragBegin", []), spans.get("dragEnd", [])
    anchors = stages.get("dragAnchor", [])
    paints, ranges = stages.get("livePaint", []), stages.get("liveRange", [])
    if (len(begins) != 1 or len(ends) != 1 or len(anchors) != 1
            or len(paints) != len(ranges) or not paints):
        return unknown("拖动边界、锚点或绘制范围不齐")
    for rows, size in ((begins, 3), (ends, 3), (anchors, 4), (paints, 4), (ranges, 4),
                       (stages.get("anchorOrigin", []), 4), (stages.get("liveAligned", []), 4)):
        if (any(len(r) != size or not all(type(x) in (float, int) and isfinite(x) for x in r)
                for r in rows) or any(a[0] > b[0] for a, b in zip(rows, rows[1:]))):
            return unknown("交接读数无效")
    begin, end = begins[0][0], ends[0][0]
    # A wheel can arrive during live resize. Later draws and dragEnd may
    # already include its motion and cannot serve as the pre-input baseline.
    limit = min(end, stamp)
    live = [(p, r) for p, r in zip(paints, ranges) if begin <= p[0] <= limit]
    if not live:
        return unknown("首滚前无有效绘制")
    paint, viewport = live[-1]
    if (not begin <= anchors[0][0] <= paint[0] <= viewport[0] <= limit
            or not 0 <= viewport[2] < viewport[3] or paint[2] <= 0):
        return unknown("最后绘制缺少同期视口")
    origins = [r for r in stages.get("anchorOrigin", []) if begin <= r[0] <= stamp]
    aligned = [r for r in stages.get("liveAligned", []) if begin <= r[0] <= stamp]
    if len(origins) != len(aligned) or not aligned:
        return unknown("缺少配对的行坐标")
    at = bisect_right([r[0] for r in aligned], paint[0]) - 1
    if at < 0 or abs(aligned[at][3] - paint[3]) > 1:
        return unknown("最后绘制与定位不对应")
    line = origins[at][2]
    if not viewport[2] <= line < viewport[3]:
        return unknown("锚点不在最后绘制范围")
    inset = anchors[0][3]
    # A layout may revise the entire prefix. Compare the same line in
    # viewport coordinates, clamped against the effective scroll extent.
    maximum = first[3] / first[4] - first[3]
    for i in range(at, len(aligned)):
        o, a = origins[i], aligned[i]
        if (o[2] != line or a[2] != paint[2] or o[0] > a[0]
                or (i and o[0] < aligned[i-1][0])):
            return unknown("交接时换行或定位记录不匹配")
        wanted = max(0, o[3] - inset)
        if i == len(aligned) - 1:
            wanted = min(wanted, maximum)
        if abs(wanted - a[3]) > 1:
            return dict(status="跳位", line=line, deltaPt=round(a[3] - wanted, 2))
    delta = first[1] - aligned[-1][3]
    if end <= stamp and aligned[-1][0] > end:
        return unknown("松手后再次定位")
    if end > stamp:
        # With delivery before mouse-up, a subsequent viewport sample must
        # bracket release. Only the already delivered upward motion is legal.
        following = next((r for r in stages["visibleStart"] if r[0] >= end), None)
        if following is None:
            return unknown("早到输入后缺松手视口")
        if not following[3] - 1 <= ends[0][2] <= first[1] + 1:
            return dict(status="跳位", line=line, last=viewport[2], first=start[2])
    shifted = (viewport[2] != start[2] or abs(delta) > 1
               or (end <= stamp and abs(ends[0][2] - first[1]) > 1))
    return dict(status="跳位" if shifted else "通过", line=line, last=viewport[2],
                first=start[2], deltaPt=round(delta, 2))


def table_continuity(approach, log, *, short=False):
    """Controlled equal-height tables only. Visibility is not a screen capture."""
    handoff = None

    def insufficient(reason):
        return False, dict(status="证据不足", reason=reason, handoff=handoff)

    def complete(leg):
        # Finger began/changed/ended, optionally followed by momentum.
        phases = [f[6] for f in leg]
        if 4 not in phases:
            return False
        lift = phases.index(4)
        coast = phases[lift+1:]
        return (phases[0] == 1 and all(p == 2 for p in phases[1:lift])
                and (not coast or (coast[0] == 11 and coast[-1] == 13
                                   and all(p == 12 for p in coast[1:-1]))))

    if (not approach or not log.get("originNS")
            or any(approach.get(k) != log.get(k) for k in ("originNS", "pid", "file"))):
        return insufficient("缺少同会话的拖前记录")
    stages = log["stages"]
    if stages.get("overflow") or approach["stages"].get("overflow"):
        return insufficient("日志溢出")
    if log["spans"].get("jump") or stages.get("mdDelta"):
        return insufficient("期间有其他跳转")
    frames = [f for f in log["frames"] if f[6]]
    starts = stages.get("visibleStart", [])
    inputs = log["spans"].get("input", [])
    if not frames or len(frames) != len(inputs) or len(frames) != len(starts):
        return insufficient("输入、视口采样不齐")
    fingers = [i for i, f in enumerate(frames) if f[6] == 1]
    if not fingers or fingers[0] or (not short and len(fingers) != 2):
        return insufficient("手势边界不完整")
    # Frames and visibleStart are sampled BEFORE delivery. The lift (or
    # momentum end) supplies the position after the final moving input.
    split = fingers[1] if len(fingers) > 1 else len(frames)
    up = frames[:split]
    if not complete(up) or (not short and not complete(frames[split:])):
        return insufficient("手势相位或结束采样不完整")
    limit = split if short else len(frames)
    for i, f in enumerate(frames[:limit]):
        stamp, _, dy = inputs[i]
        if (starts[i][2] < 0 or starts[i][3] != f[1] or f[3] <= 0
                or not 0 < f[4] < 1 or not 0 <= f[5] <= 1
                or not stamp <= starts[i][0] <= f[0] or (i and frames[i-1][0] >= stamp)):
            return insufficient("视口或滑块读数无效")
        if i == 0:
            handoff = _table_handoff(log, f, starts[i], stamp)
        direction = 1 if i < split else -1
        if dy * direction < 0:
            return insufficient("手势中途反向")
        if f[6] in (4, 13) and dy:
            return insufficient("手势结束时仍有输入")
        step = f[1] - frames[i+1][1] if i + 1 < limit else 0
        if max(abs(dy), abs(step)) >= f[3]:
            return insufficient("大步跨屏")
        if abs(step) > abs(dy) + 1 or step * direction < -1:
            return insufficient("位移超出输入，疑似跳转")
        if i + 1 < limit and step == 0 and starts[i][2] != starts[i+1][2]:
            return insufficient("视口未移动时逻辑位置改变")

    offsets = [p[2] for p in starts[:split]]
    lo, hi = offsets[-1], offsets[0]
    if lo >= hi or up[0][1] <= up[-1][1] or (not short and starts[-1][2] < hi):
        return insufficient("未经过可比区间")
    times = [f[0] for f in up]
    turn = frames[split][0] if split < len(frames) else log["frames"][-1][0]
    before, after, seen, heights = set(), set(), {}, set()
    for _, _, offset, height in approach["stages"].get("visible", []):
        if lo <= offset < hi:
            before.add(offset)
            heights.add(height)
    for t, _, offset, height in stages.get("visible", []):
        if t < times[0] or not lo <= offset < hi:
            continue
        if t < turn:
            # One viewport scan visits multiple tables in document order.
            # Only compare first appearances across different input steps.
            seen.setdefault(offset, bisect_right(times, t))
        elif not short:
            after.add(offset)
        else:
            continue
        heights.add(height)
    if not seen or not seen.keys() <= before or (not short and before != after):
        return insufficient("可见表格样本缺失或对照不一致")
    if len(heights) != 1 or min(heights) <= 0:
        return insufficient("表格高度不固定")
    missing = sorted(before - seen.keys(), reverse=True)
    order = [seen[key] for key in sorted(seen, reverse=True)]
    ordered = order == sorted(order) and offsets == sorted(offsets, reverse=True)
    status = "缺口" if missing else "通过" if ordered else "逆序"
    # A range change can leave a residual even with complete table coverage.
    residual = max(abs(thumb_residual(a, b)) for a, b in zip(up, up[1:]))
    # Classify only real window delivery, never a sender sample relative
    # to dragEnd. Older archives have no callback boundaries.
    arrival = None
    finishes = log["spans"].get("resizeFinish", [])
    wheels = log["spans"].get("windowWheelBegin", [])
    if len(finishes) == 1 and wheels and wheels[0][2] > 0:
        end, elapsed, _ = finishes[0]
        t = wheels[0][0]
        arrival = dict(fromEntryMS=round(t - (end - elapsed), 3), fromExitMS=round(t - end, 3))
    overall = status if status != "通过" else handoff["status"]
    return overall == "通过", dict(
        status=overall, interval=status, handoff=handoff, ordered=ordered, arrival=arrival,
        before=len(before), up=len(seen),
        reread=None if short else len(after), missing=missing,
        viewport=offsets[:3], thumbPct=[round(f[5]*100, 2) for f in up[:3]],
        maxThumbResidualPP=round(residual * 100, 3),
        inputPt=[p[2] for p in inputs[:min(split, 3)]],
        maxStepPt=max(abs(a[1] - b[1]) for a, b in zip(up, up[1:])))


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
