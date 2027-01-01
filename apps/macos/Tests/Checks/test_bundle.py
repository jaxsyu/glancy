"""Offline bundle checks without the app, toolchain or a desktop session."""
from pathlib import Path
import plistlib
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import check_bundle
import clean


class BundleTests(unittest.TestCase):
    def test_brand_resources_and_app_icon(self):
        self.assertEqual(check_bundle.RESOURCES.count("Glancy.icns"), 1)
        self.assertNotIn("Glancy-White.png", check_bundle.RESOURCES)
        source = Path(__file__).resolve().parents[2] / "Info.plist"
        info = dict(check_bundle.identity(source, False))
        self.assertEqual(info.pop("CFBundleIconFile"), "Glancy.icns")
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as folder:
            plist = Path(folder) / "Info.plist"
            for icon in (None, "", "Glancy-White.png"):
                with self.subTest(icon=icon):
                    invalid = info if icon is None else dict(info, CFBundleIconFile=icon)
                    plist.write_bytes(plistlib.dumps(invalid))
                    with self.assertRaisesRegex(ValueError, "CFBundleIconFile"):
                        check_bundle.identity(plist, False)

    def test_localizations_and_development_region(self):
        for language in ("en", "zh-Hans"):
            self.assertIn(language + ".lproj/Localizable.strings", check_bundle.RESOURCES)
        source = Path(__file__).resolve().parents[2] / "Info.plist"
        info = dict(check_bundle.identity(source, False))
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as folder:
            plist = Path(folder) / "Info.plist"
            info["CFBundleDevelopmentRegion"] = "fr"
            plist.write_bytes(plistlib.dumps(info))
            with self.assertRaisesRegex(ValueError, "CFBundleDevelopmentRegion"):
                check_bundle.identity(plist, False)

    def test_project_and_swift_markdown_notices_are_distinct(self):
        for name in ("Glancy-LICENSE.txt", "LICENSE.txt", "NOTICE.txt"):
            with self.subTest(resource=name):
                self.assertEqual(check_bundle.RESOURCES.count(name), 1)

    def test_exact_layout_and_executable_modes(self):
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as folder:
            app = Path(folder) / "中文 空格.app"
            root = app / "Contents"
            binaries = [root / "MacOS/Glancy"] + [root / "Helpers" / h for h in check_bundle.HELPERS]
            resources = [root / "Resources" / f for f in check_bundle.RESOURCES]
            preview = root / check_bundle.PREVIEW
            binaries.extend([preview / "MacOS/GlancyPreview",
                             preview / "XPCServices/GlancyPreviewEngine.xpc/Contents/MacOS/GlancyPreviewEngine",
                             preview / "XPCServices/GlancyPreviewWebImages.xpc/Contents/MacOS/GlancyPreviewWebImages"])
            self.assertCountEqual([str(p.relative_to(root)) for p in binaries], check_bundle.EXECUTABLES)
            resources.extend(preview / f for f in check_bundle.PREVIEW_FILES if preview / f not in binaries)
            for file in binaries + resources + [root / "Info.plist", root / "_CodeSignature/CodeResources"]:
                file.parent.mkdir(parents=True, exist_ok=True)
                file.write_bytes(b"fixture")
            for path in binaries:
                path.chmod(0o755)
            check_bundle.layout(app)
            with self.assertRaisesRegex(ValueError, "unexpected"):
                check_bundle.layout(app, bench=True)
            held = (root / "PlugIns").rename(Path(folder) / "plugins")
            check_bundle.layout(app, bench=True)
            with self.assertRaisesRegex(ValueError, "missing"):
                check_bundle.layout(app)
            held.rename(root / "PlugIns")
            for path in binaries:
                path.chmod(0o644)
                with self.assertRaisesRegex(ValueError, "not executable"):
                    check_bundle.layout(app)
                path.chmod(0o755)
            for path in binaries + resources:
                with self.subTest(file=path.name):
                    saved = path.rename(Path(folder) / "held")
                    with self.assertRaisesRegex(ValueError, "missing"):
                        check_bundle.layout(app)
                    path.touch()
                    with self.assertRaisesRegex(ValueError, "empty"):
                        check_bundle.layout(app)
                    path.unlink()
                    path.symlink_to(saved)
                    with self.assertRaisesRegex(ValueError, "symlink"):
                        check_bundle.layout(app)
                    path.unlink()
                    saved.rename(path)
            (root / "Resources/.hidden").mkdir()
            with self.assertRaisesRegex(ValueError, "unexpected"):
                check_bundle.layout(app)

    def test_markdown_preview_registration(self):
        root = Path(__file__).resolve().parents[2]
        host = check_bundle.identity(root / "Info.plist", False)
        template = plistlib.loads((root / "Preview/Info.plist").read_bytes())
        for key in ("CFBundleShortVersionString", "CFBundleVersion", "LSMinimumSystemVersion"):
            self.assertNotIn(key, template)
            template[key] = host[key]
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as folder:
            plist = Path(folder) / "Info.plist"
            plist.write_bytes(plistlib.dumps(template))
            check_bundle.preview_identity(plist, host)
            for key, value in (("CFBundleVersion", "999999"), ("CFBundleIdentifier", "org.glancy.reader.bench"),
                               ("NSExtension", {}), ("LSEnvironment", {})):
                plist.write_bytes(plistlib.dumps(dict(template, **{key: value})))
                with self.assertRaisesRegex(ValueError, "Quick Look"):
                    check_bundle.preview_identity(plist, host)
            template["NSExtension"]["NSExtensionAttributes"]["QLSupportedContentTypes"].append("com.adobe.pdf")
            plist.write_bytes(plistlib.dumps(template))
            with self.assertRaisesRegex(ValueError, "Quick Look"):
                check_bundle.preview_identity(plist, host)

    @patch("check_bundle.subprocess.check_output")
    @patch("check_bundle.tool")
    def test_preview_and_service_have_no_extra_permissions(self, tool, output):
        folder = Path(__file__).resolve().parents[2] / "Preview"
        read = "com.apple.security.temporary-exception.files."
        prefs = "com.apple.security.temporary-exception.shared-preference.read-only"
        network = "com.apple.security.network.client"
        images = {read + "home-relative-path.read-only": ["/"],
                  read + "absolute-path.read-only": ["/Users/Shared/", "/Volumes/", "/private/tmp/"]}
        sandbox = {"com.apple.security.app-sandbox": True}
        for name, identifier, expected in (
            ("Preview", "org.glancy.reader.preview", {**sandbox, **images, prefs: ["org.glancy.reader"]}),
            ("Engine", "org.glancy.reader.preview.render", sandbox),
            ("WebImages", "org.glancy.reader.preview.web-images", {**sandbox, network: True}),
        ):
            info = {"CFBundleIdentifier": identifier}
            tool.return_value = "Signature=adhoc\nIdentifier=" + identifier
            output.return_value = (folder / (name + ".entitlements")).read_bytes()
            self.assertEqual(plistlib.loads(output.return_value), expected)
            check_bundle.sandboxed(Path("fixture"), info)
            wrong_target = sandbox if expected != sandbox else {**sandbox, **images}
            forbidden = [wrong_target, {**expected, "com.apple.security.app-sandbox": False},
                         {**expected, read + "absolute-path.read-only": ["/"]},
                         {**expected, read + "home-relative-path.read-write": ["/"]},
                         {**expected, prefs: ["org.glancy.reader", "org.other"]},
                         {**expected, network: network not in expected}]
            if prefs in expected:
                forbidden.append({**sandbox, **images})
            else:
                forbidden.append({**expected, **images})
            for permission in ("network.server", "files.user-selected.read-only", "inherit"):
                forbidden.append({**expected, "com.apple.security." + permission: True})
            for invalid in forbidden:
                output.return_value = plistlib.dumps(invalid)
                with self.subTest(service=name, invalid=invalid), self.assertRaisesRegex(ValueError, "permissions"):
                    check_bundle.sandboxed(Path("fixture"), info)

    @patch("check_bundle.binary")
    @patch("check_bundle.sandboxed")
    def test_private_service_identity(self, sandboxed, binary):
        root = Path(__file__).resolve().parents[2]
        host = check_bundle.identity(root / "Info.plist", False)
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as folder:
            bundle = Path(folder)
            plist = bundle / "Info.plist"
            for service, suffix in (("Engine", "render"), ("WebImages", "web-images")):
                data = plistlib.loads((root / "Preview" / (service + ".plist")).read_bytes())
                for key in ("CFBundleShortVersionString", "CFBundleVersion", "LSMinimumSystemVersion"):
                    self.assertNotIn(key, data)
                    data[key] = host[key]
                plist.write_bytes(plistlib.dumps(data))
                name = "GlancyPreview" + service
                identifier = "org.glancy.reader.preview." + suffix
                path = check_bundle.preview_service(bundle, host, name, identifier)
                self.assertEqual(path, bundle / "MacOS" / name)
                sandboxed.assert_called_with(bundle.parent, data)
                binary.assert_called_with(path, host["LSMinimumSystemVersion"])
                for key, value in (("CFBundleIdentifier", "org.other"), ("CFBundleVersion", "999999"),
                                   ("CFBundleExecutable", "Glancy"), ("XPCService", {}), ("LSEnvironment", {})):
                    plist.write_bytes(plistlib.dumps(dict(data, **{key: value})))
                    with self.subTest(service=service, key=key), self.assertRaisesRegex(ValueError, "service"):
                        check_bundle.preview_service(bundle, host, name, identifier)

    def test_macos_deployment_and_runtime_paths(self):
        commands = """Load command 0
      cmd LC_BUILD_VERSION
 platform 1
    minos 13.0
Load command 1
      cmd LC_LOAD_DYLINKER
     name /usr/lib/dyld (offset 12)
Load command 2
      cmd LC_LOAD_WEAK_DYLIB
     name /usr/lib/libSystem.B.dylib (offset 24)
"""
        self.assertEqual(check_bundle.load_commands(commands, "13.0"), (["/usr/lib/libSystem.B.dylib"], []))
        for path in ("@rpath/other.dylib", "/opt/homebrew/lib/local.dylib", "/usr/lib/../../tmp/test.dylib",
                     "/Applications/Developer Tools/lib.dylib", "libLocal.dylib"):
            with self.subTest(path=path), self.assertRaisesRegex(ValueError, "LC_LOAD_WEAK_DYLIB"):
                check_bundle.load_commands(commands.replace("/usr/lib/libSystem.B.dylib", path), "13.0")
        with self.assertRaisesRegex(ValueError, "minos"):
            check_bundle.load_commands(commands.replace("minos 13.0", "minos 14.0"), "13.0")
        with self.assertRaisesRegex(ValueError, "platform|macOS"):
            check_bundle.load_commands(commands.replace("platform 1", "platform 2"), "13.0")
        for command in ("LC_RPATH\n path /tmp/dev (offset 12)", "LC_DYLD_ENVIRONMENT"):
            with self.assertRaisesRegex(ValueError, "unexpected"):
                check_bundle.load_commands(commands + "Load command 3\n cmd " + command, "13.0")


if __name__ == "__main__":
    unittest.main()
