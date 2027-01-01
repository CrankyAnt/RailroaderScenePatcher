#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
<#
.SYNOPSIS
Sends mouse and keyboard steps to the running test game and takes pictures of its window, in one call.

.DESCRIPTION
Each step is one text. Coordinates are pixels of the game's picture, from its top left corner.
  click 900,430      right 900,430     double 900,430     move 900,430     drag 900,430,1200,500     wheel 900,430,-3
  key Enter          key Escape        key ctrl+a         key F9           Letters, digits, F1 to F12 and the names below.
  down shift         up shift          down left          up left          Holds a key, or the left, right or middle button.
                                                A button goes down where the pointer is: move there first.
  type 529,3         Into the text field that has the focus. Without one the letters are game shortcuts.
  wait 200           Milliseconds.
  camera x=4106.9 y=529 z=5269.2 yaw=70 pitch=20 distance=40      A "Copy view" line of the camera helper.
  picture 03-selected                           The whole window as <folder>\03-selected.png.
  picture 03-selected 1300,60,620,900 0.5       That part (x,y,width,height), at half size.  With - for the part: the whole window.
It refuses when the test game isn't running or can't be brought to the front.

.EXAMPLE
./Send-Input.ps1 'click 1500,220','wait 150','key ctrl+a','type 12,5','key Enter','picture height 1300,60,620,900'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)][string[]]$Steps,
    # For the pictures. Default: the folder Pictures of the current run.
    [string]$Folder,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (!('GameTest.Native' -as [type])) {
    Add-Type -Namespace GameTest -Name Native -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct Area { public int Left, Top, Right, Bottom; }
[StructLayout(LayoutKind.Sequential)] public struct Spot { public int X, Y; }
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern short VkKeyScan(char c);
[DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Area area);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr window, ref Spot spot);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
'@
}
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$run = Get-GameTestRun $RunsRoot
$game = Get-Process -Name Railroader -ErrorAction SilentlyContinue | Where-Object Id -EQ $run.launch.processId
if (!$game) { throw 'The test game is not running.' }
if (!$Folder) { $Folder = Join-Path $run.runDirectory 'Pictures' }
$Folder = [IO.Path]::GetFullPath($Folder, $PWD.ProviderPath)

$null = [GameTest.Native]::SetProcessDPIAware()
$window = $game.MainWindowHandle
$area = [GameTest.Native+Area]::new(); $null = [GameTest.Native]::GetClientRect($window, [ref]$area)
$corner = [GameTest.Native+Spot]::new(); $null = [GameTest.Native]::ClientToScreen($window, [ref]$corner)

$buttons = @{ left = 0x02, 0x04; right = 0x08, 0x10; middle = 0x20, 0x40 }
$keys = @{
    enter = 0x0D; tab = 0x09; escape = 0x1B; space = 0x20; backspace = 0x08; delete = 0x2E; home = 0x24; end = 0x23; pageup = 0x21; pagedown = 0x22
    left = 0x25; up = 0x26; right = 0x27; down = 0x28; shift = 0xA0; ctrl = 0xA2; alt = 0xA4; rightalt = 0xA5
}
foreach ($n in 1..12) { $keys["f$n"] = 0x6F + $n }
function Get-Key([string]$Name) {
    if ($keys.ContainsKey($Name)) { return $keys[$Name] }
    if ($Name -match '^[a-z0-9]$') { return [int][char]$Name.ToUpperInvariant() }
    throw "Unknown key: $Name"
}
function Send-Key([int]$Key, [bool]$Up) {
    $flags = ($Up ? 2 : 0) -bor ($Key -in 0x21..0x28 + 0x2E, 0xA5 ? 1 : 0)
    [GameTest.Native]::keybd_event($Key, [byte][GameTest.Native]::MapVirtualKey($Key, 0), $flags, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds ($Up ? 30 : 50)
}
function Send-Chord([int[]]$Chord) {
    foreach ($key in $Chord) { Send-Key $key $false }
    [array]::Reverse($Chord)
    foreach ($key in $Chord) { Send-Key $key $true }
}
function Send-Button([string]$Button, [bool]$Up) { [GameTest.Native]::mouse_event($buttons[$Button][[int]$Up], 0, 0, 0, [UIntPtr]::Zero) }
# The game misses a press without real mouse movement just before it.
function Move-Mouse([double]$X, [double]$Y) {
    if ($X -lt 0 -or $Y -lt 0 -or $X -ge $area.Right -or $Y -ge $area.Bottom) { throw "$X,$Y is outside the game's picture of $($area.Right)x$($area.Bottom)." }
    $null = [GameTest.Native]::SetCursorPos($corner.X + [int]$X - 2, $corner.Y + [int]$Y)
    foreach ($i in 1, 2) { Start-Sleep -Milliseconds 20; [GameTest.Native]::mouse_event(1, 1, 0, 0, [UIntPtr]::Zero) }
}
function Send-Click([double]$X, [double]$Y, [string]$Button = 'left', [int]$Count = 1) {
    Move-Mouse $X $Y; Start-Sleep -Milliseconds 120
    foreach ($i in 1..$Count) { Send-Button $Button $false; Start-Sleep -Milliseconds 65; Send-Button $Button $true; Start-Sleep -Milliseconds 90 }
    Start-Sleep -Milliseconds 160
}
function Save-Picture([string]$Name, [int[]]$Part, [double]$Scale) {
    $null = [IO.Directory]::CreateDirectory($Folder)
    $whole = [Drawing.Bitmap]::new($area.Right, $area.Bottom)
    $graphics = [Drawing.Graphics]::FromImage($whole); $target = $graphics.GetHdc()
    # 3: the window's contents without its border, also when Windows draws it with the graphics card.
    $null = [GameTest.Native]::PrintWindow($window, $target, 3)
    $graphics.ReleaseHdc($target); $graphics.Dispose()
    if (!$Part) { $Part = 0, 0, $area.Right, $area.Bottom }
    $picture = [Drawing.Bitmap]::new([int]($Part[2] * $Scale), [int]($Part[3] * $Scale))
    $graphics = [Drawing.Graphics]::FromImage($picture); $graphics.InterpolationMode = 'HighQualityBicubic'
    $graphics.DrawImage($whole, [Drawing.Rectangle]::new(0, 0, $picture.Width, $picture.Height), $Part[0], $Part[1], $Part[2], $Part[3], [Drawing.GraphicsUnit]::Pixel)
    $graphics.Dispose(); $whole.Dispose()
    $file = Join-Path $Folder "$Name.png"
    $picture.Save($file); "$file ($($picture.Width)x$($picture.Height))"; $picture.Dispose()
}

$null = [GameTest.Native]::SetForegroundWindow($window)
Start-Sleep -Milliseconds 250
if ([GameTest.Native]::GetForegroundWindow() -ne $window) { throw 'The game did not come to the front; nothing sent.' }
foreach ($step in $Steps) {
    $verb, $rest = $step.Trim().Split(' ', 2)
    $n = @(if ($verb -in 'click', 'right', 'double', 'move', 'drag', 'wheel') { $rest.Split(',') | ForEach-Object { [double]::Parse($_, [cultureinfo]::InvariantCulture) } })
    switch ($verb) {
        'click' { Send-Click $n[0] $n[1] }
        'right' { Send-Click $n[0] $n[1] right }
        'double' { Send-Click $n[0] $n[1] left 2 }
        'move' { Move-Mouse $n[0] $n[1]; Start-Sleep -Milliseconds 200 }
        'drag' {
            Move-Mouse $n[0] $n[1]; Start-Sleep -Milliseconds 150; Send-Button left $false; Start-Sleep -Milliseconds 120
            foreach ($i in 1..10) { Move-Mouse ($n[0] + ($n[2] - $n[0]) * $i / 10) ($n[1] + ($n[3] - $n[1]) * $i / 10) }
            Start-Sleep -Milliseconds 150; Send-Button left $true; Start-Sleep -Milliseconds 250
        }
        'wheel' {
            Move-Mouse $n[0] $n[1]; Start-Sleep -Milliseconds 150
            foreach ($i in 1..[Math]::Abs($n[2])) { [GameTest.Native]::mouse_event(0x800, 0, 0, 120 * [Math]::Sign($n[2]), [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
        }
        'key' { Send-Chord @($rest.Split('+') | ForEach-Object { Get-Key $_ }); Start-Sleep -Milliseconds 120 }
        { $_ -in 'down', 'up' } { if ($buttons.ContainsKey($rest)) { Send-Button $rest ($verb -eq 'up') } else { Send-Key (Get-Key $rest) ($verb -eq 'up') }; Start-Sleep -Milliseconds 100 }
        'type' {
            foreach ($c in $rest.ToCharArray()) {
                $code = [GameTest.Native]::VkKeyScan($c)
                if ($code -eq -1) { throw "The keyboard layout has no key for '$c'." }
                Send-Chord @(if ($code -band 0x100) { $keys.shift }; $code -band 0xFF)
            }
        }
        'wait' { Start-Sleep -Milliseconds ([int]$rest) }
        'camera' { & (Join-Path $PSScriptRoot '../CameraHelper/Request-Camera.ps1') -View $step -RunsRoot $run.runsRoot | Select-Object -First 1; Start-Sleep -Milliseconds 500 }
        'picture' {
            $name, $part, $scale = $rest.Split(' ')
            Save-Picture $name ($part -and $part -ne '-' ? [int[]]$part.Split(',') : $null) ($scale ? [double]::Parse($scale, [cultureinfo]::InvariantCulture) : 1)
        }
        default { throw "Unknown step: $step" }
    }
}
