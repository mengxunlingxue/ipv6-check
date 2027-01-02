"""Exercise the release gate without credentials, network access or real uploads."""
import json
import plistlib
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

from script import release


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        (self.folder / release.MAC).write_bytes(b"Mac")
        (self.folder / release.WIN).write_bytes(b"Windows")
        for name, algorithm in release.MANIFESTS.items():
            (self.folder / name).write_bytes(release.manifest(self.folder, algorithm))
        self.draft = dict(tag_name="v1.2.3", target_commitish="commit", draft=True,
                          prerelease=False, assets=[
                              dict(name=f.name, state="uploaded",
                                   digest="sha256:" + release.digest(f.read_bytes()))
                              for f in self.folder.iterdir()
                          ])

    def simulate(self):
        with patch.object(release, "output", side_effect=[
            b"", b"", b'{"databaseId": 42}', json.dumps(self.draft), b""
        ]) as calls:
            self.calls = calls
            release.publish(self.folder, "v1.2.3", "commit", "notes.md")

    def test_publish_pair_from_verified_draft(self):
        self.simulate()
        create = self.calls.call_args_list[1].args
        self.assertIn("--draft", create)
        self.assertEqual([p.name for p in create[-4:]],
                         ["IPv6Check-macOS.dmg", "IPv6Check.exe", "SHA256SUMS.txt", "MD5SUMS.txt"])
        self.assertIn("draft=false", self.calls.call_args.args)

    def test_missing_local_package_stops_before_upload(self):
        for name, other in [(release.MAC, "IPv6Check-Windows.zip"),
                            ("IPv6Check-Windows.zip", release.MAC)]:
            with self.subTest(name=name), tempfile.TemporaryDirectory() as tmp:
                (Path(tmp) / other).touch()
                with self.assertRaisesRegex(SystemExit, name):
                    release.check_packages(Path(tmp), "v1.2.3", 1, "commit")

    def test_repackage_uses_existing_tag_but_publish_requires_new_tag(self):
        with patch.object(release, "output", side_effect=[b"v1.2.3", b"old"]) as cmd:
            self.assertEqual(release.release_commit("v1.2.3", False), "old")
            self.assertEqual(cmd.call_args.args[-1], "refs/tags/v1.2.3^{commit}")
        with patch.object(release, "output", return_value=b"v1.2.3"), self.assertRaises(SystemExit):
            release.release_commit("v1.2.3", True)
        with patch.object(release, "output", side_effect=[b"", b"new"]) as cmd:
            self.assertEqual(release.release_commit("v1.2.4", True), "new")
            self.assertEqual(cmd.call_args.args[-1], "HEAD")

    def test_windows_artifact_is_verified_and_extracted_without_overwriting(self):
        artifact = self.folder / "actions.zip"
        with zipfile.ZipFile(artifact, "w") as archive:
            archive.writestr(release.WIN, b"MZ verified")
        run = dict(path=".github/workflows/windows.yml", conclusion="success", head_sha="commit")
        asset = dict(name="IPv6Check-Windows", digest="sha256:" + release.digest(artifact.read_bytes()))
        args = (self.folder, "v1.2.3", 1, "commit", artifact)
        exe = self.folder / release.WIN
        with patch.object(release, "get", side_effect=lambda url: {"artifacts": [asset]}
                          if url.endswith("/artifacts") else run), \
             patch.object(release, "output", return_value=b'AssemblyVersion("1.2.3.0")'), \
             patch.object(release, "check_dmg"):
            with self.assertRaisesRegex(SystemExit, "differs"):
                release.check_packages(*args)
            self.assertEqual(exe.read_bytes(), b"Windows")
            exe.unlink()
            release.check_packages(*args)
            release.check_packages(*args)
            self.assertEqual(exe.read_bytes(), b"MZ verified")
            sums = (self.folder / "SHA256SUMS.txt").read_text()
            self.assertIn(release.digest(b"MZ verified") + "  IPv6Check.exe", sums)
            self.assertNotIn(".zip", sums)
            md5 = (self.folder / "MD5SUMS.txt").read_text()
            self.assertEqual(md5, "1748c0644a50090814d3e170723ccc5c  IPv6Check-macOS.dmg\n"
                                  "f01c23c75b832558efaaab628110cbc8  IPv6Check.exe\n")
            with patch.dict(run, head_sha="stale"), self.assertRaisesRegex(SystemExit, "commit"):
                release.check_packages(*args)
            with zipfile.ZipFile(artifact, "a") as archive:
                archive.writestr("extra", b"extra")
            with self.assertRaisesRegex(SystemExit, "original Windows Actions ZIP"):
                release.check_packages(*args)
            asset["digest"] = "sha256:" + release.digest(artifact.read_bytes())
            with self.assertRaisesRegex(SystemExit, "only IPv6Check.exe"):
                release.check_packages(*args)

    def test_read_only_image_and_app_are_checked_and_detached(self):
        dmg = self.folder / release.MAC

        def command(*args):
            if args[:2] == ("hdiutil", "attach"):
                self.assertIn("-readonly", args)
                volume = args[args.index("-mountpoint") + 1]
                if with_shortcut:
                    (volume / "Applications").symlink_to("/Applications")
                contents = volume / "IPv6 Check.app" / "Contents"
                contents.mkdir(parents=True)
                (contents / "Info.plist").write_bytes(plistlib.dumps({
                    "CFBundleIdentifier": "io.github.mengxunlingxue.ipv6-check",
                    "CFBundleShortVersionString": "1.2.3"}))
            if args[0] == "lipo":
                return b"x86_64 arm64"

        with_shortcut = False
        with patch.object(release, "output", side_effect=command) as cmd:
            release.check_dmg(dmg, "v1.2.3")
            assessments = [c.args[3] for c in cmd.call_args_list if c.args[0] == "spctl"]
            self.assertEqual(assessments, ["open", "execute"])
            self.assertEqual(cmd.call_args.args[:2], ("hdiutil", "detach"))
            with self.assertRaisesRegex(SystemExit, "version mismatch"):
                release.check_dmg(dmg, "v1.2.4")
            self.assertEqual(cmd.call_args.args[:2], ("hdiutil", "detach"))
            with_shortcut = True
            with self.assertRaisesRegex(SystemExit, "Portable DMG"):
                release.check_dmg(dmg, "v1.2.3")
            self.assertEqual(cmd.call_args.args[:2], ("hdiutil", "detach"))

    def test_missing_or_stale_manifest_leaves_draft(self):
        for name in release.MANIFESTS:
            path = self.folder / name
            original = path.read_bytes()
            path.unlink()
            for data in (None, b"stale"):
                if data:
                    path.write_bytes(data)
                with self.subTest(name=name, data=data), self.assertRaisesRegex(SystemExit, name):
                    self.simulate()
                self.assertEqual(self.calls.call_count, 4)
            path.write_bytes(original)

    def test_public_downloads_include_both_manifests(self):
        public = dict(self.draft, draft=False)
        for index, item in enumerate(public["assets"]):
            item["id"] = index
        with patch("builtins.print"), patch.object(release, "get", return_value=public), \
             patch.object(release, "output", side_effect=[
                 (self.folder / name).read_bytes() for name in release.ASSETS[:-1]
             ] + [b"old MD5 file"]) as fetch:
            with self.assertRaisesRegex(SystemExit, "MD5SUMS.txt"):
                release.verify(self.folder, "v1.2.3")
            self.assertEqual(fetch.call_count, 4)

    def test_unexpected_zip_leaves_draft(self):
        self.draft["assets"].append(dict(name="IPv6Check-Windows.zip", state="uploaded"))
        with self.assertRaisesRegex(SystemExit, "Expected only"):
            self.simulate()
        self.assertEqual(self.calls.call_count, 4)

    def test_missing_remote_asset_leaves_draft(self):
        original = self.draft["assets"]
        for item in original:
            self.draft["assets"] = [a for a in original if a != item]
            with self.subTest(name=item["name"]), self.assertRaises(SystemExit):
                self.simulate()
            self.assertEqual(self.calls.call_count, 4)

    def test_bad_upload_leaves_draft(self):
        for field, value in [("digest", "sha256:wrong"), ("state", "starter")]:
            with self.subTest(field=field), patch.dict(self.draft["assets"][0], {field: value}):
                with self.assertRaises(SystemExit):
                    self.simulate()
                self.assertEqual(self.calls.call_count, 4)

    def test_wrong_target_leaves_draft(self):
        self.draft["target_commitish"] = "different"
        with self.assertRaises(SystemExit):
            self.simulate()
        self.assertEqual(self.calls.call_count, 4)
