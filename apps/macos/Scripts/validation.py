"""Selection, local evidence and timing for the two foreground Bench suites."""
import argparse
from dataclasses import dataclass
import hashlib
import json
import os
import platform
import shutil
import subprocess
import sys
import time
from typing import Callable

from bench import ROOT, Driver, info, workspace
import clean


@dataclass(frozen=True)
class Case:
    name: str
    seconds: int  # planning estimate, never a timeout
    purpose: str
    run: Callable
    optional: bool = False


def options(parser):
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--list", action="store_true", help="列出用例，不启动应用")
    mode.add_argument("--plan", action="store_true", help="按原顺序预览，不启动应用")
    mode.add_argument("--reuse", action="store_true", help="已核对同机同环境，仅查找等价的定向成功记录")
    select = parser.add_mutually_exclusive_group()
    select.add_argument("--case", action="append", default=[], help="精确用例名，可重复指定")
    select.add_argument("--level", choices=("L1", "L2", "L3"), help="该组的快速、候选或完整范围")


@dataclass
class Plan:
    group: str
    cases: list
    omitted: list

    @property
    def names(self):
        return [c.name for c in self.cases]


def select(parser, args, group, cases, daily, candidate):
    controls = getattr(args, "controls", False)
    if controls and (args.case or args.level in ("L1", "L2")):
        parser.error("--controls 用于完整滚动组，定向对照请直接指定 control-* 用例")
    names = [c.name for c in cases]
    targeted = bool(args.case or args.level in ("L1", "L2"))
    requested = args.case or {"L1": daily, "L2": candidate}.get(args.level)
    if not targeted:
        requested = [c.name for c in cases if not c.optional or controls or (args.list and not args.level)]
    unknown = set(requested) - set(names)
    if not requested or unknown or len(set(requested)) != len(requested):
        parser.error(f"请选择非空、互异的有效用例 {sorted(unknown)}，可用 --list 查看")
    plan = Plan(group + ("-selected" if targeted else ""), [c for c in cases if c.name in requested],
                [n for n in names if n not in requested])
    if args.list or args.plan:
        print(f"{plan.group} · {'系统边缘拖动，需要 GLANCY_BENCH_DRAG=1' if group == 'live-resize' else 'Bench 前台窗口内输入'}")
        for case in plan.cases:
            print(f"  {case.name:24} ~{case.seconds:2}s  {case.purpose}" + ("（可选）" if case.optional else ""))
        print(f"共 {len(plan.cases)} 项，预计打开 {len(plan.cases)} 次，前台约 {sum(c.seconds for c in plan.cases)} 秒。"
              "仅预览，未执行。")
        parser.exit()
    if args.reuse:
        if not targeted:
            parser.error("复用限于 --case 或 L1/L2，完整验收请按原要求执行")
        reuse(plan, parser)
        parser.exit()
    if not __debug__:
        parser.error("需要启用 Python 断言")
    return plan


def digest(path):
    value = hashlib.sha256()
    if path.is_symlink() or not path.exists():
        raise ValueError("输入缺失或含间接路径")
    for file in sorted(path.rglob("*")) if path.is_dir() else [path]:
        if file.is_symlink():
            raise ValueError("拒绝间接路径")
        if file.is_file() and "__pycache__" not in file.parts:
            value.update(str(file.relative_to(path)).encode() + b"\0")
            value.update(hashlib.sha256(file.read_bytes()).digest())
    return value.hexdigest()


def file_inputs(driver=None):
    """Hash staged Bench and fixtures before the cases add generated samples."""
    docs = ROOT.parents[1] / "docs"
    try:
        return dict(release=digest(ROOT / "out/Glancy.app"),
                    bench=digest(driver.app if driver else ROOT / "out/GlancyBench.app"),
                    fixtures=digest(driver.data if driver else ROOT / "fixtures"),
                    scripts=digest(ROOT / "Scripts"), samples=digest(docs / "design/samples"),
                    architecture=digest(docs / "Glancy_架构设计.md"))
    except (ValueError, OSError):
        return None


def identity(plan):
    """Conservative exact match only. Never store environment values or device identifiers."""
    inputs = file_inputs()
    if not inputs:
        return None
    try:
        env = {k: v for k, v in os.environ.items()
               if (k.startswith("GLANCY_") and k != "GLANCY_BENCH_DRAG") or k in ("DEVELOPER_DIR", "SDKROOT", "LANG", "LC_ALL")}
        conditions = [plan.group, plan.names, env, sys.version, platform.machine(), platform.mac_ver()[0],
                      info(["sw_vers", "-buildVersion"]), info(["swiftc", "-version"]),
                      info(["sysctl", "-n", "machdep.cpu.brand_string", "hw.memsize"]),
                      info(["pmset", "-g", "custom"]), info(["pmset", "-g", "batt"]).splitlines()[:1]]
        return dict(**inputs, conditions=hashlib.sha256(json.dumps(conditions, sort_keys=True).encode()).hexdigest())
    except (ValueError, OSError, subprocess.CalledProcessError):
        return None  # Losing reuse eligibility must not prevent a fresh Bench measurement.


def latest(root, group):
    passed, failed = root / group, root / (group + ".failed")
    pending = root / ("." + group + ".pending")
    if pending.exists() or any(p.is_symlink() for p in (passed, failed, pending)):
        raise ValueError("有未完成或间接路径的记录")
    paths = [p for p in (failed, passed) if p.exists()]
    if not paths:
        raise ValueError("没有可用记录")
    folder = max(paths, key=lambda p: (p / clean.MARK).lstat().st_mtime_ns)
    status = "failed" if folder == failed else "passed"
    files = clean.verified(folder, status)
    if not files or "validation.json" not in files:
        raise ValueError("缺少分级记录或校验失败")
    summary = json.loads((folder / "validation.json").read_bytes())
    if summary["group"] != group:
        raise ValueError("组名不一致")
    ok = ("raw.jsonl" in files and status == "passed" and summary["status"] == "passed" and bool(summary["cases"])
          and all(case["status"] == "passed" for case in summary["cases"]))
    return ok, summary


def reuse(plan, parser):
    try:
        with clean.locked() as root:
            ok, saved = latest(root, plan.group)
            if (not ok or not clean.reusable(root / plan.group)
                    or [c["case"] for c in saved["cases"]] != plan.names
                    or not saved.get("identity") or saved["identity"] != identity(plan)):
                raise ValueError("最近结果未通过、条件不符或缺少指纹")
    except (OSError, KeyError, TypeError, ValueError) as exc:
        parser.error(f"无法复用，未启动应用。{exc}")
    print(f"复用历史 {plan.group} · {', '.join(plan.names)} · Bench {saved['identity']['bench'][:12]}。"
          "本次前台 0 秒，打开 0 次，无新实测。")


class TimedDriver(Driver):
    """Account for foreground reservations without sampling or delaying app input."""
    foreground = 0.0
    since = None
    opens = trips = legs = 0

    def __init__(self, tmp, output):
        super().__init__(tmp, output)
        self.copies = {}

    def copy_sample(self, source, name):
        shutil.copyfile(source, self.data / name)
        self.copies[name] = source

    def copies_match(self):
        # A source may change just for the copy and be restored before the final check.
        try:
            return all(digest(self.data / name) == digest(source) for name, source in self.copies.items())
        except (ValueError, OSError):
            return False

    def launch(self, *args, **kwargs):
        self.legs = 0
        if kwargs.get("foreground"):
            self.since = time.monotonic()
        result = super().launch(*args, **kwargs)
        self.opens += 1
        return result

    def stop(self, **kwargs):
        try:
            super().stop(**kwargs)
        finally:
            if self.since is not None:
                self.foreground += time.monotonic() - self.since
                self.since = None

    def record(self, name, **fields):
        super().record(name, **fields)
        if name in ("trace", "coast", "chartTravel"):
            first, last = fields["frames"][0], fields["frames"][-1]
            if (first[1] <= 1 and last[1] > 1 and abs(last[1] + last[3] - last[2]) <= 1
                    or abs(first[1] + first[3] - first[2]) <= 1 and first[1] > 1 and last[1] <= 1):
                self.legs += 1
                if self.legs % 2 == 0:
                    self.trips += 1


class Blocked(RuntimeError):
    """Required foreground, permission or environment is unavailable."""


def report(summary):
    cases = summary["cases"]
    states = [f"{label} {sum(c['status'] == key for c in cases)}" for key, label in
              [("passed", "通过"), ("failed", "失败"), ("blocked", "阻塞"), ("skipped", "未执行")]]
    print(f"{summary['group']} {summary['status']} · {' / '.join(states)} · "
          f"总计 {summary['wall']:.2f}s，前台流程 {summary['foreground']:.2f}s，"
          f"打开 {summary['opens']} 次，完整往返 {summary['trips']} 次，未选 {len(summary['omitted'])} 项")


def execute(plan, prepare, finish):
    start = time.monotonic()
    results = [dict(case=name, status="skipped") for name in plan.names]
    with clean.result_dir(plan.group) as output:
        d = None
        status = "blocked"
        key = staged = None
        try:
            with workspace(output) as tmp:
                selected = plan.group.endswith("-selected")
                expected = identity(plan) if selected else None
                d = TimedDriver(tmp, output)
                if selected:
                    staged = file_inputs(d)
                try:
                    prepare(d)
                    status = "failed"
                    for case, result in zip(plan.cases, results):
                        then = time.monotonic()
                        before, opened, trips, failures = d.foreground, d.opens, d.trips, d.failures
                        result["status"] = "failed"
                        try:
                            case.run(d)
                            if failures == d.failures:
                                result["status"] = "passed"
                        except Blocked:
                            result["status"] = "blocked"
                            raise
                        finally:
                            d.stop()
                            result.update(wall=time.monotonic()-then, foreground=d.foreground-before,
                                          opens=d.opens-opened, trips=d.trips-trips)
                            print(f"{case.name} {result['status']} · {result['wall']:.2f}s / 前台 {result['foreground']:.2f}s",
                                  flush=True)
                except Exception as exc:
                    d.record("failure", error=str(exc))
                    raise
                finally:
                    d.stop()
                    finish(d)
                if d.failures:
                    raise SystemExit(1)
                # Keep the run's own fingerprints even when concurrent changes
                # prevent attribution to the current checkout. Never reuse on doubt.
                if (expected and staged and all(expected[k] == v for k, v in staged.items())
                        and staged == file_inputs() and d.copies_match()):
                    key = expected
            status = "passed"
        except Blocked as exc:
            status = "blocked"
            raise SystemExit(f"阻塞，{exc}") from exc
        finally:
            summary = dict(group=plan.group, status=status, cases=results, omitted=plan.omitted, identity=key,
                           staged=staged,
                           wall=time.monotonic()-start, foreground=d.foreground if d else 0,
                           opens=d.opens if d else 0, trips=d.trips if d else 0)
            # Keep raw.jsonl unchanged, in particular the terminal followup "end" record.
            with (output / "validation.json").open("x") as stream:
                json.dump(summary, stream, ensure_ascii=False, indent=2)
            report(summary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="只读汇总各组最近记录，缺少计时或任一失败即返回非零")
    parser.add_argument("groups", nargs="+", choices=clean.TIMED_GROUPS)
    groups = parser.parse_args().groups
    failed = False
    with clean.locked() as root:
        for group in groups:
            try:
                ok, result = latest(root, group)
                print("历史", end=" ")
                report(result)
                failed |= not ok
            except (OSError, ValueError, KeyError, TypeError) as exc:
                print(group, "无有效分级记录", exc)
                failed = True
    sys.exit(int(failed))
