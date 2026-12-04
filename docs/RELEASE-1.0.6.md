# CleanWinVista 1.0.6 — Installer offers CleanPano and MiniWin

A clean, macOS-style floating dock for Windows 11. In this release the installer can also fetch my other free apps.

![CleanWinVista](images/social-preview.png)

## Download

**[CleanWinVista-Setup-1.0.6.exe](../../releases/download/v1.0.6/CleanWinVista-Setup-1.0.6.exe)** — 64 MB, Windows 11 x64. Per-user install, no administrator rights needed.

SHA-256: `da371744515a2769e9d385fbbe375e3abc4582134bb9996d706e05c8fbd8a131`

> The installer isn't code-signed yet, so Windows SmartScreen may say "Unknown publisher". Compare the SHA-256 above before running it (`Get-FileHash .\CleanWinVista-Setup-1.0.6.exe`).

## What's new

- **Optional CleanPano and MiniWin in the installer.** Two unticked boxes on the Options step: [CleanPano](https://github.com/CleanPano/CleanPano), my free PC cleaner, and [MiniWin](https://github.com/ElChefZ/MiniWin), tiling windows. If you tick one, the latest installer is downloaded from that app's GitHub release over HTTPS, its SHA-256 is checked, and its own installer opens when you click Finish. If the download fails, the dock still installs and the last page shows where to get the app.
- **Nothing is bundled any more.** The CleanPano installer used to ship inside this one; now nothing is downloaded unless you tick a box, and the installer is about 1 MB smaller.

All 218 unit tests pass. To update, just run the new installer; your settings are kept.

## Support

CleanWinVista is free. Donations: **BTC** `bc1qnkpm79xsymwn0w6gyq7hthrhd247r9pcysqs2w` · **ETH** `0xaaee7cd8a131bca4372ef14823a9dfe12f2108e3`
