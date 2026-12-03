# Bot Bell for Orca

[한국어](README.ko.md)

A desktop bell for your [Orca](https://github.com/stablyai/orca) bots. Bot Bell collects two
things and puts them on a small bell that floats over any window on your Windows desktop:

| Kind | When it appears | When it goes away |
| --- | --- | --- |
| **Question** | A bot item is in *Needs you* with a question for you | By itself, once you answer and the item leaves *Needs you*. It always counts on the badge. |
| **Message** | A bot finished saying something in a chat (Home or another) that you have not opened yet: morning briefings, mail alerts, reports | When you click it (Orca opens that chat), press its bin, or use *Clear all messages* |

Bots on other PCs paired with this Orca are included; their name gets a small `· <PC name>`.
Ordinary agents in workspaces (not bots) are not collected.

It comes in two parts:

- **The Orca plugin** (`mhkang25.bot-bell`, this repository's `plugin/` folder). A background
  worker without a panel. It reads your bots through the Orca CLI and serves the list to the widget
  on `127.0.0.1`.
- **The bell widget** (`BotBell.exe`, `widget/`). A small always-on-top WPF window for
  Windows 10/11 x64. Orca's plugin catalog cannot install programs, so the widget is a separate
  download from [Releases](https://github.com/mhkang25/orca-bot-bell/releases).

## Install

### 1. The plugin

In Orca: **Settings → Plugins**, find **Bot Bell** in the community catalog and install it.
If you have not added the community catalog yet, add it first (Settings → Plugins → Add
marketplace, URL `https://github.com/stablyai/orca-community-plugins.git`, ref `main`).

Or open its page: [Open in Orca](https://orca.dev/plugins/mhkang25.bot-bell?catalog=community)

From a terminal:

```sh
orca plugin install mhkang25.bot-bell --json        # from the community catalog
orca plugin install mhkang25/orca-bot-bell --json   # or straight from this repository
```

It runs code, so Orca asks you to approve it once (see [What it can do](#what-it-can-do)).
Requires Orca 1.4.259 or later.

### 2. The widget (optional, Windows)

1. Download `BotBell-widget-win-x64-v<version>.zip` from the
   [latest release](https://github.com/mhkang25/orca-bot-bell/releases/latest).
2. Unzip it anywhere.
3. In that folder: `powershell -ExecutionPolicy Bypass -File install.ps1`

It copies `BotBell.exe` (self-contained, no .NET install needed) to
`%LOCALAPPDATA%\OrcaInbox\widget`, starts it at sign-in (current user only, no admin rights) and
starts it now. The bell shows up at the bottom right; drag it anywhere.
`install.ps1 -NoAutostart` skips the sign-in entry. `uninstall.ps1` removes the widget and its
settings and leaves the plugin alone.

## Without the widget

The plugin works on its own, with less to see. As long as no widget has connected since the
plugin started, Orca's status bar shows **Bot Bell N** (N questions and messages waiting; amber
when a question is waiting) and hides it when nothing is waiting. There is no list inside Orca:
answer questions and read messages in the bots' own chats. Once the widget connects, the status
bar item stays hidden.

## Using the widget

- Click the bell to open the list. Filters: All, Questions, Messages.
- Click a question: Orca opens that bot's home chat (`orca://bot/<id>`). The question stays until
  you answer it.
- Click a message: Orca opens that bot's chat and the message leaves the list. The bin removes it
  without opening.
- *Clear all messages* (list header or right-click menu) removes every message and keeps the
  questions.
- New items fly into the bell as the bot's face (or a letter). While something is waiting, the
  bell blinks every 30 seconds (`ReminderSeconds` in `%LOCALAPPDATA%\OrcaInbox\widget.json`,
  `0` turns it off).
- Right-click menu: bell style and list style (white or black), new item animation (bot face or
  letter), reset position, quit.
- The widget follows the Windows display language: Korean when it is Korean, English otherwise.
  `BOTBELL_LANG=en` or `BOTBELL_LANG=ko` forces one.

## What it can do

Orca shows this list when you approve the plugin.

- **Runs its own code** (`trusted-worker`) in a separate Node.js process with your user account's
  access to this machine.
- `agent:read`: hear when a bot chat's status changes, to refresh quickly.
- `workspace:read` / `workspace:write`: find a bot's home workspace and open it when you click an
  item.
- `storage:own`: keep the list (latest 200; questions you have not answered are never dropped),
  the ids of messages you removed, and the last known names and faces of bots on paired PCs.

What the worker actually does:

- Runs read-only Orca CLI commands: `orca bot list`, `orca bot item list --status needs-you`,
  `orca bot chats`, `orca worktree ps`, `orca environment list` (with `--environment <server>`
  for paired PCs).
- Reads bot names and avatars from `%USERPROFILE%\.orca\bots\*\bot.json`.
- For bots on paired PCs, it loads Orca's own runtime client from the Orca installation to read
  their avatars (`bots.list`, `bots.avatar.read`), because the CLI has no command for that. Like the
  Orca CLI, it runs the environment store inline (needed from Orca 1.4.287). The last faces it got are
  kept, so they stay while that PC is off. If an Orca update moves those files, bots that were never
  read show their initials.
- Serves the list to the widget on `127.0.0.1` only, on a port from 47823, with a random token
  written to `%LOCALAPPDATA%\OrcaInbox\endpoint.json`. Nothing is sent anywhere else, and there is
  no tracking or telemetry.

It never answers questions, sends anything to your bots, or changes other PCs. *Clear all
messages* and the bin only change Bot Bell's own list.

## Files

| Path | What |
| --- | --- |
| `%LOCALAPPDATA%\OrcaInbox\endpoint.json` | Port and token for the widget, written by the plugin |
| `%LOCALAPPDATA%\OrcaInbox\widget.json` | Bell position and widget settings |
| `%LOCALAPPDATA%\OrcaInbox\widget\BotBell.exe` | The widget, when installed with `install.ps1` |
| `%LOCALAPPDATA%\OrcaInbox\avatars\` | Uploaded avatars of bots on paired PCs |

## Build from source

Plugin:

```sh
cd plugin
orca plugin validate . --json
orca plugin test . --json          # unit tests, no Orca needed
npm install && npx tsc -p .         # type check (run `orca plugin types .` first)
```

`ORCA_INBOX_LIVE=1 orca plugin test .` also runs one read-only check against the real Orca CLI.

Widget (.NET 8 SDK):

```powershell
dotnet build widget\BotBell\BotBell.csproj -c Release
powershell -ExecutionPolicy Bypass -File widget\make_release_zip.ps1 -OutDir <folder>
```

The bot pictures in `plugin/assets/` come from Orca's own avatar art (MIT); see
[plugin/THIRD_PARTY_NOTICES.md](plugin/THIRD_PARTY_NOTICES.md). `plugin/tools/make_faces.py`
regenerates them from an Orca installation when Orca adds new mascots or outfits.

## License

[MIT](LICENSE). Bot Bell is an independent community plugin, not made or endorsed by the Orca
team.
