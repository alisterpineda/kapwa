# Releasing

A release is a tag `vX.Y.Z` pushed by hand. CI builds the image with that version and publishes it, and the
release's notes are written by hand on GitHub. [Upgrading](upgrading.md) says what the image's tags are and
what a version promises to someone who installs it.

No release is tagged yet, and none is planned before the work the plan calls V1.0 is done. What follows is in
place for when one is.

There are no prereleases. The `main` image, which every push to main publishes, is the build to try first.

## What CI does on every push

`.github/workflows/ci.yml` runs on every pull request and every push to main. It tests the API and the web app
side by side, in the jobs `api` and `web`, whose steps show how long the build and each set of tests took. On
main it then builds the image, starts it with `compose.yaml` and checks that it answers and reports its
version, and publishes it for amd64 and arm64 under the commit's full SHA and under `main`. Until the first
release it publishes it under `latest` as well, so `compose.yaml` has an image to pull.

A run that finishes after main has moved on publishes under its SHA alone, so `main` never goes back to an
older commit.

## The version a main build reports

`src/Kapwa.Api/Kapwa.Api.csproj` carries the number main is working towards, with `-dev` after it: now
`0.1.0-dev`. A main build reports it with its commit, as `0.1.0-dev+abc1234`. A release build takes its number
from its tag and never from this file.

## Choose the number

The first release is `0.1.0`. After it, the number says what an upgrade asks of an install:

- Major, such as `1.0.0`: the upgrade needs manual steps.
- Minor, such as `0.2.0`: the release may migrate the database.
- Patch, such as `0.1.1`: the release never migrates the database. A release that adds a migration is at
  least a minor one.

Releases only go forward: a number lower than the newest release, such as `0.1.3` after `0.2.0`, is refused.

## Tag the release

Main must be green in CI and pushed, because the tag has to name a commit that is on main. Then tag that
commit and push the tag:

```sh
git tag -a vX.Y.Z -m "Kapwa X.Y.Z"
git push origin vX.Y.Z
```

The tag alone names the release's version: no commit sets it first.

## What CI does on a tag

The push starts a CI run on the tag. Follow it with:

```sh
gh run watch
```

The run tests the code, then refuses the tag, and publishes nothing, when:

- the tag is not `vX.Y.Z` with plain numbers;
- the tagged commit is not on main;
- another `vX.Y.Z` tag is higher;
- the registry already holds an image tagged `X.Y.Z`.

Otherwise it builds the image with version `X.Y.Z`, starts it and checks that it reports that version, and
publishes it under `X.Y.Z`, `X.Y`, `X` and `latest`. A release never moves the `main` tag, and from the first
release on a main build no longer moves `latest`.

## Move main on

After the release, change the number in `src/Kapwa.Api/Kapwa.Api.csproj` to the next minor version with
`-dev`, such as `0.2.0-dev` after `0.1.0`, so main builds say they are past the release. The test
`BuildVersionTests` accepts any number of that form.

## Write the notes

List what went in since the previous release:

```sh
git log --oneline v<previous>..vX.Y.Z
```

Write the notes from that list into a file. Leave out commits that fix what no release shipped, and say
whether the release migrates the database. For a major release, give the manual steps. Then make the GitHub
Release:

```sh
gh release create vX.Y.Z --title "Kapwa X.Y.Z" --notes-file <file>
```

## When a release is broken

Fix it on main and release the next version. A tag is never moved or pushed again, and a version's image is
never published twice. This also holds for a run that failed after publishing some of its tags: the next
version follows.

## The first publish

The first image CI pushes creates the package `kapwa` under the repository owner's account on GitHub, and a
new package is private. Make it public once, in the package's settings on GitHub, so `docker compose pull`
works without signing in.
