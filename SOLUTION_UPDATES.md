# SmartTV Updates - Background Commands, Shutdown Fix, and 15-Min Timer

## Changes Made

### 1. Fixed Shutdown Not Working in Background
**File:** `E:\SmartTV\desktop\src\SmartTV\App.xaml.cs`

**Problem:** Shutdown command didn't work when SmartTV was running in background mode (`--background`), because the input lock was still active.

**Solution:** Added `_inputLockService.Unlock("Desligando o PC");` before the shutdown command in the `EXIT_APP` case (lines 185-188). This releases the input lock before the PC shuts down, allowing the shutdown to proceed regardless of the window state.

### 2. Added 15-Minute Shutdown Timer Default
**File:** `E:\SmartTV\desktop\src\SmartTV\Views\MainWindow.xaml.cs`

**Change:** Updated the `SHUTDOWN_PC` command handler to use the configured shutdown timer instead of hardcoded 30 minutes (1800 seconds).

**Before:** `int seconds = args.GetPayloadInt("seconds") ?? 1800;`
**After:** `int seconds = args.GetPayloadInt("seconds") ?? _storage.Settings.ShutdownTimerMinutes * 60;`

### 3. Added Shutdown Timer Setting UI
**Files:** 
- `E:\SmartTV\desktop\src\SmartTV\Core\Models\AppModels.cs`
- `E:\SmartTV\desktop\src\SmartTV\Views\MainWindow.xaml`
- `E:\SmartTV\desktop\src\SmartTV\Views\MainWindow.xaml.cs`

**Changes:**

**a) AppSettings class** - Added `ShutdownTimerMinutes` property with default value of 15:
```csharp
public int ShutdownTimerMinutes { get; set; } = 15;
```

**b) Settings modal UI** - Added TextBox in `MainWindow.xaml` (lines 322-325):
```xml
<StackPanel Grid.Column="1">
    <TextBlock Text="Desligar PC após (min)" FontSize="13" Foreground="{StaticResource TextSecondaryBrush}" Margin="0,0,0,6"/>
    <TextBox x:Name="TxtShutdownTimer" Style="{StaticResource DarkTextBoxStyle}" Text="15"/>
</StackPanel>
```

**c) Save settings** - Updated `BtnSaveSettings_Click` to save the shutdown timer value (lines 1159-1162):
```csharp
if (int.TryParse(TxtShutdownTimer.Text, out int minutes))
{
    _storage.Settings.ShutdownTimerMinutes = Math.Clamp(minutes, 1, 60);
}
```

**d) Usage** - The `SHUTDOWN_PC` remote command now respects the setting:
- Default: 15 minutes (900 seconds)
- User can configure 1-60 minutes in settings
- The setting is persisted to `settings.json`

## How to Use

### Configure Shutdown Timer:
1. Open SmartTV on your PC
2. Open the cellular control at `http://<ip>:<port>/controle`
3. Click "Configurações" (Settings)
4. Find "Desligar PC após (min)" and set desired minutes (1-60)
5. Click "Salvar" to apply

### Shutdown Commands:
- **Remote control:** Use the `SHUTDOWN_PC` command from the cellular remote
- **Background mode:** Now works properly (input lock is unlocked first)
- **Default:** 15 minutes before auto-shutdown

### Background Mode:
Run `SmartTV.exe --background` to start in tray mode. Now all commands including shutdown work properly in background.