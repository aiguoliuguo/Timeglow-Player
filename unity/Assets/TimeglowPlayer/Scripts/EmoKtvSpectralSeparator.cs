using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvSpectralSeparator : UdonSharpBehaviour
{
    public const int ChunkFrames = 2048;
    public const int TailFrames = 1536;
    public const int WindowFrames = ChunkFrames + TailFrames; // 3584 samples
    public const int WetMetaRows = 2;
    public const int FullDryRows = 3;
    public const int WetMetaFloats = ChunkFrames * 2 * WetMetaRows; // 8192 floats (32 KB)
    public const int FullDryFloats = ChunkFrames * 2 * FullDryRows; // 12288 floats (48 KB)
    private const int ReorderSlots = 4;
    private const int ChunkFloats = ChunkFrames * 2;

    public EmoKtvAiResources resources;
    public UdonSharpBehaviour receiver;
    public float inputGain = 1f;
    [System.NonSerialized] public bool CaptureDry;
    [System.NonSerialized] public bool Ready;
    [System.NonSerialized] public int Generation, Readbacks, Errors, Submitted, OutputOffset;
    [System.NonSerialized] public float[] BatchWet, BatchDry;

    private byte[] uploadBytes;
    private float[] readbackData, completedWet, completedDry;
    private int[] completedOffsets;
    private int nextReadOffset, outSlot, bank;
    private bool primed;
    private int propInputRate, propOutputOffset, propInputGain, propGeneration, propSequence, propCaptureDry;
    private int propA, propB, propC;
    private bool propsCached;

    public bool IsStagingFirstChunk => false;

    public bool Begin(int generation)
    {
        if (resources == null || resources.State != 0 || resources.passes == null || resources.passes.Length != 8) return false;
        if (!resources.BeginCreate()) return false;
        Generation = generation;
        Readbacks = Errors = Submitted = OutputOffset = nextReadOffset = outSlot = bank = 0;
        primed = false;
        Ready = false;
        return true;
    }

    private void CacheProps()
    {
        if (propsCached) return;
        propInputRate = VRCShader.PropertyToID("_InputRate");
        propOutputOffset = VRCShader.PropertyToID("_OutputOffset");
        propInputGain = VRCShader.PropertyToID("_InputGain");
        propGeneration = VRCShader.PropertyToID("_Generation");
        propSequence = VRCShader.PropertyToID("_Sequence");
        propCaptureDry = VRCShader.PropertyToID("_CaptureDry");
        propA = VRCShader.PropertyToID("_A");
        propB = VRCShader.PropertyToID("_B");
        propC = VRCShader.PropertyToID("_C");
        propsCached = true;
    }

    public void Step()
    {
        if (resources.State == 1) resources.StepCreate();
        if (resources.State == 2 && !Ready)
        {
            CacheProps();
            BatchWet = new float[ChunkFloats];
            completedWet = new float[ReorderSlots * ChunkFloats];
            if (CaptureDry)
            {
                BatchDry = new float[ChunkFloats];
                completedDry = new float[ReorderSlots * ChunkFloats];
            }
            else
            {
                BatchDry = null;
                completedDry = null;
            }
            readbackData = new float[CaptureDry ? FullDryFloats : WetMetaFloats];
            uploadBytes = new byte[EmoKtvAiResources.UploadBytes];
            completedOffsets = new int[ReorderSlots];
            for (int i = 0; i < ReorderSlots; i++) completedOffsets[i] = -1;
            // Clear ping-pong MaskB (ringAId) and IfftOutB (prevTailId)
            VRCGraphics.Blit(Texture2D.blackTexture, resources.Surfaces[resources.prevTailId]);
            VRCGraphics.Blit(Texture2D.blackTexture, resources.Surfaces[resources.ringAId]);
            bank = 0;
            Ready = true;
        }
        if (resources.State == 3) resources.StepRelease();
        if (resources.State == 0)
        {
            BatchWet = BatchDry = readbackData = completedWet = completedDry = null;
            completedOffsets = null;
            uploadBytes = null;
            Ready = false;
            primed = false;
        }
    }

    private void RunPasses(int offset, int rate, bool emitReadback)
    {
        Material[] passes = resources.passes;
        int[] passIdx = resources.passIndices;
        RenderTexture[] surfaces = resources.Surfaces;
        int[] targets = resources.targetIds;

        int curMaskId = bank == 0 ? targets[3] : resources.ringAId;
        int prevMaskId = bank == 0 ? resources.ringAId : targets[3];
        int curIfftId = bank == 0 ? targets[6] : resources.prevTailId;
        int prevIfftId = bank == 0 ? resources.prevTailId : targets[6];

        passes[0].SetInt(propInputRate, rate);
        passes[0].SetInt(propOutputOffset, offset);
        passes[0].SetFloat(propInputGain, inputGain);

        // 0: Resample, 1: FFT1, 2: FFT2
        for (int i = 0; i <= 2; i++)
            VRCGraphics.Blit(Texture2D.blackTexture, surfaces[targets[i]], passes[i], passIdx[i]);

        // 3: ComputeMask -> curMask
        VRCGraphics.Blit(Texture2D.blackTexture, surfaces[curMaskId], passes[3], passIdx[3]);

        // 4: ApplyMask (_B = curMask, _C = prevMask)
        passes[4].SetTexture(propB, surfaces[curMaskId]);
        passes[4].SetTexture(propC, surfaces[prevMaskId]);
        VRCGraphics.Blit(Texture2D.blackTexture, surfaces[targets[4]], passes[4], passIdx[4]);

        // 5: IFFT1, 6: IFFT2 -> curIfft
        VRCGraphics.Blit(Texture2D.blackTexture, surfaces[targets[5]], passes[5], passIdx[5]);
        VRCGraphics.Blit(Texture2D.blackTexture, surfaces[curIfftId], passes[6], passIdx[6]);

        if (emitReadback)
        {
            RenderTexture outRt = surfaces[resources.batchOutId + outSlot];
            passes[7].SetTexture(propA, surfaces[curIfftId]);
            passes[7].SetTexture(propB, surfaces[prevIfftId]);
            passes[7].SetInt(propGeneration, Generation);
            passes[7].SetInt(propSequence, offset);
            passes[7].SetInt(propCaptureDry, CaptureDry ? 1 : 0);
            VRCGraphics.Blit(Texture2D.blackTexture, outRt, passes[7], passIdx[7]);

            outSlot = (outSlot + 1) % resources.batchOutCount;
            Submitted++;
            resources.InFlight++;
            int rows = CaptureDry ? FullDryRows : WetMetaRows;
            VRCAsyncGPUReadback.Request(outRt, 0, 0, ChunkFrames, 0, rows, 0, 1, this);
        }
        bank ^= 1;
    }

    public bool Prime(float[] planar, int rate)
    {
        if (!Ready || resources.State != 2 || primed || planar == null || planar.Length != EmoKtvAiResources.UploadSamples) return false;
        System.Buffer.BlockCopy(planar, 0, uploadBytes, 0, uploadBytes.Length);
        resources.Upload.LoadRawTextureData(uploadBytes);
        resources.Upload.Apply(false, false);
        RunPasses(-ChunkFrames, rate, false);
        primed = true;
        return true;
    }

    public bool Submit(float[] planar, int offset, int rate)
    {
        if (!Ready || resources.State != 2 || resources.InFlight >= resources.batchOutCount ||
            Submitted - nextReadOffset / ChunkFrames >= ReorderSlots ||
            planar == null || planar.Length != EmoKtvAiResources.UploadSamples) return false;
        System.Buffer.BlockCopy(planar, 0, uploadBytes, 0, uploadBytes.Length);
        resources.Upload.LoadRawTextureData(uploadBytes);
        resources.Upload.Apply(false, false);
        RunPasses(offset, rate, true);
        return true;
    }

    public override void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest request)
    {
        resources.InFlight = Mathf.Max(0, resources.InFlight - 1);
        if (!Ready || resources.State != 2) return;
        if (request.hasError || !request.TryGetData(readbackData)) { Errors++; return; }
        int metaBase = ChunkFloats;
        if (Mathf.RoundToInt(readbackData[metaBase]) != Generation) return;
        int offset = Mathf.RoundToInt(readbackData[metaBase + 1]);
        if (offset < nextReadOffset || offset % ChunkFrames != 0 || offset >= nextReadOffset + ChunkFrames * ReorderSlots)
        { Errors++; return; }
        int slot = (offset / ChunkFrames) % ReorderSlots;
        if (completedOffsets[slot] >= 0) { Errors++; return; }

        System.Array.Copy(readbackData, 0, completedWet, slot * ChunkFloats, ChunkFloats);
        if (CaptureDry)
            System.Array.Copy(readbackData, ChunkFloats * 2, completedDry, slot * ChunkFloats, ChunkFloats);
        completedOffsets[slot] = offset;
        Readbacks++;

        for (int i = 0; i < ReorderSlots; i++)
        {
            slot = (nextReadOffset / ChunkFrames) % ReorderSlots;
            if (completedOffsets[slot] != nextReadOffset) break;
            System.Array.Copy(completedWet, slot * ChunkFloats, BatchWet, 0, ChunkFloats);
            if (CaptureDry)
                System.Array.Copy(completedDry, slot * ChunkFloats, BatchDry, 0, ChunkFloats);
            OutputOffset = nextReadOffset;
            completedOffsets[slot] = -1;
            nextReadOffset += ChunkFrames;
            if (receiver != null) receiver.SendCustomEvent("SpectralResultReady");
            if (!Ready || resources.State != 2) break;
        }
    }

    public void Stop()
    {
        Ready = false;
        primed = false;
        if (resources != null) resources.BeginRelease();
    }
}
