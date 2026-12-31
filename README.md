# Roos Works Shutdown Timer

Shuts down, restarts or sleeps your Windows PC after a timer, at a set time, when a program closes, when a
download is done, or when CPU and GPU usage stay low. Follows the light or dark setting of Windows.

<!-- download -->
**[Download Shutdown Timer 1.2.0](https://github.com/roos-works/shutdown-timer/raw/main/updates/Roos-Works-Shutdown-Timer-1.2.0.exe)**

You need Windows 10 or 11 and the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64).
There is no installer: put the exe in a folder of your own and start it. The exe is not digitally signed, so Windows may show a SmartScreen warning.

## Good to know

- **Test mode** runs the whole plan but leaves the PC on.
- Every plan ends with a warning: keep the PC on, add 30 minutes, or do it now.
- Closing the window while a plan is running keeps it in the tray, next to the clock. Without a plan, closing stops the app.
- "Download done" looks at all download traffic on the PC. Without a network connection it keeps waiting.
- "Program closes" waits until every copy of that program has been closed for 10 seconds.
- "PC is quiet" uses the average CPU and GPU usage of the last 30 seconds, so a short peak does not count. For the GPU it takes the busiest part, like Task Manager. Watching a video can count as quiet too. If Windows gives no GPU usage on your PC, choose CPU.
- If the PC was asleep at the planned moment, the plan is skipped.
- To remove the app, delete the exe and the folder `%APPDATA%\Roos Works Shutdown Timer` (settings, history and installation number).

## Updates

The app looks in this repository for a new version when it starts and then every 24 hours. It only updates when you click
**Update to ...**, and never offers that while a plan is running. See [CHANGELOG.md](CHANGELOG.md) for what changed.

## Usage reporting

The app sends a small usage report to Roos Works (roos-works.com) when it starts and then every 24 hours while it is running:
the name and version of the app, the name and version of Windows, and a random number that belongs to the installation.
It doesn't contain your name, computer name, files, settings or anything you do in the app. This can't be turned off.
The full text is in the About window (the "i" at the top).

## Licence

Copyright (C) 2026 Roos Works

This program is free software under the [GNU General Public License version 3](LICENSE.txt) (GPL-3.0-only).
It comes without any warranty. The fonts Chakra Petch and Inter have their own licence, the SIL Open Font License; see `src/Fonts`.

## For developers

From `src`: `dotnet publish -c Release -o ..\app`. `PlanEngine.cs` has the rules, `PowerActions.cs` is the only file that can turn off the PC.

- `--selftest <file>` checks the logic with a fake clock. `--render <folder>` saves pictures of every screen.
- With `SHUTDOWNTIMER_TEST_ROOT` set to an empty folder, the app keeps its settings there, refuses to turn off the PC and sends nothing.
- `src\tools\test-online.ps1` tests check-ins and updates with a server on this PC.
- `src\tools\publish-update.ps1` prepares a release in `updates`. Pushing that to `main` offers it to all users.
