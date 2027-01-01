#Requires -Version 7.5
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
<#
.SYNOPSIS
Lets the running test game do something or report something, without clicks. The helper mod GamePilot answers.

.DESCRIPTION
Railroad
  New [<name>] [-Map <map>] [-Sandbox]        From the main menu. Company railroad on the base map unless told otherwise.
  Save <name>                                 Lowercase letters, digits and hyphens.
  Load <name> [-Railroad <railroad>]          From the main menu or a running game.
  OpenEditor -Pack <mod id> -Map <map id>     From the main menu.
  SetTime -Hours 13        Time of day.       PassTime -Hours 24   The game's own wait; work crews build during it.
  ClearLog                                    Empties the game's Log and closes its window.

Trains. A position is written as Scene Patcher shows it: segment, end and distance from that end.
  PlaceTrain -Segment <id> -End a|b -Distance <m> -Toward a|b [-Cars rr/ls-440-a23,...]
                                              The locomotive stands at the position, the cars lie toward that end.
  DriveTrain waypoint -Segment <id> -End a|b -Distance <m> [-MaxMph 15] [-Wait]
  DriveTrain yard -Toward a|b -Metres <m> [-Wait]      DriveTrain road -Toward a|b [-MaxMph 15]
  DriveTrain stop [-Wait]                     Brakes to a stand and holds.
  DriveTrain off                              AutoEngineer off; a moving train coasts.
  ShowTrains       RemoveTrains               Only the trains placed here.
  -Locomotive <car id> picks another train than the last one placed. -Wait answers when the train stands still.

Cars and structures
  FillCars -Cars <car id>[=<load>],...        Makes the cars the player's, turns work cars on and fills them.
  EmptyLoads                                  Empties every locomotive, tender and car, and makes them the player's.
  Supply <map object> [-Off]                  Sets what a click on the structure's handle sets.

Milestones. Prerequisites, cost and work trains are skipped.
  StartMilestone <id>      CompleteMilestone <id>       Complete: delivery milestones only.
  BuildPhase next|all|<phase> [-Segment ...] [-Group ...]
  TrackState NotStarted|Cleared|Ballasted|Tied|Complete [-Segment ...] [-Group ...]     As the Track window.
  MapFeature <id> [-Off]                      As a tick in the View window of the Map Editor.

Reports, as JSON
  Report [-Segment ...] [-Group ...] [-Milestone ...] [-Object ...] [-With Cars,Features,Detail]
      Without -Milestone it lists all milestones. -Object takes a map object, or a scene path or its last parts, such as
      'Ela Bridge/Steel'; 'path/*' lists the children. "drawn" needs the camera near the object.
  Materials [-Segment ...] [-Group ...]       What the track still needs, which cars carry it, and the work cars.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('New', 'Save', 'Load', 'OpenEditor', 'SetTime', 'PassTime', 'ClearLog', 'PlaceTrain', 'DriveTrain', 'ShowTrains', 'RemoveTrains',
        'FillCars', 'EmptyLoads', 'Supply', 'StartMilestone', 'CompleteMilestone', 'BuildPhase', 'TrackState', 'MapFeature', 'Report', 'Materials')]
    [string]$Action,
    [Parameter(Position = 1)][string]$Target,
    [string]$Map, [string]$Pack, [switch]$Sandbox, [string]$Railroad, [double]$Hours,
    [string[]]$Segment, [ValidateSet('a', 'b')][string]$End, [double]$Distance, [ValidateSet('a', 'b')][string]$Toward,
    [string[]]$Cars, [ValidateRange(1, 80)][int]$MaxMph, [double]$Metres, [string]$Locomotive, [switch]$Wait,
    [string[]]$Group, [string[]]$Milestone, [string[]]$Object, [ValidateSet('Cars', 'Features', 'Detail')][string[]]$With, [switch]$Off,
    # Default: 400 to open a world, 300 with -Wait, else 30.
    [ValidateRange(5, 1800)][int]$TimeoutSeconds,
    [string]$RunsRoot
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../GameTestRuns/GameTestRequests.ps1')
$dir = Get-GameTestFolder (Get-GameTestRun $RunsRoot) GamePilot
if (!$TimeoutSeconds) { $TimeoutSeconds = if ($Action -in 'New', 'Load', 'OpenEditor') { 400 } elseif ($Wait) { 300 } else { 30 } }

$body = @{ timeoutSeconds = $TimeoutSeconds }
foreach ($name in $PSBoundParameters.Keys | Where-Object { $_ -notin [Management.Automation.PSCmdlet]::CommonParameters -and $_ -notin 'TimeoutSeconds', 'RunsRoot' }) {
    $value = $PSBoundParameters[$name]
    # pwsh -File passes a list as one text.
    if ($value -is [array]) { $value = @($value -split ',' | ForEach-Object Trim | Where-Object { $_ }) }
    if ($value -is [switch]) { $value = [bool]$value }
    $body[$name.Substring(0, 1).ToLowerInvariant() + $name.Substring(1)] = $value
}
$answer = Invoke-GameTestRequest $dir Game $body $TimeoutSeconds
if ($Action -in 'Report', 'Materials') { Get-Content -LiteralPath $answer.path -Raw } else { $answer.value.line }
