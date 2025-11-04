Shader "CT/VolumeProjector3D_Local_Opaque"
{
    Properties
    {
        // --- These control the "colors" ---
        _BaseColor("Base Color", Color) = (1,1,1,1)
        _VolumeTex("Volume Tex (R8/RHalf)", 3D) = "" {}
        _Intensity("Intensity", Range(0,4)) = 1
        _Gamma("Gamma", Range(0.1, 3.0)) = 1
        _ClampMin("Clamp Min", Range(0,1)) = 0       // <-- Adjust this
        _ClampMax("Clamp Max", Range(0,1)) = 1       // <-- Adjust this
        // --- End color controls ---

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

            // Set via MaterialPropertyBlock
            float4x4 _ObjectToVolume;

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings  {
                float4 positionHCS : SV_POSITION;
                float3 posOS       : TEXCOORD0; // Pass LOCAL position
                float3 nOS         : TEXCOORD1; // Pass LOCAL normal
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = vpi.positionCS;

                // --- THIS IS THE KEY ---
                // We pass the raw, untransformed local position and normal
                OUT.posOS = IN.positionOS.xyz;
                OUT.nOS   = IN.normalOS;
                // --- END KEY ---
                
                return OUT;
            }

            // Samples texture using LOCAL object-space position
            float SampleLocal(float3 posOS)
            {
                // Transform LOCAL pos -> [0,1] UVW pos
                float3 uvw = mul(_ObjectToVolume, float4(posOS,1)).xyz;
                uvw = saturate(uvw);
                return SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;
            }

            // Triplanar sample using LOCAL object-space position and normal
            float TriplanarLocal(float3 posOS, float3 nOS)
            {
                float3 n = normalize(nOS);
                float3 w = pow(abs(n), 4.0);
                w /= max(w.x + w.y + w.z, 1e-5);
                
                float3 uvw = mul(_ObjectToVolume, float4(posOS,1)).xyz;
                
                float vX = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.zyx).r;
                float vY = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.xzy).r;
                float vZ = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw.xyz).r;
                
                return saturate(vX*w.x + vY*w.y + vZ*w.z);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // --- THIS IS THE KEY ---
                // Use the functions that take LOCAL space inputs
                float v = (_UseTriplanar > 0.5) ? TriplanarLocal(IN.posOS, IN.nOS)
                                                : SampleLocal(IN.posOS);
                // --- END KEY ---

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