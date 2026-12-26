"""Read-only resize diagnosis. No app, archive imports, simulated events or result writes."""
import argparse
import gzip
import hashlib
import json
import math
from pathlib import Path
import re
import sys
import time
import zlib

from clean import OUT, verified
from resize_checks import adjacent, coverage, first_wrap, release_tail, reversal, table_continuity, thumb_back


def number(text):
    value = float(text)
    if not math.isfinite(value):
        raise ValueError("非有限读数")
    return value


def decode(data):
    return json.loads(data, parse_float=number, parse_constant=number)


def read_file(root, name):
    path = root / name
    if (root.is_symlink() or path.resolve() != root.resolve() / name or path.is_symlink()
            or not path.is_file()):
        raise ValueError(f"证据路径无效 {name}")
    return path.read_bytes()


class Archive:
    def __init__(self, root):
        self.root, self.hashes = root, {}
        for line in read_file(root, "SHA256SUMS").decode().splitlines():
            digest, name = line.split(maxsplit=1)
            if name in self.hashes or not re.fullmatch("[0-9a-f]{64}", digest):
                raise ValueError(f"重复或无效清单项 {name}")
            self.hashes[name] = digest

    def read(self, name):
        data = read_file(self.root, name)
        if hashlib.sha256(data).hexdigest() != self.hashes.get(name):
            raise ValueError(f"校验失败 {name}")
        return gzip.decompress(data) if name.endswith(".gz") else data

    def group(self, group):
        if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]*", group):
            raise ValueError(f"无效组名 {group}")
        logs = [n for n in (group + "/raw.jsonl", group + "/raw.jsonl.gz") if n in self.hashes]
        pattern = re.compile(group + r"/([\w.-]+)/composite\.json")
        routes = sorted(m[1] for name in self.hashes if (m := pattern.fullmatch(name)))
        if len(logs) == 1 and not routes:
            return recordings(self.read(logs[0]))
        if logs or not routes:
            raise ValueError(f"{group} 缺少唯一类型的证据")
        cases, builds = [], set()
        for label in routes:
            if label in (".", ".."):
                raise ValueError("非法子目录")
            prefix = f"{group}/{label}/"
            trace = decode(self.read(prefix + "trace.json.gz"))
            builds.add(trace["binary"])
            frames = decode(self.read(prefix + "composite.json"))
            stamp = trace["origin"] + trace["trace"]["spans"]["retained"][0][0]
            cases.append((label, dict(composite=frames, stamp=stamp)))
        return builds, cases, []


def recordings(raw):
    rows = [decode(line) for line in raw.splitlines() if line.strip()]
    kinds = [row["test"] for row in rows]
    # Bench streams have a terminal summary. Older build/route captures do not.
    if "environment" in kinds:
        if (kinds[0] != "environment" or kinds.count("environment") != 1
                or kinds[-1] != "end" or kinds.count("end") != 1):
            raise ValueError("environment 记录不完整，需要唯一的开头和末行 end 汇总")
        count = rows[-1].get("failedChecks")
        if type(count) is not int or count < 0:
            raise ValueError("end 汇总缺少有效的 failedChecks")
    cases, builds, failures = [], set(), []
    approach = None
    for row in rows:
        kind = row["test"]
        if kind == "approach":
            approach = row["log"]
        if kind in ("environment", "build"):
            builds.add(row.get("sha") or row.get("executable"))
        if row.get("passed") is False or kind == "failure":
            failures.append(kind)
        if kind == "end" and row["failedChecks"] > len(failures):
            failures.append(f"汇总显示 {row['failedChecks']} 项失败")
        if kind == "route":
            label = row["result"]["key"]
        elif kind == "partialReread":
            label = kind + ":" + "+".join(row["legs"])
        elif kind in ("directReread", "shortReread"):
            label = kind
            row.setdefault("approach", approach)
        elif kind in ("markedLastScreen", "plainLastScreen", "wrap-boundary", "release-tail"):
            label = kind
        else:
            continue
        if not isinstance(label, str) or not label.strip():
            raise ValueError("缺少用例名")
        cases.append((label, row))
    return builds, cases, failures


def local(group):
    status = "failed" if group.endswith(".failed") else "passed"
    if group.removesuffix(".failed") not in ("live-resize", "live-resize-selected"):
        raise ValueError("仅支持已归档的 live-resize 结果")
    root = OUT / "tests"
    folder = root / group
    if OUT.is_symlink() or root.is_symlink() or "raw.jsonl" not in (verified(folder, status) or {}):
        raise ValueError(f"结果缺失或已变动 {group}")
    builds, cases, failures = recordings(read_file(folder, "raw.jsonl"))
    if status == "failed" and not failures:
        failures.append("原组未成功完成")
    return builds, cases, failures


def pixels(row):
    # The sampler's clock is shared with the trace in this recording only.
    frames = adjacent(row["composite"], row["stamp"])
    if not frames:
        raise ValueError("缺少切列前后合成采样")
    def describe(frame):
        width, ink, _, top, bottom = frame[2:7]
        if not (top > 61 and bottom < 690 and bottom - top > 4):
            return f"{width:g}pt/滑块不可辨/墨点{ink:g}"
        return f"{width:g}pt/{top:g}–{bottom:g}px/墨点{ink:g}"
    return "独立画面抽样 " + " → ".join(map(describe, frames))


def diagnose(row):
    log = row["log"]
    if row["test"] in ("directReread", "shortReread"):
        short = row["test"] == "shortReread"
        tables_ok, details = table_continuity(row.get("approach"), log, short=short)
        tables = "上滑表格" + details["status"] + " " + json.dumps(details, ensure_ascii=False)
        if short:
            return tables_ok, 0, tables
    for key in ("livePaint", "liveRange", "anchorOrigin", "liveScrollRange"):
        for sample in log["stages"].get(key, []):
            if len(sample) != 4 or any(type(v) not in (int, float) for v in sample):
                raise ValueError(f"无效 {key} 读数")
    ok, counts = coverage(log)
    verdict = "绘制覆盖复核通过" if ok else "绘制覆盖复核失败"
    text = (f"{verdict}  绘制 {counts['frames']} 范围 {counts['ranges']} 缺失 {counts['misses']}  "
            + (" → ".join(f"{w:g}pt/{h:g}pt/{bar*100:.2f}%" for w, h, bar in first_wrap(log))
               or "缺少可靠切列配对"))
    if row["test"] == "directReread":
        text += " " + tables
        ok = ok and tables_ok
    if row["test"] == "release-tail":
        holds, details = release_tail(log)
        text += " 松手距底复核" + ("通过" if holds else "失败") + " " + json.dumps(details, ensure_ascii=False)
        ok = ok and holds
    if row["test"] == "partialReread":
        down = [f for f in log["frames"] if f[6]]
        before = row["approach"]["frames"][-1]
        starts, restores, _ = reversal(before, log["spans"]["dragEnd"][-1], log["stages"]["mdDelta"], down)
        back = thumb_back(down)
        reversed_ok = starts and restores and back < 1
        text += " 折返复核" + ("通过" if reversed_ok else "失败")
        text += f"（起点 {starts} 恢复 {restores} 滑块回退 {back:.3f}pp）"
        ok = ok and reversed_ok
    return ok, counts["frames"], text


def run(args):
    start = time.perf_counter()
    if len(set(args.groups)) != len(args.groups):
        raise ValueError("组名重复")
    load = local if args.local else Archive(args.archive).group
    selected, prior = [], 0
    for group in args.groups:
        builds, cases, failures = load(group)
        if len(builds) != 1 or not cases:
            raise ValueError(f"{group} 缺少用例或唯一构建")
        build, = builds
        if not re.fullmatch("[0-9a-f]{64}", build):
            raise ValueError(f"{group} 无效构建标识")
        print(f"历史 {group}  Bench {build[:12]}  共 {len(cases)} 条")
        for failure in failures:
            print("  保留历史失败", failure)
        prior += len(failures)
        selected.extend((group, label, row) for label, row in cases if not args.case or label in args.case)
    unknown = set(args.case) - {label for _, label, _ in selected}
    if unknown or not selected:
        raise ValueError(f"无效选择 {sorted(unknown)}")
    if args.list or args.plan:
        for group, label, _ in selected:
            print(group, label)
        print(f"只读预览 {len(selected)} 条，未判定。前台 0 秒，打开 0 次。")
        return 0
    failed = frames = composites = 0
    print("绘制读数为视图宽度/文档高度/滑块位置。明细只复算所列指标，原用例整体结论以原始验收为准。"
          "画面独立采样，只读历史，不判定新构建或真人体验。")
    for group, label, row in selected:
        if "composite" in row:
            print(group, label, pixels(row))
            composites += 1
        else:
            ok, count, detail = diagnose(row)
            failed += int(not ok)
            frames += count
            print(group, label, detail)
    print(f"离线轨迹 {len(selected)-composites} 条，绘制 {frames} 次，画面 {composites} 组，"
          f"复核失败 {failed} 条，历史失败标记 {prior} 项，耗时 {time.perf_counter()-start:.3f} 秒。")
    return int(bool(prior or failed))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("groups", nargs="+")
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--archive", type=Path, default=OUT / "tests/d11-16/round10", help="含 SHA256SUMS 的归档")
    source.add_argument("--local", action="store_true", help="读取本地 live-resize 组，可含 -selected 和 .failed")
    parser.add_argument("--case", action="append", default=[], help="精确名称，保留所有同名试次")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--list", action="store_true")
    mode.add_argument("--plan", action="store_true")
    try:
        return run(parser.parse_args(argv))
    except (OSError, ValueError, KeyError, TypeError, IndexError, AttributeError, AssertionError,
            EOFError, zlib.error, OverflowError) as err:
        parser.error(f"无法复核 {err}")


if __name__ == "__main__":
    sys.exit(main())
