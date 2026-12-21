# Fork launcher releases

The [Fork Launcher Releases workflow](../.github/workflows/launcher-releases.yml) builds the Windows setup and update ZIP, Linux tarball, and Apple Silicon and Intel macOS DMGs.

## Stock releases

On the fork, open **Actions → Fork Launcher Releases → Run workflow** and select `main`. Enter a stock version such as `0.8.0`, or leave it blank to use the release manifest on upstream `main`. Clear **Publish** for an artifacts-only run.

Windows and Linux check out the matching `v<version>` tag from upstream. macOS uses the same source when it includes the macOS launcher, or a compatible fork port pinned by full commit SHA. The 0.6.0 port is already pinned. For a later release without upstream macOS support, pass a tested fork commit descended from its upstream tag in **macOS revision**. The official upstream tag and existing releases are retained. The fork publishes a separate release named `launcher-v<version>`.

## Preview releases

Start from updated fork `main` or merge it into an existing preview before pushing. Use a fork-only branch named `preview/<feature-slug>` containing the feature, macOS launcher support, and this workflow. Pushes build all platforms automatically and publish a prerelease after verifying the package checksums. The upstream PR can keep its own feature branch.

A preview defaults to the upstream version in its release manifest and Alpha 1. To pin the base or continue an existing sequence, add `.github/launcher-preview.json` on that preview branch:

```json
{"base_version": "0.6.0", "first_alpha": 6}
```

With this configuration, the first build of `preview/monster-hunt` publishes `v0.6.0-monster-hunt-alpha6`. The next distinct commit gets Alpha 7. A rerun reuses its assigned tag. Existing published assets are retained.

The workflow uses the fork's read-only reference DLL credential and optional macOS signing credentials. Preview branches execute their own source, so only trusted collaborators should be able to push to them.

Both macOS architectures build their own release plugin. CI checks each payload against the private managed DLLs and the hashes in `installer/tested-client.macos.json`. This covers the available references only. A complete client scan requires a local build with `--client-reference` pointing to a real macOS installation.
