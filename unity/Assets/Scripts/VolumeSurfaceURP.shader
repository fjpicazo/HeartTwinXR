Shader "CT/VolumeSurfaceURP"
{
    Properties
    {
        // Vector needs 4 components; we'll use (Window, Level, unused, unused)
        _WindowLevel("Window (x) / Level (y)", Vector) = (2000, 200, 0, 0)
        _Opacity("Opacity", Range(0,1)) = 1
        _Tint("Tint", Color) = (1,1,1,1)
        _UseLUT("Use LUT (0/1)", Float) = 0
        [NoScaleOffset]_VolumeTex("Volume Tex3D (R)", 3D) = "" {}
        // 1D transfer function packed into a 2D texture with height=1
        [NoScaleOffset]_LUT("Transfer 1D (optional)", 2D) = "white" {} // width=N, height=1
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

            // URP lighting/utility includes
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // Textures & samplers
            TEXTURE3D(_VolumeTex);
            SAMPLER(sampler_VolumeTex);

            TEXTURE2D(_LUT);
            SAMPLER(sampler_LUT);

            float4 _Tint;
            float  _Opacity;
            float4 _WindowLevel;     // xy = (Window, Level)
            float  _UseLUT;          // 0 = grayscale, 1 = use LUT

            float4x4 _WorldToVolume; // set from script
            float4 _ClipPlane;       // (n.xyz, d), world-space plane, positive = clipped

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 worldPos   : TEXCOORD0;
                float3 worldNrm   : TEXCOORD1;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 worldPos = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(worldPos);
                o.worldPos = worldPos;
                o.worldNrm = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            // Window/Level mapping; input v01 is [0,1] normalized intensity
            float wl_map(float v01, float2 WL)
            {
                // Classic WL on normalized domain:
                // display = saturate( (v01 - (Level - Window/2)) / Window )
                float low  = WL.y - WL.x * 0.5;
                float high = WL.y + WL.x * 0.5;
                return saturate( (v01 - low) / (high - low) );
            }

            float3 apply_lighting(float3 n, float3 baseColor)
            {
                // Simple lambert with main directional light
                Light mainLight = GetMainLight();
                float ndotl = saturate(dot(normalize(n), normalize(mainLight.direction)));
                return baseColor * (0.25 + 0.75 * ndotl);
            }

            half4 frag (Varyings i) : SV_Target
            {
                // Clip against plane: discard the positive side
                float planeSide = dot(_ClipPlane.xyz, i.worldPos) + _ClipPlane.w;
                if (planeSide > 0) discard;

                // World → normalized volume coords
                float3 uvw = mul(_WorldToVolume, float4(i.worldPos, 1.0)).xyz;

                // Outside volume?
                if (any(uvw < 0.0) || any(uvw > 1.0)) discard;

                // Sample 3D texture (R channel)
                float v = SAMPLE_TEXTURE3D(_VolumeTex, sampler_VolumeTex, uvw).r;

                // Window / Level
                float g = wl_map(v, _WindowLevel.xy);

                // Color: grayscale or LUT
                float3 col;
                if (_UseLUT >= 0.5)
                {
                    // Sample 1D LUT (use v-axis 0.5 since height=1)
                    col = SAMPLE_TEXTURE2D(_LUT, sampler_LUT, float2(g, 0.5)).rgb;
                }
                else
                {
                    col = float3(g, g, g);
                }

                // Simple lighting with mesh normal
                col = apply_lighting(i.worldNrm, col) * _Tint.rgb;

                return half4(col, _Opacity);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
