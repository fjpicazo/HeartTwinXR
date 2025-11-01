// =============================================
// Local-Space CT Volume Projection — Complete Bundle
// (Pull 3D CT pixels in OBJECT space; per-mesh optional overrides)
// =============================================

// -------------------------------------------------
// FILE 1: Shaders/CT_VolumeProjector3D_Local.shader
// -------------------------------------------------
Shader "CT/VolumeProjector3D_Local"
{
    Properties
    {
        _BaseColor("Base Color", Color) = (1,1,1,1)
        _VolumeTex("Volume Tex (R8/RHalf)", 3D) = "" {}
        _Intensity("Intensity", Range(0,4)) = 1
        _Gamma("Gamma", Range(0.1, 3.0)) = 1
        _Opacity("Opacity (overlay)", Range(0,1)) = 1
        _ClampMin("Clamp Min", Range(0,1)) = 0
        _ClampMax("Clamp Max", Range(0,1)) = 1
        _UseTriplanar("Triplanar Blend", Float) = 0
        // NOTE: _ObjectToVolume is NOT a Property; it's a uniform set from code.
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
        LOD 100
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex   vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE3D(_VolumeTex);
            SAMPLER(sampler_VolumeTex);

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float  _Intensity, _Gamma, _Opacity, _ClampMin, _ClampMax;
            float  _UseTriplanar;
            CBUFFER_END

            // Matrix is a plain uniform (set via MPB)
            float4x4 _ObjectToVolume;

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings  {
                float4 positionHCS : SV_POSITION;
                float3 posOS       : TEXCOORD0;
                float3 nOS         : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = vpi.positionCS;
                OUT.posOS = IN.positionOS.xyz;      // object-space position
                OUT.nOS   = IN.normalOS;
                return OUT;
            }

            float SampleLocal(float3 posOS)
            {
                float3 uvw = mul(_ObjectToVolume, float4(posOS,1)).xyz; // [0,1]^3
                uvw = saturate(uvw);
                return SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;
            }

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
                float v = (_UseTriplanar > 0.5) ? TriplanarLocal(IN.posOS, IN.nOS)
                                                : SampleLocal(IN.posOS);
                v = saturate((v - _ClampMin) / max(_ClampMax - _ClampMin, 1e-5));
                v = pow(v * _Intensity, _Gamma);
                float3 overlay = lerp(_BaseColor.rgb, v.xxx, _Opacity);
                return half4(overlay, 1.0);
            }
            ENDHLSL
        }
    }
}


