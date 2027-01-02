"""Prepare a matched DMG and EXE, publish via a verified draft, or check public downloads."""
import argparse
import hashlib
import io
import json
import plistlib
import re
import subprocess
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPO = "mengxunlingxue/ipv6-check"
MAC = "IPv6Check-macOS.dmg"
WIN = "IPv6Check.exe"
WIN_ARTIFACT = "IPv6Check-Windows"
MANIFESTS = {"SHA256SUMS.txt": "sha256", "MD5SUMS.txt": "md5"}
ASSETS = (MAC, WIN, *MANIFESTS)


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


def manifest(folder, algorithm):
    lines = []
    for name in (MAC, WIN):
        data = (folder / name).read_bytes()
        # MD5 is provided for compatibility. GitHub asset checks always use SHA-256.
        checksum = hashlib.new(algorithm, data, usedforsecurity=False).hexdigest()
        lines.append(f"{checksum}  {name}\n")
    return "".join(lines).encode()


def release_commit(tag, publishing):
    # Repackaging an existing release must use the tag's sources, not a newer main.
    tagged = output("git", "tag", "--list", tag).strip()
    require(not (publishing and tagged), "Tag already exists locally. Use prepare to repackage it.")
    ref = f"refs/tags/{tag}^{{commit}}" if tagged else "HEAD"
    return output("git", "rev-parse", "--verify", ref).decode().strip()


def windows_executable(artifact, tag, run_id, commit):
    run = get(f"actions/runs/{run_id}")
    require(run["path"] == ".github/workflows/windows.yml" and
            run["conclusion"] == "success" and run["head_sha"] == commit,
            "Windows tests must pass on the release commit")
    artifacts = get(f"actions/runs/{run_id}/artifacts")["artifacts"]
    data = artifact.read_bytes()
    win_hash = "sha256:" + digest(data)
    require(any(a["name"] == WIN_ARTIFACT and a["digest"] == win_hash
                for a in artifacts), "Expected the original Windows Actions ZIP")
    source = output("git", "show", f"{commit}:Windows/Updates.cs").decode()
    require(f'AssemblyVersion("{tag[1:]}.0")' in source, "Windows version mismatch")
    # The Actions digest authenticates the ZIP. Only the original EXE is distributed.
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        require(archive.namelist() == [WIN], f"Windows ZIP must contain only {WIN}")
        return archive.read(WIN)


def check_dmg(dmg, tag):
    output("codesign", "--verify", "--strict", dmg)
    output("xcrun", "stapler", "validate", dmg)
    output("spctl", "--assess", "--type", "open", "--context", "context:primary-signature", dmg)
    with tempfile.TemporaryDirectory() as tmp:
        volume = Path(tmp) / "volume"
        volume.mkdir()
        output("hdiutil", "attach", "-readonly", "-nobrowse", "-noautoopen",
               "-mount", "required", "-mountpoint", volume, dmg)
        try:
            app = volume / "IPv6 Check.app"
            visible = [item for item in volume.iterdir() if not item.name.startswith(".")]
            require(visible == [app], "Portable DMG must contain only IPv6 Check.app as a visible item")
            require(app.is_dir() and not app.is_symlink(), "Missing IPv6 Check.app on disk image")
            check_app(app, tag)
        finally:
            output("hdiutil", "detach", volume)


def check_app(app, tag):
    info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
    require(info["CFBundleIdentifier"] == "io.github.mengxunlingxue.ipv6-check" and
            info["CFBundleShortVersionString"] == tag[1:], "macOS app or version mismatch")
    archs = output("lipo", "-archs", app / "Contents/MacOS/IPv6Check").split()
    require({b"arm64", b"x86_64"}.issubset(archs), "Expected a universal macOS app")
    output("codesign", "--verify", "--deep", "--strict", "--all-architectures", app)
    output("xcrun", "stapler", "validate", app)
    output("spctl", "--assess", "--type", "execute", app)


def check_packages(folder, tag, run_id, commit, windows_zip=None):
    artifact = windows_zip or folder / f"{WIN_ARTIFACT}.zip"
    for path in (folder / MAC, artifact):
        require(path.is_file(), f"Missing {path}")
    exe = windows_executable(artifact, tag, run_id, commit)
    check_dmg(folder / MAC, tag)
    target = folder / WIN
    try:
        with target.open("xb") as f:
            f.write(exe)
    except FileExistsError:
        require(not target.is_symlink() and target.read_bytes() == exe,
                f"{target} differs from the verified Windows executable")

    for name, algorithm in MANIFESTS.items():
        (folder / name).write_bytes(manifest(folder, algorithm))


def check_assets(release, folder):
    assets = {a["name"]: a for a in release["assets"]}
    for name, algorithm in MANIFESTS.items():
        path = folder / name
        require(path.is_file() and path.read_bytes() == manifest(folder, algorithm),
                f"Missing or stale local checksums: {name}")
    require(set(assets) == set(ASSETS), "Expected only the DMG, EXE and both checksum files")
    for name in ASSETS:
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
           *(folder / name for name in ASSETS))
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
    for name in ASSETS:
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
    cli.add_argument("--windows-zip", type=Path, help="Original Actions ZIP (input only)")
    cli.add_argument("--notes", type=Path, help="Release notes file for publish")
    args = cli.parse_args()
    require(re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", args.tag), "Expected vX.Y.Z")
    folder = ROOT / "dist" / args.tag
    if args.action == "verify":
        return verify(folder, args.tag)
    require(args.run, "Pass --run with the Windows workflow run ID")
    commit = release_commit(args.tag, args.action == "publish")
    check_packages(folder, args.tag, args.run, commit, args.windows_zip)
    print(f"Ready: {folder} at {commit}")
    if args.action == "publish":
        require(args.notes and args.notes.is_file(), "Pass --notes with a release notes file")
        publish(folder, args.tag, commit, args.notes.resolve())
        verify(folder, args.tag)


if __name__ == "__main__":
    main()
