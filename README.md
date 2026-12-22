# PipDesk Lite

PipDesk turns a cheap 3.5-inch USB screen into a desk display for your AI coding sessions. It shows which Claude Code, Codex, Gemini CLI or Antigravity session is working, which has finished and which is waiting for you.

It is one Windows program. It needs no API keys, changes nothing in your assistants and works as a desktop preview even without the screen.

![Focus with one session waiting for input](preview/Focus-Input.png)

## The screen

You need the small 480 × 320 USB screen sold on AliExpress and elsewhere as a "3.5 inch IPS USB secondary screen", often for showing PC temperatures. The open source projects that support it call it **Turing Smart Screen 3.5", revision A**.

Listings look alike and sellers mix versions, so go by what Windows reports. PipDesk works only with this one:

| | |
| --- | --- |
| Device name | `USB35INCHIPSV2` |
| Hardware ID | `USB\VID_1A86&PID_5722` |

To check a screen you already have, plug it in and run this in PowerShell. It prints a line ending in `USB35INCHIPSV2` if the screen is supported:

```powershell
Get-PnpDevice -PresentOnly | Where-Object InstanceId -like '*USB35INCHIPSV2' | Select-Object InstanceId
```

## Install

You need Windows 10 or 11 with .NET Framework 4.8, which current versions already include. There is no installer and you do not need an administrator account.

1. Plug the screen in with a USB cable that carries data. Some cables only charge. Windows sets up the screen by itself.
2. Close the program that came with the screen, if it is running. Only one program can use the screen at a time.
3. Download **PipDesk.exe** from [Releases](../../releases/latest) and put it in a folder where it can stay, such as `Documents\PipDesk`.
4. Double-click it. The program is not signed, so Windows may say **Windows protected your PC**. If you trust it, choose **More info**, then **Run anyway**. You can also build it yourself, as described below.

## Set up

1. **Look at the top right of the window.** It should say **USB connected on COM** and a number. If not, see [If something is wrong](#if-something-is-wrong).
2. **Open Sources** and switch on the tools you use. Claude Code, Codex and Antigravity start switched on, Gemini CLI does not. PipDesk sees only tools that run under the same Windows account.
3. **Open Device** to set the brightness. If the picture is upside down, pick the other landscape option under **Orientation**.
4. **Start a session** in one of your tools. It appears on the screen within a few seconds. Nothing running? Turn on **Sample data** and choose **Test on USB · 15 s**.
5. Optional: turn on **Device → Start when I sign in**.

Closing the window keeps PipDesk running in the tray. Click the teal Pip icon to open it again. **Device → Quit PipDesk** stops it.

## If something is wrong

| What you see | What to do |
| --- | --- |
| **Waiting for USB display** | Try another cable and another USB port, then run the PowerShell check above. If it prints nothing, the screen is a different version. |
| **Port busy or access denied** | Close the program that came with the screen, or any other one using it. |
| **Screen not responding** | Unplug the screen for five seconds and plug it back in. |
| Lines or an old picture | **Device → Redraw screen** |
| **All clear**, but a session is open | Focus hides idle sessions, so send that session a message. Also check that its tool is on in **Sources**. |
| No Claude sessions at all | If Claude keeps its data in another folder, set it under **Sources → Claude data folder**. Sessions inside WSL are not supported. |

## Remove

Turn off **Start when I sign in**, quit PipDesk and delete `PipDesk.exe`. Your settings are in `%LOCALAPPDATA%\PipDesk`, which you can delete too.

## Build it yourself

Download the source and run `BUILD.cmd`. It uses the compiler that comes with Windows, runs the checks and writes `PipDesk.exe` next to it. Quit a running PipDesk first.

## Focus

**Scene → Focus** is the default layout. It shows only what needs you, so you can read it out of the corner of your eye.

- A session waiting for your input turns its whole row orange and moves to the top. The bar at its left edge pulses.
- When a session asks for input or finishes, the backlight flashes twice and that session fills the whole panel: orange **Needs you** for 12 seconds, green **Done** for 7.
- Until you answer a question, the panel stays at full brightness and flashes again every 30 seconds for up to ten minutes. A low normal brightness makes this stand out more. **Device → Flash when a session needs you or finishes** turns it off.
- After questions, the newest change is on top. For a working session that is when its turn started or your last message to it.
- A finished turn gets a green row. It stays until you start a new turn in that session, clear it from the tray, or two hours pass. Restarting PipDesk brings back Claude finishes from the last two hours and Codex finishes from the last 30 minutes, except those you cleared.
- An unanswered Claude question stays up for as long as its session is open. Other tools drop theirs after 24 hours.
- Working sessions show three small moving bars.
- Idle sessions never get a row. Stopped or unreadable sessions show for 30 minutes.
- Fewer sessions get bigger rows, up to five rows. When more qualify, the latest finish and the working sessions keep their rows and older finishes give way. The rest show as "+N more", and the tray lists them.
- Each row names its tool: Claude Code, Codex, Gemini CLI or Antigravity. Color only ever means state.
- When nothing is going on, the panel says **All clear**.

While Windows is locked, every layout hides the names and tools and shows "Session 1", "Session 2" and so on. Alerts wait until you unlock.

[Alert for a question](preview/Focus-Alert-Input.png) · [Alert for a finish](preview/Focus-Alert-Done.png)

[Two working](preview/Focus-Two.png) · [A busy day](preview/Focus-Busy.png) · [All clear](preview/Focus-Clear.png) · [Portrait](preview/Focus-Portrait.png)

## Six sessions

In **Scene → Six sessions**, choose **Workshop** for tiny workers, **Signal** for a status strip above the name or **Circuit** for animated electrical traces. Each Circuit square has its own path. Old Horizon Grid presets open in Circuit. The original Horizon remains available. Each tile shows the session name, provider, state and elapsed time. A full orange tile in any of the three grids means **Needs input**. The entire square pulses between two bright oranges with steady black text. A single alert cycles every four seconds. Multiple alerts take turns to limit USB traffic. Input requests come first, then other sessions by most recent change. A menu alone does not trigger a pulse. **Animate tiles** controls decorative motion in all three grids. Windows lock keeps its own weights and coffee routine.

Choose **Scene → Tile colors** to adjust all three grids. **High contrast** uses black type on white for work and on orange for input. Other sessions use white on black, with a white status strip for finished turns. **Ivory** restores the earlier cream palette. **Dark contrast** keeps a dark background with a bright working strip. **Original** restores each theme’s colors, including custom presets.

![High contrast Workshop with one idle and one working session](preview/Workshop-HighContrast.png)

[Compare Dark contrast](preview/Workshop-DarkContrast.png) · [Compare Original](preview/Workshop-Original.png) · [See six long titles](preview/Workshop-Long.png)

With widgets off, landscape gives you six 160 × 160 squares in three columns. Portrait gives you two columns. Optional widgets share a 24 px strip. Long names wrap over up to five lines. If the name still needs more room, only the text changes pages every four seconds. Small marks below show the current page. Text already shortened by a source reader stays shortened. Within each group, live sessions sort by latest source activity, newest first. Entries drop off the panel and tray after 12 hours without an update, except requests for input. Missing or invalid timestamps are excluded. A new source timestamp brings a session back. A dash marks an empty slot.

## Reading the screen

![Sessions on the Horizon theme](preview/Horizon.png)

Each row shows the session name and an icon for its tool. High contrast uses monochrome icons. In color, Claude uses an orange burst, Codex a turquoise terminal, Gemini a purple sparkle and Antigravity a multicolored arch. Turn on **Device → Hide session names on the screen** to show short codes instead of names on the panel, preview and tray. **Hide names when inspecting** controls the separate PC reveal. Duplicate names from one provider get a short code. State indicators distinguish working, finished, waiting, stopped, unknown and idle. See [the quick guide](GUIDE.md).

**Device → Sessions on screen** selects 4–10 rows in the other themes. Switching back from a grid restores the previous count. If more requests are waiting than there are slots, the newest requests are shown. Right-click the tray icon and open **Sessions** for recent records, including sessions currently off screen. **Clear shown** acknowledges completed turns in the preview. The tray can acknowledge a single turn or the last completed USB frame. A new turn replaces the previous mark. Unacknowledged finishes whose records disappear are retained in memory for up to two hours from last sighting, capped at 256. Disabling a source or quitting clears its history. To keep cleared finishes from returning after a restart, `%LOCALAPPDATA%\PipDesk\cleared.json` holds a hash and a finish time for each one, with no titles or session IDs.

**Sample data** is for testing layouts. In a grid, set **Sample sessions** from 0 to 6. Try 2, then turn on **Extra-long sample names** to check the fit. **Test on USB** sends a labeled, temporary sample to the display and restores actual tracking after 15 seconds. Other settings such as theme, sources and brightness still apply to the real layout.

## Sources and limits

![Source selection with sample signals](preview/Sources.png)

- **Claude Code** reads small PID records from `~/.claude/sessions` or `CLAUDE_CONFIG_DIR`. The folder picker can override this. Process creation time is checked when available. Some approval prompts can remain busy. Claude Code calls a session idle when its turn ends, even if a command is still running in the background. PipDesk then looks for a shell started by that session, by process name, parent and start time, and shows the session as working until the command ends. Commands older than an hour are treated as servers and ignored.
- **Codex** reads recent turn state from local `thread_history_*.sqlite` and thread names and timestamps from `state_*.sqlite` under `CODEX_HOME` or `~/.codex`. Archived threads, low-level exec jobs and subagents are excluded. For busy and recently completed turns, PipDesk also checks the last 128 KiB of the matching local Codex session file for question and reply events. The file may contain private messages. The detector keeps only a pending timestamp and does not display or save the question or answers. An asynchronous question remains pending after the initial tool acknowledgment. A user message, a new turn or an abort resets it. Other approvals, events outside the tail and dismissals without a corresponding event can be missed. Builds without this local schema will report missing or unsupported data.
- **Antigravity** looks for summary databases under `~/.gemini/antigravity`, `antigravity-cli` and `antigravity-ide`. These are snapshots of the most recently persisted state, which may lag or miss a turn. It does not open Antigravity transcripts.
- **Gemini CLI** estimates activity from user, model and tool status fields in `~/.gemini/tmp/*/chats/session-*.jsonl` or older JSON files. This is an opt-in local read of chat files. The parser discards message bodies, tool arguments and results. Very long lines, partial responses and complex tool chains can produce unknown or inaccurate states. Source labels and names can themselves contain personal information.
- Claude uses live processes. The other tools show recent activity, not an inventory of open windows. Inactive records expire after 30 minutes. The 12-hour display limit also applies to active records, but not to requests for input. Some sources expire earlier. The source formats are internal and may change. Brief turns between polls can be missed. Monitoring does not install hooks, edit assistant settings, read credentials or forward session information to another computer.

## Customize

Alongside the three grids, **Scene** offers Slavic Crew, Executive, Minimal, Drava, Horizon, Fjord and Midnight. Drava is a night river where each row is a fishing float: it bobs while working, dips with a pulsing orange tip when it needs you, and a fish jumps when it finishes. Its sky follows the real hour. On the landscape scenes, Shuffle cycles through typing, weights, running and painting every 16 seconds. You can choose a single animation or switch it off. Animations are decorative. The rows carry the actual states.

**Widgets** controls the optional top row. Clock, date and weather start off. Reorder them with the arrows and choose 12/24 hours and °C/°F. For personal weather, enable Weather, type a city, search and select a result. Only the search and forecast go online. The free [Open-Meteo service](https://open-meteo.com/en/terms) is for non-commercial use. Data come from [Open-Meteo](https://open-meteo.com/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), with rounded temperatures and shortened condition descriptions. The service receives the city search and selected city coordinates, not assistant data. The screen does not show the city name. Forecasts refresh every 20 minutes. If offline, weather shows a dash and retries after five minutes. Disable weather to turn requests off.

**Export preset** writes shareable layout JSON. Import a preset on another PC to restore the scene, animation, row count, widget order and units. Import never switches on weather, connects sources or transfers the selected city. For a custom grid, select Original under Tile colors and start with an export from your chosen scene to customize the eight RGB colors. Grid scenes use `workshop`, `signal` or `circuit`. The grid palette holds working, input, done, idle and stopped backgrounds, a band base, provider text and title text. Status highlights and Circuit tracks use fixed colors.

Personal preferences stay in `%LOCALAPPDATA%\PipDesk\settings.json`. **Device → Keep layout next to PipDesk.exe** writes only the layout, orientation and brightness to `PipDesk.settings.json`. Earlier full sidecars are ignored and may contain private data. Keep them out of shared folders. Choose sources and weather separately on each Windows account. Provider paths must be local and cannot use junctions or network shares. Disable optional sign-in startup before moving the app.

## Maintenance

Only the present `USB\VID_1A86&PID_5722\USB35INCHIPSV2` panel is addressed. The app detects its COM port, retries after disconnect, and sends changed RGB565 tiles. It leaves the factory firmware intact. If busy, close the vendor monitor app. If a stale image remains, disconnect the panel for several seconds and reconnect. If upside down, use Landscape flipped.

Run `BUILD.cmd` to compile with the Windows .NET Framework compiler and run the core checks. Quit a running copy first when rebuilding in place. The tests use artificial records. Run `preview\DashboardCheck.exe` separately for the hidden WPF interaction tests. `preview\SourceCheck.exe` reports local source counts without titles. `preview\DisplayCheck.exe --send` runs a short sample-data hardware test with the app closed.

All scenes, the river angler and the animated field robot are original drawings generated by this code. Protocol references include [Turing Rev A](https://github.com/mathoudebine/turing-smart-screen-python/blob/main/library/lcd/lcd_comm_rev_a.py) and [USB35INCHIPSV2 notes](https://github.com/Kwonsunuk/turing-lcd-monitor). Additional references include [Claude session records](https://agent-standup.com/claude-code-session-files/), [Gemini CLI event types](https://github.com/google-gemini/gemini-cli/blob/main/packages/core/src/services/chatRecordingTypes.ts), [Open-Meteo geocoding](https://open-meteo.com/en/docs/geocoding-api) and [forecast fields](https://open-meteo.com/en/docs).
