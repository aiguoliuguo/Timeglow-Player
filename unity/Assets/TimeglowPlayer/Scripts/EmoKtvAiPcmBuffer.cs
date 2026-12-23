using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvAiPcmBuffer : UdonSharpBehaviour
{
    public const int Capacity = 262144;
    public const int Window = 16384; // Unity/VRChat GetOutputData hard maximum
    [System.NonSerialized] public int Frames, Rate, Reads, Gaps;
    [System.NonSerialized] public bool Primed;
    [System.NonSerialized] public float FirstMediaTime, SignalPeak;
    [System.NonSerialized] public string Error = "";
    private AudioSource source;
    private float[] left, right, previousLeft, previousRight, ringLeft, ringRight;
    private int[] candidates;
    private double previousDsp, warmUntil;
    private int mismatchReads, retainedFrom;
    private int ringCapacity = Capacity;

    public int FirstRetainedFrame => Mathf.Max(retainedFrom, Frames - ringCapacity);

    public void Begin(AudioSource input, int rate, int capacity = Capacity)
    {
        End(); source = input; Rate = rate;
        ringCapacity = Mathf.Max(Window, capacity);
        left = new float[Window]; right = new float[Window];
        previousLeft = new float[Window]; previousRight = new float[Window];
        ringLeft = new float[ringCapacity]; ringRight = new float[ringCapacity];
        candidates = new int[10];
        Frames = Reads = Gaps = mismatchReads = 0; Error = "";
        source.GetOutputData(left, 0); source.GetOutputData(right, 1);
        warmUntil = AudioSettings.dspTime + Window / (double)Rate;
    }

    public void Reprime()
    {
        Primed = false;
        Frames = mismatchReads = 0;
        SignalPeak = 0f;
        Error = "";
        warmUntil = AudioSettings.dspTime;
    }

    public void End()
    {
        source = null; left = right = previousLeft = previousRight = ringLeft = ringRight = null;
        candidates = null; Primed = false; Frames = retainedFrom = 0;
        ringCapacity = Capacity;
    }

    private bool Matches(int advance)
    {
        if (advance < 0 || advance > Window - 64) return false;
        int overlap = Window - advance, stride = Mathf.Max(1, Mathf.Min(1024, overlap) / 16);
        float difference = 0f, energy = 0f;
        for (int j = 0; j < 16; j++)
        {
            int at = overlap - 1 - j * stride;
            float a = previousLeft[advance + at], b = left[at];
            float c = previousRight[advance + at], d = right[at];
            difference += (a - b) * (a - b) + (c - d) * (c - d);
            energy += a * a + b * b + c * c + d * d;
        }
        return difference <= 1e-18f + energy * 1e-7f;
    }

    public bool Tick(float mediaTime)
    {
        if (source == null || left == null) return false;
        double dsp = AudioSettings.dspTime;
        if (dsp < warmUntil) return true;
        if (Primed && dsp == previousDsp) return true;
        source.GetOutputData(left, 0); source.GetOutputData(right, 1); Reads++;
        SignalPeak = Mathf.Max(Mathf.Abs(left[Window - 1]), Mathf.Abs(right[Window - 32]));
        if (AudioSettings.dspTime != dsp) return true;
        if (!Primed)
        {
            System.Array.Copy(left, ringLeft, Window); System.Array.Copy(right, ringRight, Window);
            Frames = Window; FirstMediaTime = mediaTime - Window / (float)Rate; Primed = true;
        }
        else
        {
            int expected = Mathf.RoundToInt((float)(dsp - previousDsp) * Rate);
            if (expected < 0 || expected > Window - 64) { Gaps++; Error = "音频采样间隔过长"; return false; }
            candidates[0] = expected; candidates[1] = expected - 1; candidates[2] = expected + 1;
            candidates[3] = expected - 512; candidates[4] = expected + 512;
            candidates[5] = expected - 1024; candidates[6] = expected + 1024;
            candidates[7] = 0; candidates[8] = expected - 2048; candidates[9] = expected + 2048;
            int advance = -1;
            for (int i = 0; i < candidates.Length; i++) if (Matches(candidates[i])) { advance = candidates[i]; break; }
            if (advance < 0)
            {
                // The audio thread can advance between the two channel reads.
                source.GetOutputData(left, 0); source.GetOutputData(right, 1); Reads++;
                SignalPeak = Mathf.Max(Mathf.Abs(left[Window - 1]), Mathf.Abs(right[Window - 32]));
                for (int i = 0; i < candidates.Length; i++) if (Matches(candidates[i])) { advance = candidates[i]; break; }
            }
            if (advance < 0)
            {
                // Keep the previous coherent snapshot; the next window can recover overlap.
                mismatchReads++;
                if (mismatchReads <= 2) return true;
                Gaps++; Error = "音频样本不连续"; return false;
            }
            mismatchReads = 0;
            if (advance > 0)
            {
                int offset = Frames % ringCapacity, first = Mathf.Min(advance, ringCapacity - offset);
                System.Array.Copy(left, Window - advance, ringLeft, offset, first);
                System.Array.Copy(right, Window - advance, ringRight, offset, first);
                if (first < advance)
                {
                    System.Array.Copy(left, Window - advance + first, ringLeft, 0, advance - first);
                    System.Array.Copy(right, Window - advance + first, ringRight, 0, advance - first);
                }
                Frames += advance;
            }
        }
        float[] oldLeft = previousLeft, oldRight = previousRight;
        previousLeft = left; previousRight = right;
        left = oldLeft; right = oldRight;
        previousDsp = dsp;
        return true;
    }

    public void BeginProcessed(int rate, float firstMediaTime)
    {
        End();
        Rate = rate;
        FirstMediaTime = firstMediaTime;
        SignalPeak = 0f;
        Error = "";
        Primed = true;
    }

    public void AdvanceProcessed(int count)
    {
        ringLeft = ringRight = null;
        Frames += count;
        retainedFrom = Frames;
        SignalPeak = 0f;
    }

    private void CopyInterleaved(float[] stereo, int source, int destination, int count)
    {
        int end = destination + count;
        for (int at = destination; at < end; at++, source += 2)
        {
            ringLeft[at] = stereo[source];
            ringRight[at] = stereo[source + 1];
        }
    }

    public void AppendProcessed(float[] stereo)
    {
        if (ringLeft == null)
        {
            ringLeft = new float[ringCapacity];
            ringRight = new float[ringCapacity];
        }
        int at = Frames % ringCapacity;
        int count = stereo.Length / 2;
        int first = Mathf.Min(count, ringCapacity - at);
        CopyInterleaved(stereo, 0, at, first);
        if (first < count) CopyInterleaved(stereo, first * 2, 0, count - first);
        float peak = 0f;
        for (int i = 0; i < stereo.Length; i += 128)
            peak = Mathf.Max(peak, Mathf.Max(Mathf.Abs(stereo[i]), Mathf.Abs(stereo[i + 1])));
        SignalPeak = peak;
        Frames += count;
    }

    public bool CopyStereo(int start, int length, float[] targetLeft, float[] targetRight)
    {
        int end = start + length;
        if (!Primed || start < Frames - ringCapacity) return false;
        int firstFrame = Mathf.Max(0, start);
        int available = Mathf.Min(Frames, end) - firstFrame;
        int destination = firstFrame - start;
        if (available <= 0 || destination >= length) return false;
        if (destination > 0)
        {
            System.Array.Clear(targetLeft, 0, destination);
            System.Array.Clear(targetRight, 0, destination);
        }
        int at = firstFrame % ringCapacity;
        int first = Mathf.Min(available, ringCapacity - at);
        System.Array.Copy(ringLeft, at, targetLeft, destination, first);
        System.Array.Copy(ringRight, at, targetRight, destination, first);
        if (first < available)
        {
            System.Array.Copy(ringLeft, 0, targetLeft, destination + first, available - first);
            System.Array.Copy(ringRight, 0, targetRight, destination + first, available - first);
        }
        int tail = length - destination - available;
        if (tail > 0)
        {
            System.Array.Clear(targetLeft, destination + available, tail);
            System.Array.Clear(targetRight, destination + available, tail);
        }
        return true;
    }

    public bool CopyWindow(int start, float[] planar)
    {
        if (!Primed || planar == null || planar.Length != EmoKtvAiResources.UploadSamples ||
            start < Frames - ringCapacity) return false;
        const int width = EmoKtvAiResources.UploadFrames;
        int begin = Mathf.Max(FirstRetainedFrame, start), end = Mathf.Min(Frames, start + width), count = end - begin;
        if (count <= 0) { System.Array.Clear(planar, 0, planar.Length); return true; }
        int at = begin % ringCapacity, destination = begin - start, first = Mathf.Min(count, ringCapacity - at);
        if (destination > 0)
        {
            System.Array.Clear(planar, 0, destination);
            System.Array.Clear(planar, width, destination);
        }
        int filled = destination + count;
        if (filled < width)
        {
            System.Array.Clear(planar, filled, width - filled);
            System.Array.Clear(planar, width + filled, width - filled);
        }
        System.Array.Copy(ringLeft, at, planar, destination, first);
        System.Array.Copy(ringRight, at, planar, width + destination, first);
        if (first < count)
        {
            System.Array.Copy(ringLeft, 0, planar, destination + first, count - first);
            System.Array.Copy(ringRight, 0, planar, width + destination + first, count - first);
        }
        return true;
    }
}
