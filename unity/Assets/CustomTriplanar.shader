Shader "Custom/BetterTriplanar"
{
    Properties
    {
        _MainTex("Main Texture", 2D) = "white" {}
        _DetailTex("Detail Overlay", 2D) = "gray" {}
        _Scale("Texture Scale", Float) = 1.0
        _DetailScale("Detail Scale", Float) = 4.0
        _Tint("Tint Color", Color) = (1,1,1,1)

        // Defaults pushed brighter & higher contrast
        _Brightness("Brightness", Range(0,2)) = 1.2
        _Contrast("Contrast", Range(0,2)) = 1.2
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 posWS       : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            TEXTURE2D(_DetailTex);
            SAMPLER(sampler_DetailTex);

            float _Scale;
            float _DetailScale;
            float4 _Tint;
            float _Brightness;
            float _Contrast;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Triplanar blending weights
                float3 blending = abs(IN.normalWS);
                blending /= (blending.x + blending.y + blending.z + 1e-5);

                // Projected UVs
                float2 xProj = IN.posWS.yz * _Scale;
                float2 yProj = IN.posWS.xz * _Scale;
                float2 zProj = IN.posWS.xy * _Scale;

                half4 colX = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, xProj);
                half4 colY = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, yProj);
                half4 colZ = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, zProj);

                half4 baseCol = colX * blending.x + colY * blending.y + colZ * blending.z;

                // Detail overlay
                float2 dX = IN.posWS.yz * _DetailScale;
                float2 dY = IN.posWS.xz * _DetailScale;
                float2 dZ = IN.posWS.xy * _DetailScale;

                half4 detX = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, dX);
                half4 detY = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, dY);
                half4 detZ = SAMPLE_TEXTURE2D(_DetailTex, sampler_DetailTex, dZ);

                half4 detailCol = detX * blending.x + detY * blending.y + detZ * blending.z;

                // Apply detail as a subtle multiplier
                baseCol.rgb *= lerp(1.0, detailCol.rgb, 0.6);

                // Apply contrast (push away from mid-grey)
                baseCol.rgb = (baseCol.rgb - 0.5) * _Contrast + 0.5;

                // Apply brightness and tint
                baseCol.rgb *= _Brightness;
                baseCol.rgb *= _Tint.rgb;

                return half4(baseCol.rgb, 1);
            }
            ENDHLSL
        }
    }
}
