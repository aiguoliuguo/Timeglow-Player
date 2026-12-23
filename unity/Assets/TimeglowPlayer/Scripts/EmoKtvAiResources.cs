using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvAiResources : UdonSharpBehaviour
{
    public const int UploadFrames = 4096;
    public const int UploadSamples = UploadFrames * 2;
    public const int UploadBytes = UploadSamples * sizeof(float);

    public TextAsset weightsData, bandsData, coefficientsData;
    public int weightRows = 333;
    public bool spectralOnly;
    public Material[] passes;
    public int[] passIndices;
    public Material appendA, appendB, resample;
    public int[] widths, heights, formats, targetIds, inputA, inputB, inputC;
    public int canonicalId, outputId, ringAId, ringBId;
    public int localPool0Id, localPool1Id, globalPool0Id, globalPool1Id;
    public int batchOutId, batchOutCount, prevTailId;

    // 0 off, 1 creating, 2 ready, 3 releasing. Only this owner creates GPU objects.
    [System.NonSerialized] public int State;
    [System.NonSerialized] public int InFlight;
    [System.NonSerialized] public int CreatedCount, DestroyedCount, LiveOwned;
    [System.NonSerialized] public string Error = "";
    [System.NonSerialized] public Texture2D Weights, Bands, Coefficients, Upload;
    [System.NonSerialized] public RenderTexture[] Surfaces;
    private int stage, cursor, confirmFrame;
    private bool unbound, queued;
    private UnityEngine.Object[] retiring;
    private byte[] weightUpload;

    public bool BeginCreate()
    {
        if (State != 0) return false;
        Error = "";
        int expectedPasses = spectralOnly ? passes != null ? passes.Length : 0 : 28;
        if ((!spectralOnly && (weightsData == null || bandsData == null)) || coefficientsData == null ||
            passes == null || expectedPasses <= 0 || passes.Length != expectedPasses ||
            widths == null || heights == null || formats == null || widths.Length != heights.Length || widths.Length != formats.Length ||
            targetIds == null || targetIds.Length != passes.Length || inputA == null || inputB == null || inputC == null ||
            inputA.Length != passes.Length || inputB.Length != passes.Length || inputC.Length != passes.Length ||
            (!spectralOnly && (passIndices == null || passIndices.Length != passes.Length)))
        { Error = "伴奏资源配置不完整"; return false; }
        CreatedCount = DestroyedCount = LiveOwned = 0;
        InFlight = 0;
        stage = cursor = 0;
        unbound = queued = false;
        retiring = new UnityEngine.Object[widths.Length + 4];
        Surfaces = new RenderTexture[widths.Length];
        State = 1;
        return true;
    }

    private void Own(UnityEngine.Object item)
    {
        if (item == null) return;
        retiring[CreatedCount] = item;
        CreatedCount++;
        LiveOwned++;
    }

    private Texture Resolve(int id)
    {
        if (id >= 0) return Surfaces[id];
        if (id == -2) return Weights;
        if (id == -3) return Bands;
        if (id == -4) return Upload;
        return Texture2D.blackTexture;
    }

    public void StepCreate()
    {
        if (State != 1) return;
        if (stage == 0 && spectralOnly) stage = 1;
        if (stage == 0)
        {
            weightUpload = weightsData.bytes;
            int weightCount = 8192 * weightRows;
            if (weightUpload.Length != weightCount * 2)
            {
                Error = "伴奏权重大小不匹配";
                BeginRelease();
                return;
            }
            Weights = new Texture2D(2048, weightRows, TextureFormat.RGBAHalf, false, true);
            Own(Weights);
            if (Weights == null || Weights.format != TextureFormat.RGBAHalf || Weights.width != 2048 || Weights.height != weightRows)
            {
                Error = "显卡无法创建伴奏权重纹理";
                BeginRelease();
                return;
            }
            Weights.name = "EmoAiOwnedWeights";
            Weights.filterMode = FilterMode.Point;
            Weights.LoadRawTextureData(weightUpload);
            Weights.Apply(false, true);
            weightUpload = null;
            stage++;
            return;
        }
        if (stage == 1)
        {
            if (!spectralOnly)
            {
                Bands = new Texture2D(8, 20, TextureFormat.RGBAFloat, false, true);
                Own(Bands);
                Bands.name = "EmoAiOwnedBands";
                Bands.filterMode = FilterMode.Point;
                Bands.LoadRawTextureData(bandsData.bytes);
                Bands.Apply(false, true);
            }
            Coefficients = new Texture2D(32, 147, TextureFormat.RFloat, false, true);
            Own(Coefficients);
            Coefficients.name = "EmoAiOwnedResampler";
            Coefficients.filterMode = FilterMode.Point;
            Coefficients.LoadRawTextureData(coefficientsData.bytes);
            Coefficients.Apply(false, true);
            Upload = new Texture2D(UploadFrames / 4, 2, TextureFormat.RGBAFloat, false, true);
            Own(Upload);
            Upload.name = "EmoAiOwnedUpload";
            Upload.filterMode = FilterMode.Point;
            stage++;
            return;
        }
        if (stage == 2)
        {
            int step = spectralOnly ? 2 : 8;
            int end = Mathf.Min(cursor + step, Surfaces.Length);
            while (cursor < end)
            {
                RenderTexture rt = new RenderTexture(widths[cursor], heights[cursor], 0, (RenderTextureFormat)formats[cursor], RenderTextureReadWrite.Linear);
                Surfaces[cursor] = rt;
                Own(rt);
                rt.name = "EmoAiOwnedRT" + cursor;
                rt.filterMode = FilterMode.Point;
                rt.wrapMode = TextureWrapMode.Clamp;
                rt.Create();
                if (!rt.IsCreated()) { Error = "显卡无法创建伴奏缓冲"; BeginRelease(); return; }
                VRCGraphics.Blit(Texture2D.blackTexture, rt);
                cursor++;
            }
            if (cursor == Surfaces.Length) { stage++; cursor = 0; }
            return;
        }
        if (stage == 3)
        {
            int end = Mathf.Min(cursor + 8, passes.Length);
            while (cursor < end)
            {
                Material m = passes[cursor];
                m.SetTexture("_A", Resolve(inputA[cursor]));
                m.SetTexture("_B", Resolve(inputB[cursor]));
                m.SetTexture("_C", Resolve(inputC[cursor]));
                if (!spectralOnly)
                {
                    m.SetTexture("_W", Weights);
                    m.SetTexture("_M", Bands);
                    m.SetTexture("_K", Coefficients);
                }
                else
                {
                    m.SetTexture("_K", Coefficients);
                }
                cursor++;
            }
            if (cursor != passes.Length) return;
            if (resample != null)
            {
                resample.SetTexture("_A", Upload);
                resample.SetTexture("_K", Coefficients);
                resample.SetInt("_InputChannelStride", UploadFrames);
            }
            State = 2;
        }
    }

    public void BeginRelease()
    {
        if (State == 0 || State == 3) return;
        State = 3;
        cursor = 0;
        unbound = queued = false;
    }

    private void Unbind(Material material)
    {
        if (material == null) return;
        material.SetTexture("_A", Texture2D.blackTexture);
        material.SetTexture("_B", Texture2D.blackTexture);
        material.SetTexture("_C", Texture2D.blackTexture);
        material.SetTexture("_W", Texture2D.blackTexture);
        material.SetTexture("_M", Texture2D.blackTexture);
        material.SetTexture("_K", Texture2D.blackTexture);
        material.SetTexture("_S0", Texture2D.blackTexture);
        material.SetTexture("_S1", Texture2D.blackTexture);
        material.SetTexture("_S2", Texture2D.blackTexture);
        material.SetTexture("_S3", Texture2D.blackTexture);
        material.SetTexture("_S4", Texture2D.blackTexture);
        material.SetTexture("_S5", Texture2D.blackTexture);
        material.SetTexture("_S6", Texture2D.blackTexture);
        material.SetTexture("_S7", Texture2D.blackTexture);
    }

    private void OnDestroy()
    {
        // World teardown cannot wait for another Update. Unity defers native GPU destruction.
        if (retiring == null) return;
        if (Surfaces != null) for (int i = 0; i < Surfaces.Length; i++) if (Surfaces[i] != null) Surfaces[i].Release();
        for (int i = 0; i < CreatedCount; i++) if (retiring[i] != null) Destroy(retiring[i]);
    }

    public void StepRelease()
    {
        if (State != 3 || InFlight != 0) return;
        if (!unbound)
        {
            int end = Mathf.Min(cursor + 8, passes.Length);
            while (cursor < end) { Unbind(passes[cursor]); cursor++; }
            if (cursor != passes.Length) return;
            Unbind(appendA); Unbind(appendB); Unbind(resample);
            unbound = true;
        }
        if (!queued)
        {
            for (int i = 0; i < Surfaces.Length; i++) if (Surfaces[i] != null) Surfaces[i].Release();
            for (int i = 0; i < CreatedCount; i++) if (retiring[i] != null) Destroy(retiring[i]);
            Weights = Bands = Coefficients = Upload = null;
            weightUpload = null;
            Surfaces = null;
            queued = true;
            confirmFrame = Time.frameCount + 2;
            return;
        }
        if (Time.frameCount < confirmFrame) return;
        LiveOwned = 0;
        for (int i = 0; i < CreatedCount; i++) if (retiring[i] != null) LiveOwned++;
        if (LiveOwned != 0) return;
        DestroyedCount = CreatedCount;
        retiring = null;
        State = 0;
    }
}
