Shader "Hidden/EmoKTV/PitchGpu"
{
    Properties
    {
        _Input("Planar PCM and overlap", 2D) = "black" {}
        _Previous("Previous grain", 2D) = "black" {}
        _Coefficients("Resample coefficients", 2D) = "black" {}
        _Match("Sample offset", 2D) = "black" {}
        _Operation("Operation", Int) = 0
        _UsePrevious("Use GPU overlap", Int) = 0
        _HasOverlap("Has overlap", Int) = 0
        _Tone("Semitones", Int) = 0
        _Hop("Hop index", Int) = 0
        _Epoch("Playback generation", Int) = 0
        _Ratio("Pitch ratio", Float) = 1
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            Texture2D<float> _Input, _Previous, _Coefficients, _Match;
            int _Operation, _UsePrevious, _HasOverlap, _Tone, _Hop, _Epoch;
            float _Ratio;
            static const int HopFrames = 1536;
            static const int OverlapFrames = 384;
            static const int Center = 324;

            int3 PackedAddress(int sample)
            {
                return int3(sample & 1023, sample >> 10, 0);
            }

            float InputAt(int sample, int channel)
            {
                return _Input.Load(PackedAddress(sample + channel * 5120));
            }

            float PreviousAt(int offset)
            {
                if (_UsePrevious != 0)
                    return _Previous.Load(PackedAddress(HopFrames * 2 + offset));
                return _Input.Load(PackedAddress(10240 + offset));
            }

            float Correlation(int start)
            {
                float dotSum = 0, norm = 1e-16;
                [loop] for (int i = 0; i < OverlapFrames; i += 32)
                {
                    int at = start + (int)round(i * _Ratio);
                    float left = InputAt(at, 0);
                    float right = InputAt(at, 1);
                    dotSum += left * PreviousAt(i * 2) + right * PreviousAt(i * 2 + 1);
                    norm += left * left + right * right;
                }
                return dotSum / sqrt(norm);
            }

            int FindOverlap()
            {
                if (_HasOverlap == 0) return Center;
                int best = Center;
                float bestScore = Correlation(Center);
                [loop] for (int d = -320; d <= 320; d += 64)
                {
                    float score = Correlation(Center + d) * (1 - abs(d) * .0004);
                    if (score > bestScore) { best = Center + d; bestScore = score; }
                }
                int coarse = best;
                [loop] for (int d = -48; d <= 48; d += 8)
                {
                    int candidate = coarse + d, offset = abs(candidate - Center);
                    if (offset > 320) continue;
                    float score = Correlation(candidate) * (1 - offset * .0004);
                    if (score > bestScore) { best = candidate; bestScore = score; }
                }
                return best;
            }

            float frag(v2f_img input) : SV_Target
            {
                if (_Operation == 0) return (float)FindOverlap();

                int2 pixel = int2(input.pos.xy);
                int index = pixel.y * 1024 + pixel.x;
                int grainSamples = (HopFrames + OverlapFrames) * 2;
                if (index == grainSamples) return (float)_Hop;
                if (index == grainSamples + 1) return (float)_Epoch;
                if (index == grainSamples + 2) return (float)_Tone;
                if (index >= grainSamples) return 0;

                int sample = index / 2, channel = index & 1;
                float position = sample * _Ratio;
                int whole = (int)position;
                int phase = min(31, (int)((position - whole) * 32)) * 4;
                int at = (int)_Match.Load(int3(0, 0, 0)) + whole - 1;
                float value = 0;
                [unroll] for (int tap = 0; tap < 4; tap++)
                    value += InputAt(at + tap, channel) * _Coefficients.Load(int3(phase + tap, _Tone + 12, 0));
                if (_HasOverlap != 0 && sample < OverlapFrames)
                    value = lerp(PreviousAt(index), value, sample / (float)OverlapFrames);
                return value;
            }
            ENDHLSL
        }
    }
}
