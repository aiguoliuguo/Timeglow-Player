Shader "Hidden/EmoKTV/LightVocal"
{
    Properties
    {
        _A("A", 2D) = "black" {}
        _B("B", 2D) = "black" {}
        _C("C", 2D) = "black" {}
        _W("Weights", 2D) = "black" {}
        _M("Bands", 2D) = "black" {}
        _K("Resampling coefficients", 2D) = "black" {}
        _S0("Slice 0", 2D) = "black" {}
        _S1("Slice 1", 2D) = "black" {}
        _S2("Slice 2", 2D) = "black" {}
        _S3("Slice 3", 2D) = "black" {}
        _S4("Slice 4", 2D) = "black" {}
        _S5("Slice 5", 2D) = "black" {}
        _S6("Slice 6", 2D) = "black" {}
        _S7("Slice 7", 2D) = "black" {}
        _Weight("Weight", Int) = 0
        _Bias("Bias", Int) = 0
        _Norm("Norm", Int) = 0
        _Wih("Wih", Int) = 0
        _Whh("Whh", Int) = 0
        _Bih("Bih", Int) = 0
        _Bhh("Bhh", Int) = 0
        _Identity("Identity", Int) = 1408
        _Analysis("Analysis", Int) = 0
        _Synthesis("Synthesis", Int) = 1024
        _Denominator("Denominator", Int) = 1280
        _Hidden("Hidden", Int) = 96
        _InDim("Residual flag", Int) = 0
        _RowsPerHop("Rows per hop", Int) = 20
        _BatchCount("Batch count", Int) = 1
        _MaxBatch("Max batch", Int) = 8
        _HopIndex("Hop index", Int) = 0
        _HopStart("Hop start", Int) = 0
        _OutputMode("Output mode", Int) = 1
        _CaptureDry("Capture dry", Int) = 0
        _InputGain("Input gain", Float) = 1
        _InputChannelStride("Input channel stride", Int) = 4096
        _InputRate("Input rate", Int) = 44100
        _OutputOffset("Output offset", Int) = 0
        _Generation("Generation", Int) = 0
        _InputOffset("Input offset", Int) = 0
    }

    HLSLINCLUDE
    #pragma target 4.5
    #include "UnityCG.cginc"

    Texture2D<float4> _A, _B, _C, _W, _M, _K;
    Texture2D<float4> _S0, _S1, _S2, _S3, _S4, _S5, _S6, _S7;

    int _Weight, _Bias, _Norm, _Wih, _Whh, _Bih, _Bhh;
    int _Identity, _Analysis, _Synthesis, _Denominator;
    int _Hidden, _InDim, _RowsPerHop, _BatchCount, _MaxBatch, _HopIndex, _HopStart;
    int _OutputMode, _CaptureDry, _InputChannelStride, _InputRate, _OutputOffset, _Generation, _InputOffset;
    float _InputGain;

    static const float PI = 3.14159265358979323846;

    static const float2 TW32[32] =
    {
        float2( 1.00000000,  0.00000000), float2( 0.98078528, -0.19509032),
        float2( 0.92387953, -0.38268343), float2( 0.83146961, -0.55557023),
        float2( 0.70710678, -0.70710678), float2( 0.55557023, -0.83146961),
        float2( 0.38268343, -0.92387953), float2( 0.19509032, -0.98078528),
        float2( 0.00000000, -1.00000000), float2(-0.19509032, -0.98078528),
        float2(-0.38268343, -0.92387953), float2(-0.55557023, -0.83146961),
        float2(-0.70710678, -0.70710678), float2(-0.83146961, -0.55557023),
        float2(-0.92387953, -0.38268343), float2(-0.98078528, -0.19509032),
        float2(-1.00000000,  0.00000000), float2(-0.98078528,  0.19509032),
        float2(-0.92387953,  0.38268343), float2(-0.83146961,  0.55557023),
        float2(-0.70710678,  0.70710678), float2(-0.55557023,  0.83146961),
        float2(-0.38268343,  0.92387953), float2(-0.19509032,  0.98078528),
        float2( 0.00000000,  1.00000000), float2( 0.19509032,  0.98078528),
        float2( 0.38268343,  0.92387953), float2( 0.55557023,  0.83146961),
        float2( 0.70710678,  0.70710678), float2( 0.83146961,  0.55557023),
        float2( 0.92387953,  0.38268343), float2( 0.98078528,  0.19509032)
    };

    static const int BAND_LEFT[20] =
    {
        0, 4, 8, 12, 16, 20, 24, 32, 40, 48,
        64, 80, 96, 128, 160, 192, 240, 288, 352, 416
    };

    inline float4 W4(int q)
    {
        return _W.Load(int3(q & 2047, q >> 11, 0));
    }

    inline float W1(int i)
    {
        float4 v = W4(i >> 2);
        int r = i & 3;
        return r < 2 ? (r == 0 ? v.x : v.y) : (r == 2 ? v.z : v.w);
    }

    inline float M(int col, int band)
    {
        return _M.Load(int3(col, band, 0)).r;
    }

    inline float2 mulc(float2 a, float2 b)
    {
        return float2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
    }

    inline float4 sig4(float4 x)
    {
        return 1.0 / (1.0 + exp(-x));
    }

    inline float ReadPcm(int sample, int channel)
    {
        // Upload texture is packed as (UploadFrames / 4) x 2 RGBAFloat (planar L on row 0, R on row 1)
        // or fallback flat RFloat when _InputChannelStride == 8192 (not used in v2, kept packed).
        int q = sample >> 2;
        float4 v = _A.Load(int3(q, channel, 0));
        int r = sample & 3;
        float s = r < 2 ? (r == 0 ? v.x : v.y) : (r == 2 ? v.z : v.w);
        return s * _InputGain;
    }

    inline float4 ReadSlice(int b, int x, int y)
    {
        if (b < 4)
        {
            if (b < 2) return b == 0 ? _S0.Load(int3(x, y, 0)) : _S1.Load(int3(x, y, 0));
            return b == 2 ? _S2.Load(int3(x, y, 0)) : _S3.Load(int3(x, y, 0));
        }
        if (b < 6) return b == 4 ? _S4.Load(int3(x, y, 0)) : _S5.Load(int3(x, y, 0));
        return b == 6 ? _S6.Load(int3(x, y, 0)) : _S7.Load(int3(x, y, 0));
    }
    ENDHLSL

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        // Pass 0: ResampleBatch -> 2048 x 1 RGFloat (896 + _BatchCount * 128 unique stereo samples)
        Pass
        {
            Name "ResampleBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int x = (int)input.pos.x;
                int total = 896 + _BatchCount * 128;
                if (x >= total) return 0;
                int sample = _OutputOffset + x;
                if (sample < 0) return 0;
                if (_InputRate == 44100)
                {
                    int idx = _InputOffset + 15 + x;
                    return float4(ReadPcm(idx, 0), ReadPcm(idx, 1), 0, 0);
                }
                int phaseStart = ((_OutputOffset % 147) + 147) % 147;
                int center = 15 + (phaseStart + x) * 160 / 147 - phaseStart * 160 / 147;
                int phase = ((phaseStart + x) * 160) % 147;
                int startIdx = _InputOffset + center - 15;
                int curQ = startIdx >> 2;
                float4 vL = _A.Load(int3(curQ, 0, 0));
                float4 vR = _A.Load(int3(curQ, 1, 0));
                float2 val = 0;
                [unroll]
                for (int tap = 0; tap < 32; tap++)
                {
                    int idx = startIdx + tap;
                    int q = idx >> 2;
                    if (q != curQ)
                    {
                        curQ = q;
                        vL = _A.Load(int3(curQ, 0, 0));
                        vR = _A.Load(int3(curQ, 1, 0));
                    }
                    int r = idx & 3;
                    float sL = r < 2 ? (r == 0 ? vL.x : vL.y) : (r == 2 ? vL.z : vL.w);
                    float sR = r < 2 ? (r == 0 ? vR.x : vR.y) : (r == 2 ? vR.z : vR.w);
                    float k = _K.Load(int3(tap, phase, 0)).r;
                    val += float2(sL, sR) * k;
                }
                return float4(val * _InputGain, 0, 0);
            }
            ENDHLSL
        }

        // Pass 1: FFT_Stage1 -> 1024 x MaxBatch RGFloat (32x32 2D Cooley-Tukey stage 1, L + iR packed)
        Pass
        {
            Name "FFT_Stage1"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int b = p.y;
                if (b >= _BatchCount) return 0;
                int k1 = p.x >> 5;
                int n2 = p.x & 31;
                int baseSample = b * 128;
                float2 sum = 0;
                [loop]
                for (int n1 = 0; n1 < 32; n1++)
                {
                    int s = (n1 << 5) + n2;
                    float2 z = _A.Load(int3(baseSample + s, 0, 0)).rg * W1(_Analysis + s);
                    float2 rot = TW32[(k1 * n1) & 31];
                    sum += mulc(z, rot);
                }
                float twAngle = -2.0 * PI * (float)(k1 * n2) / 1024.0;
                float twS, twC;
                sincos(twAngle, twS, twC);
                return float4(mulc(sum, float2(twC, twS)), 0, 0);
            }
            ENDHLSL
        }

        // Pass 2: FFT_Stage2 -> 513 x MaxBatch RGBAFloat (stage 2 + unpack L.xy, R.xy)
        Pass
        {
            Name "FFT_Stage2"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int f = p.x, b = p.y;
                if (b >= _BatchCount) return 0;
                int k1 = f & 31, k2 = f >> 5;
                int fBar = (1024 - f) & 1023;
                int k1b = fBar & 31, k2b = fBar >> 5;
                int rowA = k1 << 5;
                int rowB = k1b << 5;
                float2 zPos = 0, zNeg = 0;
                [loop]
                for (int n2 = 0; n2 < 32; n2++)
                {
                    float2 rA = TW32[(k2 * n2) & 31];
                    float2 rB = TW32[(k2b * n2) & 31];
                    float2 tA = _A.Load(int3(rowA + n2, b, 0)).rg;
                    float2 tB = _A.Load(int3(rowB + n2, b, 0)).rg;
                    zPos += mulc(tA, rA);
                    zNeg += mulc(tB, rB);
                }
                float2 specL = float2(0.5 * (zPos.x + zNeg.x), 0.5 * (zPos.y - zNeg.y));
                float2 specR = float2(0.5 * (zPos.y + zNeg.y), -0.5 * (zPos.x - zNeg.x));
                return float4(specL, specR);
            }
            ENDHLSL
        }

        // Pass 3: InputScaleBatch -> 1 x MaxBatch RFloat
        Pass
        {
            Name "InputScaleBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int b = (int)input.pos.y;
                if (b >= _BatchCount) return 0;
                float energy = 0;
                [loop]
                for (int f = 0; f < 512; f += 4)
                {
                    float4 lr0 = _A.Load(int3(f + 0, b, 0));
                    float4 lr1 = _A.Load(int3(f + 1, b, 0));
                    float4 lr2 = _A.Load(int3(f + 2, b, 0));
                    float4 lr3 = _A.Load(int3(f + 3, b, 0));
                    energy += dot(lr0, lr0) + dot(lr1, lr1) + dot(lr2, lr2) + dot(lr3, lr3);
                }
                float4 lrLast = _A.Load(int3(512, b, 0));
                energy += dot(lrLast, lrLast);
                return float4(sqrt(max(energy / 1026.0, 1e-8)), 0, 0, 0);
            }
            ENDHLSL
        }

        // Pass 4: BandEncSplit -> 24 x (80 * MaxBatch) RGBAFloat (4-way split across bins to eliminate Band 19 tail)
        Pass
        {
            Name "BandEncSplit"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int row80 = p.y;
                int b = row80 / 80;
                if (b >= _BatchCount) return 0;
                int rem = row80 - b * 80;
                int ks = rem / 20;
                int band = rem - ks * 20;
                int left = (int)M(0, band);
                int bins = (int)M(1, band);
                int chunk = (bins + 3) >> 2;
                int fiStart = ks * chunk;
                if (fiStart >= bins) return 0;
                int fiEnd = min(bins, fiStart + chunk);
                int wo4 = ((int)M(2, band)) >> 2;
                float invScale = 1.0 / _B.Load(int3(0, b, 0)).r;

                float4 sum = 0;
                int wBase = wo4 + x4 * bins * 6;

                [loop]
                for (int fi = fiStart; fi < fiEnd; fi++)
                {
                    float4 lr = _A.Load(int3(left + fi, b, 0));
                    float3 fL = float3(lr.x * invScale, lr.y * invScale, log(1.0 + sqrt(dot(lr.xy, lr.xy) + 1e-12) * invScale));
                    float3 fR = float3(lr.z * invScale, lr.w * invScale, log(1.0 + sqrt(dot(lr.zw, lr.zw) + 1e-12) * invScale));
                    int wb = wBase + fi * 6;
                    sum += fL.x * W4(wb + 0) + fL.y * W4(wb + 1) + fL.z * W4(wb + 2)
                         + fR.x * W4(wb + 3) + fR.y * W4(wb + 4) + fR.z * W4(wb + 5);
                }
                return sum;
            }
            ENDHLSL
        }

        // Pass 5: RMSNormBatch -> (Hidden/4) x (RowsPerHop * MaxBatch) RGBAHalf, or (48 * MaxBatch) x 1 when _RowsPerHop == 1
        Pass
        {
            Name "RMSNormBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int hidden4 = _Hidden >> 2;
                int x4, b, row, aRow;
                if (_RowsPerHop == 1)
                {
                    b = p.x / hidden4;
                    if (b >= _BatchCount) return 0;
                    x4 = p.x - b * hidden4;
                    row = 0;
                    aRow = b;
                }
                else
                {
                    x4 = p.x;
                    b = p.y / _RowsPerHop;
                    if (b >= _BatchCount) return 0;
                    row = p.y - b * _RowsPerHop;
                    aRow = p.y;
                }
                float sum = 0;
                float4 val = 0;
                [loop]
                for (int k4 = 0; k4 < hidden4; k4++)
                {
                    float4 v = _A.Load(int3(k4, aRow, 0));
                    if (_InDim != 0) v += ReadSlice(b, k4, row);
                    if (k4 == x4) val = v;
                    sum += dot(v, v);
                }
                return val * rsqrt(sum / (float)_Hidden + 1e-6) * W4((_Norm >> 2) + x4);
            }
            ENDHLSL
        }

        // Pass 6: GruWihBatch -> (3 * Hidden / 4) x (RowsPerHop * MaxBatch) RGBAHalf (repacked 4x4 tiles)
        Pass
        {
            Name "GruWihBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int b = p.y / _RowsPerHop;
                if (b >= _BatchCount) return 0;
                int hidden4 = _Hidden >> 2;
                float4 sum = W4((_Bih >> 2) + x4);
                int wBase = (_Wih >> 2) + x4 * hidden4 * 4;
                [loop]
                for (int k4 = 0; k4 < hidden4; k4++)
                {
                    float4 a = _A.Load(int3(k4, p.y, 0));
                    int wb = wBase + (k4 << 2);
                    sum.x += dot(a, W4(wb + 0));
                    sum.y += dot(a, W4(wb + 1));
                    sum.z += dot(a, W4(wb + 2));
                    sum.w += dot(a, W4(wb + 3));
                }
                return sum;
            }
            ENDHLSL
        }

        // Pass 7: GruWhhSplit -> (Hidden/4) x (RowsPerHop * 3 * K_Splits) RGBAHalf (Split-K parallel Whh)
        Pass
        {
            Name "GruWhhSplit"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int kSplits = _InDim;
                int group = p.y / _RowsPerHop;
                int row = p.y - group * _RowsPerHop;
                int gate = group / kSplits;
                int ks = group - gate * kSplits;
                int hidden4 = _Hidden >> 2;
                int chunk = hidden4 / kSplits;
                int kStart = ks * chunk;
                int kEnd = kStart + chunk;
                int gateOut4 = gate * hidden4 + x4;
                int wBase = (_Whh >> 2) + gateOut4 * hidden4 * 4;
                float4 acc = 0;
                [loop]
                for (int k4 = kStart; k4 < kEnd; k4++)
                {
                    float4 h = _B.Load(int3(k4, row, 0));
                    int wb = wBase + (k4 << 2);
                    acc.x += dot(h, W4(wb + 0));
                    acc.y += dot(h, W4(wb + 1));
                    acc.z += dot(h, W4(wb + 2));
                    acc.w += dot(h, W4(wb + 3));
                }
                return acc;
            }
            ENDHLSL
        }

        // Pass 8: GlobalInSplit -> 48 x (20 * MaxBatch) RGBAFloat (20-way band-parallel Split-K for 1920 -> 192)
        Pass
        {
            Name "GlobalInSplit"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int b = p.y / 20;
                if (b >= _BatchCount) return 0;
                int band = p.y - b * 20;
                int wBase = (_Weight >> 2) + (x4 * 480 + band * 24) * 4;
                float4 sum = 0;
                [loop]
                for (int c4 = 0; c4 < 24; c4++)
                {
                    int wb = wBase + (c4 << 2);
                    float4 a = _A.Load(int3(c4, p.y, 0));
                    sum.x += dot(a, W4(wb + 0));
                    sum.y += dot(a, W4(wb + 1));
                    sum.z += dot(a, W4(wb + 2));
                    sum.w += dot(a, W4(wb + 3));
                }
                return sum;
            }
            ENDHLSL
        }

        // Pass 9: GlobalOutBatch -> 24 x (20 * MaxBatch) RGBAHalf (192 -> 1920 + residual _B; _A is 384x1 horizontal GlobalNorm)
        Pass
        {
            Name "GlobalOutBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int b = p.y / 20;
                if (b >= _BatchCount) return 0;
                int band = p.y - b * 20;
                int out4 = band * 24 + x4;
                float4 sum = W4((_Bias >> 2) + out4) + _B.Load(int3(x4, p.y, 0));
                int wBase = (_Weight >> 2) + out4 * 48 * 4;
                int aBase = b * 48;
                [loop]
                for (int k4 = 0; k4 < 48; k4++)
                {
                    float4 a = _A.Load(int3(aBase + k4, 0, 0));
                    int wb = wBase + (k4 << 2);
                    sum.x += dot(a, W4(wb + 0));
                    sum.y += dot(a, W4(wb + 1));
                    sum.z += dot(a, W4(wb + 2));
                    sum.w += dot(a, W4(wb + 3));
                }
                return sum;
            }
            ENDHLSL
        }

        // Pass 10: MaskHiddenBatch -> 24 x (20 * MaxBatch) RGBAHalf (96 -> 96 + SiLU, repacked 4x4 tiles)
        Pass
        {
            Name "MaskHiddenBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int b = p.y / 20;
                if (b >= _BatchCount) return 0;
                int band = p.y - b * 20;
                int wo4 = ((int)M(6, band)) >> 2;
                int bo4 = ((int)M(7, band)) >> 2;
                float4 sum = W4(bo4 + x4);
                int wBase = wo4 + x4 * 24 * 4;
                [loop]
                for (int k4 = 0; k4 < 24; k4++)
                {
                    float4 a = _A.Load(int3(k4, p.y, 0));
                    int wb = wBase + (k4 << 2);
                    sum.x += dot(a, W4(wb + 0));
                    sum.y += dot(a, W4(wb + 1));
                    sum.z += dot(a, W4(wb + 2));
                    sum.w += dot(a, W4(wb + 3));
                }
                return sum * sig4(sum);
            }
            ENDHLSL
        }

        // Pass 11: MaskSpectrumBatch -> 513 x MaxBatch RGBAFloat (static binary search + repacked tiles)
        Pass
        {
            Name "MaskSpectrumBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int f = p.x, b = p.y;
                if (b >= _BatchCount) return 0;
                int lo = 0, hi = 19;
                [unroll]
                for (int step = 0; step < 5; step++)
                {
                    int mid = (lo + hi + 1) >> 1;
                    if (f >= BAND_LEFT[mid]) lo = mid; else hi = mid - 1;
                }
                int band = lo;
                int within = f - BAND_LEFT[band];
                int wo4 = ((int)M(4, band)) >> 2;
                int bo4 = ((int)M(5, band)) >> 2;
                float4 mLR = W4(bo4 + within);
                int wBase = wo4 + within * 24 * 4;
                int row = b * 20 + band;
                [loop]
                for (int k4 = 0; k4 < 24; k4++)
                {
                    float4 a = _A.Load(int3(k4, row, 0));
                    int wb = wBase + (k4 << 2);
                    mLR.x += dot(a, W4(wb + 0));
                    mLR.y += dot(a, W4(wb + 1));
                    mLR.z += dot(a, W4(wb + 2));
                    mLR.w += dot(a, W4(wb + 3));
                }
                float4 carrier = _B.Load(int3(f, b, 0));
                float2 outL = mulc(carrier.xy, mLR.xy);
                float2 outR = mulc(carrier.zw, mLR.zw);
                if (f == 0 || f == 512) { outL.y = 0; outR.y = 0; }
                return float4(outL, outR);
            }
            ENDHLSL
        }

        // Pass 12: IFFT_Stage1 -> 1024 x MaxBatch RGFloat (repack L + iR -> 32x32 2D IFFT stage 1)
        Pass
        {
            Name "IFFT_Stage1"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int b = p.y;
                if (b >= _BatchCount) return 0;
                int n1 = p.x >> 5;
                int k2 = p.x & 31;
                float2 sum = 0;
                [loop]
                for (int k1 = 0; k1 < 32; k1++)
                {
                    int k = (k1 << 5) + k2;
                    int f = k <= 512 ? k : 1024 - k;
                    float4 lr = _A.Load(int3(f, b, 0));
                    float2 z = k <= 512
                        ? float2(lr.x - lr.w, lr.y + lr.z)
                        : float2(lr.x + lr.w, -lr.y + lr.z);
                    float2 rot = TW32[(n1 * k1) & 31];
                    sum += mulc(z, float2(rot.x, -rot.y));
                }
                float twS, twC;
                sincos(2.0 * PI * (float)(n1 * k2) / 1024.0, twS, twC);
                return float4(mulc(sum, float2(twC, twS)), 0, 0);
            }
            ENDHLSL
        }

        // Pass 13: IFFT_Stage2 -> 256 x MaxBatch RGFloat (samples 768..1023 only, / 1024)
        Pass
        {
            Name "IFFT_Stage2"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x = p.x, b = p.y;
                if (b >= _BatchCount) return 0;
                int n1 = x & 31;
                int n2 = 24 + (x >> 5);
                int row = n1 << 5;
                float2 sum = 0;
                [loop]
                for (int k2 = 0; k2 < 32; k2++)
                {
                    float2 rot = TW32[(n2 * k2) & 31];
                    float2 u = _A.Load(int3(row + k2, b, 0)).rg;
                    sum += mulc(u, float2(rot.x, -rot.y));
                }
                return float4(sum / 1024.0, 0, 0);
            }
            ENDHLSL
        }

        // Pass 14: SynthesisBatch -> 128 x (MaxBatch + 1) or 128 x (MaxBatch * 2 + 1) RGFloat
        Pass
        {
            Name "SynthesisBatch"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int s = p.x, y = p.y;
                if (y == _MaxBatch)
                {
                    if (s == 0) return float4((float)_Generation, (float)_HopStart, 0, 0);
                    if (s == 1) return float4((float)_BatchCount, 0, 0, 0);
                    return 0;
                }
                if (y > _MaxBatch)
                {
                    if (_CaptureDry == 0) return 0;
                    int bd = y - (_MaxBatch + 1);
                    if (bd >= _BatchCount) return 0;
                    return float4(_C.Load(int3(bd * 128 + 768 + s, 0, 0)).rg, 0, 0);
                }
                int b = y;
                if (b >= _BatchCount) return 0;
                float2 first = _A.Load(int3(s, b, 0)).rg * W1(_Synthesis + s);
                float2 prevRaw = b == 0 ? _B.Load(int3(s, 0, 0)).rg : _A.Load(int3(128 + s, b - 1, 0)).rg;
                float2 tail = prevRaw * W1(_Synthesis + 128 + s);
                float2 vocal = (first + tail) / W1(_Denominator + s);
                float2 orig = _C.Load(int3(b * 128 + 768 + s, 0, 0)).rg;
                return float4(_OutputMode == 0 ? vocal : orig - vocal, 0, 0);
            }
            ENDHLSL
        }

        // Pass 15: SaveTail -> 128 x 1 RGFloat (persists last hop's raw IFFT samples 896..1023)
        Pass
        {
            Name "SaveTail"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int s = (int)input.pos.x;
                return float4(_A.Load(int3(128 + s, _BatchCount - 1, 0)).rg, 0, 0);
            }
            ENDHLSL
        }

        // Pass 16: GruGateReduce -> (Hidden/4) x RowsPerHop RGBAHalf (reduces Split-K partial sums + GRU gates)
        Pass
        {
            Name "GruGateReduce"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x, row = p.y;
                int hidden4 = _Hidden >> 2;
                int kSplits = _InDim;
                int wihRow = _HopIndex * _RowsPerHop + row;

                float4 xiR = _A.Load(int3(x4, wihRow, 0));
                float4 xiZ = _A.Load(int3(x4 + hidden4, wihRow, 0));
                float4 xiN = _A.Load(int3(x4 + hidden4 * 2, wihRow, 0));

                int bhh4 = _Bhh >> 2;
                float4 hhR = W4(bhh4 + x4);
                float4 hhZ = W4(bhh4 + hidden4 + x4);
                float4 hhN = W4(bhh4 + hidden4 * 2 + x4);

                int strideG = kSplits * _RowsPerHop;
                int yR = row;
                int yZ = strideG + row;
                int yN = strideG * 2 + row;
                [loop]
                for (int ks = 0; ks < kSplits; ks++)
                {
                    int off = ks * _RowsPerHop;
                    hhR += _C.Load(int3(x4, yR + off, 0));
                    hhZ += _C.Load(int3(x4, yZ + off, 0));
                    hhN += _C.Load(int3(x4, yN + off, 0));
                }

                float4 r = sig4(xiR + hhR);
                float4 z = sig4(xiZ + hhZ);
                float4 n = tanh(xiN + r * hhN);
                float4 prior = _B.Load(int3(x4, row, 0));
                return (1.0 - z) * n + z * prior;
            }
            ENDHLSL
        }

        // Pass 17: GlobalInReduce -> 48 x MaxBatch RGBAHalf (reduces 20 band partials from _C + bias)
        Pass
        {
            Name "GlobalInReduce"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x, b = p.y;
                if (b >= _BatchCount) return 0;
                float4 sum = W4((_Bias >> 2) + x4);
                int baseRow = b * 20;
                [unroll]
                for (int band = 0; band < 20; band++)
                {
                    sum += _C.Load(int3(x4, baseRow + band, 0));
                }
                return sum;
            }
            ENDHLSL
        }

        // Pass 18: BandEncReduce -> 24 x (20 * MaxBatch) RGBAHalf (reduces 4 bin chunks from _C + bias + SiLU + identity)
        Pass
        {
            Name "BandEncReduce"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x4 = p.x;
                int b = p.y / 20;
                if (b >= _BatchCount) return 0;
                int band = p.y - b * 20;
                int bo4 = ((int)M(3, band)) >> 2;
                int baseRow = b * 80 + band;
                float4 sum = W4(bo4 + x4)
                           + _C.Load(int3(x4, baseRow + 0, 0))
                           + _C.Load(int3(x4, baseRow + 20, 0))
                           + _C.Load(int3(x4, baseRow + 40, 0))
                           + _C.Load(int3(x4, baseRow + 60, 0));
                return sum * sig4(sum) + W4(((_Identity + band * 96) >> 2) + x4);
            }
            ENDHLSL
        }
    }
}
