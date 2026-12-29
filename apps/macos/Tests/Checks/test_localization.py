"""Offline checks for the two native string tables and their Swift call sites."""
from collections import Counter
import json
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Scripts"))
import clean

# One UTF-8 key/value per line. Parse before loading as a dictionary to catch duplicates.
ENTRY = re.compile(r'\s*"([a-zA-Z][\w.]*)"\s*=\s*("(?:[^"\\]|\\.)*")\s*;\s*')
ARG = re.compile(r'%(?:([1-9]\d*)\$)?(@|ld)')


def table(path):
    values = {}
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        if not line.strip():
            continue
        match = ENTRY.fullmatch(line)
        if not match:
            raise ValueError(f"{path}:{number}: invalid entry")
        key, value = match[1], json.loads(match[2])
        if key in values or not value.strip():
            raise ValueError(f"{path}:{number}: duplicate or empty {key}")
        values[key] = value
    return values


def signature(template):
    stripped = template.replace("%%", "")
    args = ARG.findall(stripped)
    if not args or "%" in ARG.sub("", stripped):
        raise ValueError(f"invalid format: {template}")
    if any(pos for pos, _ in args) and not all(pos for pos, _ in args):
        raise ValueError(f"mixed argument positions: {template}")
    slots = Counter((int(pos) if pos else i, kind) for i, (pos, kind) in enumerate(args, 1))
    if sorted(i for i, _ in slots.elements()) != list(range(1, len(args) + 1)):
        raise ValueError(f"invalid argument positions: {template}")
    return slots


def validate(english, chinese, references):
    for name, values in (("en", english), ("zh-Hans", chinese)):
        if references.keys() != values.keys():
            raise ValueError(f"{name}: missing {references.keys() - values.keys()}, unused {values.keys() - references.keys()}")
    for key, method in references.items():
        if method == "format":
            if signature(english[key]) != signature(chinese[key]):
                raise ValueError(f"{key}: format mismatch")
        elif ARG.search(english[key]) or ARG.search(chinese[key]):
            raise ValueError(f"{key}: unformatted parameter")


class LocalizationTests(unittest.TestCase):
    def test_settings_title_bar(self):
        from localization import title_bar_aligned
        self.assertTrue(title_bar_aligned([29, 29, 29]))
        for centers in ([], [29, 29], [29, 29, 30], [101] * 3, [309] * 3):
            self.assertFalse(title_bar_aligned(centers))

    def test_interrupted_language_run_cleans_private_key(self):
        from settings import settings
        driver = Mock(tmp=Path("glancy-bench-test"))
        with patch("settings.subprocess.run") as run:
            run.return_value.returncode = 0
            with self.assertRaises(InterruptedError):
                settings(driver, scenario=Mock(side_effect=InterruptedError))
        driver.stop.assert_called_once_with()
        commands = [call.args[0] for call in run.call_args_list]
        self.assertIn(["defaults", "delete", "org.glancy.reader.bench", "glancy-bench-test.theme.language"], commands)
        for command, action, domain, key in commands:
            self.assertEqual((command, domain), ("defaults", "org.glancy.reader.bench"))
            self.assertIn(action, ("read", "delete"))
            self.assertTrue(key.startswith("glancy-bench-test.theme"))

    def test_tables(self):
        refs = {}
        for source in (ROOT / "Sources/Glancy").glob("*.swift"):
            text = source.read_text()
            calls = re.findall(r'L10n\.(text|format)\(\s*"([\w.]+)"', text)
            self.assertEqual(len(calls), len(re.findall(r'L10n\.(?:text|format)\(', text)), source)
            for method, key in calls:
                self.assertEqual(refs.setdefault(key, method), method, key)
        paths = [ROOT / "Resources" / (lang + ".lproj/Localizable.strings") for lang in ("en", "zh-Hans")]
        subprocess.run(["/usr/bin/plutil", "-lint", *paths], check=True)
        validate(*map(table, paths), refs)
        print(f"{len(refs)} referenced keys in each table, {list(refs.values()).count('format')} formats")

    def test_invalid_copies(self):
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as tmp:
            path = Path(tmp) / "Localizable.strings"
            original = '"page" = "%@, page %ld";\n'
            for invalid in (original * 2, '"page" = " ";', original.rstrip(';\n')):
                path.write_text(invalid)
                with self.assertRaises(ValueError):
                    table(path)
            en = {"page": "%@, page %ld"}
            refs = {"page": "format"}
            validate(en, {"page": "第 %2$ld 页，%1$@"}, refs)
            for invalid in ("", '"page" = "%@";', '"page" = "%@ %@";', '"page" = "%2$@ %1$ld";',
                            '"page" = "%1$@ %1$ld";', '"page" = "%1$@ %ld";'):
                path.write_text(invalid)
                with self.subTest(entry=invalid), self.assertRaises(ValueError):
                    validate(en, table(path), refs)

    def test_launch_language(self):
        # An isolated command-line bundle exercises Foundation's actual language matching.
        # Both preferences here are process arguments. No defaults are written.
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as tmp:
            contents = Path(tmp) / "LanguageChecks.app/Contents"
            binary = contents / "MacOS/LanguageChecks"
            binary.parent.mkdir(parents=True)
            shutil.copytree(ROOT / "Resources", contents / "Resources")
            (contents / "Info.plist").write_bytes(plistlib.dumps({
                "CFBundleIdentifier": "org.glancy.language-check",
                "CFBundleExecutable": binary.name,
                "CFBundleDevelopmentRegion": "en",
            }))
            main = Path(tmp) / "main.swift"
            main.write_text("""
let saved = ReadingPreferences.language
L10n.apply(saved)
print(L10n.system.rawValue, saved?.rawValue ?? "system", L10n.current.rawValue, L10n.text("menu.file"))
print(L10n.format("sidebar.page", "书 50% %@ 📘", 42))
for choice: AppLanguage? in [.simplifiedChinese, .english, nil] {
    let previous = L10n.current, generation = L10n.generation
    let changed = L10n.apply(choice)
    precondition(changed == (previous != L10n.current))
    precondition(!L10n.apply(choice))
    precondition(L10n.generation == generation + (changed ? 1 : 0))
    print(L10n.current.rawValue, L10n.text("menu.file"), L10n.format("sidebar.page", "📘", 42))
}
""")
            sources = ROOT / "Sources/Glancy"
            subprocess.run(["swiftc", "-module-cache-path", ROOT / ".build/modules", sources / "L10n.swift",
                            sources / "ReadingPreferences.swift", main, "-o", binary], check=True)
            for languages, saved, expected in [
                ("fr", None, "en system en File"),
                ("fr, zh-Hans, en", "bad", "zh-Hans system zh-Hans 文件"),
                ("en, zh-Hans", "zh-Hans", "en zh-Hans zh-Hans 文件"),
                ("zh-Hans, en", "zh-Hans", "zh-Hans zh-Hans zh-Hans 文件"),
                ("zh-Hans", "en", "zh-Hans en en File"),
            ]:
                args = [binary, "-AppleLanguages", f"({languages})"]
                if saved:
                    args.extend(["-reading.language", saved])
                with self.subTest(languages=languages, saved=saved):
                    lines = subprocess.check_output(args, text=True).splitlines()
                    suffix = ", page 42" if expected.endswith("File") else "，第 42 页"
                    zh = "zh-Hans 文件 📘，第 42 页"
                    en = "en File 📘, page 42"
                    system = zh if expected.startswith("zh-Hans ") else en
                    self.assertEqual(lines, [expected, "书 50% %@ 📘" + suffix, zh, en, system])


if __name__ == "__main__":
    unittest.main()
