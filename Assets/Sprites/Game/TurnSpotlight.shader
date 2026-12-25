Shader "EdEN/Turn Spotlight"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Tint ("Light Color", Color) = (1, 0.79, 0.39, 1)
        _Softness ("Edge Softness", Range(0.05, 0.6)) = 0.28
        [HideInInspector] _WorldStrength ("World Strength", Float) = -1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Softness;
                float _WorldStrength;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half alpha : COLOR;
            };

            Varyings Vert(float3 position : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings output;
                output.position = TransformObjectToHClip(position);
                output.uv = uv;
                output.alpha = color.a;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // World quads receive a property block. The profile uses its UI vertex alpha.
                bool world = _WorldStrength >= 0.0;
                float2 uv = input.uv;
                float x = abs(2.0 * uv.x - 1.0);
                float y = uv.y;
                float width = world ? lerp(1.0, 0.32, y) : lerp(1.56, 0.4, y);
                float ray = x / width;
                float cone = 1.0 - smoothstep(1.0 - _Softness, 1.0, ray);
                float core = 1.0 - smoothstep(0.0, 0.68, ray);
                float shaft = cone * (0.26 + 0.18 * core + 0.16 * y);
                float halo = exp2(-3.6 * (x*x + 5.0 * (y-0.48)*(y-0.48)));
                float alpha;
                if (world)
                {
                    float pool = length(float2(x, (y - 0.07) * 15.0));
                    float floorLight = (1.0 - smoothstep(0.58, 0.99, pool)) * 0.42;
                    float rim = (1.0 - smoothstep(0.015, 0.085, abs(pool - 0.76))) * 0.32;
                    alpha = (shaft + halo * 0.36) * smoothstep(0.04, 0.12, y)
                          * (1.0 - smoothstep(0.72, 1.0, y)) + floorLight + rim;
                    alpha *= (1.0 - smoothstep(0.86, 1.0, x)) * _WorldStrength;
                }
                else
                {
                    float edge = min(1.0 - x, 2.7 * min(y, 1.0 - y));
                    float border = 1.0 - smoothstep(0.012, 0.032, edge);
                    alpha = (shaft + halo * 0.52 + border * 0.72) * input.alpha;
                }
                return half4(_Tint.rgb, saturate(alpha * _Tint.a));
            }
            ENDHLSL
        }
    }
}
