Shader "CT/VolumeProjector3D_World_Opaque"
{
    Properties
    {
        // --- Same properties as your C# script expects ---
        _BaseColor("Base Color", Color) = (1,1,1,1)
        _VolumeTex("Volume Tex (R8/RHalf)", 3D) = "" {}
        _Intensity("Intensity", Range(0,4)) = 1
        _Gamma("Gamma", Range(0.1, 3.0)) = 1
        _ClampMin("Clamp Min", Range(0,1)) = 0
        _ClampMax("Clamp Max", Range(0,1)) = 1
        _UseTriplanar("Triplanar Blend", Float) = 0
        _AlphaClip("Enable Alpha Clip (0/1)", Float) = 0
        _Cutoff("Clip Threshold", Range(0,1)) = 0.001
        // NOTE: _ObjectToVolume is a uniform (set from code via MPB), not a Property
    }

    SubShader
    {
        // Opaque surface
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100
        ZWrite On
        Cull Back

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex   vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE3D(_VolumeTex);
            SAMPLER(sampler_VolumeTex);

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float  _Intensity, _Gamma, _ClampMin, _ClampMax;
            float  _UseTriplanar;
            float  _AlphaClip;
            float  _Cutoff;
            CBUFFER_END

            // This is the matrix from your C# script (ct_bounds -> [0,1])
            // It expects WORLD space coordinates.
            float4x4 _ObjectToVolume;

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings  {
                float4 positionHCS  : SV_POSITION;
                float3 worldPos     : TEXCOORD0; // Pass WORLD position
                float3 worldNormal  : TEXCOORD1; // Pass WORLD normal
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // --- THIS IS THE FIX ---
                // GetVertexPositionInputs calculates both Clip (CS) and World (WS) positions
                VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs   vni = GetVertexNormalInputs(IN.normalOS);
                
                OUT.positionHCS = vpi.positionCS;
                OUT.worldPos    = vpi.positionWS;    // <-- Use World Space Position
                OUT.worldNormal = vni.normalWS;  // <-- Use World Space Normal
                // --- END FIX ---
                
                return OUT;
            }

            // Samples texture using WORLD space position
            float SampleWorld(float3 posWS)
            {
                // Transform WORLD pos -> [0,1] UVW pos
                float3 uvw = mul(_ObjectToVolume, float4(posWS, 1)).xyz;
                uvw = saturate(uvw); // Clamp to [0,1]
                return SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;
            }

            // Triplanar sample using WORLD space position and normal
            float TriplanarWorld(float3 posWS, float3 nWS)
            {
                float3 n = normalize(nWS);
                float3 w = pow(abs(n), 4.0); // Blend weights
                w /= max(w.x + w.y + w.z, 1e-5);
                
                // Transform WORLD pos -> [0,1] UVW pos
                float3 uvw = mul(_ObjectToVolume, float4(posWS, 1)).xyz;
                
                // Sample from X, Y, Z axes
                // (Using the same swizzles as your original shader)
                float vX = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.zyx).r;
                float vY = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.xzy).r;
                float vZ = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.xyz).r;
                
                // Blend
                return saturate(vX*w.x + vY*w.y + vZ*w.z);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // --- THIS IS THE FIX ---
                // Use the functions that take WORLD space inputs
                float v = (_UseTriplanar > 0.5) ? TriplanarWorld(IN.worldPos, IN.worldNormal)
                                                : SampleWorld(IN.worldPos);
                // --- END FIX ---

                // Window/contrast -> [0..1]
                v = saturate((v - _ClampMin) / max(_ClampMax - _ClampMin, 1e-5));
                v = pow(v * _Intensity, _Gamma);

                // Optional hard cut
                if (_AlphaClip > 0.5 && v < _Cutoff) discard;

                // Fully opaque (no blending)
                float3 rgb = lerp(_BaseColor.rgb, v.xxx, 1.0);
                return half4(rgb, 1.0);
            }
            ENDHLSL
        }
    }
}