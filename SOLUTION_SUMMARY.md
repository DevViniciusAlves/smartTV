# SmartTV Background Commands Solution

## Problem
The user wanted SmartTV commands to work in the background (not requiring the TV to be literally open on screen), and for streaming apps to open properly when commanded.

## Root Cause
The `OnBackgroundRelayCommand` method in `App.xaml.cs` only handled a limited set of commands (VOL_UP, VOL_DOWN, MUTE, volume SET, audio outputs, mouse move/click, SHOW_WINDOW, EXIT_APP). The `OPEN_STREAM` command was not handled in background mode.

## Solution
Added `OPEN_STREAM` case to the `OnBackgroundRelayCommand` method in `App.xaml.cs` (lines 188-195).

### Changes Made
File: `E:\SmartTV\desktop\src\SmartTV\App.xaml.cs`

Added switch case for `OPEN_STREAM` that:
1. Extracts stream ID from command payload (`streamId` or `id`)
2. Looks up the `StreamProfile` by ID
3. If found, shows the main window via `ShowOrCreateMainWindow()`

### How It Works

1. **Background mode**: Run `SmartTV.exe --background` to start in tray mode without showing the main window

2. **Volume commands**: WORK in background (VOL_UP, VOL_DOWN, MUTE, SET_VOLUME)

3. **Streaming commands**: When `OPEN_STREAM` is received in background mode:
   - `OnBackgroundRelayCommand` shows the main window
   - The main window's `HandleRemoteCommandAsync` processes the OPEN_STREAM
   - The streaming view opens with the selected service

4. **Existing flow**: The main window's own command handler already properly opens streaming apps via `WebViewHost.OpenStreamAsync(profile)`

### Usage
```bash
# Start SmartTV in background mode
SmartTV.exe --background

# Use cellular control at http://<tv-ip>:<port>/controle to send commands
# - Volume up/down/mute work immediately in background
# - Streaming shortcuts open the main window and streaming app
```

### Files Modified
- `E:\SmartTV\desktop\src\SmartTV\App.xaml.cs` - Added OPEN_STREAM handling in background relay command handler