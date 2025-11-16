Shader "CT/VolumeProjector3D_Local_Opaque"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (1,1,1,1)
        _VolumeTex("Volume Tex (R8/RHalf)", 3D) = "" {}
        _Intensity("Intensity", Range(0,4)) = 1
        _Gamma("Gamma", Range(0.1, 3.0)) = 1
        _ClampMin("Clamp Min", Range(0,1)) = 0
        _ClampMax("Clamp Max", Range(0,1)) = 1
        
        _AlphaClip("Enable Alpha Clip (0/1)", Float) = 0
        _Cutoff("Clip Threshold", Range(0,1)) = 0.001
    }

    SubShader
    {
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
            float  _AlphaClip;
            float  _Cutoff;
            CBUFFER_END

            float4x4 _ObjectToVolume; // This is (World-to-Volume * Object-to-World) from C#

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings  {
                float4 positionHCS : SV_POSITION;
                float3 posOS       : TEXCOORD0; // Object space position
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                
                VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = vpi.positionCS;
                
                OUT.posOS = IN.positionOS.xyz; // Pass object space position
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Transform object space position to [0,1] UVW texture space
                float3 uvw = mul(_ObjectToVolume, float4(IN.posOS, 1.0)).xyz;
                uvw = saturate(uvw); // Clamp to ensure within 0-1 range

                float v = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;

                // Window/contrast -> [0..1]
                v = saturate((v - _ClampMin) / max(_ClampMax - _ClampMin, 1e-5));
                v = pow(v * _Intensity, _Gamma);

                // Optional hard cut
                if (_AlphaClip > 0.5 && v < _Cutoff) discard;

                float3 rgb = lerp(_BaseColor.rgb, v.xxx, 1.0);
                return half4(rgb, 1.0);
            }
            ENDHLSL
        }
    }
}