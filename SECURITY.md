# Security policy

## Security and trust

The Vintage Story module executes C# with the current user's Windows permissions and starts the vendor server executable. WindowsGSH cannot guarantee arbitrary third-party modules or the authenticity of manually supplied server files. Review this repository, its manifest, and download origins before use.

## Download modules safely

Use the official [WindowsGSH.VintageStory repository](https://github.com/WindowsGSH/WindowsGSH.VintageStory) or an independently verified source, and review its manifest and executable code before installing. Obtain the server package only from your authenticated official Vintage Story account.

## Protect credentials and server data

This module does not collect or write Vintage Story account credentials. If `VintagestoryData` contains admin passwords or tokens in vendor configuration, restrict filesystem access to it and never post it, along with save data, logs, or backups, in issues or support requests.

## Report a vulnerability

Use the [private repository advisory page](https://github.com/WindowsGSH/WindowsGSH.VintageStory/security/advisories/new) or contact maintainers privately. Do not publicly disclose an unpatched issue or credential.

## Include in a report

Include the module and WindowsGSH versions, affected workflow, reproduction steps, impact, and the smallest redacted diagnostic sample needed to reproduce the issue.

## Supported versions

Security fixes target the latest module release and current WindowsGSH module API unless stated otherwise.
