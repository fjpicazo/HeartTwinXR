Shader "CT/VolumeSurfaceURP"
{
    Properties
    {
        _WindowLevel("Window (x) / Level (y)", Vector) = (2000, 200, 0, 0)
        _Opacity("Opacity", Range(0,1)) = 1
        _Tint("Tint", Color) = (1,1,1,1)
        _UseLUT("Use LUT (0/1)", Float) = 0
        _LockToObject("Lock Volume To Object (0 World / 1 Object)", Float) = 1
        [NoScaleOffset]_VolumeTex("Volume Tex3D (R)", 3D) = "" {}
        [NoScaleOffset]_LUT("Transfer 1D (optional)", 2D) = "white" {} // height=1
    }
    SubShader
    {
        Tags{ "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags{ "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // Textures
            TEXTURE3D(_VolumeTex); SAMPLER(sampler_VolumeTex);
            TEXTURE2D(_LUT);       SAMPLER(sampler_LUT);

            // Params
            float4 _Tint;
            float  _Opacity;
            float4 _WindowLevel;        // xy = (Window, Level)
            float  _UseLUT;
            float  _LockToObject;

            // Transforms
            float4x4 _WorldToVolume;    // world-locked mapping
            float4x4 _ObjectToVolume;   // object-locked mapping (captured at slice time)
            float4   _ClipPlane;        // (n.xyz, d) world space

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 worldPos   : TEXCOORD0;
                float3 worldNrm   : TEXCOORD1;
                float3 posOS      : TEXCOORD2; // object-space position
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 worldPos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(worldPos);
                o.worldPos = worldPos;
                o.worldNrm = TransformObjectToWorldNormal(v.normalOS);
                o.posOS = v.positionOS.xyz;
                return o;
            }

            float wl_map(float v01, float2 WL)
            {
                float low  = WL.y - WL.x * 0.5;
                float high = WL.y + WL.x * 0.5;
                return saturate( (v01 - low) / (high - low) );
            }

            float3 apply_lighting(float3 n, float3 baseColor)
            {
                Light L = GetMainLight();
                float ndotl = saturate(dot(normalize(n), normalize(L.direction)));
                return baseColor * (0.25 + 0.75 * ndotl);
            }

            half4 frag (Varyings i) : SV_Target
            {
                // Clip plane (world)
                float planeSide = dot(_ClipPlane.xyz, i.worldPos) + _ClipPlane.w;
                if (planeSide > 0) discard;

                // Choose mapping
                float3 uvw = (_LockToObject >= 0.5)
                    ? mul(_ObjectToVolume, float4(i.posOS, 1.0)).xyz
                    : mul(_WorldToVolume,  float4(i.worldPos, 1.0)).xyz;

                // Bounds
                if (any(uvw < 0.0) || any(uvw > 1.0)) discard;

                // Sample volume
                float v = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;

                // Window/Level
                float g = wl_map(v, _WindowLevel.xy);

                // Color
                float3 col = (_UseLUT >= 0.5)
                    ? SAMPLE_TEXTURE2D(_LUT, sampler_LUT, float2(g, 0.5)).rgb
                    : float3(g, g, g);

                // Lighting (mesh normal)
                col = apply_lighting(i.worldNrm, col) * _Tint.rgb;

                return half4(col, _Opacity);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
