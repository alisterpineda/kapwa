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

## Viewers become guests

**If your install sets `Oidc__ViewerGroup`, move that group to the guests in the same change that takes the new version:** set `Oidc__GuestGroup` to it and remove `Oidc__ViewerGroup`, or give `Oidc__ViewerGroup` a group of people who should read everything. **Otherwise everyone in the old group becomes a full viewer, who reads private records and every living person, at their next web sign-in or MCP token check.**

The role that was called viewer is now called guest, and viewer is now a role that reads everything an editor does, private records, living people and Issues included, and changes nothing. Visitors are now called the public.

Otherwise an admin need change nothing:

- Every viewer becomes a guest, with the access they had. To let someone read everything, give them the role viewer on Admin › Users, or, where roles come from groups, put them in the viewer group.
- The settings saved for Visitors and Viewers on Admin › Access are now under Public and Guests.
- An install that has users but never saved its Access settings gets the old viewer settings saved for guests: living people in full, with source files and memos.
- A new install starts guests on Masked, with source files and without memos.

If you go back to a version from before this change, set `Oidc__ViewerGroup` back to the group it named then, as well as following "Going back" below. The older version doesn't know `Oidc__GuestGroup`, so the people in that group would have no role from their next sign-in.

## Before upgrading to the simpler masking of living people

Kapwa used to mask citations and memos (then called research notes) about living people. It no longer does: visitors and viewers read them in full unless they are private, including names as written, text, dates and images. The one exception is that visitors read no memos until you turn them on (see "Memos and visitors" below). Check your tree before you take that version.

No release is tagged, so the two versions are main builds. The one to check with has Issues in the sidebar and still has choices for a masked name's given name and surname on Admin › Access. An install that follows `latest` can skip past it, so set `KAPWA_IMAGE` in `.env` to `ghcr.io/alisterpineda/kapwa:<the full commit SHA>`, naming that build's commit: the last one on main before the one that removed those choices. Upgrade to it as described under "Upgrade".

1. On that build, open Issues. For each privacy issue, make its record private, correct it, or dismiss it if you are content for it to show. Issues lists privacy problems only while living people are masked or hidden for visitors or viewers.
2. Check what Issues does not: transcriptions, translations, "where in the source" and names as written that are linked to no one.
3. Then upgrade to the newer build.

The Access settings change too:

- Hidden becomes Masked.
- An audience set to another name form, to a hidden surname or with Relationships off now shows a living person as "Living" and their surname, with their sex and family ties.
- A masked person's page shows no facts, photo, notes or external IDs, even where those were turned on.

If you want visitors to see less than this, turn public access off on Admin › Access first. That does not change what signed-in viewers see.

## Memos and visitors

Visitors no longer read memos until an admin turns Memos on for them on Admin › Access. An install that already has public access on hides its memos from visitors when it takes this version. Viewers read memos as before.

## Inferred deaths

Kapwa can now infer that people with no recorded death, birth or baptism date have died, from their other facts and their close family. An upgrade shows nobody new to visitors or viewers: "Infer deaths" on Admin › Access is off until an admin turns it on. Editors and admins read the inferred status on each person at once, so check it first. README.md, "Access", has the rule.

A birth or baptism date now counts as the last day it can mean, so a few people who showed in full can show as living: "about 1915" counts as 1925.

## Admins see who a user is

Admin › Users now shows the person in the tree each user chose under "Who you are" in Preferences, including choices made before the upgrade. Preferences used to say that only the user and the agents signed in as them were told. An admin can now also set, change or clear it. It gives the user no access.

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

A browser tab left open keeps running the web app it loaded. When the new version changes the web app, a "Reload to
update" button, which loads it, shows in the tab's sidebar within about half a minute of the new version answering. A
tab in the background may show it only once it is looked at again. With no button, the tab already runs the current web
app.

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
