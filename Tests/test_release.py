"""Exercise the release gate without credentials, network access or real uploads."""
import json
import tempfile
import unittest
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
        (self.folder / release.SUMS).write_bytes(release.manifest(self.folder))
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
        self.assertEqual([p.name for p in create[-3:]],
                         [release.MAC, release.WIN, release.SUMS])
        self.assertIn("draft=false", self.calls.call_args.args)

    def test_missing_local_package_stops_before_upload(self):
        for name in (release.MAC, release.WIN):
            with self.subTest(name=name), tempfile.TemporaryDirectory() as tmp:
                other = release.MAC if name == release.WIN else release.WIN
                (Path(tmp) / other).touch()
                with self.assertRaisesRegex(SystemExit, name):
                    release.check_packages(Path(tmp), "v1.2.3", 1, "commit")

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
