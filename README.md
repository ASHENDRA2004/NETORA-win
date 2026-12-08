# NETORA for Windows

See how much internet data your PC uses: live speed, which apps use the most, per-network history, data plans with
alerts, and weekly/monthly reports. Everything stays on your PC.

Windows 10 (1809+) and Windows 11 · x64 and ARM64 · C# / .NET 10 / WPF with the Windows 11 Fluent theme.
Companion to [NETORA for macOS](https://github.com/ASHENDRA2004/NETORA-APP).

**[⬇ Download the latest version](https://github.com/ASHENDRA2004/NETORA-win/releases/latest)**

<p align="center">
  <img src="docs/screenshots/overview-dark.png" width="640" alt="Overview page, dark theme">
  <img src="docs/screenshots/flyout-light.png" width="230" alt="Tray flyout, light theme">
</p>

| Applications | Data plans |
|---|---|
| ![Applications](docs/screenshots/apps-light.png) | ![Data plans](docs/screenshots/plans-dark.png) |
| **Live monitor** | **Reports** |
| ![Live monitor](docs/screenshots/live-dark.png) | ![Reports](docs/screenshots/reports-light.png) |

<sub>Screenshots use synthetic demo data (`NETORA.exe --screenshots`), rendered on the Windows build machine.</sub>

---

## Install

1. Download **`NETORA-Setup-<version>-x64.exe`** from the [latest release](https://github.com/ASHENDRA2004/NETORA-win/releases/latest)
   (on a Snapdragon / ARM PC, take the `arm64` file).
2. Run it. Windows SmartScreen may say **“Windows protected your PC”** because the installer isn't signed with a paid
   code-signing certificate. Click **More info → Run anyway**.
3. Click through the installer (no administrator password needed). Tick **Start NETORA when I sign in** to keep it running.
4. NETORA opens its dashboard and adds an icon (↓↑ arrows) to the notification area. If you can't see it, click **^** on the
   taskbar and drag the icon onto the taskbar so it always shows.

No installer wanted? Download `NETORA-<version>-x64-portable.zip`, extract it anywhere and run `NETORA.exe`.

To uninstall: **Settings → Apps → Installed apps → NETORA → Uninstall**. Your history stays in
`%LOCALAPPDATA%\NETORA` until you delete that folder (or use Settings › Data › Delete all data first).

## Using it

| Where | What you get |
|---|---|
| Tray icon | The arrows light up while downloading/uploading; hover for live speed and today's total. **Left-click** opens the quick panel, **right-click** for Dashboard, Live monitor, Reports, Speed meter, Settings, Quit. |
| Quick panel | Live ↓/↑ speed with a 60-second graph, today's total, your plan's remaining data, top 5 apps today, last 7 days. |
| Speed meter | Optional small always-on-top ↓/↑ readout you can drag anywhere (Windows can't show text in the tray). Turn on in Settings or the tray menu. |
| Overview | Today / yesterday / week / month / year / all time; totals with change vs previous period; hourly, daily or monthly chart; top apps; networks; plans; a 7×24 “when you use data” heatmap. |
| Live monitor | Download/upload speed, 10-minute graph with hover read-out, session total, VPN tunnel speed, apps using the network right now. |
| Applications | Per-app download/upload/total and share, donut chart, search and sort, daily history per app, an explicit *Unattributed* row. |
| Networks | Every Wi-Fi / Ethernet / cellular network with today/week/month totals and a 30-day chart; rename or remove. Metered connections are flagged. |
| Data plans | Allowance, reset day, warning/critical %, optional daily limit, all networks or only some (e.g. your phone hotspot). Shows remaining, days left, what you can use per day, average, projection and estimated run-out date. |
| Reports | Weekly, monthly or custom range: totals, change, busiest day, chart, top apps, networks. Export **CSV** / **JSON**, or **Print → Microsoft Print to PDF**. |
| Alerts | 50 / 75 / 90 / 100 % of a plan plus your own thresholds, daily limit, unusually high usage, apps downloading heavily in the background, weekly and monthly reports — each sent once. |

## Per-app usage needs administrator rights

Windows only lets administrators see which program is using the network (the same data Resource Monitor shows, read
through the kernel's network event trace). So:

* **Total usage, networks, plans, alerts and reports always work**, without administrator rights.
* For **per-app usage**, open Settings › Per-app usage › **Restart as administrator** (one UAC prompt). Once elevated, you can
  tick **Start with administrator rights** under Startup so per-app tracking runs from sign-in without prompts.
* Traffic recorded while per-app tracking was off appears as **Unattributed**.

## How it measures

* **Totals** come from the 64-bit byte counters Windows keeps for every network adapter, read every second (configurable).
  Each reading is subtracted from the previous one; the first reading after start is only a baseline, adapter resets
  and implausible jumps are handled, and loopback, Hyper-V/WSL/VirtualBox/VMware virtual adapters and IPv6 transition
  tunnels are ignored. **VPN tunnels** are shown separately and not added, because the same traffic is already counted
  (encrypted) on your Wi-Fi or Ethernet adapter.
* **Per-app** numbers come from the kernel TCP/IP event trace (sizes and process IDs only), grouped by program, so every
  Chrome or Edge process counts towards one row. Loopback traffic is excluded.
* **Network name** is the Windows network profile name (the Wi-Fi name for Wi-Fi); the *metered* flag comes from Windows.
* History is stored in 15-minute buckets in a local SQLite file, so days and weeks follow your time zone (including
  +05:30 and daylight saving changes).
* Numbers can differ a little from your provider's: they count at their end, with their own rounding and overhead.

## Privacy

No account, no analytics, no ads, no telemetry; NETORA makes no network requests of its own. It never reads packet
contents, websites, passwords or messages. Data: `%LOCALAPPDATA%\NETORA\netora.db` (settings in `settings.json` next to it).

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
dotnet test tests/Netora.Core.Tests
dotnet publish src/Netora.App -c Release -r win-x64 --self-contained -o out/win-x64
out\win-x64\NETORA.exe
```

Checks the build machine runs (see [.github/workflows/build.yml](.github/workflows/build.yml)):

```powershell
out\win-x64\NETORA.exe --selftest selftest.json     # real counters, a real ~25 MB download, per-app trace, database
out\win-x64\NETORA.exe --screenshots shots          # renders every page with synthetic demo data
iscc /DVersion=1.0.0 /DArch=x64 installer\netora.iss  # installer (Inno Setup 6.3+)
```

## Project layout

```
src/Netora.Core/        Platform-independent logic: counters, storage, periods, plans, alerts, reports (unit tested)
src/Netora.App/         Windows app: tray icon, quick panel, dashboard pages, charts, services
  Services/             Adapter counters, network identity, ETW per-app trace, sampler, startup, single instance
tests/Netora.Core.Tests xUnit tests
installer/netora.iss    Inno Setup script
```

## License

[MIT](LICENSE)
