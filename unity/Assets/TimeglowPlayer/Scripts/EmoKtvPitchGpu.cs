using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPitchGpu : UdonSharpBehaviour
{
    public const int QueueDepth = 8;
    private const int Width = 1024;
    private const int ChannelStride = 5120;
    private const int OutputSamples = Width * 4;
    private const int GrainSamples = (1536 + 384) * 2;

    public Material processingMaterial, matchingMaterial;
    [System.NonSerialized] public bool Failed;
    [System.NonSerialized] public int Submitted, Readbacks, DeliveredTone;

    private Material matchMaterial, renderMaterial;
    private Texture2D upload, coefficients;
    private RenderTexture match, firstOutput, secondOutput, previousOutput;
    private byte[] uploadBytes;
    private float[] readback, completed;
    private int[] completedHops;
    private int epoch, lastTaken, previousHop, inFlight;

    public void BeginStream(int generation)
    {
        epoch = generation;
        lastTaken = previousHop = -2;
        previousOutput = null;
        if (completedHops != null)
            for (int i = 0; i < completedHops.Length; i++) completedHops[i] = -1;
    }

    public void DisableGpu()
    {
        Failed = true;
        previousOutput = null;
    }

    private bool Create(float[] taps)
    {
        if (processingMaterial == null || matchingMaterial == null) return false;
        upload = new Texture2D(Width, 11, TextureFormat.RFloat, false, true);
        coefficients = new Texture2D(128, 25, TextureFormat.RFloat, false, true);
        match = new RenderTexture(1, 1, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        firstOutput = new RenderTexture(Width, 4, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        secondOutput = new RenderTexture(Width, 4, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        if (!match.Create() || !firstOutput.Create() || !secondOutput.Create() ||
            upload.format != TextureFormat.RFloat || coefficients.format != TextureFormat.RFloat) return false;
        byte[] coefficientBytes = new byte[taps.Length * 4];
        System.Buffer.BlockCopy(taps, 0, coefficientBytes, 0, coefficientBytes.Length);
        coefficients.LoadRawTextureData(coefficientBytes);
        coefficients.Apply(false, true);
        matchMaterial = matchingMaterial;
        renderMaterial = processingMaterial;
        matchMaterial.SetInt("_Operation", 0);
        renderMaterial.SetInt("_Operation", 1);
        renderMaterial.SetTexture("_Coefficients", coefficients);
        renderMaterial.SetTexture("_Match", match);
        uploadBytes = new byte[Width * 11 * 4];
        readback = new float[OutputSamples];
        completed = new float[QueueDepth * OutputSamples];
        completedHops = new int[QueueDepth];
        for (int i = 0; i < completedHops.Length; i++) completedHops[i] = -1;
        return true;
    }

    private void BindGrain(Material material, int hop, int tone, float ratio, bool usePrevious)
    {
        material.SetTexture("_Input", upload);
        material.SetTexture("_Previous", previousOutput);
        material.SetInt("_UsePrevious", usePrevious ? 1 : 0);
        material.SetInt("_HasOverlap", hop > 0 ? 1 : 0);
        material.SetInt("_Hop", hop);
        material.SetInt("_Epoch", epoch);
        material.SetInt("_Tone", tone);
        material.SetFloat("_Ratio", ratio);
    }

    public bool Submit(int hop, int tone, float ratio, float[] left, float[] right, int frames,
        float[] overlap, float[] taps)
    {
        if (Failed || inFlight >= QueueDepth) return false;
        if (renderMaterial == null && !Create(taps))
        {
            DisableGpu();
            return false;
        }
        bool usePrevious = previousOutput != null && previousHop + 1 == hop;
        System.Buffer.BlockCopy(left, 0, uploadBytes, 0, frames * 4);
        System.Buffer.BlockCopy(right, 0, uploadBytes, ChannelStride * 4, frames * 4);
        if (!usePrevious && hop > 0)
            System.Buffer.BlockCopy(overlap, 0, uploadBytes, ChannelStride * 2 * 4, overlap.Length * 4);
        upload.LoadRawTextureData(uploadBytes); upload.Apply(false, false);
        BindGrain(matchMaterial, hop, tone, ratio, usePrevious);
        BindGrain(renderMaterial, hop, tone, ratio, usePrevious);
        RenderTexture output = previousOutput == firstOutput ? secondOutput : firstOutput;
        VRCGraphics.Blit(Texture2D.blackTexture, match, matchMaterial);
        VRCGraphics.Blit(Texture2D.blackTexture, output, renderMaterial);
        previousOutput = output;
        previousHop = hop;
        inFlight++;
        Submitted++;
        VRCAsyncGPUReadback.Request(output, 0, this);
        return true;
    }

    public override void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest request)
    {
        inFlight = Mathf.Max(0, inFlight - 1);
        if (Failed || readback == null) return;
        if (request.hasError || !request.TryGetData(readback)) { DisableGpu(); return; }
        if (Mathf.RoundToInt(readback[GrainSamples + 1]) != epoch) return;
        int hop = Mathf.RoundToInt(readback[GrainSamples]);
        if (hop < 0 || hop <= lastTaken || hop > previousHop) return;
        int index = hop % QueueDepth;
        System.Array.Copy(readback, 0, completed, index * OutputSamples, GrainSamples + 3);
        completedHops[index] = hop;
        Readbacks++;
    }

    public bool TryTake(int hop, float[] block, float[] overlap)
    {
        if (Failed || completedHops == null) return false;
        int index = hop % QueueDepth;
        if (completedHops[index] != hop) return false;
        int offset = index * OutputSamples;
        System.Array.Copy(completed, offset, block, 0, block.Length);
        System.Array.Copy(completed, offset + block.Length, overlap, 0, overlap.Length);
        DeliveredTone = Mathf.RoundToInt(completed[offset + GrainSamples + 2]);
        completedHops[index] = -1;
        lastTaken = hop;
        return true;
    }

    private void OnDestroy()
    {
        if (upload != null) Destroy(upload);
        if (coefficients != null) Destroy(coefficients);
        if (match != null) Destroy(match);
        if (firstOutput != null) Destroy(firstOutput);
        if (secondOutput != null) Destroy(secondOutput);
    }
}
