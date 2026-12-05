#Requires -Version 7.2
# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT

<#
.SYNOPSIS
Reports levels and possible bell onsets in PCM16 WAV captures.
.DESCRIPTION
Levels cover the entire capture and all channels. Onsets mark sharp rises in
the mixed recording's 5 ms RMS envelope, at least 15 ms apart. Any sound can
produce a marker. A short gap can indicate a second strike.
.PARAMETER Path
One or more paths to 16-bit PCM WAV files.
.PARAMETER SecondOnsetWindowMs
Largest gap to mark as a possible second onset. The default is 120 ms.
.PARAMETER MinimumRiseDb
Minimum rise above the preceding 10 ms envelope. The default is 3 dB.
.EXAMPLE
./Analyze-AudioCapture.ps1 ./east.wav ./west.wav
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)]
    [ValidateNotNullOrEmpty()][string[]]$Path,
    [ValidateRange(15, 1000)][int]$SecondOnsetWindowMs = 120,
    [ValidateRange(1.0, 30.0)][double]$MinimumRiseDb = 3.0
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$displayCulture = [Globalization.CultureInfo]::InvariantCulture

# Keep the per-sample loop in compiled code. Only the 5 ms envelope is kept in memory.
if (-not ('GameTest.AudioCapture.WaveLevels' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GameTest.AudioCapture
{
    public sealed class WaveLevels
    {
        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public long FrameCount { get; private set; }
        public int WindowFrames { get; private set; }
        public double Rms { get; private set; }
        public double Peak { get; private set; }
        public List<double> Envelope { get; } = new List<double>();

        public static WaveLevels Read(string path)
        {
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                var stream = reader.BaseStream;
                if (ReadTag(reader) != "RIFF")
                    throw new InvalidDataException("Expected a RIFF WAV file.");

                long end = 8L + reader.ReadUInt32();
                if (end > stream.Length || end < 12 || ReadTag(reader) != "WAVE")
                    throw new InvalidDataException("The WAV header is invalid or the file is truncated.");

                int format = 0, channels = 0, sampleRate = 0, blockAlign = 0, bits = 0;
                long dataStart = -1, dataLength = 0;
                while (stream.Position + 8 <= end)
                {
                    string id = ReadTag(reader);
                    long size = reader.ReadUInt32();
                    long nextChunk = stream.Position + size + (size & 1);
                    if (nextChunk > end)
                        throw new InvalidDataException("A WAV chunk extends past the RIFF data.");

                    if (id == "fmt " && size >= 16)
                    {
                        format = reader.ReadUInt16();
                        channels = reader.ReadUInt16();
                        sampleRate = reader.ReadInt32();
                        reader.ReadUInt32(); // Byte rate is redundant with sample rate and block alignment.
                        blockAlign = reader.ReadUInt16();
                        bits = reader.ReadUInt16();
                    }
                    else if (id == "data" && dataStart < 0)
                    {
                        dataStart = stream.Position;
                        dataLength = size;
                    }
                    stream.Position = nextChunk;
                }

                if (format != 1 || bits != 16 || channels <= 0 || blockAlign != 2 * channels || sampleRate <= 0)
                    throw new InvalidDataException("Expected interleaved 16-bit PCM WAV audio.");
                if (dataStart < 0 || dataLength % blockAlign != 0)
                    throw new InvalidDataException("The WAV data chunk is missing or ends in a partial frame.");

                var levels = new WaveLevels
                {
                    SampleRate = sampleRate,
                    Channels = channels,
                    FrameCount = dataLength / blockAlign,
                    WindowFrames = Math.Max(1, (int)Math.Round(sampleRate * 0.005))
                };
                stream.Position = dataStart;
                levels.Measure(reader);
                return levels;
            }
        }

        private static string ReadTag(BinaryReader reader)
        {
            return Encoding.ASCII.GetString(reader.ReadBytes(4));
        }

        private void Measure(BinaryReader reader)
        {
            const double fullScale = 32768.0;
            double totalSquares = 0;
            int peak = 0;
            for (long offset = 0; offset < FrameCount; offset += WindowFrames)
            {
                long sampleCount = Math.Min(WindowFrames, FrameCount - offset) * Channels;
                double windowSquares = 0;
                for (long i = 0; i < sampleCount; i++)
                {
                    int sample = reader.ReadInt16();
                    peak = Math.Max(peak, Math.Abs(sample));
                    windowSquares += sample * sample;
                }
                totalSquares += windowSquares;
                Envelope.Add(Math.Sqrt(windowSquares / sampleCount) / fullScale);
            }
            Peak = peak / fullScale;
            Rms = FrameCount == 0 ? 0 : Math.Sqrt(totalSquares / (FrameCount * Channels)) / fullScale;
        }
    }
}
'@
}

function Format-Dbfs([double]$Amplitude) {
    if ($Amplitude -eq 0) { return '-Infinity' }
    return (20 * [Math]::Log10($Amplitude)).ToString('F2', $displayCulture)
}

function Get-OnsetTimes($Levels, [double]$RiseDb) {
    $windowMs = 1000.0 * $Levels.WindowFrames / $Levels.SampleRate
    $envelopePeak = 0.0
    foreach ($level in $Levels.Envelope) { $envelopePeak = [Math]::Max($envelopePeak, $level) }
    # Ignore rises below one PCM step or more than 35 dB below the strongest window.
    $floor = [Math]::Max(1.0 / 32768, $envelopePeak * [Math]::Pow(10, -35.0 / 20))
    $riseRatio = [Math]::Pow(10, $RiseDb / 20)
    $lastOnsetMs = [double]::NegativeInfinity
    $previousLevel = $earlierLevel = 0.0
    $wasRising = $false
    for ($i = 0; $i -lt $Levels.Envelope.Count; $i++) {
        $level = $Levels.Envelope[$i]
        $baseline = [Math]::Max($floor / $riseRatio, ($previousLevel + $earlierLevel) / 2.0)
        $isRising = $level -ge $floor -and $level -ge $baseline * $riseRatio
        $onsetMs = $i * $windowMs
        if ($isRising -and !$wasRising -and $onsetMs - $lastOnsetMs -ge 15) {
            $onsetMs
            $lastOnsetMs = $onsetMs
        }
        $wasRising = $isRising
        $earlierLevel = $previousLevel
        $previousLevel = $level
    }
}

foreach ($file in $Path) {
    $resolvedPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($file)
    try {
        $levels = [GameTest.AudioCapture.WaveLevels]::Read($resolvedPath)
    }
    catch {
        throw "Cannot analyse '$file'. $($_.Exception.GetBaseException().Message)"
    }

    Write-Output $resolvedPath
    [string]::Format($displayCulture, '  {0:F3} s at {1} Hz, {2} channel(s)', ($levels.FrameCount / $levels.SampleRate), $levels.SampleRate, $levels.Channels)
    '  RMS {0} dBFS   Peak {1} dBFS' -f (Format-Dbfs $levels.Rms), (Format-Dbfs $levels.Peak)

    $onsets = @(Get-OnsetTimes $levels $MinimumRiseDb)
    '  Onsets {0} (short gap <= {1} ms)' -f $onsets.Count, $SecondOnsetWindowMs
    for ($i = 0; $i -lt $onsets.Count; $i++) {
        if ($i -eq 0) {
            [string]::Format($displayCulture, '    {0:F3} s', ($onsets[$i] / 1000))
            continue
        }
        $gap = $onsets[$i] - $onsets[$i - 1]
        $second = if ($gap -le $SecondOnsetWindowMs) { '   Possible second onset' } else { '' }
        [string]::Format($displayCulture, '    {0:F3} s   +{1:F1} ms{2}', ($onsets[$i] / 1000), $gap, $second)
    }
}
