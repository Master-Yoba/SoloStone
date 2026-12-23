"""Resolve source revisions, version and release tag for a fork launcher build."""

import json
import os
import re
import subprocess
from pathlib import Path

UPSTREAM = "KeyStarr/SoloStone"
FORK = "Master-Yoba/SoloStone"
MACOS_PORTS = {"0.6.0": "ad2dc5c0c167aa1df0e2998446c3727a7ee157ba"}
VERSION = re.compile(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)")
SHA = re.compile(r"[0-9a-f]{40}")
FEATURE = re.compile(r"[a-z0-9]+(?:-[a-z0-9]+)*")
MACOS_BUILD = "installer/build-macos.py"


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def contains(revision, file):
    return subprocess.run(
        ["git", "cat-file", "-e", f"{revision}:{file}"],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    ).returncode == 0


def check_version(version):
    if not isinstance(version, str) or not VERSION.fullmatch(version):
        raise SystemExit("Use a stock release version such as 0.8.0.")
    return version


def preview_number(base_version, feature, tags, source_tags, first_alpha):
    prefix = f"v{base_version}-{feature}-alpha"
    numbers = {tag: int(tag[len(prefix):]) for tag in tags
               if tag.startswith(prefix) and re.fullmatch(r"[1-9][0-9]*", tag[len(prefix):])}
    existing = [number for tag, number in numbers.items() if tag in source_tags]
    return max(existing) if existing else max(first_alpha, max(numbers.values(), default=0) + 1)


def tested_version(source, path):
    record = json.loads(git("show", f"{source}:{path}"))
    version = f"{record['version']}.{record['build']}"
    if not re.fullmatch(r"[0-9]+(?:\.[0-9]+){3}", version):
        raise SystemExit(f"Invalid Hearthstone version in {path}.")
    return version


def resolve():
    event = os.environ["GITHUB_EVENT_NAME"]
    ref = os.environ["GITHUB_REF"]
    tags = git("tag", "--list").splitlines()
    preview_branch = os.environ.get("RELEASE_PREVIEW_BRANCH", "").strip() if event == "workflow_dispatch" else ""
    push_preview = event == "push" and ref.startswith("refs/heads/preview/")
    preview = push_preview or bool(preview_branch)
    publish = push_preview or os.environ.get("RELEASE_PUBLISH") == "true"
    if preview:
        if push_preview:
            feature = ref.removeprefix("refs/heads/preview/")
            source = git("rev-parse", "HEAD")
        else:
            if publish and ref != "refs/heads/main":
                raise SystemExit("Dispatched preview releases can only be published from main.")
            branch = preview_branch.removeprefix("refs/heads/")
            git("fetch", "--no-tags", f"https://github.com/{FORK}.git", f"refs/heads/{branch}")
            source = git("rev-parse", "FETCH_HEAD^{commit}")
            slug_override = os.environ.get("RELEASE_PREVIEW_SLUG", "").strip()
            feature = slug_override or branch.removeprefix("preview/").removeprefix("feature/")
        if not FEATURE.fullmatch(feature):
            raise SystemExit("Name the branch preview/<feature-slug> or supply preview_slug, for example duels.")
        config = json.loads(git("show", f"{source}:.github/launcher-preview.json")) if contains(source, ".github/launcher-preview.json") else {}
        manifest = json.loads(git("show", f"{source}:release-manifest.json"))
        base = check_version(config.get("base_version", manifest["latest"]["version"]))
        first_alpha = config.get("first_alpha", 1)
        if type(first_alpha) is not int or first_alpha < 1:
            raise SystemExit("first_alpha must be a positive integer.")
        source_tags = git("tag", "--points-at", source).splitlines()
        alpha = preview_number(base, feature, tags, source_tags, first_alpha)
        version = f"{base}-{feature}-alpha{alpha}"
        name = f"SoloStone {base} {feature.replace('-', ' ').title()} Alpha {alpha}"
        tag = f"v{version}"
        source_repo = macos_repo = FORK
        macos_source = source
        if not contains(source, MACOS_BUILD):
            raise SystemExit("Start the preview branch from a base that includes the macOS launcher.")
    elif event == "workflow_dispatch":
        if publish and ref != "refs/heads/main":
            raise SystemExit("Stock releases can only be published from main.")
        requested = os.environ.get("RELEASE_VERSION")
        if not requested:
            git("fetch", "--no-tags", f"https://github.com/{UPSTREAM}.git", "refs/heads/main")
            requested = json.loads(git("show", "FETCH_HEAD:release-manifest.json"))["latest"]["version"]
        base = version = check_version(requested)
        name = f"SoloStone {base} (Fork Launchers)"
        tag = f"launcher-v{base}"
        source_repo = UPSTREAM
        git("fetch", "--no-tags", f"https://github.com/{UPSTREAM}.git", f"refs/tags/v{base}")
        source = git("rev-parse", "FETCH_HEAD^{commit}")
        macos_repo = UPSTREAM
        macos_source = source
        if not contains(source, MACOS_BUILD):
            macos_source = os.environ.get("RELEASE_MACOS_REVISION") or MACOS_PORTS.get(base, "")
            if not SHA.fullmatch(macos_source):
                raise SystemExit("Supply the full commit SHA of a compatible macOS port in the fork.")
            git("merge-base", "--is-ancestor", source, macos_source)
            if not contains(macos_source, MACOS_BUILD):
                raise SystemExit("The selected macOS port revision is missing installer/build-macos.py.")
            macos_repo = FORK
    else:
        raise SystemExit("This workflow builds preview pushes and manually dispatched stock releases.")

    if tag in tags and git("rev-parse", f"refs/tags/{tag}^{{commit}}") != source:
        raise SystemExit(f"Release tag {tag} already points to a different commit.")

    client_version = tested_version(source, "installer/tested-client.json")
    macos_client_version = tested_version(macos_source, "installer/tested-client.macos.json")
    return {
        "version": version,
        "name": name,
        "tag": tag,
        "source": source,
        "source_repo": source_repo,
        "macos_source": macos_source,
        "macos_repo": macos_repo,
        "client_version": client_version,
        "macos_client_version": macos_client_version,
        "prerelease": str(preview).lower(),
        "publish": str(publish).lower(),
    }


if __name__ == "__main__":
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        for key, value in resolve().items():
            print(f"{key}={value}", file=output)
