# Vintage Story Dedicated Server

[![WindowsGSH](.github/assets/windowsgsh-badge.svg)](https://windowsgsh.com)
[![Status](https://img.shields.io/badge/status-needs_live_test-F59E0B)](#status)
[![Module version](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FWindowsGSH%2FWindowsGSH.VintageStory%2Fmain%2FVintageStory.mod%2Fmodule.json&query=%24.version&prefix=v&label=module&color=0F766E)](VintageStory.mod/module.json)
[![Requires WindowsGSH](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FWindowsGSH%2FWindowsGSH.VintageStory%2Fmain%2FVintageStory.mod%2Fmodule.json%3Fbadge%3Dminimum&query=%24.minimumWindowsGshVersion&prefix=v&label=requires%20WindowsGSH&color=2563EB)](VintageStory.mod/module.json)
[![Licence](https://img.shields.io/badge/licence-MIT-64748B)](LICENSE.md)

This module launches, monitors, and backs up Vintage Story dedicated servers.

## Status

**NEEDS LIVE TEST.** Executable resolution and launch arguments pass static host validation. End-to-end behavior requires a current live server.

## Installation

WindowsGSH does not download Vintage Story. Install or copy the authenticated official Windows package into the server folder yourself, then point WindowsGSH at it; the module launches `VintagestoryServer.exe` directly.

## Configuration

WindowsGSH launches the server with `--dataPath VintagestoryData` on every start. There is no separate settings file managed by this module; the server's own configuration under `VintagestoryData` is left untouched.

## Networking

| Purpose | Default | Protocol | Exposure |
| --- | ---: | --- | --- |
| Game traffic | `42420` | TCP | Public; firewall/UPnP eligible |

## Query, console, and administration

WindowsGSH reports supervised process state. RCON and remote administration are not advertised until implemented and verified.

## Files and backups

- Executable: `VintagestoryServer.exe`
- Data path: `VintagestoryData`
- Backup target: `VintagestoryData` directory

## Known limitations

- The configured Game Port is declared to WindowsGSH for host/firewall purposes but is not currently passed to the server process; the actual listening port is whatever the server's own configuration under `VintagestoryData` specifies.
- Installation is manual; WindowsGSH cannot verify the package is the authenticated official build.
- RCON is not implemented.

## Beta verification checklist

- [ ] Install an authenticated official Vintage Story package and verify `VintagestoryServer.exe`.
- [ ] Confirm `--dataPath` resolves to `VintagestoryData` and existing configuration is honored.
- [ ] Start, attach, restart WindowsGSH, stop, and confirm `VintagestoryData` is preserved.
- [ ] Verify direct connection and player join on the port the server actually listens on.
- [ ] Test direct and WindowsGSM `serverfiles` imports using Copy and Adopt.
- [ ] Back up and restore `VintagestoryData`.

## Support

Report issues through the [issue tracker](https://github.com/WindowsGSH/WindowsGSH.VintageStory/issues) with sanitized version and log details. Never post credentials or private world data.

## Support development

If you like the work I do and would like to support continued WindowsGSH and module development, you can contribute here:

- [Ko-fi](https://ko-fi.com/shenniko)
- [PayPal](https://paypal.me/shenniko)

## Trust and source

Modules execute with WindowsGSH's Windows permissions. Review [`VintageStoryModule.cs`](VintageStory.mod/VintageStoryModule.cs), [`module.json`](VintageStory.mod/module.json), and [SECURITY.md](SECURITY.md) before installing. Obtain Vintage Story server files only through your authenticated official Vintage Story account.
