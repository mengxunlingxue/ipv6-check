"""Prepare a matched pair of ZIPs, publish via a verified draft, or check public downloads."""
import argparse
import hashlib
import json
import plistlib
import re
import subprocess
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPO = "mengxunlingxue/ipv6-check"
MAC = "IPv6Check-macOS.zip"
WIN = "IPv6Check-Windows.zip"
SUMS = "SHA256SUMS.txt"


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def output(*args):
    return subprocess.check_output(args, cwd=ROOT)


def get(path):
    url = f"https://api.github.com/repos/{REPO}/{path}"
    return json.loads(output("curl", "-fsSL", "--max-time", "30", url))


def digest(data):
    return hashlib.sha256(data).hexdigest()


def manifest(folder):
    return "".join(f"{digest((folder / name).read_bytes())}  {name}\n"
                   for name in (MAC, WIN)).encode()


def check_packages(folder, tag, run_id, commit):
    for name in (MAC, WIN):
        require((folder / name).is_file(), f"Missing {folder / name}")
    run = get(f"actions/runs/{run_id}")
    require(run["path"] == ".github/workflows/windows.yml" and
            run["conclusion"] == "success" and run["head_sha"] == commit,
            "Windows tests must pass on the release commit")
    artifacts = get(f"actions/runs/{run_id}/artifacts")["artifacts"]
    win_hash = "sha256:" + digest((folder / WIN).read_bytes())
    require(any(a["name"] == "IPv6Check-Windows" and a["digest"] == win_hash
                for a in artifacts), "Expected the original Windows Actions ZIP")
    with zipfile.ZipFile(folder / WIN) as archive:
        require(archive.namelist() == ["IPv6Check.exe"] and not archive.testzip(),
                "Windows ZIP must contain only IPv6Check.exe")
    source = output("git", "show", f"{commit}:Windows/Updates.cs").decode()
    require(f'AssemblyVersion("{tag[1:]}.0")' in source, "Windows version mismatch")

    with tempfile.TemporaryDirectory() as tmp:
        output("ditto", "-x", "-k", folder / MAC, tmp)
        app = Path(tmp) / "IPv6 Check.app"
        info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
        require(info["CFBundleIdentifier"] == "io.github.mengxunlingxue.ipv6-check" and
                info["CFBundleShortVersionString"] == tag[1:], "macOS app or version mismatch")
        archs = output("lipo", "-archs", app / "Contents/MacOS/IPv6Check").split()
        require({b"arm64", b"x86_64"}.issubset(archs), "Expected a universal macOS app")
        output("codesign", "--verify", "--deep", "--strict", "--all-architectures", app)
        output("xcrun", "stapler", "validate", app)
        output("spctl", "--assess", "--type", "execute", app)
    (folder / SUMS).write_bytes(manifest(folder))


def check_assets(release, folder):
    assets = {a["name"]: a for a in release["assets"]}
    require((folder / SUMS).read_bytes() == manifest(folder), "Local checksums are stale")
    for name in (MAC, WIN, SUMS):
        item = assets.get(name)
        expected = "sha256:" + digest((folder / name).read_bytes())
        require(item and item["state"] == "uploaded" and item["digest"] == expected,
                f"Missing, incomplete or mismatched release asset: {name}")
    return assets


def publish(folder, tag, commit, notes):
    require(not output("git", "ls-remote", f"https://github.com/{REPO}.git", f"refs/tags/{tag}"),
            "Tag already exists. Inspect the existing release before retrying.")
    output("gh", "release", "create", tag, "--repo", REPO, "--draft", "--target", commit,
           "--title", f"IPv6 Check {tag}", "--notes-file", notes,
           folder / MAC, folder / WIN, folder / SUMS)
    release_id = json.loads(output("gh", "release", "view", tag, "--repo", REPO,
                                   "--json", "databaseId"))["databaseId"]
    endpoint = f"repos/{REPO}/releases/{release_id}"
    draft = json.loads(output("gh", "api", endpoint))
    require(draft["draft"] and not draft["prerelease"] and draft["tag_name"] == tag and
            draft["target_commitish"] == commit, "Unexpected release draft")
    check_assets(draft, folder)
    output("gh", "api", "-X", "PATCH", endpoint, "-F", "draft=false", "-f", "make_latest=true")


def verify(folder, tag):
    release = get(f"releases/tags/{tag}")
    require(release["tag_name"] == tag and not release["draft"] and not release["prerelease"],
            "Not a public stable release")
    assets = check_assets(release, folder)
    for name in (MAC, WIN, SUMS):
        # An asset replacement can leave cached redirects pointing at the old file.
        url = f"https://github.com/{REPO}/releases/download/{tag}/{name}?asset={assets[name]['id']}"
        data = output("curl", "-fsSL", "--retry", "2", "--max-time", "90", url)
        require(data == (folder / name).read_bytes(), f"Public download differs: {name}")
        print(f"Verified {name}")


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("action", choices=["prepare", "publish", "verify"])
    cli.add_argument("tag")
    cli.add_argument("--run", type=int, help="Windows portable workflow run ID")
    cli.add_argument("--notes", type=Path, help="Release notes file for publish")
    args = cli.parse_args()
    require(re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", args.tag), "Expected vX.Y.Z")
    folder = ROOT / "dist" / args.tag
    if args.action == "verify":
        return verify(folder, args.tag)
    require(args.run, "Pass --run with the Windows workflow run ID")
    commit = output("git", "rev-parse", "HEAD").decode().strip()
    check_packages(folder, args.tag, args.run, commit)
    print(f"Ready: {folder} at {commit}")
    if args.action == "publish":
        require(args.notes and args.notes.is_file(), "Pass --notes with a release notes file")
        publish(folder, args.tag, commit, args.notes.resolve())
        verify(folder, args.tag)


if __name__ == "__main__":
    main()
