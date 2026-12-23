---
name: release
description: Release a new version of the Test262Harness packages to nuget.org - choose the version, write the release notes, create the GitHub release and its tag, and check that the packages arrived. Use when asked to release, publish or tag a version of this repository, or when a publish run failed.
---

# Releasing

A release is a `vX.Y.Z` tag on `main` (`vX.Y.Z-suffix` for a prerelease). Pushing the tag runs `.github/workflows/publish.yml`, which is `dotnet fallout Compile Test Pack Publish` in the `nuget` environment. Fallout takes the version from the tag and pushes every package to nuget.org, using a short-lived key from trusted publishing (`GetTrustedPublishingApiKey` in `build/Build.Publish.cs`). Untagged pushes to `main` publish `-preview` packages to MyGet instead. Nothing in the repository needs a version bump: `<VersionPrefix>` in `Directory.Build.props` is only the placeholder for untagged builds.

A version pushed to nuget.org cannot be replaced or deleted, so finish steps 1 to 3 before the tag exists.

1. Check that `main` is ready. CI must be green on the last commit that ran it (`gh run list --branch main --limit 3`; commits that change only Markdown start no run), and no open PR may be meant for the release. Choose the version by SemVer from what changed since the previous tag (`git log --oneline vPREVIOUS..origin/main`). If the release adds a package ID that nuget.org has never seen, first make sure the nuget.org trusted-publishing policy may push new packages (its scope and glob), not only new versions.
2. Generate GitHub's automatic release notes, without creating the release yet:
   ```sh
   gh api repos/lahma/test262-harness-dotnet/releases/generate-notes -f tag_name=vX.Y.Z -f target_commitish=main -f previous_tag_name=vPREVIOUS --jq .body > notes.md
   ```
3. If the release has highlights, add a `## Highlights` section at the top of `notes.md`. Write a few bullets on what consumers will notice, linking the PRs:
   - new features and settings;
   - changes to the generated tests;
   - performance;
   - anything consumers must act on, such as a new SDK requirement or new package IDs.

   Keep the generated `## What's Changed`, `## New Contributors` and `**Full Changelog**` parts below it, unchanged. A release that only bumps dependencies gets no highlights.
4. Create the release in one step: this also creates the tag, which starts publishing, so the notes are final as soon as the release appears. Add `--prerelease` for a prerelease tag.
   ```sh
   gh release create vX.Y.Z --target main --title vX.Y.Z --notes-file notes.md
   ```
5. Follow the `publish` run (`gh run list --workflow publish.yml --limit 1`, then `gh run watch <id>`). Check that every package (`Test262Harness`, `Test262Harness.Generator`, `Test262Harness.Console` and any the release adds) has the new version on nuget.org at `https://api.nuget.org/v3-flatcontainer/<lower-case id>/index.json`; it can take a few minutes to appear. If a push fails, fix the cause and re-run the failed job: the push skips versions that are already on the feed.
