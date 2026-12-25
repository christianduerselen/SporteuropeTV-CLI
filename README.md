# SporteuropeTV-CLI (`setv`)

Unofficial command-line client for the creator area of [sporteurope.tv](https://sporteurope.tv): list and
inspect the posts of your channel, create livestream posts as drafts, change them and publish them.
It needs no browser and no user at the keyboard, so it can be driven by scripts and agents.

The official Creator API of sporteurope.tv is read-only. This tool therefore uses the same internal web
interface as the website itself. That interface is undocumented and can change at any time. The project
is not affiliated with sporteurope.tv.

## Install

Download the executable for your platform from the
[latest release](https://github.com/christianduerselen/SporteuropeTV-CLI/releases/latest)
(`setv-win-x64.exe`, `setv-linux-x64`, `setv-linux-arm64`). It is a single self-contained file; no .NET
installation is needed. On Linux:

    curl -L -o setv https://github.com/christianduerselen/SporteuropeTV-CLI/releases/latest/download/setv-linux-x64
    chmod +x setv

Beta versions are pre-releases: they are on the
[releases page](https://github.com/christianduerselen/SporteuropeTV-CLI/releases), not behind `latest`.

With the [.NET 10 SDK](https://dotnet.microsoft.com/download) it can instead be installed as a .NET tool.
Every release carries the package `SporteuropeTV.Cli.<version>.nupkg`; download it into a folder and run:

    dotnet tool install --global SporteuropeTV.Cli --add-source <folder> --version <version>

Or build the package yourself:

    dotnet pack src/Setv -c Release
    dotnet tool install --global SporteuropeTV.Cli --add-source artifacts --prerelease

To run from the source tree without installing: `dotnet run --project src/Setv -- <command>`.

## Updating

A release executable replaces itself:

    setv self-update            move to the newest release
    setv self-update --check    only say whether there is one
    setv self-update --to 1.0.0 move to exactly this version, also an older one

Without `--pre` only final releases count - unless the running version is a beta itself, then betas count
too. The download comes from the [releases](https://github.com/christianduerselen/SporteuropeTV-CLI/releases)
of this repository, is compared with the `SHA256SUMS` of the same release and is asked for its version
before it takes the place of the running file; if any of that fails, nothing is changed. The checksum
catches a damaged download. It does not protect against a release that was tampered with at the source,
because it comes from the same place. The folder of the executable must be writable. On Windows the
replaced file stays next to the new one as `setv.old.exe` until the next start.

An installation as a .NET tool is not touched by `self-update`, because dotnet keeps records of it. There
the command names the package to download and the `dotnet tool update` call to run instead.

## Signing in

The tool signs in with e-mail address and password, the same way the website does, and then keeps the
session (see [Files](#files)). The password itself is never stored.

Where the sign-in data comes from, first match wins:

| | E-mail | Password |
|---|---|---|
| 1 | `setv login --email <address>` | `setv login --password-stdin` (first line of standard input) or `--password <password>` |
| 2 | environment variable `SETV_EMAIL` | environment variable `SETV_PASSWORD` |
| 3 | `setv config set email <address>` | output of the `credential-command` |
| 4 | `username` in the output of the `credential-command` | prompt at the terminal (`setv login` only) |

`--password` is there for completeness. A command-line argument shows up in the process list and in
the shell history, so prefer one of the other ways where you can.

**Unattended use.** With sources 2 or 3 in place no explicit `setv login` is needed. Any command signs
in by itself when there is no session, and signs in again, once, when the session has expired.

**Credential command.** A command line that prints the password, run through the system shell whenever
the tool has to sign in. It may print just the password, or a JSON object with `password` and optionally
`username` or `email`, bare or below `login`. The latter is what Bitwarden's `bw get item` prints:

    setv config set credential-command "bw get item sporteurope.tv"

(`bw` needs an unlocked vault, i.e. `BW_SESSION` in the environment.) The command is stored in the
configuration file in the clear, so it must not contain a secret itself.

### Device limit

sporteurope.tv limits how many devices (sessions) an account may be signed in on, and every sign-in
counts. `setv devices` shows them. Therefore the tool reuses its session for as long as it lasts, and
`setv logout` ends it on the platform, which frees the slot.

When a sign-in is refused because the limit is reached, the tool stops with exit code 4 and lists the
devices. It only signs another device out if told so: once with `setv login --replace-oldest-device`,
or always with `setv config set on-device-limit replace-oldest`. In both cases the device that was used
least recently has to make room, which may be a person's phone or browser.

## Commands

    setv login [--email <address>] [--password <password> | --password-stdin] [--replace-oldest-device]
    setv logout                   end the session on the platform and delete it locally
    setv whoami                   account and channel of the session
    setv devices                  devices signed in to the account, and the limit
    setv list [--status DRAFT|PUBLISHED|SCHEDULED] [--type LIVESTREAM|VIDEO] [--upcoming] [--limit N]
    setv show <id>                details of a post
    setv livestreams              stream inputs of the channel
    setv create --title "League: Home vs. Away" --description-file text.txt --start "2026-11-29 15:45"
                [--image picture.jpg] [--livestream <name|id>] [--yes]
    setv update <id> [--title ...] [--description-file ...] [--start ...] [--image ...]
                [--allow-published] [--yes]
    setv publish <id> [--yes]     publish a draft
    setv unpublish <id> [--yes]   take a post back to draft
    setv delete <id> [--allow-published] [--yes]   delete a post for good
    setv config                   show defaults and file locations
    setv config set <key> <value> | setv config unset <key>
    setv self-update [--check] [--pre] [--to <version>]   replace this executable with a release

`setv <command> --help` describes every option.

- **Writing commands are a dry run unless `--yes` is given.** The dry run prints the request that would be sent.
- `create` always creates a draft. Publishing is a separate step.
- `update` and `delete` refuse to touch a post that is not a draft unless `--allow-published` is given.
- `delete` cannot be undone. The platform may still list the post for a few seconds after it confirmed the deletion.
- `--start` is read in the [time zone](#time-zone) of the tool. A time with an offset (`2026-11-29T15:45+01:00`) is
  taken as is.
- With `--json` the commands print [JSON](#json-output) instead of text. Stream keys, passphrases, tokens
  and the signed links that sign a device out are replaced by `<hidden>` in every output.
- Hashtags in a description become tags of the post on the platform.
- Limits of the platform: title 10 to 250 characters, description 10 to 1200 characters.

### Exit codes

| Code | Meaning |
|---|---|
| 0 | success |
| 1 | error (message on standard error) |
| 3 | not signed in: no session and no sign-in data, session expired without sign-in data, or sign-in rejected |
| 4 | sign-in refused because the device limit is reached |

A rejected sign-in is never repeated automatically, because repeated failures can lock an account.

## JSON output

Every command except `login`, `logout` and `config` takes `--json` (see `--help` for the fields of `self-update`), and then prints nothing but JSON on
standard output. Notices and errors go to standard error, and the [exit code](#exit-codes) says whether it worked.

The read commands print the platform's own answer (times in UTC, secrets hidden). The writing commands
print a result of their own:

    {
      "command": "create",
      "dry_run": false,
      "changed": true,
      "id": "a38be358-2b57-4f90-9093-1ad83717788e",
      "status": "DRAFT",
      "title": "League: Home vs. Away",
      "start": "2026-11-29T14:45:00.000000Z",
      "start_local": "2026-11-29T15:45:00+01:00",
      "time_zone": "Europe/Berlin",
      "edit_url": "https://sporteurope.tv/profil/einstellungen/creator/medien/a38be358-..."
    }

| Field | Meaning |
|---|---|
| `changed` | `true` only if the platform was really changed. `false` in a dry run and when there was nothing to do. |
| `dry_run` | `true` when `--yes` was not given. |
| `id`, `status`, `title`, `start` | The post as it is on the platform after the command. In a dry run that is the unchanged post; for `create` without `--yes` there is no post yet, so `id` and `status` are `null`. |
| `start_local`, `time_zone` | The same start in the [time zone](#time-zone) of the tool. |
| `request` | Dry run only: what `--yes` would send. |
| `changes` | `update` only: which of `title`, `description`, `start`, `image` were given. |
| `previous_status` | `publish` and `unpublish` only. |
| `deleted` | `delete --yes` only; `status` is then `null`. |
| `note` | A remark, e.g. that the post already had the wanted status. |
## Time zone

The platform stores every start as a moment in UTC and shows it to each viewer in the viewer's own zone.
`setv` therefore has to know which zone a time such as `2026-11-29 15:45` is meant in. By default that is
the zone of the computer it runs on - on a server usually UTC, which puts every start off by the distance
between UTC and the venue. Set the zone of the venue once:

    setv config set time-zone Europe/Berlin

or per call with `--time-zone Europe/Berlin`. Summer and winter time are then handled by the zone, which a
fixed offset in `--start` does not do. Names like `Europe/Berlin` and Windows names like
`W. Europe Standard Time` work on every system; on Linux the zones themselves come from the system's time
zone data (package `tzdata`).

All times the tool prints are in the same zone, and it says which one, together with the distance from UTC
at that moment:

    Start:       Sun 2026-11-29 15:45 (Europe/Berlin, UTC+01:00)

`--json` output is the platform's own answer and stays in UTC.

## Configuration
| Key | Meaning | Default |
|---|---|---|
| `language` | Content language of new posts and of API answers: `de`, `en`, `it` or `fr`. Per call: `--language`. | `de` |
| `default-livestream` | Stream input (name or id) used by `create` without `--livestream`. A channel with a single input needs neither. | none |
| `time-zone` | Zone that start times are entered and shown in, see [Time zone](#time-zone). | zone of this computer |
| `email` | E-mail address of the account. | none |
| `credential-command` | Command that prints the password, see [Signing in](#signing-in). | none |
| `on-device-limit` | `fail` or `replace-oldest`, see [Device limit](#device-limit). | `fail` |

## Files

**The tool stores data on your computer**, in one directory and nowhere else:

| Platform | Directory |
|---|---|
| Windows | `%LOCALAPPDATA%\setv-cli` |
| Linux | `~/.local/share/setv-cli` |
| any | the directory named by the environment variable `SETV_HOME`, if set |

`setv config` prints the exact paths. The directory holds two files:

| File | Content | Protection |
|---|---|---|
| `session.json` | The session cookies of the signed-in account. Whoever has this file has access to the account, without knowing the password. | Windows: encrypted for the current user (DPAPI), so it is useless on another machine or account. Linux: readable by its owner only, not encrypted. |
| `config.json` | The [configuration](#configuration), including the e-mail address and the credential command if you set them. | None, plain text. |

The password is never written to disk, and the tool sends nothing anywhere except to sporteurope.tv.

- Keep the directory out of synced or shared folders (cloud drives, repositories) and decide deliberately
  whether backups may contain it. That matters most for `SETV_HOME`, which you choose yourself.
- On Linux and in containers, give the tool a user of its own or a private volume; the session file is
  only as safe as that user's home directory.
- `setv logout` ends the session on the platform and deletes `session.json`. To remove every trace of
  the tool, sign out and delete the directory.
- Use a separate `SETV_HOME` per account to keep several accounts apart.

## Interface used

Base `https://api.sporteurope.tv/api`, cookie session (`cs`). Writing calls send the header
`X-XSRF-TOKEN` with the value of the cookie `XSRF-TOKEN` (refreshed by `GET web/personal/csrf`).

| Purpose | Call |
|---|---|
| Sign in | `POST web/auth/login` with `email` and `password`; 409 with the device list at the device limit |
| Sign out | `POST web/personal/auth/logout` |
| Devices | `GET web/personal/devices`; each entry carries a signed `delete_url` (`DELETE`) |
| Account and channel | `GET web/personal/user` |
| List posts | `GET frontend/personal/assets?page=&per_page=` |
| Read / change / delete a post | `GET` / `PUT` / `DELETE frontend/personal/assets/{id}` (`PUT` takes the complete post) |
| Create a post | `POST frontend/personal/assets` |
| Stream inputs | `GET frontend/personal/livestreams` |
| Upload an image | `POST frontend/personal/media-files/images` returns `upload_url`; then multipart `POST` with field `file` |

## Development

    dotnet build
    dotnet test

The tests run against a stand-in for the API and cover sign-in, session renewal, the device limit,
request bodies, time conversion, the hiding of secrets and the choice and verification of an update.

Versions follow [Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning): `version.json`
holds major and minor, the patch number is the count of commits since that file last changed (starting at
0, so the commit that set `1.0` is `1.0.0`), and every build carries its commit id (`setv --version`, e.g.
`1.0.3+1a2b3c4d5e`). To release, run the
*Release* workflow on `main` (`gh workflow run release.yml`): it creates the tag `v<version>` and a GitHub
release with the executables, the .NET tool package and their checksums. A version with a prerelease part such as `-beta1.7` becomes a GitHub
pre-release, which the `releases/latest` links above skip. The same executables can be built locally:

    dotnet publish src/Setv -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true

## License

[MIT](LICENSE)
