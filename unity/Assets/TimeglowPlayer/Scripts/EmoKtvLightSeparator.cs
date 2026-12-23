using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLightSeparator : UdonSharpBehaviour
{
    public const int MaxBatch = 8;
    public const int PoolStride = MaxBatch + 1;
    public const int WetMetaRows = MaxBatch + 1;
    public const int FullDryRows = MaxBatch * 2 + 1;
    public const int WetMetaFloats = 128 * 2 * WetMetaRows;
    public const int FullDryFloats = 128 * 2 * FullDryRows;
    private const int ReorderSlots = 8;
    private const int MaxBatchFloats = MaxBatch * 256;

    public EmoKtvAiResources resources;
    public UdonSharpBehaviour receiver;
    public float inputGain = 1f;
    [System.NonSerialized] public bool CaptureDry;
    [System.NonSerialized] public float[] BatchWet, BatchDry;
    [System.NonSerialized] public int BatchHopStart, BatchHopCount;
    [System.NonSerialized] public int Generation, Submitted, Readbacks, Errors;
    [System.NonSerialized] public bool Ready, HasPendingHalf;

    private byte[] uploadBytes;
    private float[] readbackData, reorderWet, reorderDry;
    private int[] reorderHopStart, reorderHopCount;
    private int batchOrigin, batchSlot, nextDeliverHop, lastBatchCount, pendingStartHop, pendingCount;
    private int lp0, lp1, gp0, gp1;
    private Material[] activePasses;
    private int[] activePassIndices;
    private RenderTexture[] activeSurfaces;
    private int[] activeTargets;
    private Texture2D activeUpload;
    private int[] slicePropIds;
    private int propBatchCount, propHopIndex, propB, propInputOffset, propInputRate, propInputGain, propOutputOffset;
    private int propGeneration, propHopStart, propCaptureDry;

    public bool Begin(int generation)
    {
        if (!resources.BeginCreate()) return false;
        Generation = generation;
        Submitted = Readbacks = Errors = batchSlot = nextDeliverHop = 0;
        lp0 = lp1 = gp0 = gp1 = 0;
        lastBatchCount = -1;
        HasPendingHalf = false;
        Ready = false;
        return true;
    }

    private void CachePropertyIds()
    {
        if (slicePropIds != null) return;
        slicePropIds = new int[MaxBatch];
        for (int i = 0; i < MaxBatch; i++) slicePropIds[i] = VRCShader.PropertyToID("_S" + i);
        propBatchCount = VRCShader.PropertyToID("_BatchCount");
        propHopIndex = VRCShader.PropertyToID("_HopIndex");
        propB = VRCShader.PropertyToID("_B");
        propInputOffset = VRCShader.PropertyToID("_InputOffset");
        propInputRate = VRCShader.PropertyToID("_InputRate");
        propInputGain = VRCShader.PropertyToID("_InputGain");
        propOutputOffset = VRCShader.PropertyToID("_OutputOffset");
        propGeneration = VRCShader.PropertyToID("_Generation");
        propHopStart = VRCShader.PropertyToID("_HopStart");
        propCaptureDry = VRCShader.PropertyToID("_CaptureDry");
    }

    public void Step()
    {
        if (resources.State == 1) resources.StepCreate();
        if (resources.State == 2 && !Ready)
        {
            CachePropertyIds();
            uploadBytes = new byte[EmoKtvAiResources.UploadBytes];
            readbackData = new float[CaptureDry ? FullDryFloats : WetMetaFloats];
            BatchWet = new float[MaxBatchFloats];
            reorderWet = new float[ReorderSlots * MaxBatchFloats];
            if (CaptureDry)
            {
                BatchDry = new float[MaxBatchFloats];
                reorderDry = new float[ReorderSlots * MaxBatchFloats];
            }
            else
            {
                BatchDry = null;
                reorderDry = null;
            }
            reorderHopStart = new int[ReorderSlots];
            reorderHopCount = new int[ReorderSlots];
            for (int i = 0; i < ReorderSlots; i++) reorderHopStart[i] = -1;
            activePasses = resources.passes;
            activePassIndices = resources.passIndices;
            activeSurfaces = resources.Surfaces;
            activeTargets = resources.targetIds;
            activeUpload = resources.Upload;
            lastBatchCount = -1;
            Ready = true;
        }
        if (resources.State == 3) resources.StepRelease();
        if (resources.State == 0)
        {
            uploadBytes = null; readbackData = null;
            BatchWet = BatchDry = reorderWet = reorderDry = null;
            reorderHopStart = reorderHopCount = null;
            activePasses = null; activePassIndices = null; activeSurfaces = null; activeTargets = null; activeUpload = null;
            HasPendingHalf = false;
            Ready = false;
        }
    }

    public bool UploadBatch(float[] source, int origin)
    {
        if (!Ready || resources.State != 2 || source == null || source.Length != EmoKtvAiResources.UploadSamples) return false;
        System.Buffer.BlockCopy(source, 0, uploadBytes, 0, uploadBytes.Length);
        activeUpload.LoadRawTextureData(uploadBytes);
        activeUpload.Apply(false, false);
        batchOrigin = origin;
        return true;
    }

    private void RunGruSteps(int stepMatIdx, int normMatIdx, int poolBase, int persist, int count)
    {
        Material stepMat = activePasses[stepMatIdx];
        Material normMat = activePasses[normMatIdx];
        int splitPass = activePassIndices[stepMatIdx];
        RenderTexture splitRt = activeSurfaces[resources.inputC[stepMatIdx]];
        for (int b = 0; b < count; b++)
        {
            int prev = poolBase + (persist + b) % PoolStride;
            int next = poolBase + (persist + b + 1) % PoolStride;
            stepMat.SetTexture(propB, activeSurfaces[prev]);
            stepMat.SetInt(propHopIndex, b);
            VRCGraphics.Blit(Texture2D.blackTexture, splitRt, stepMat, splitPass);
            VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[next], stepMat, 16);
            normMat.SetTexture(slicePropIds[b], activeSurfaces[next]);
        }
    }

    public bool BeginBatchHalf(int startHop, int count, int rate)
    {
        if (!Ready || resources.State != 2 || HasPendingHalf || count < 1 || count > MaxBatch) return false;
        if (resources.InFlight >= resources.batchOutCount) return false;

        if (count != lastBatchCount)
        {
            for (int i = 0; i < activePasses.Length; i++) activePasses[i].SetInt(propBatchCount, count);
            lastBatchCount = count;
        }

        long numerator = (startHop * 128L - 896L) * rate;
        int origin = (int)((numerator >= 0 ? numerator : numerator - 44099L) / 44100L) - 15;
        Material resample = activePasses[0];
        resample.SetInt(propInputOffset, origin - batchOrigin);
        resample.SetInt(propInputRate, rate);
        resample.SetFloat(propInputGain, inputGain);
        resample.SetInt(propOutputOffset, startHop * 128 - 896);

        // Frontend: Resample(0), FFT1(1), FFT2(2), InputScale(3), BandEncSplit(4)+Reduce(18), InputNorm(5)
        for (int i = 0; i <= 3; i++)
            VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[i]], activePasses[i], activePassIndices[i]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.inputC[4]], activePasses[4], activePassIndices[4]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[4]], activePasses[4], 18);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[5]], activePasses[5], activePassIndices[5]);

        // Block 0: LocalWih0(6), LocalStep0(7+16), LocalNorm0(8), GlobalIn0(9+17), GlobalWih0(10), GlobalStep0(11+16), GlobalNorm0(12), GlobalOut0(13)
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[6]], activePasses[6], activePassIndices[6]);
        RunGruSteps(7, 8, resources.localPool0Id, lp0, count);
        lp0 = (lp0 + count) % PoolStride;
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[8]], activePasses[8], activePassIndices[8]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.inputC[9]], activePasses[9], activePassIndices[9]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[9]], activePasses[9], 17);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[10]], activePasses[10], activePassIndices[10]);
        RunGruSteps(11, 12, resources.globalPool0Id, gp0, count);
        gp0 = (gp0 + count) % PoolStride;
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[12]], activePasses[12], activePassIndices[12]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[13]], activePasses[13], activePassIndices[13]);

        pendingStartHop = startHop;
        pendingCount = count;
        HasPendingHalf = true;
        return true;
    }

    public bool FinishBatchHalf()
    {
        if (!Ready || resources.State != 2 || !HasPendingHalf) return false;
        int startHop = pendingStartHop;
        int count = pendingCount;
        HasPendingHalf = false;

        // Block 1: LocalWih1(14), LocalStep1(15+16), LocalNorm1(16), GlobalIn1(17+17), GlobalWih1(18), GlobalStep1(19+16), GlobalNorm1(20), GlobalOut1(21)
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[14]], activePasses[14], activePassIndices[14]);
        RunGruSteps(15, 16, resources.localPool1Id, lp1, count);
        lp1 = (lp1 + count) % PoolStride;
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[16]], activePasses[16], activePassIndices[16]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.inputC[17]], activePasses[17], activePassIndices[17]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[17]], activePasses[17], 17);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[18]], activePasses[18], activePassIndices[18]);
        RunGruSteps(19, 20, resources.globalPool1Id, gp1, count);
        gp1 = (gp1 + count) % PoolStride;
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[20]], activePasses[20], activePassIndices[20]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[21]], activePasses[21], activePassIndices[21]);

        // Backend: MaskHidden(22), MaskSpectrum(23), IFFT1(24), IFFT2(25)
        for (int i = 22; i <= 25; i++)
            VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[activeTargets[i]], activePasses[i], activePassIndices[i]);

        // Synthesis(26) -> rotating BatchOut[batchSlot], SaveTail(27) -> PrevTail
        RenderTexture outRt = activeSurfaces[resources.batchOutId + batchSlot];
        Material synth = activePasses[26];
        synth.SetInt(propGeneration, Generation);
        synth.SetInt(propHopStart, startHop);
        synth.SetInt(propCaptureDry, CaptureDry ? 1 : 0);
        VRCGraphics.Blit(Texture2D.blackTexture, outRt, synth, activePassIndices[26]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.prevTailId], activePasses[27], activePassIndices[27]);

        batchSlot = (batchSlot + 1) % resources.batchOutCount;
        Submitted += count;
        resources.InFlight++;
        int readRows = CaptureDry ? FullDryRows : WetMetaRows;
        VRCAsyncGPUReadback.Request(outRt, 0, 0, 128, 0, readRows, 0, 1, this);
        return true;
    }

    public bool SubmitBatch(int startHop, int count, int rate)
    {
        if (!BeginBatchHalf(startHop, count, rate)) return false;
        return FinishBatchHalf();
    }

    public void ResetGraph()
    {
        if (!Ready || resources.State != 2 || resources.InFlight != 0) return;
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.prevTailId]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.localPool0Id]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.localPool1Id]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.globalPool0Id]);
        VRCGraphics.Blit(Texture2D.blackTexture, activeSurfaces[resources.globalPool1Id]);
        lp0 = lp1 = gp0 = gp1 = 0;
        batchSlot = nextDeliverHop = Submitted = Readbacks = 0;
        HasPendingHalf = false;
        for (int i = 0; i < ReorderSlots; i++) reorderHopStart[i] = -1;
    }

    public override void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest request)
    {
        resources.InFlight = Mathf.Max(0, resources.InFlight - 1);
        if (!Ready || resources.State != 2) return;
        if (request.hasError || !request.TryGetData(readbackData)) { Errors++; return; }
        int metaBase = MaxBatch * 256;
        if (Mathf.RoundToInt(readbackData[metaBase]) != Generation) return;
        int hopStart = Mathf.RoundToInt(readbackData[metaBase + 1]);
        int hopCount = Mathf.RoundToInt(readbackData[metaBase + 2]);
        if (hopCount < 1 || hopCount > MaxBatch || hopStart < nextDeliverHop) { Errors++; return; }

        int freeSlot = -1;
        for (int i = 0; i < ReorderSlots; i++)
        {
            if (reorderHopStart[i] < 0) { freeSlot = i; break; }
        }
        if (freeSlot < 0) { Errors++; return; }

        int copyFloats = hopCount * 256;
        System.Array.Copy(readbackData, 0, reorderWet, freeSlot * MaxBatchFloats, copyFloats);
        if (CaptureDry)
            System.Array.Copy(readbackData, (MaxBatch + 1) * 256, reorderDry, freeSlot * MaxBatchFloats, copyFloats);
        reorderHopStart[freeSlot] = hopStart;
        reorderHopCount[freeSlot] = hopCount;

        for (int pass = 0; pass < ReorderSlots; pass++)
        {
            int found = -1;
            for (int i = 0; i < ReorderSlots; i++)
            {
                if (reorderHopStart[i] == nextDeliverHop) { found = i; break; }
            }
            if (found < 0) break;
            int count = reorderHopCount[found];
            int floats = count * 256;
            System.Array.Copy(reorderWet, found * MaxBatchFloats, BatchWet, 0, floats);
            if (CaptureDry)
                System.Array.Copy(reorderDry, found * MaxBatchFloats, BatchDry, 0, floats);
            BatchHopStart = nextDeliverHop;
            BatchHopCount = count;
            reorderHopStart[found] = -1;
            nextDeliverHop += count;
            Readbacks++;
            if (receiver != null) receiver.SendCustomEvent("AiResultReady");
            if (!Ready || resources.State != 2) break;
        }
    }

    public void Stop()
    {
        Ready = false;
        HasPendingHalf = false;
        resources.BeginRelease();
    }
}
