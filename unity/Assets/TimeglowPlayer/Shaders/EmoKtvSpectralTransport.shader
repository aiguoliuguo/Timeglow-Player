Shader "Hidden/EmoKTV/SpectralTransport"
{
    Properties
    {
        _A("Input A", 2D) = "black" {}
        _B("Input B", 2D) = "black" {}
        _C("Input C", 2D) = "black" {}
        _K("Resampler", 2D) = "black" {}
        _InputRate("Input rate", Int) = 44100
        _OutputOffset("Output offset", Int) = 0
        _InputGain("Input gain", Float) = 1
        _InputChannelStride("Input channel stride", Int) = 4096
        _Generation("Generation", Int) = 0
        _Sequence("Output sequence", Int) = 0
        _CaptureDry("Capture dry", Int) = 0
    }

    HLSLINCLUDE
    #pragma target 4.5
    #include "UnityCG.cginc"

    Texture2D<float4> _A, _B, _C, _K;
    int _InputRate, _OutputOffset, _InputChannelStride, _Generation, _Sequence, _CaptureDry;
    float _InputGain;

    static const float PI = 3.14159265358979323846;

    static const float2 TW64[64] =
    {
        float2( 1.00000000,  0.00000000), float2( 0.99518473, -0.09801714),
        float2( 0.98078528, -0.19509032), float2( 0.95694034, -0.29028468),
        float2( 0.92387953, -0.38268343), float2( 0.88192126, -0.47139674),
        float2( 0.83146961, -0.55557023), float2( 0.77301045, -0.63439328),
        float2( 0.70710678, -0.70710678), float2( 0.63439328, -0.77301045),
        float2( 0.55557023, -0.83146961), float2( 0.47139674, -0.88192126),
        float2( 0.38268343, -0.92387953), float2( 0.29028468, -0.95694034),
        float2( 0.19509032, -0.98078528), float2( 0.09801714, -0.99518473),
        float2( 0.00000000, -1.00000000), float2(-0.09801714, -0.99518473),
        float2(-0.19509032, -0.98078528), float2(-0.29028468, -0.95694034),
        float2(-0.38268343, -0.92387953), float2(-0.47139674, -0.88192126),
        float2(-0.55557023, -0.83146961), float2(-0.63439328, -0.77301045),
        float2(-0.70710678, -0.70710678), float2(-0.77301045, -0.63439328),
        float2(-0.83146961, -0.55557023), float2(-0.88192126, -0.47139674),
        float2(-0.92387953, -0.38268343), float2(-0.95694034, -0.29028468),
        float2(-0.98078528, -0.19509032), float2(-0.99518473, -0.09801714),
        float2(-1.00000000,  0.00000000), float2(-0.99518473,  0.09801714),
        float2(-0.98078528,  0.19509032), float2(-0.95694034,  0.29028468),
        float2(-0.92387953,  0.38268343), float2(-0.88192126,  0.47139674),
        float2(-0.83146961,  0.55557023), float2(-0.77301045,  0.63439328),
        float2(-0.70710678,  0.70710678), float2(-0.63439328,  0.77301045),
        float2(-0.55557023,  0.83146961), float2(-0.47139674,  0.88192126),
        float2(-0.38268343,  0.92387953), float2(-0.29028468,  0.95694034),
        float2(-0.19509032,  0.98078528), float2(-0.09801714,  0.99518473),
        float2( 0.00000000,  1.00000000), float2( 0.09801714,  0.99518473),
        float2( 0.19509032,  0.98078528), float2( 0.29028468,  0.95694034),
        float2( 0.38268343,  0.92387953), float2( 0.47139674,  0.88192126),
        float2( 0.55557023,  0.83146961), float2( 0.63439328,  0.77301045),
        float2( 0.70710678,  0.70710678), float2( 0.77301045,  0.63439328),
        float2( 0.83146961,  0.55557023), float2( 0.88192126,  0.47139674),
        float2( 0.92387953,  0.38268343), float2( 0.95694034,  0.29028468),
        float2( 0.98078528,  0.19509032), float2( 0.99518473,  0.09801714)
    };

    inline float2 mulc(float2 a, float2 b)
    {
        return float2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
    }

    inline float hann2048(int k)
    {
        return 0.5 - 0.5 * cos(2.0 * PI * (float)k / 2048.0);
    }

    inline float ReadPcm(int sample, int channel)
    {
        int q = sample >> 2;
        float4 v = _A.Load(int3(q, channel, 0));
        int r = sample & 3;
        float s = r < 2 ? (r == 0 ? v.x : v.y) : (r == 2 ? v.z : v.w);
        return s * _InputGain;
    }
    ENDHLSL

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        // Pass 0: Resample -> 3584 x 1 RGFloat (4 frames x 512 hop + 1536 tail = 3584 stereo samples)
        Pass
        {
            Name "SpectralResample"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int x = (int)input.pos.x;
                if (x >= 3584) return 0;
                int sample = _OutputOffset + x;
                if (sample < 0) return 0;
                if (_InputRate == 44100)
                {
                    int idx = 15 + x;
                    return float4(ReadPcm(idx, 0), ReadPcm(idx, 1), 0, 0);
                }
                int phaseStart = ((_OutputOffset % 147) + 147) % 147;
                int center = 15 + (phaseStart + x) * 160 / 147 - phaseStart * 160 / 147;
                int phase = ((phaseStart + x) * 160) % 147;
                int startIdx = center - 15;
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

        // Pass 1: FFT2048_Stage1 -> 2048 x 4 RGFloat (32x64 Cooley-Tukey stage 1, L + iR packed)
        Pass
        {
            Name "SpectralFftStage1"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int k1 = p.x >> 5;   // 0..63
                int n2 = p.x & 31;   // 0..31
                int frame = p.y;     // 0..3
                int baseSample = frame * 512;
                float2 sum = 0;
                [loop]
                for (int n1 = 0; n1 < 64; n1++)
                {
                    int n = (n1 << 5) + n2;
                    float2 z = _A.Load(int3(baseSample + n, 0, 0)).rg * hann2048(n);
                    float2 rot = TW64[(k1 * n1) & 63];
                    sum += mulc(z, rot);
                }
                float twS, twC;
                sincos(-2.0 * PI * (float)(k1 * n2) / 2048.0, twS, twC);
                return float4(mulc(sum, float2(twC, twS)), 0, 0);
            }
            ENDHLSL
        }

        // Pass 2: FFT2048_Stage2 -> 1025 x 4 ARGBFloat (stage 2 + unpack L.xy, R.xy)
        Pass
        {
            Name "SpectralFftStage2"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int f = p.x, frame = p.y;
                int k1 = f & 63, k2 = f >> 6;
                int fBar = (2048 - f) & 2047;
                int k1b = fBar & 63, k2b = fBar >> 6;
                int rowA = k1 << 5;
                int rowB = k1b << 5;
                float2 zPos = 0, zNeg = 0;
                [loop]
                for (int n2 = 0; n2 < 32; n2++)
                {
                    float2 rA = TW64[((k2 * n2) & 31) << 1];
                    float2 rB = TW64[((k2b * n2) & 31) << 1];
                    float2 tA = _A.Load(int3(rowA + n2, frame, 0)).rg;
                    float2 tB = _A.Load(int3(rowB + n2, frame, 0)).rg;
                    zPos += mulc(tA, rA);
                    zNeg += mulc(tB, rB);
                }
                float2 specL = float2(0.5 * (zPos.x + zNeg.x), 0.5 * (zPos.y - zNeg.y));
                float2 specR = float2(0.5 * (zPos.y + zNeg.y), -0.5 * (zPos.x - zNeg.x));
                return float4(specL, specR);
            }
            ENDHLSL
        }

        // Pass 3: ComputeCenterMask -> 1025 x 4 RFloat (complex phase-aware Mid/Side vocal suppression mask)
        Pass
        {
            Name "SpectralComputeMask"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int f = p.x, frame = p.y;
                float hz = (float)f * (44100.0 / 2048.0);
                // Smooth vocal band transition: preserve sub-bass (<120 Hz) and high air (>10500 Hz)
                float lowWeight = smoothstep(115.0, 175.0, hz);
                float highWeight = 1.0 - smoothstep(8800.0, 10800.0, hz);
                float bandWeight = lowWeight * highWeight;
                if (bandWeight <= 1e-5) return float4(1.0, 0, 0, 0);

                float4 lr = _A.Load(int3(f, frame, 0));
                float2 mid = 0.5 * (lr.xy + lr.zw);
                float2 side = 0.5 * (lr.xy - lr.zw);
                float eMid = dot(mid, mid);
                float eSide = dot(side, side);
                // Side-to-Mid power ratio:
                //   L == R (center vocal)        -> ratio = 0     -> suppress Mid
                //   L != 0, R == 0 (panned)      -> ratio = 1     -> preserve ~1.0
                //   L == -R (anti-phase stereo)  -> ratio -> inf  -> preserve 1.0
                float ratio = eSide / max(eMid, 1e-24);
                float softGain = 1.0 - exp(-ratio * ratio / 0.04);
                float gain = lerp(1.0, softGain, bandWeight);
                return float4(gain, 0, 0, 0);
            }
            ENDHLSL
        }

        // Pass 4: ApplySmoothMask -> 1025 x 4 ARGBFloat (3x3 TF smoothing + coherent Mid subtraction preserving Side)
        Pass
        {
            Name "SpectralApplyMask"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int f = p.x, frame = p.y;
                int fPrev = max(0, f - 1);
                int fNext = min(1024, f + 1);

                // Smooth 3-bin frequency x 2-frame causal temporal filter to suppress musical noise
                // _C is previous block's 1025x4 Mask RT (frame 3 holds the prior boundary mask)
                float cur = 0.25 * _B.Load(int3(fPrev, frame, 0)).r
                          + 0.50 * _B.Load(int3(f, frame, 0)).r
                          + 0.25 * _B.Load(int3(fNext, frame, 0)).r;
                float prev = frame == 0
                    ? (0.25 * _C.Load(int3(fPrev, 3, 0)).r + 0.50 * _C.Load(int3(f, 3, 0)).r + 0.25 * _C.Load(int3(fNext, 3, 0)).r)
                    : (0.25 * _B.Load(int3(fPrev, frame - 1, 0)).r + 0.50 * _B.Load(int3(f, frame - 1, 0)).r + 0.25 * _B.Load(int3(fNext, frame - 1, 0)).r);
                float gain = 0.70 * cur + 0.30 * prev;

                float4 lr = _A.Load(int3(f, frame, 0));
                float2 mid = 0.5 * (lr.xy + lr.zw);
                float2 side = 0.5 * (lr.xy - lr.zw);
                float2 outL = side + mid * gain;
                float2 outR = -side + mid * gain;
                if (f == 0 || f == 1024) { outL.y = 0; outR.y = 0; }
                return float4(outL, outR);
            }
            ENDHLSL
        }

        // Pass 5: IFFT2048_Stage1 -> 2048 x 4 RGFloat (repack L + iR -> 32x64 2D IFFT stage 1)
        Pass
        {
            Name "SpectralIfftStage1"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int n1 = p.x >> 5;   // 0..63
                int k2 = p.x & 31;   // 0..31
                int frame = p.y;     // 0..3
                float2 sum = 0;
                [loop]
                for (int k1 = 0; k1 < 64; k1++)
                {
                    int k = (k1 << 5) + k2;
                    int f = k <= 1024 ? k : 2048 - k;
                    float4 lr = _A.Load(int3(f, frame, 0));
                    float2 z = k <= 1024
                        ? float2(lr.x - lr.w, lr.y + lr.z)
                        : float2(lr.x + lr.w, -lr.y + lr.z);
                    float2 rot = TW64[(n1 * k1) & 63];
                    sum += mulc(z, float2(rot.x, -rot.y));
                }
                float twS, twC;
                sincos(2.0 * PI * (float)(n1 * k2) / 2048.0, twS, twC);
                return float4(mulc(sum, float2(twC, twS)), 0, 0);
            }
            ENDHLSL
        }

        // Pass 6: IFFT2048_Stage2 -> 2048 x 4 RGFloat (stage 2 / 2048 * hann2048)
        Pass
        {
            Name "SpectralIfftStage2"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int n = p.x, frame = p.y;
                int n1 = n & 63, n2 = n >> 6;
                int row = n1 << 5;
                float2 sum = 0;
                [loop]
                for (int k2 = 0; k2 < 32; k2++)
                {
                    float2 rot = TW64[((n2 * k2) & 31) << 1];
                    float2 u = _A.Load(int3(row + k2, frame, 0)).rg;
                    sum += mulc(u, float2(rot.x, -rot.y));
                }
                return float4((sum / 2048.0) * hann2048(n), 0, 0);
            }
            ENDHLSL
        }

        // Pass 7: OverlapAddOut -> 2048 x 3 RGFloat
        //   _A: current block IfftOut (2048x4), _B: previous block IfftOut (2048x4), _C: Canonical
        //   row 0: wet output [0..2047] (exact COLA sum / 1.5)
        //   row 1: metadata (x=0 -> Generation, Sequence)
        //   row 2: optional dry [0..2047] when _CaptureDry != 0
        Pass
        {
            Name "SpectralOverlapAddOut"
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag(v2f_img input) : SV_Target
            {
                int2 p = (int2)input.pos.xy;
                int x = p.x, y = p.y;
                if (y == 1)
                {
                    if (x == 0) return float4((float)_Generation, (float)_Sequence, 0, 0);
                    return 0;
                }
                if (y == 2)
                {
                    if (_CaptureDry == 0) return 0;
                    return float4(_C.Load(int3(x, 0, 0)).rg, 0, 0);
                }
                // Row 0: accumulate previous block tail directly from _B + current block frames t = 0..3
                float2 sum = 0;
                if (x < 1536)
                {
                    int prevPos = 2048 + x;
                    [unroll]
                    for (int tp = 1; tp < 4; tp++)
                    {
                        int localPrev = prevPos - tp * 512;
                        if (localPrev < 2048)
                            sum += _B.Load(int3(localPrev, tp, 0)).rg;
                    }
                }
                [unroll]
                for (int t = 0; t < 4; t++)
                {
                    int localIdx = x - t * 512;
                    if (localIdx >= 0 && localIdx < 2048)
                        sum += _A.Load(int3(localIdx, t, 0)).rg;
                }
                // 4-overlap 2048-pt Hann^2 COLA sum is identically 1.5
                return float4(sum / 1.5, 0, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
