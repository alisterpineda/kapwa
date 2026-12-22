# Upgrading

Kapwa has numbered versions, such as `0.1.0`. The version Kapwa is on is the last line at the top of the user
menu, in the sidebar's footer, for anyone signed in: "Kapwa 0.1.0+abc1234". The part after the `+` is the
commit the image was built from. Kapwa also logs it when it starts: "Kapwa 0.1.0+abc1234 is starting."

No release is tagged yet. Until the first one, the only builds are those of the main branch, which report
`0.1.0-dev` and their commit, and `latest` follows them.

## Image tags

Each release is published under four tags of `ghcr.io/alisterpineda/kapwa`, for amd64 and arm64:

| Tag      | Follows                                                    |
| -------- | ---------------------------------------------------------- |
| `X.Y.Z`  | One release, such as `0.1.0`. It never moves.              |
| `X.Y`    | The newest release of that major and minor, such as `0.1`. |
| `X`      | The newest release of that major, such as `0`.             |
| `latest` | The newest release, or the newest main build until there is a release. |

`compose.yaml` names `latest`, so an install that sets nothing follows the newest release.

Two more tags are not releases. `main` follows the newest build of the main branch, which has had less testing
than a release: it is the build to try first. A main build also has a tag that is its full commit SHA, which
never moves. There are no prereleases.

## What a version promises

- A major version, such as `1.0.0`, needs manual steps. Its release notes on GitHub say what they are.
- A minor version, such as `0.2.0`, may migrate the database.
- A patch version, such as `0.1.1`, never migrates the database.

The number alone says whether going back needs a backup restore: from a patch of the same minor version,
it does not, and from a newer minor or major version, it does.

A main build promises none of this. Any of them may migrate the database, so between two main builds, going
back always needs a backup restore.

## Upgrade

Make a backup first: the database and the media folder, taken together, as the README's "Self-hosting with
Docker Compose" section says. Kapwa migrates the database when a new version starts, and an older Kapwa cannot
use a database that a newer one has migrated. The backup is the only way back from a minor or major version,
and from a main build.

Then note the version Kapwa is on, from the user menu. Going back needs it.

Then pull the new image and start it:

```sh
docker compose pull
docker compose up -d
```

An install that names its image with `KAPWA_IMAGE` in `.env` does not follow `latest`. Change that value to
the version to move to first, such as `KAPWA_IMAGE=ghcr.io/alisterpineda/kapwa:0.2.0`, and then run the two
commands.

A browser tab left open keeps running the web app it loaded. When the new version changes the web app, an "Update
available" card in the tab's sidebar offers a Reload button, which loads it, within about half a minute of the new
version answering. A tab in the background may show it only once it is looked at again. With no card, the tab already
runs the current web app.

An AI tool connected over MCP may keep the list of tools it read when it was connected, and Kapwa cannot tell it that
the list has changed. When a new version changes the tools, disconnect and reconnect Kapwa in that tool, then start a
new conversation. A tool still on the old list may name tools that no longer exist.

## Staying on one version

To stay on one version, set `KAPWA_IMAGE` in `.env` to its tag:

```sh
KAPWA_IMAGE=ghcr.io/alisterpineda/kapwa:0.1.0
```

`docker compose pull` then fetches nothing newer, because `0.1.0` never moves. To take patch releases and
nothing else, name `0.1` instead, which is safe because a patch never migrates the database. Naming `0` takes
minor releases as well, which may migrate it.

Before the first release, the tag that never moves is a main build's commit SHA:

```sh
KAPWA_IMAGE=ghcr.io/alisterpineda/kapwa:<the full commit SHA>
```

## Going back

From a patch version to an older one of the same minor version, set `KAPWA_IMAGE` in `.env` to the older
version and run `docker compose up -d`. The database was not migrated, so nothing else is needed.

From a minor or major version, or between main builds, restore the backup made before the upgrade, and set
`KAPWA_IMAGE` in `.env` to the version noted before the upgrade before starting Kapwa again. Without it,
`docker compose up -d` starts the newer version, which migrates the database again.

Changing the image alone is not enough, because the database has already been migrated. An older Kapwa started
on it refuses to start, and says so:

> This database was migrated by a newer Kapwa: it holds migrations this build does not define (...). Start the
> newer build, or restore the backup made before the upgrade.

The database is left as it was, so starting the newer version again brings Kapwa back.

## Building the image yourself

To run a build of your own, such as a change not yet on main, build the image from the repository root and
name it in `.env`:

```sh
docker build -t kapwa:local .
```

```sh
KAPWA_IMAGE=kapwa:local
```

`docker compose up -d` then starts that image. It reports the project file's version with no commit, since
the build is not told one.
