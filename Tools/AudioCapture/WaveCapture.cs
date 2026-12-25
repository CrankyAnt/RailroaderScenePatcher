// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Text;

namespace AudioCapture;

internal sealed class WaveCapture : IDisposable
{
    internal const int OutputRate = 48000;
    const int QueueSize = 1 << 20;
    readonly object gate = new object();
    readonly float[] queue = new float[QueueSize];
    readonly float[] block = new float[16384];
    readonly int inputRate;
    readonly long frameLimit;
    readonly string temporaryPath;
    readonly BinaryWriter writer;
    int head,
        queued,
        channels;
    bool accepting = true;
    string? failure;
    float[]? previous;
    long inputFrames;

    internal string Path { get; }
    internal long Frames { get; private set; }
    internal bool AtLimit => Frames >= frameLimit;

    internal WaveCapture(string path, int inputRate, double seconds)
    {
        if (inputRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(inputRate));
        Path = path;
        temporaryPath = path + ".part";
        this.inputRate = inputRate;
        frameLimit = (long)Math.Round(seconds * OutputRate);
        writer = new BinaryWriter(
            new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536)
        );
    }

    internal void Enqueue(float[] samples, int channelCount)
    {
        lock (gate)
        {
            if (!accepting || failure != null)
                return;
            if (
                channelCount < 1
                || channelCount > 8
                || samples.Length % channelCount != 0
                || (channels != 0 && channels != channelCount)
            )
            {
                failure = "Audio channel layout changed or is unsupported.";
                return;
            }
            if (samples.Length > QueueSize - queued)
            {
                failure = "Audio queue overflowed.";
                return;
            }
            channels = channelCount;
            int tail = (head + queued) % QueueSize;
            int first = Math.Min(samples.Length, QueueSize - tail);
            Array.Copy(samples, 0, queue, tail, first);
            Array.Copy(samples, first, queue, 0, samples.Length - first);
            queued += samples.Length;
        }
    }

    internal void Drain()
    {
        for (int budget = QueueSize; budget > 0 && !AtLimit; )
        {
            int count,
                channelCount;
            lock (gate)
            {
                if (failure != null)
                    throw new InvalidDataException(failure);
                if (queued == 0)
                    return;
                channelCount = channels;
                count = Math.Min(block.Length, queued);
                count -= count % channelCount;
                int first = Math.Min(count, QueueSize - head);
                Array.Copy(queue, head, block, 0, first);
                Array.Copy(queue, 0, block, first, count - first);
                head = (head + count) % QueueSize;
                queued -= count;
            }
            WriteBlock(count, channelCount);
            budget -= count;
        }
    }

    void WriteBlock(int count, int channelCount)
    {
        var last = previous;
        if (last == null)
        {
            WriteHeader(channelCount, 0);
            last = previous = new float[channelCount];
        }
        for (int offset = 0; offset < count && !AtLimit; offset += channelCount)
        {
            long inputTime = inputFrames * OutputRate;
            while (!AtLimit && Frames * inputRate <= inputTime)
            {
                double fraction = 1 - (inputTime - Frames * inputRate) / (double)OutputRate;
                for (int channel = 0; channel < channelCount; channel++)
                {
                    var current = block[offset + channel];
                    var sample = fraction == 1 ? current : last[channel] + (current - last[channel]) * fraction;
                    sample = double.IsNaN(sample) ? 0 : Math.Max(-1, Math.Min(1, sample));
                    writer.Write((short)Math.Min(32767, Math.Round(sample * 32768)));
                }
                Frames++;
            }
            Array.Copy(block, offset, last, 0, channelCount);
            inputFrames++;
        }
    }

    void WriteHeader(int channelCount, uint bytes)
    {
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36u + bytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16u);
        writer.Write((ushort)1);
        writer.Write((ushort)channelCount);
        writer.Write(OutputRate);
        writer.Write(OutputRate * channelCount * 2);
        writer.Write((ushort)(channelCount * 2));
        writer.Write((ushort)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(bytes);
    }

    internal void Finish()
    {
        lock (gate)
        {
            accepting = false;
            if (failure != null)
                throw new InvalidDataException(failure);
        }
        Drain();
        if (Frames == 0)
            throw new InvalidDataException("Unity delivered no audio samples.");
        writer.Seek(0, SeekOrigin.Begin);
        WriteHeader(channels, checked((uint)(Frames * channels * 2)));
        writer.Dispose();
        File.Move(temporaryPath, Path);
    }

    public void Dispose()
    {
        lock (gate)
            accepting = false;
        try
        {
            writer.Dispose();
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
