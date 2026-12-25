# SporteuropeTV-CLI (`setv`)

Unofficial command-line client for the creator area of [sporteurope.tv](https://sporteurope.tv): list and
inspect the posts of your channel, create livestream posts as drafts, change them and publish them.

The official Creator API of sporteurope.tv is read-only. This tool therefore uses the same internal web
interface as the website itself, with the session of its own browser profile. That interface is
undocumented and can change at any time. The project is not affiliated with sporteurope.tv.

## How signing in works

`setv login` opens a browser window in which you sign in by hand. The tool never sees or stores your
password; afterwards it works with the session cookies of that browser profile only. Each sign-in counts
as a device on the platform, so the tool keeps and reuses the session instead of signing in again.

The profile lives outside of any synced folder (see [Files](#files)). Treat it like a password: whoever
has the folder has access to the account.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Google Chrome (default). Another Chromium browser can be configured with `setv config set browser msedge`.
  With `setv config set browser chromium` the tool uses Playwright's own Chromium, which needs a one-time
  download: `pwsh src/Setv/bin/Debug/net10.0/playwright.ps1 install chromium`.

## Install

    dotnet pack src/Setv -c Release
    dotnet tool install --global SporteuropeTV.Cli --add-source artifacts

The package contains the browser driver for the platform it was packed on, so pack it on the kind of
machine you install it on. To run from the source tree without installing: `dotnet run --project src/Setv -- <command>`.

## Commands

    setv login [--auto-close]     open the browser window and sign in by hand
    setv whoami                   account and channel of the session
    setv list [--status DRAFT|PUBLISHED|SCHEDULED] [--type LIVESTREAM|VIDEO] [--upcoming] [--limit N]
    setv show <id>                details of a post
    setv livestreams              stream inputs of the channel
    setv create --title "League: Home vs. Away" --description-file text.txt --start "2026-11-29 15:45"
                [--image picture.jpg] [--livestream <name|id>] [--yes]
    setv update <id> [--title ...] [--description-file ...] [--start ...] [--image ...]
                [--allow-published] [--yes]
    setv publish <id> [--yes]     publish a draft
    setv unpublish <id> [--yes]   take a post back to draft
    setv config                   show defaults and file locations
    setv config set <key> <value> | setv config unset <key>

`setv <command> --help` describes every option.

- **Writing commands are a dry run unless `--yes` is given.** The dry run prints the request that would be sent.
- `create` always creates a draft. Publishing is a separate step.
- `update` refuses to touch a post that is not a draft unless `--allow-published` is given.
- `--start` is local time of this computer. A time with an offset (`2026-11-29T15:45+01:00`) is taken as is.
- The read commands accept `--json` for the raw API answer. Stream keys, passphrases and tokens are
  replaced by `<hidden>` in every output.
- Hashtags in a description become tags of the post on the platform.
- Limits of the platform: title 10 to 250 characters, description 10 to 1200 characters.

Exit codes: `0` success, `1` error, `3` not signed in (no session, session expired, or sign-in not completed).

## Configuration

| Key | Meaning | Default |
|---|---|---|
| `language` | Content language of new posts and of API answers: `de`, `en`, `it` or `fr`. Per call: `--language`. | `de` |
| `default-livestream` | Stream input (name or id) used by `create` without `--livestream`. A channel with a single input needs neither. | none |
| `browser` | Browser channel of the session profile: `chrome`, `msedge`, ... or `chromium`. | `chrome` |

## Files

Everything is stored below `%LOCALAPPDATA%\setv-cli` (Linux/macOS: the local application data directory,
e.g. `~/.local/share/setv-cli`). Set the environment variable `SETV_HOME` to use another directory, for
example to keep several accounts apart.

- `profile/` - browser profile with the session
- `config.json` - the configuration above

## Interface used

Base `https://api.sporteurope.tv/api`, cookie session. Writing calls send the header `X-XSRF-TOKEN` with
the value of the cookie `XSRF-TOKEN` (refreshed by `GET web/personal/csrf`).

| Purpose | Call |
|---|---|
| Account and channel | `GET web/personal/user` |
| List posts | `GET frontend/personal/assets?page=&per_page=` |
| Read / change a post | `GET` / `PUT frontend/personal/assets/{id}` (`PUT` takes the complete post) |
| Create a post | `POST frontend/personal/assets` |
| Stream inputs | `GET frontend/personal/livestreams` |
| Upload an image | `POST frontend/personal/media-files/images` returns `upload_url`; then multipart `POST` with field `file` |

A session that answers 401 after some days is often not signed out: the website renews it while a page
loads. The tool does the same once (loads the start page in the background) before it asks for a new sign-in.

## Development

    dotnet build
    dotnet test

The tests cover everything that does not need the website: request bodies, time conversion, hiding of
secrets, choice of the stream input.

## License

[MIT](LICENSE)
