# CleanWinVista 1.0.5 — Dock always on top

A clean, macOS-style floating dock for Windows 11. This release keeps the dock in front of your windows.

![CleanWinVista](images/social-preview.png)

## Download

**[CleanWinVista-Setup-1.0.5.exe](../../releases/download/v1.0.5/CleanWinVista-Setup-1.0.5.exe)** — 65 MB, Windows 11 x64. Per-user install, no administrator rights needed.

SHA-256: `b1839a361cda2a55fe9b0bde93d2c6a82c998c7dbafb547d8f47fd8581fc536a`

> The installer isn't code-signed yet, so Windows SmartScreen may say "Unknown publisher". Compare the SHA-256 above before running it (`Get-FileHash .\CleanWinVista-Setup-1.0.5.exe`).

## What's fixed

- **The dock could end up behind other windows.** Another app (a window manager that reorders windows, or a full-screen app) could push it underneath. Now, whenever the dock reappears or the mouse reaches it, it moves back above all windows, without taking focus.

All 218 unit tests pass. To update, just run the new installer; your settings are kept.

## Support

CleanWinVista is free. Donations: **BTC** `bc1qnkpm79xsymwn0w6gyq7hthrhd247r9pcysqs2w` · **ETH** `0xaaee7cd8a131bca4372ef14823a9dfe12f2108e3`
