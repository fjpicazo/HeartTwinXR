// =============================================
// Volumetric 3D Texture Projector (Raymarch) — URP
// Place a unit cube (scale = 1) with this material; scale/rotate/position
// the GameObject to place the volume in world. The shader analytically
// intersects the camera ray with the cube's AABB (object space -0.5..+0.5)
// and raymarches the 3D texture with simple emission+absorption.
// Works in URP, desktop and Quest (target 3.5). No temporary buffers.
// =============================================

// ---------------------------------------------
// FILE 1: Shaders/CT_RaymarchedVolume.shader
// ---------------------------------------------
Shader "CT/RaymarchedVolume"
{
    Properties
    {
        _VolumeTex("Volume Tex (R8/RHalf)", 3D) = "" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        _Opacity("Global Opacity", Range(0,1)) = 1
        _Density("Density (absorption)", Range(0,10)) = 1
        _Brightness("Brightness (emission)", Range(0,4)) = 1
        _StepSize("Step Size (local units)", Range(0.0005, 0.05)) = 0.01
        _MaxSteps("Max Steps", Range(16, 1024)) = 256
        _ClampMin("Clamp Min", Range(0,1)) = 0
        _ClampMax("Clamp Max", Range(0,1)) = 1
        _Gamma("Gamma", Range(0.1,3)) = 1
        _UseTriplanar("Triplanar (0/1)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE3D(_VolumeTex);
            SAMPLER(sampler_VolumeTex);

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float  _Opacity;
            float  _Density;
            float  _Brightness;
            float  _StepSize;
            float  _MaxSteps;
            float  _ClampMin;
            float  _ClampMax;
            float  _Gamma;
            float  _UseTriplanar;
            CBUFFER_END

            struct Attributes {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings {
                float4 positionHCS : SV_POSITION;
                float3 posWS       : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = vpi.positionCS;
                OUT.posWS = vpi.positionWS;
                return OUT;
            }

            float sampleTex3D(float3 uvw)
            {
                return SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;
            }

            float triplanar(float3 p, float3 n)
            {
                float3 w = pow(abs(n), 4.0);
                w /= max(w.x + w.y + w.z, 1e-5);
                float vX = sampleTex3D(p.zyx);
                float vY = sampleTex3D(p.xzy);
                float vZ = sampleTex3D(p.xyz);
                return vX*w.x + vY*w.y + vZ*w.z;
            }

            // Ray-box intersection with object-space AABB [-0.5, 0.5]
            bool RayBox(float3 ro, float3 rd, out float tEnter, out float tExit)
            {
                float3 inv = 1.0 / max(abs(rd), 1e-6);
                float3 t0 = (-0.5 - ro) * sign(rd) * inv;
                float3 t1 = ( 0.5 - ro) * sign(rd) * inv;
                float3 tmin3 = min(t0, t1);
                float3 tmax3 = max(t0, t1);
                tEnter = max(tmin3.x, max(tmin3.y, tmin3.z));
                tExit  = min(tmax3.x, min(tmax3.y, tmax3.z));
                return tExit > max(tEnter, 0.0);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Build ray in OBJECT space
                float3 camWS = GetCameraPositionWS();
                float3 roWS  = camWS;
                float3 rdWS  = normalize(IN.posWS - camWS);

                float4x4 W2O = UNITY_MATRIX_I_M;
                float3 ro = mul(W2O, float4(roWS,1)).xyz;
                float3 rd = normalize(mul((float3x3)W2O, rdWS));

                float t0, t1;
                if (!RayBox(ro, rd, t0, t1))
                    return half4(0,0,0,0);

                // March from entry to exit
                float t = max(t0, 0.0);
                float dt = _StepSize;             // in object units (cube is size 1)
                int maxSteps = (int)_MaxSteps;

                float3 accumRGB = 0;
                float accumA = 0;

                [loop]
                for (int i = 0; i < 1024; i++)
                {
                    if (i >= maxSteps) break;
                    if (t > t1 || accumA >= 0.995) break;

                    float3 posOS = ro + rd * t;        // [-0.5,0.5]
                    float3 uvw   = saturate(posOS + 0.5);

                    // Sample
                    float v = (_UseTriplanar > 0.5) ? triplanar(uvw, rd) : sampleTex3D(uvw);
                    // Window/contrast
                    v = saturate((v - _ClampMin) / max(_ClampMax - _ClampMin, 1e-5));
                    v = pow(v, _Gamma);

                    // Simple emission-absorption
                    float a = saturate(v * _Density * dt * 4.0);
                    float3 c = v * _Brightness * _BaseColor.rgb;

                    // Front-to-back compositing
                    c *= a;
                    accumRGB += (1.0 - accumA) * c;
                    accumA   += (1.0 - accumA) * a;

                    t += dt;
                }

                accumA *= _Opacity;
                return half4(accumRGB, accumA);
            }
            ENDHLSL
        }
    }
}

