# CleanWinVista 1.0.7 — Dock always comes to the front on rollover

A clean, macOS-style floating dock for Windows 11. This release fixes the dock not coming back when you move the mouse to it, especially next to a tiling window manager.

![CleanWinVista](images/social-preview.png)

## Download

**[CleanWinVista-Setup-1.0.7.exe](../../releases/download/v1.0.7/CleanWinVista-Setup-1.0.7.exe)** — 64 MB, Windows 11 x64. Per-user install, no administrator rights needed.

SHA-256: `2999718b16a31ba0cc989d9c113451424e49899814bb04b00b3626f718c8b0db`

> The installer isn't code-signed yet, so Windows SmartScreen may say "Unknown publisher". Compare the SHA-256 above before running it (`Get-FileHash .\CleanWinVista-Setup-1.0.7.exe`).

## What's new

- **The dock shows up over a window that fills the screen.** With a tiling manager such as [MiniWin](https://github.com/ElChefZ/MiniWin), a single window covers the whole monitor. The dock mistook it for a full-screen app and refused to appear when the mouse touched the screen edge. Now only windows without a title bar or resize border (video, games, F11) count as full screen.
- **Rollover brings the dock to the front in every mode.** It used to happen only at the moment the cursor entered the dock, and not at all in "Always visible". Now, while the cursor is on the dock, it checks whether another app's window covers it and moves back on top, without taking focus.

All 218 unit tests pass. To update, just run the new installer; your settings are kept.

## Support

CleanWinVista is free. Donations: **BTC** `bc1qnkpm79xsymwn0w6gyq7hthrhd247r9pcysqs2w` · **ETH** `0xaaee7cd8a131bca4372ef14823a9dfe12f2108e3`
