// SoundComfort - loudness, gain and voice history at three time scales, for the interactive charts.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public enum HistoryRange { Seconds30, Minutes5, Minutes30 }

/// <summary>
/// Keeps the last <see cref="Points"/> values of each series at three resolutions: one per
/// refresh (30 s at 10 Hz), the average of 10 (5 min) and of 60 (30 min). NaN means "no sound".
/// </summary>
public sealed class MeterHistory
{
    public const int Points = 300;
    public const int Input = 0, Output = 1, Gain = 2, Voice = 3, SeriesCount = 4;
    private static readonly int[] Factors = { 1, 10, 60 };

    private sealed class Ring
    {
        public readonly float[][] Data = new float[SeriesCount][];
        public readonly double[] Sum = new double[SeriesCount];
        public readonly int[] Valid = new int[SeriesCount];
        public int Head, Pending, Filled;
        public Ring() { for (int s = 0; s < SeriesCount; s++) Data[s] = Enumerable.Repeat(float.NaN, Points).ToArray(); }
    }

    private readonly Ring[] _rings = { new(), new(), new() };

    /// <summary>Seconds between two points of a range.</summary>
    public static double StepSeconds(HistoryRange r) => 0.1 * Factors[(int)r];

    /// <summary>Total time a range shows.</summary>
    public static TimeSpan Span(HistoryRange r) => TimeSpan.FromSeconds(StepSeconds(r) * Points);

    /// <summary>Adds one refresh (10 per second). Pass NaN for a value that does not exist now.</summary>
    public void Add(float input, float output, float gain, float voice)
    {
        Span<float> v = stackalloc float[] { input, output, gain, voice };
        for (int r = 0; r < _rings.Length; r++)
        {
            var ring = _rings[r];
            for (int s = 0; s < SeriesCount; s++)
            {
                if (!float.IsFinite(v[s])) continue;
                ring.Sum[s] += v[s];
                ring.Valid[s]++;
            }
            if (++ring.Pending < Factors[r]) continue;
            for (int s = 0; s < SeriesCount; s++)
            {
                // A point counts as sound when at least half of its refreshes had sound.
                ring.Data[s][ring.Head] = ring.Valid[s] * 2 >= ring.Pending ? (float)(ring.Sum[s] / ring.Valid[s]) : float.NaN;
                ring.Sum[s] = 0;
                ring.Valid[s] = 0;
            }
            ring.Pending = 0;
            ring.Head = (ring.Head + 1) % Points;
            ring.Filled = Math.Min(Points, ring.Filled + 1);
        }
    }

    /// <summary>Points stored so far in a range (it fills up from the right).</summary>
    public int Filled(HistoryRange r) => _rings[(int)r].Filled;

    /// <summary>The series oldest to newest, <see cref="Points"/> long.</summary>
    public float[] Series(HistoryRange r, int series)
    {
        var ring = _rings[(int)r];
        var src = ring.Data[series];
        var result = new float[Points];
        for (int i = 0; i < Points; i++) result[i] = src[(ring.Head + i) % Points];
        return result;
    }
}
